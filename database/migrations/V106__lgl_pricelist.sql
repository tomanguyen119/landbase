-- =============================================================================
-- LANDBASE – V106 Legal (lgl) and sales gate, price lists (prop): runtime grants, immutability triggers, the only write path of the
-- sales gate (hand-written, same principles as V100/V105; design: 02 §4, 03 §2.1 P-A, §3.9, §3.10)
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
GRANT SELECT, INSERT, UPDATE ON SCHEMA::lgl TO landbase_runtime;
GO
-- Legal evidence and price lists are soft-deleted (IsDeleted) or closed by status, never removed. A line of a DRAFT price-list version may
-- be removed (the trigger below refuses it once the version has left DRAFT).
DENY DELETE ON OBJECT::lgl.LegalDocumentType TO landbase_runtime;
DENY DELETE ON OBJECT::lgl.LegalDocument TO landbase_runtime;
DENY DELETE ON OBJECT::lgl.SalesGateCheck TO landbase_runtime;
DENY DELETE ON OBJECT::lgl.SalesGateDecision TO landbase_runtime;
DENY DELETE ON OBJECT::prop.PriceList TO landbase_runtime;
DENY DELETE ON OBJECT::prop.PriceListVersion TO landbase_runtime;
GRANT DELETE ON OBJECT::prop.PriceListLine TO landbase_runtime;
GO
-- ---------------------------------------------------------------------------------------------------------------------------------------
-- Legal documents: the content of a verified document is evidence and cannot change (a correction is a new document that supersedes it).
-- ---------------------------------------------------------------------------------------------------------------------------------------
CREATE OR ALTER TRIGGER lgl.TR_LegalDocument_Guard ON lgl.LegalDocument AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status <> 'DRAFT'
                 AND (i.TypeId <> d.TypeId OR i.ProjectId <> d.ProjectId OR ISNULL(i.SubdivisionId, -1) <> ISNULL(d.SubdivisionId, -1)
                   OR i.DocumentNo <> d.DocumentNo OR i.IssuedBy <> d.IssuedBy OR i.IssuedDate <> d.IssuedDate
                   OR ISNULL(i.EffectiveFrom, '19000101') <> ISNULL(d.EffectiveFrom, '19000101')
                   OR ISNULL(i.ExpiryDate, '19000101') <> ISNULL(d.ExpiryDate, '19000101') OR i.DocumentId <> d.DocumentId
                   OR ISNULL(i.VerifiedBy, -1) <> ISNULL(d.VerifiedBy, -1) OR i.LegalEntityId <> d.LegalEntityId
                   OR i.IsDeleted <> d.IsDeleted))
        THROW 51040, 'LGL_DOCUMENT_IMMUTABLE: a verified legal document cannot be changed or deleted; supersede it with a new document.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status = 'VERIFIED')
                       OR (d.Status = 'VERIFIED' AND i.Status IN ('EXPIRED', 'SUPERSEDED', 'REVOKED'))
                       OR (d.Status = 'EXPIRED' AND i.Status IN ('SUPERSEDED', 'REVOKED'))))
        THROW 51041, 'LGL_DOCUMENT_TRANSITION: invalid legal document status transition.', 1;
END;
GO
-- ---------------------------------------------------------------------------------------------------------------------------------------
-- Sales-gate decisions: PENDING_APPROVAL → APPROVED | REJECTED | CANCELLED; what was submitted (levels, snapshot, rule version) is frozen.
-- ---------------------------------------------------------------------------------------------------------------------------------------
CREATE OR ALTER TRIGGER lgl.TR_SalesGateDecision_Guard ON lgl.SalesGateDecision AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.FromLevel <> d.FromLevel OR i.ToLevel <> d.ToLevel OR i.SubdivisionId <> d.SubdivisionId OR i.ProjectId <> d.ProjectId
                  OR ISNULL(i.RuleVersionId, -1) <> ISNULL(d.RuleVersionId, -1) OR ISNULL(i.ChecksSnapshotJson, N'') <> ISNULL(d.ChecksSnapshotJson, N'')
                  OR i.Reason <> d.Reason OR i.IsDeleted <> d.IsDeleted OR i.LegalEntityId <> d.LegalEntityId)
        THROW 51042, 'LGL_GATE_DECISION_IMMUTABLE: a submitted sales-gate decision cannot be changed.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (d.Status <> 'PENDING_APPROVAL' AND (i.Status <> d.Status OR ISNULL(i.DecidedBy, -1) <> ISNULL(d.DecidedBy, -1)))
                  OR (d.Status = 'PENDING_APPROVAL' AND i.Status NOT IN ('PENDING_APPROVAL', 'APPROVED', 'REJECTED', 'CANCELLED')))
        THROW 51043, 'LGL_GATE_DECISION_TRANSITION: invalid sales-gate decision transition.', 1;
END;
GO
-- ---------------------------------------------------------------------------------------------------------------------------------------
-- The sales gate of a subdivision (V105 denies the column to the runtime login). Called only by the M04 writer that M05 invokes when a
-- sales-gate decision is approved, in the approval's transaction. Re-checks the level the decision was made from.
-- ---------------------------------------------------------------------------------------------------------------------------------------
CREATE OR ALTER PROCEDURE prj.usp_SetSalesGateLevel
    @SubdivisionId bigint, @FromLevel nvarchar(30), @ToLevel nvarchar(30), @UserId bigint, @At datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @ToLevel NOT IN (N'CLOSED', N'HOLD', N'DEPOSIT', N'CONTRACT') OR @FromLevel = @ToLevel
        THROW 51044, 'PRJ_SALES_GATE_LEVEL: invalid sales gate level.', 1;
    UPDATE prj.Subdivision
    SET SalesGateLevel = @ToLevel, SalesGateChangedAt = @At, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE Id = @SubdivisionId AND IsDeleted = 0 AND SalesGateLevel = @FromLevel;
    IF @@ROWCOUNT <> 1 THROW 51045, 'LGL_GATE_SNAPSHOT_STALE: the sales gate changed since the decision was made.', 1;
END;
GO
GRANT EXECUTE ON OBJECT::prj.usp_SetSalesGateLevel TO landbase_runtime;
GO
-- ---------------------------------------------------------------------------------------------------------------------------------------
-- Price-list versions (03 §3.9): DRAFT → PENDING_APPROVAL → APPROVED → ACTIVE → SUPERSEDED; PENDING_APPROVAL → DRAFT (returned) | REJECTED;
-- APPROVED → SUPERSEDED (a later version became active first). Prices, totals and the effective date are frozen once submitted.
-- ---------------------------------------------------------------------------------------------------------------------------------------
CREATE OR ALTER TRIGGER prop.TR_PriceListVersion_Guard ON prop.PriceListVersion AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status = 'PENDING_APPROVAL')
                       OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('DRAFT', 'APPROVED', 'REJECTED'))
                       OR (d.Status = 'APPROVED' AND i.Status IN ('ACTIVE', 'SUPERSEDED'))
                       OR (d.Status = 'ACTIVE' AND i.Status = 'SUPERSEDED')))
        THROW 51050, 'PROP_PRICELIST_TRANSITION: invalid price list version transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status NOT IN ('DRAFT')
                 AND (i.EffectiveFrom <> d.EffectiveFrom OR i.LineCount <> d.LineCount OR i.TotalValueExVat <> d.TotalValueExVat
                   OR i.TotalPrice <> d.TotalPrice OR ISNULL(i.RuleVersionsJson, N'') <> ISNULL(d.RuleVersionsJson, N'')
                   OR ISNULL(i.CalculatedAt, '19000101') <> ISNULL(d.CalculatedAt, '19000101') OR i.PriceListId <> d.PriceListId
                   OR i.VersionNo <> d.VersionNo OR i.IsDeleted <> d.IsDeleted))
        THROW 51051, 'PROP_PRICELIST_IMMUTABLE: a submitted price list version cannot be changed.', 1;
END;
GO
CREATE OR ALTER TRIGGER prop.TR_PriceListLine_DraftOnly ON prop.PriceListLine AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT PriceListVersionId FROM inserted UNION SELECT PriceListVersionId FROM deleted) x
               JOIN prop.PriceListVersion v ON v.Id = x.PriceListVersionId
               WHERE v.Status <> 'DRAFT')
        THROW 51052, 'PROP_PRICELIST_NOT_DRAFT: lines can change only while the price list version is a draft.', 1;
END;
GO
