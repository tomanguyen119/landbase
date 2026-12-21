-- =============================================================================
-- LANDBASE – V166 Project lifecycle stages + gate checklist (hand-written; ADR-113, audit agent A02)
-- prj.ProjectStage / prj.ProjectStageCheck come from the model (V002–V004, additive: two new tables, no change to existing rows).
-- This file only adds grants and the database defences of the two rules the service enforces:
--   * a stage is COMPLETED only when none of its required checks is still PENDING;
--   * the checks of a COMPLETED / SKIPPED stage do not change (reopen the stage first, with a reason).
-- Rollback: database/rollback/V166__prj_lifecycle_stages.rollback.sql
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- prj: SELECT / INSERT / UPDATE on the schema already granted (V105). Stages and checks are never deleted (history).
DENY DELETE ON OBJECT::prj.ProjectStage TO landbase_runtime;
DENY DELETE ON OBJECT::prj.ProjectStageCheck TO landbase_runtime;
DENY UPDATE ON OBJECT::prj.ProjectStage (TenantId, LegalEntityId, ProjectId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::prj.ProjectStageCheck (TenantId, StageId, ProjectId, CreatedAt, CreatedBy) TO landbase_runtime;
GO

CREATE OR ALTER TRIGGER prj.TR_ProjectStage_Gate ON prj.ProjectStage AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               JOIN prj.ProjectStageCheck c ON c.StageId = i.Id
               WHERE i.Status = 'COMPLETED' AND d.Status <> 'COMPLETED' AND c.IsRequired = 1 AND c.Status = 'PENDING')
        THROW 51660, 'PRJ_STAGE_GATE_OPEN: a stage is completed only when its required checks are done or not applicable.', 1;
END;
GO

CREATE OR ALTER TRIGGER prj.TR_ProjectStageCheck_Write ON prj.ProjectStageCheck AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN prj.ProjectStage s ON s.Id = i.StageId
               WHERE s.Status IN ('COMPLETED', 'SKIPPED') OR s.ProjectId <> i.ProjectId)
        THROW 51661, 'PRJ_STAGE_LOCKED: the checks of a completed or skipped stage do not change.', 1;
END;
GO

-- Lifecycle link land → investment case → project (A02): an APPROVED case created before its project existed may be linked to the project
-- once (ProjectId NULL → project), nothing else of the approved case changes. Same rules as V125 otherwise.
CREATE OR ALTER TRIGGER ivm.TR_InvestmentCase_Write ON ivm.InvestmentCase AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status IN ('APPROVED', 'CANCELLED')
                      AND NOT (d.Status = 'APPROVED' AND i.Status = 'APPROVED' AND d.ProjectId IS NULL AND i.ProjectId IS NOT NULL
                               AND ISNULL(i.ApprovedBy, 0) = ISNULL(d.ApprovedBy, 0) AND ISNULL(i.ApprovedAt, '19000101') = ISNULL(d.ApprovedAt, '19000101')
                               AND ISNULL(i.FeasibilityDocumentId, 0) = ISNULL(d.FeasibilityDocumentId, 0)
                               AND ISNULL(i.ApprovedSnapshotId, 0) = ISNULL(d.ApprovedSnapshotId, 0) AND i.CashFlowRevision = d.CashFlowRevision
                               AND ISNULL(i.PaybackMonths, -1) = ISNULL(d.PaybackMonths, -1)))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT' AND (i.TotalInvestment <> d.TotalInvestment OR i.ExpectedRevenue <> d.ExpectedRevenue
                      OR i.ExpectedProfit <> d.ExpectedProfit OR ISNULL(i.IrrPct, -1) <> ISNULL(d.IrrPct, -1) OR i.Title <> d.Title OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Id IS NOT NULL AND i.Status = 'APPROVED' AND i.ApprovedBy = i.CreatedBy))
        THROW 51201, 'IVM_CASE_TRANSITION: invalid investment case change.', 1;
END;
GO
