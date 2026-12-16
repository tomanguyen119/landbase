-- =============================================================================
-- LANDBASE – V104 AI platform (slice 1): runtime grants (hand-written, same principles as V100)
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
GRANT SELECT, INSERT, UPDATE ON SCHEMA::ai TO landbase_runtime;
GO
-- Conversation messages, tool executions, usage and guardrail events are evidence: append-only, never deleted.
DENY UPDATE, DELETE ON OBJECT::ai.Message TO landbase_runtime;
DENY UPDATE, DELETE ON OBJECT::ai.ToolExecution TO landbase_runtime;
DENY UPDATE, DELETE ON OBJECT::ai.UsageLog TO landbase_runtime;
DENY UPDATE, DELETE ON OBJECT::ai.GuardrailEvent TO landbase_runtime;
-- Configuration rows are soft-deleted (IsDeleted) or retired, never removed. The fallback chain of a profile is replaced as a whole,
-- so its lines (configuration, not evidence; every change is audited) may be deleted.
DENY DELETE ON OBJECT::ai.Setting TO landbase_runtime;
DENY DELETE ON OBJECT::ai.Provider TO landbase_runtime;
DENY DELETE ON OBJECT::ai.ModelCatalog TO landbase_runtime;
DENY DELETE ON OBJECT::ai.ModelProfile TO landbase_runtime;
DENY DELETE ON OBJECT::ai.DataPolicy TO landbase_runtime;
DENY DELETE ON OBJECT::ai.UsageBudget TO landbase_runtime;
DENY DELETE ON OBJECT::ai.Conversation TO landbase_runtime;
GRANT DELETE ON OBJECT::ai.ModelProfileFallback TO landbase_runtime;
GO
-- An approved data policy (what may leave for which provider) is immutable; it can only be retired by a newer approved one.
CREATE OR ALTER TRIGGER ai.TR_DataPolicy_Immutable ON ai.DataPolicy AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status IN ('APPROVED', 'RETIRED', 'REJECTED')
                 AND NOT (d.Status = 'APPROVED' AND i.Status = 'RETIRED'
                          AND i.DataClass = d.DataClass AND i.AllowedResidency = d.AllowedResidency AND i.PiiHandling = d.PiiHandling
                          AND i.ContentLogging = d.ContentLogging AND i.ConversationRetentionDays = d.ConversationRetentionDays
                          AND i.ApprovedBy = d.ApprovedBy AND i.ApprovedAt = d.ApprovedAt AND i.IsDeleted = d.IsDeleted))
        THROW 51020, 'AI_DATA_POLICY_IMMUTABLE: an approved AI data policy can only be retired.', 1;
END;
GO
