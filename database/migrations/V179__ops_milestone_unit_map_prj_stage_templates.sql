-- =============================================================================
-- LANDBASE – V179 Milestone → unit construction status mapping (LD-026) and stage templates per project type, no reopen, four eyes (LD-041)
-- (hand-written). The new tables and columns come from the model (V002–V004, additive: ops.MilestoneStatusMap, ops.MilestoneStatusMapUnit,
-- prj.StageTemplate; ops.Milestone.CorrectsMilestoneId / CorrectionReason / UnitsUpdated; prj.ProjectStage.RequiresSecondApproval /
-- AdjustsStageId / CloseRequestedBy / CloseRequestedAt and status PENDING_APPROVAL). RLS of the new tables is generated (V004).
-- This file adds the grants and the database defences of the rules the services enforce:
--   * a confirmed milestone is final (V124, unchanged) – a correction is a NEW milestone that names the confirmed one it corrects, with a reason;
--   * the scope of a milestone mapping and its unit list do not change once written (deactivate it and add another);
--   * a COMPLETED / SKIPPED stage never changes status again (no reopen; a correction is a new adjustment stage);
--   * the checks of a stage waiting for the second approval are locked like those of a closed stage;
--   * whether a stage needs a second approval and which stage it adjusts are fixed when the stage is created.
-- Rollback: database/rollback/V179__ops_milestone_unit_map_prj_stage_templates.rollback.sql
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ops: SELECT / INSERT / UPDATE on the schema already granted (V124). Mappings are deactivated, never deleted (history of what a milestone moved).
DENY DELETE ON OBJECT::ops.MilestoneStatusMap TO landbase_runtime;
DENY DELETE ON OBJECT::ops.MilestoneStatusMapUnit TO landbase_runtime;
DENY UPDATE ON OBJECT::ops.MilestoneStatusMap (TenantId, LegalEntityId, ProjectId, MilestoneCode, ScopeType, SubdivisionId, FloorFrom, FloorTo, CreatedAt, CreatedBy)
    TO landbase_runtime;
DENY UPDATE ON OBJECT::ops.MilestoneStatusMapUnit TO landbase_runtime;
DENY UPDATE ON OBJECT::ops.Milestone (CorrectsMilestoneId, CorrectionReason) TO landbase_runtime;
GO

-- V124 rules (PLANNED → REPORTED | CANCELLED; REPORTED → CONFIRMED | PLANNED; nothing changes once CONFIRMED / CANCELLED – no revoke) plus LD-026:
-- a correction milestone is created PLANNED and corrects a CONFIRMED milestone of the same project.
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
                      AND (i.ReachedDate <> d.ReachedDate OR i.EvidenceDocumentId <> d.EvidenceDocumentId OR i.ReportedBy <> d.ReportedBy))
                  OR (d.Id IS NOT NULL AND (ISNULL(i.CorrectsMilestoneId, 0) <> ISNULL(d.CorrectsMilestoneId, 0)
                      OR ISNULL(i.CorrectionReason, N'') <> ISNULL(d.CorrectionReason, N'')))
                  OR (d.Id IS NULL AND i.CorrectsMilestoneId IS NOT NULL
                      AND NOT EXISTS (SELECT 1 FROM ops.Milestone o WHERE o.Id = i.CorrectsMilestoneId AND o.ProjectId = i.ProjectId
                                      AND o.Status = 'CONFIRMED' AND o.IsDeleted = 0)))
        THROW 51190, 'OPS_MILESTONE_TRANSITION: invalid milestone change.', 1;
END;
GO

-- A UNITS mapping lists units of its own project only (the service checks it too; the unit list is written once with the mapping).
CREATE OR ALTER TRIGGER ops.TR_MilestoneStatusMapUnit_Write ON ops.MilestoneStatusMapUnit AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN ops.MilestoneStatusMap m ON m.Id = i.MapId
               WHERE m.ScopeType <> 'UNITS' OR m.TenantId <> i.TenantId)
        THROW 51191, 'OPS_MAP_SCOPE: units are listed only for a UNITS mapping of the same tenant.', 1;
END;
GO

-- prj: SELECT / INSERT / UPDATE on the schema already granted (V105). Templates are deactivated, never deleted.
DENY DELETE ON OBJECT::prj.StageTemplate TO landbase_runtime;
DENY UPDATE ON OBJECT::prj.StageTemplate (TenantId, ProjectType, StageCode, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::prj.ProjectStage (RequiresSecondApproval, AdjustsStageId) TO landbase_runtime;
GO

-- V166 gate (a stage is COMPLETED only with no required check PENDING) plus LD-041: a COMPLETED / SKIPPED stage never changes status again.
CREATE OR ALTER TRIGGER prj.TR_ProjectStage_Gate ON prj.ProjectStage AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status IN ('COMPLETED', 'SKIPPED') AND i.Status <> d.Status)
        THROW 51662, 'PRJ_STAGE_CLOSED: a completed or skipped stage is not reopened; add an adjustment stage.', 1;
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
               WHERE s.Status IN ('COMPLETED', 'SKIPPED', 'PENDING_APPROVAL') OR s.ProjectId <> i.ProjectId)
        THROW 51661, 'PRJ_STAGE_LOCKED: the checks of a completed, skipped or pending-approval stage do not change.', 1;
END;
GO
