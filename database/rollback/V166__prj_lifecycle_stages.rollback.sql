-- =============================================================================
-- LANDBASE – rollback of V166 (project lifecycle stages, ADR-113)
-- Data-preserving: removes the triggers and grants only. The two tables (prj.ProjectStage, prj.ProjectStageCheck) belong to the generated
-- baseline (V002–V004); they are dropped only when empty, so recorded lifecycle history is never lost by a rollback.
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
IF EXISTS (SELECT 1 FROM prj.ProjectStageCheck) OR EXISTS (SELECT 1 FROM prj.ProjectStage)
    PRINT 'prj.ProjectStage / prj.ProjectStageCheck contain data: tables kept (export them before any manual drop).';
ELSE
BEGIN
    -- The RLS policy lists the tables: remove them from it before dropping (policy name as generated in V004).
    DECLARE @sql nvarchar(max) = N'';
    SELECT @sql = @sql + N'ALTER SECURITY POLICY ' + QUOTENAME(SCHEMA_NAME(p.schema_id)) + N'.' + QUOTENAME(p.name) + N' DROP '
        + CASE pr.predicate_type WHEN 0 THEN N'FILTER' ELSE N'BLOCK' END + N' PREDICATE ON ' + QUOTENAME(SCHEMA_NAME(o.schema_id)) + N'.' + QUOTENAME(o.name)
        + CASE pr.predicate_type WHEN 1 THEN N' ' + pr.operation_desc ELSE N'' END + N';' + CHAR(10)
    FROM sys.security_predicates pr JOIN sys.security_policies p ON p.object_id = pr.object_id JOIN sys.objects o ON o.object_id = pr.target_object_id
    WHERE o.object_id IN (OBJECT_ID(N'prj.ProjectStageCheck'), OBJECT_ID(N'prj.ProjectStage'));
    EXEC sys.sp_executesql @sql;
    DROP TABLE prj.ProjectStageCheck;
    DROP TABLE prj.ProjectStage;
END;
GO
