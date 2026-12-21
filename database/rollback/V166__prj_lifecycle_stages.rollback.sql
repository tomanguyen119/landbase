-- =============================================================================
-- LANDBASE – rollback of V166 (project lifecycle stages, ADR-113)
-- Data-preserving: removes the triggers and grants only. The two tables (prj.ProjectStage, prj.ProjectStageCheck) belong to the generated
-- baseline (V002–V004); they are kept, so recorded lifecycle history is never lost and V166 can be applied again.
-- Run by the DBA as owner; the application must be on a version without /prj/projects/{id}/lifecycle first.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'prj.TR_ProjectStageCheck_Write', N'TR') IS NOT NULL DROP TRIGGER prj.TR_ProjectStageCheck_Write;
IF OBJECT_ID(N'prj.TR_ProjectStage_Gate', N'TR') IS NOT NULL DROP TRIGGER prj.TR_ProjectStage_Gate;
GO
-- Restore the V125 investment-case trigger (an approved case can no longer be linked to a project afterwards).
-- DRAFT → PENDING_APPROVAL | CANCELLED; PENDING_APPROVAL → APPROVED | DRAFT | CANCELLED; APPROVED / CANCELLED final; figures fixed once submitted.
CREATE OR ALTER TRIGGER ivm.TR_InvestmentCase_Write ON ivm.InvestmentCase AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status IN ('APPROVED', 'CANCELLED'))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT' AND (i.TotalInvestment <> d.TotalInvestment OR i.ExpectedRevenue <> d.ExpectedRevenue
                      OR i.ExpectedProfit <> d.ExpectedProfit OR ISNULL(i.IrrPct, -1) <> ISNULL(d.IrrPct, -1) OR i.Title <> d.Title OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Id IS NOT NULL AND i.Status = 'APPROVED' AND i.ApprovedBy = i.CreatedBy))
        THROW 51201, 'IVM_CASE_TRANSITION: invalid investment case change.', 1;
END;
GO
REVOKE DELETE ON OBJECT::prj.ProjectStage FROM landbase_runtime;
REVOKE DELETE ON OBJECT::prj.ProjectStageCheck FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::prj.ProjectStage (TenantId, LegalEntityId, ProjectId, CreatedAt, CreatedBy) FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::prj.ProjectStageCheck (TenantId, StageId, ProjectId, CreatedAt, CreatedBy) FROM landbase_runtime;
GO
-- The tables are kept (with or without rows): they belong to the generated baseline, so dropping them here would make V166 impossible to
-- apply again after this rollback (found by the rollback test of the audit, 12_IMPLEMENTATION_CHANGELOG §2). To remove them for good, take
-- them out of database/model and export any rows first (database/README.md rule 5).
DELETE FROM dbo.SchemaVersion WHERE Version = 166;   -- lets the migrator apply V166 again later
GO
