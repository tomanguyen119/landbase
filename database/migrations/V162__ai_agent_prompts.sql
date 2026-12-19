-- =============================================================================
-- LANDBASE – V162 AI agents: versioned agent prompts, usage by agent (hand-written; ADR-099)
-- Tables / columns come from the model (V002–V004): ai.AgentPrompt (RLS by tenant), ai.Message.PromptVersion, ai.UsageLog.AgentCode.
-- Guards below the application:
--   * an agent prompt version is never deleted, and its identity (agent, version number, source) never changes;
--   * once a version leaves DRAFT its content is frozen: DRAFT → ACTIVE (confirmed) → RETIRED (replaced by a newer confirmed version);
--     a conversation that used version N can always show what version N said.
-- Nothing business-related is seeded: version 1 of each agent is the product prompt shipped in code (AgentCatalog), written on first use.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY DELETE ON OBJECT::ai.AgentPrompt TO landbase_runtime;
DENY UPDATE ON OBJECT::ai.AgentPrompt (TenantId, AgentCode, VersionNo, Source, CreatedAt, CreatedBy) TO landbase_runtime;
GO

CREATE OR ALTER TRIGGER ai.TR_AgentPrompt_Guard ON ai.AgentPrompt AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status = 'ACTIVE') OR (d.Status = 'ACTIVE' AND i.Status = 'RETIRED')))
        THROW 51990, 'AI_PROMPT_VERSION_TRANSITION: invalid agent prompt status change.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status <> 'DRAFT'
                 AND (i.DisplayName <> d.DisplayName OR i.RoleText <> d.RoleText OR i.ScopeText <> d.ScopeText OR i.SystemPrompt <> d.SystemPrompt
                   OR i.ToolCodes <> d.ToolCodes OR ISNULL(i.RequiredPermissions, N'') <> ISNULL(d.RequiredPermissions, N'')
                   OR i.MaxActionLevel <> d.MaxActionLevel OR i.MemoryPolicy <> d.MemoryPolicy
                   OR ISNULL(i.Guardrails, N'') <> ISNULL(d.Guardrails, N'') OR ISNULL(i.Lexicon, N'') <> ISNULL(d.Lexicon, N'')
                   OR ISNULL(i.ContextTypes, N'') <> ISNULL(d.ContextTypes, N'') OR i.IsDeleted <> d.IsDeleted
                   OR ISNULL(i.ConfirmedBy, -1) <> ISNULL(d.ConfirmedBy, -1) OR ISNULL(i.ConfirmedAt, '19000101') <> ISNULL(d.ConfirmedAt, '19000101')))
        THROW 51991, 'AI_PROMPT_VERSION_FROZEN: a confirmed agent prompt version cannot be changed; create a new version.', 1;
END;
GO
