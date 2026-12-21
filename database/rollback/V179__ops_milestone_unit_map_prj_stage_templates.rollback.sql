-- =============================================================================
-- LANDBASE – rollback of V179 (LD-026 milestone → unit status mapping, LD-041 stage templates / no reopen / four eyes) – run by a DBA, after a
-- backup, together with a rollback of the application version that uses it.
-- Data-preserving: removes only what V179 added – the new trigger and the grants / denies of the runtime account – and restores the V124 / V166
-- trigger bodies. The tables and columns of LD-026 / LD-041 belong to the generated baseline (V002–V004) and are KEPT with their rows (mappings,
-- templates, correction links and second-approval data are history). V179 can then be applied again.
-- Target: SQL Server 2016+ (native RLS). On SQL Server 2014 the database is rolled back by restoring the pre-deploy backup
-- (deploy/windows-iis/HUONG-DAN-CAI-DAT-WS2016-SQL2014.md, "CSDL").
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'ops.TR_MilestoneStatusMapUnit_Write', N'TR') IS NOT NULL DROP TRIGGER ops.TR_MilestoneStatusMapUnit_Write;
GO

-- V124 body.
CREATE OR ALTER TRIGGER ops.TR_Milestone_Write ON ops.Milestone AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'PLANNED')
                  OR (d.Id IS NOT NULL AND d.Status IN ('CONFIRMED', 'CANCELLED'))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'PLANNED' AND i.Status IN ('REPORTED', 'CANCELLED'))
                            OR (d.Status = 'REPORTED' AND i.Status IN ('CONFIRMED', 'PLANNED'))))
                  OR (d.Id IS NOT NULL AND d.Status <> 'PLANNED' AND (i.MilestoneCode <> d.MilestoneCode OR ISNULL(i.SubdivisionId, 0) <> ISNULL(d.SubdivisionId, 0)
                      OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Id IS NOT NULL AND d.Status = 'REPORTED' AND i.Status = 'CONFIRMED'
                      AND (i.ReachedDate <> d.ReachedDate OR i.EvidenceDocumentId <> d.EvidenceDocumentId OR i.ReportedBy <> d.ReportedBy)))
        THROW 51190, 'OPS_MILESTONE_TRANSITION: invalid milestone change.', 1;
END;
GO

-- V166 bodies.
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

REVOKE DELETE ON OBJECT::ops.MilestoneStatusMap FROM landbase_runtime;
REVOKE DELETE ON OBJECT::ops.MilestoneStatusMapUnit FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::ops.MilestoneStatusMap (TenantId, LegalEntityId, ProjectId, MilestoneCode, ScopeType, SubdivisionId, FloorFrom, FloorTo, CreatedAt, CreatedBy)
    FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::ops.MilestoneStatusMapUnit FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::ops.Milestone (CorrectsMilestoneId, CorrectionReason) FROM landbase_runtime;
REVOKE DELETE ON OBJECT::prj.StageTemplate FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::prj.StageTemplate (TenantId, ProjectType, StageCode, CreatedAt, CreatedBy) FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::prj.ProjectStage (RequiresSecondApproval, AdjustsStageId) FROM landbase_runtime;
GO
DELETE FROM dbo.SchemaVersion WHERE Version = 179;   -- lets the migrator apply V179 again later
GO
