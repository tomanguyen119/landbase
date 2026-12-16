-- =============================================================================
-- LANDBASE – V102 workflow schema: runtime grants (hand-written, same principles as V100)
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
GRANT SELECT, INSERT, UPDATE ON SCHEMA::wf TO landbase_runtime;
GO
-- Approval history is evidence: append-only. Definitions, steps, instances and tasks are closed by status, never deleted.
DENY UPDATE, DELETE ON OBJECT::wf.WorkflowHistory TO landbase_runtime;
DENY DELETE ON SCHEMA::wf TO landbase_runtime;
-- A definition version is immutable once saved except for retiring it (IsActive 1 -> 0); steps of a saved version never change.
DENY UPDATE ON OBJECT::wf.WorkflowStep TO landbase_runtime;
GO
CREATE OR ALTER TRIGGER wf.TR_WorkflowDefinition_Immutable ON wf.WorkflowDefinition AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.WorkflowCode <> d.WorkflowCode OR i.DocumentType <> d.DocumentType OR i.VersionNo <> d.VersionNo
                  OR ISNULL(i.Variant, N'') <> ISNULL(d.Variant, N'') OR ISNULL(i.LegalEntityId, -1) <> ISNULL(d.LegalEntityId, -1)
                  OR ISNULL(i.MinAmount, -1) <> ISNULL(d.MinAmount, -1) OR ISNULL(i.MaxAmount, -1) <> ISNULL(d.MaxAmount, -1)
                  OR i.Priority <> d.Priority OR (d.IsActive = 0 AND i.IsActive = 1) OR i.TenantId <> d.TenantId)
        THROW 51010, 'WF_DEFINITION_IMMUTABLE: a saved workflow definition version can only be deactivated.', 1;
END;
GO
