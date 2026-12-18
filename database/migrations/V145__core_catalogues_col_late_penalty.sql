-- =============================================================================
-- LANDBASE – V145 Configurable catalogues (core) + late-payment penalty notices (col) (hand-written; ADR-082)
-- Part A: tenant catalogue items keep an immutable code; they are soft-deleted only (and only when never used – checked by the service);
--         values that already exist in the migrated free-code columns (customer segment, activity outcome) become system items of their tenant,
--         so old records stay valid and their codes stay selectable until a person deactivates them.
-- Part B: penalty policies are versioned and approved by another person; an approved policy is frozen (it may only be retired or closed by a
--         later version). Notice lines are immutable; notices move DRAFT → APPROVED → ISSUED, WAIVE_PENDING ⇄ back, → WAIVED, DRAFT → CANCELLED.
--         Nothing here touches col.Installment or the ledger: a notice is a document for the customer, not a receivable (BQ-18).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ------------------------------------------------------------------------------ Part A – catalogues
DENY DELETE ON OBJECT::core.CatalogueType TO landbase_runtime;
DENY DELETE ON OBJECT::core.CatalogueItem TO landbase_runtime;
DENY UPDATE ON OBJECT::core.CatalogueItem (TenantId, TypeId, ItemCode, ParentItemId, IsSystem, CreatedAt, CreatedBy) TO landbase_runtime;
GO

-- A used or system item is never (soft-)deleted; a child's parent is a top-level item of the same type and tenant.
CREATE OR ALTER TRIGGER core.TR_CatalogueItem_Write ON core.CatalogueItem AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.IsDeleted = 1 AND d.IsDeleted = 0 AND (d.IsSystem = 1 OR d.FirstUsedAt IS NOT NULL))
        THROW 51450, 'CATALOGUE_ITEM_IN_USE: a system or used catalogue item cannot be deleted.', 1;
    IF EXISTS (SELECT 1 FROM inserted i
               WHERE i.ParentItemId IS NOT NULL AND NOT EXISTS (
                   SELECT 1 FROM core.CatalogueItem p WHERE p.Id = i.ParentItemId AND p.TenantId = i.TenantId AND p.TypeId = i.TypeId
                     AND p.ParentItemId IS NULL))
        THROW 51451, 'CATALOGUE_PARENT_INVALID: the parent must be a top-level item of the same catalogue.', 1;
END;
GO

-- Catalogue types whose items come from existing data (the start-up registrar keeps name / flags in step with the code afterwards).
MERGE core.CatalogueType AS t
USING (VALUES (N'CRM_CUSTOMER_SEGMENT', N'M08', N'Phân khúc khách hàng'), (N'CRM_ACTIVITY_OUTCOME', N'M08', N'Kết quả hoạt động chăm sóc'))
      AS s (TypeCode, OwnerModule, Name) ON t.TypeCode = s.TypeCode
WHEN NOT MATCHED THEN INSERT (TypeCode, OwnerModule, Name, AllowCustomItems, AllowChildren, AllowColor, SystemItemsLocked)
                      VALUES (s.TypeCode, s.OwnerModule, s.Name, 1, 0, 0, 0);
GO

-- Existing values → system items of each tenant (row-level security is switched off for this transaction only: the migration reads every tenant).
ALTER SECURITY POLICY sec.[rls_crm] WITH (STATE = OFF);
ALTER SECURITY POLICY sec.[rls_core] WITH (STATE = OFF);
GO
INSERT core.CatalogueItem (TenantId, TypeId, ItemCode, Label, SortOrder, IsActive, IsSystem, FirstUsedAt)
SELECT v.TenantId, ty.Id, v.Code, v.Code, 0, 1, 1, SYSUTCDATETIME()
FROM (SELECT DISTINCT TenantId, SegmentCode AS Code FROM crm.Customer WHERE SegmentCode IS NOT NULL) v
JOIN core.CatalogueType ty ON ty.TypeCode = N'CRM_CUSTOMER_SEGMENT'
WHERE NOT EXISTS (SELECT 1 FROM core.CatalogueItem x WHERE x.TenantId = v.TenantId AND x.TypeId = ty.Id AND x.ItemCode = v.Code AND x.IsDeleted = 0);
INSERT core.CatalogueItem (TenantId, TypeId, ItemCode, Label, SortOrder, IsActive, IsSystem, FirstUsedAt)
SELECT v.TenantId, ty.Id, v.Code, v.Code, 0, 1, 1, SYSUTCDATETIME()
FROM (SELECT DISTINCT TenantId, OutcomeCode AS Code FROM crm.Activity WHERE OutcomeCode IS NOT NULL) v
JOIN core.CatalogueType ty ON ty.TypeCode = N'CRM_ACTIVITY_OUTCOME'
WHERE NOT EXISTS (SELECT 1 FROM core.CatalogueItem x WHERE x.TenantId = v.TenantId AND x.TypeId = ty.Id AND x.ItemCode = v.Code AND x.IsDeleted = 0);
GO
ALTER SECURITY POLICY sec.[rls_crm] WITH (STATE = ON);
ALTER SECURITY POLICY sec.[rls_core] WITH (STATE = ON);
GO

-- ------------------------------------------------------------------------------ Part B – late-payment penalties
IF OBJECT_ID(N'col.PenaltyNoticeNo', N'SO') IS NULL CREATE SEQUENCE col.PenaltyNoticeNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 20;
GO
DENY DELETE ON OBJECT::col.PenaltyPolicy TO landbase_runtime;
DENY DELETE ON OBJECT::col.PenaltyNotice TO landbase_runtime;
DENY DELETE, UPDATE ON OBJECT::col.PenaltyNoticeLine TO landbase_runtime;
DENY UPDATE ON OBJECT::col.PenaltyPolicy (TenantId, LegalEntityId, ProjectId, VersionNo, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::col.PenaltyNotice (TenantId, LegalEntityId, NoticeNo, TransactionId, ProjectId, PeriodTo, TotalAmount, LineCount, CreatedAt, CreatedBy)
    TO landbase_runtime;
GO

-- Policy: the content is frozen once submitted; an approved version only changes to RETIRED or gets an earlier-or-equal EffectiveTo (closed by a
-- later version). DRAFT → PENDING_APPROVAL → APPROVED | REJECTED | DRAFT (returned / withdrawn); APPROVED → RETIRED.
CREATE OR ALTER TRIGGER col.TR_PenaltyPolicy_Write ON col.PenaltyPolicy AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status = 'PENDING_APPROVAL')
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'REJECTED', 'DRAFT'))
                            OR (d.Status = 'APPROVED' AND i.Status = 'RETIRED')))
                  OR (d.Status <> 'DRAFT' AND (i.RateType <> d.RateType OR ISNULL(i.RatePct, -1) <> ISNULL(d.RatePct, -1)
                        OR ISNULL(i.FixedAmountPerDay, -1) <> ISNULL(d.FixedAmountPerDay, -1) OR i.GraceDays <> d.GraceDays
                        OR i.GraceSource <> d.GraceSource OR i.StartRule <> d.StartRule OR i.CapBasis <> d.CapBasis
                        OR ISNULL(i.CapPct, -1) <> ISNULL(d.CapPct, -1) OR i.Components <> d.Components OR i.EffectiveFrom <> d.EffectiveFrom
                        OR ISNULL(i.ContractTemplateCode, N'') <> ISNULL(d.ContractTemplateCode, N'') OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Status IN ('APPROVED', 'RETIRED', 'REJECTED')
                      AND ISNULL(i.EffectiveTo, '99991231') > ISNULL(d.EffectiveTo, '99991231')))
        THROW 51452, 'COL_PENALTY_POLICY_FROZEN: a submitted or approved penalty policy cannot be changed.', 1;
END;
GO

-- Notice: DRAFT → APPROVED | CANCELLED; APPROVED → ISSUED | WAIVE_PENDING; ISSUED → WAIVE_PENDING; WAIVE_PENDING → WAIVED | back to its
-- previous status. WAIVED, CANCELLED are final.
CREATE OR ALTER TRIGGER col.TR_PenaltyNotice_Transition ON col.PenaltyNotice AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('APPROVED', 'CANCELLED'))
                            OR (d.Status = 'APPROVED' AND i.Status IN ('ISSUED', 'WAIVE_PENDING'))
                            OR (d.Status = 'ISSUED' AND i.Status = 'WAIVE_PENDING')
                            OR (d.Status = 'WAIVE_PENDING' AND (i.Status = 'WAIVED' OR i.Status = d.WaiveFromStatus))))
                  OR (d.Status IN ('WAIVED', 'CANCELLED') AND i.IsDeleted <> d.IsDeleted))
        THROW 51453, 'COL_PENALTY_NOTICE_TRANSITION: invalid penalty notice change.', 1;
END;
GO
