-- =============================================================================
-- LANDBASE – V164 Investment analytics + plans / targets (hand-written; ADR-102)
-- ivm.CashFlowLine / ivm.AnalyticsSnapshot: the cash-flow schedule of an investment case and the computed results (NPV, IRR…) frozen on approval.
-- rpt.TargetPlan / rpt.TargetLine: versioned target plans approved through workflow TARGET_PLAN ("vs target" on dashboards and Report Studio).
-- Tables come from the model (V002–V004); this file only grants and adds the guard triggers.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ivm: SELECT / INSERT / UPDATE on the schema already granted (V125). Draft cash flows are saved as a whole.
GRANT DELETE ON OBJECT::ivm.CashFlowLine TO landbase_runtime;
DENY DELETE ON OBJECT::ivm.AnalyticsSnapshot TO landbase_runtime;
DENY UPDATE ON OBJECT::ivm.AnalyticsSnapshot (TenantId, CaseId, Revision, ComputedAt, ComputedBy, InputJson, ResultJson) TO landbase_runtime;
GO

-- rpt: plans are soft-deleted / cancelled, lines of a draft are replaced as a whole.
GRANT INSERT, UPDATE ON OBJECT::rpt.TargetPlan TO landbase_runtime;
GRANT INSERT, DELETE ON OBJECT::rpt.TargetLine TO landbase_runtime;
DENY DELETE ON OBJECT::rpt.TargetPlan TO landbase_runtime;
DENY UPDATE ON OBJECT::rpt.TargetPlan (TenantId, LegalEntityId, PlanCode, VersionNo, PeriodType, CreatedAt, CreatedBy) TO landbase_runtime;
GO

-- A cash flow changes only while its case is a draft.
CREATE OR ALTER TRIGGER ivm.TR_CashFlowLine_Write ON ivm.CashFlowLine AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT CaseId FROM inserted UNION SELECT CaseId FROM deleted) x
               JOIN ivm.InvestmentCase c ON c.Id = x.CaseId WHERE c.Status <> 'DRAFT')
        THROW 51640, 'IVM_CASHFLOW_LOCKED: the cash flow changes only while the case is a draft.', 1;
END;
GO

-- A snapshot is immutable; the only change is freezing it once (approval of its case).
CREATE OR ALTER TRIGGER ivm.TR_AnalyticsSnapshot_Write ON ivm.AnalyticsSnapshot AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.IsFrozen = 1 OR i.IsFrozen = 0 OR i.FrozenAt IS NULL)
        THROW 51641, 'IVM_SNAPSHOT_FROZEN: an analytics snapshot is immutable once frozen.', 1;
END;
GO

-- Lines change only while the plan is a draft; an approved / superseded plan keeps its figures.
CREATE OR ALTER TRIGGER rpt.TR_TargetLine_Write ON rpt.TargetLine AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT PlanId FROM inserted UNION SELECT PlanId FROM deleted) x
               JOIN rpt.TargetPlan p ON p.Id = x.PlanId WHERE p.Status <> 'DRAFT')
        THROW 51642, 'RPT_TARGET_LOCKED: target lines change only while the plan is a draft.', 1;
END;
GO

-- DRAFT → PENDING_APPROVAL | CANCELLED; PENDING_APPROVAL → APPROVED | DRAFT | CANCELLED; APPROVED → SUPERSEDED; never approved by its author.
CREATE OR ALTER TRIGGER rpt.TR_TargetPlan_Write ON rpt.TargetPlan AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status IN ('SUPERSEDED', 'CANCELLED') AND (i.Status <> d.Status OR i.Title <> d.Title))
                  OR (d.Id IS NOT NULL AND d.Status = 'APPROVED' AND i.Status NOT IN ('APPROVED', 'SUPERSEDED'))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status AND NOT (
                         (d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                      OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))
                      OR (d.Status = 'APPROVED' AND i.Status = 'SUPERSEDED')))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT' AND i.Title <> d.Title)
                  OR (i.Status = 'APPROVED' AND i.ApprovedBy = i.CreatedBy))
        THROW 51643, 'RPT_TARGET_TRANSITION: invalid target plan change.', 1;
END;
GO
