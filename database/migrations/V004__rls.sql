-- =============================================================================
-- LANDBASE – V004 row-level security: predicate functions + one security policy per schema
-- GENERATED from database/model/landbase.model.mjs – DO NOT EDIT BY HAND
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF DATABASE_PRINCIPAL_ID(N'landbase_system') IS NULL CREATE ROLE landbase_system AUTHORIZATION dbo;
GO
IF DATABASE_PRINCIPAL_ID(N'landbase_runtime') IS NULL CREATE ROLE landbase_runtime AUTHORIZATION dbo;
GO
-- Cross-tenant bypass needs BOTH the session flag IsSystem = 1 AND membership of landbase_system (only the Worker login has it):
-- an application bug in the API cannot grant itself the bypass. No session context => no row (fail closed).
CREATE OR ALTER FUNCTION sec.fn_rls_tenant (@TenantId bigint)
RETURNS TABLE WITH SCHEMABINDING
AS RETURN
    SELECT 1 AS ok
    WHERE @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)
       OR ( CAST(SESSION_CONTEXT(N'IsSystem') AS bit) = 1
            AND IS_ROLEMEMBER(N'landbase_system') = 1
            AND (SESSION_CONTEXT(N'TenantId') IS NULL OR @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)) );
GO
CREATE OR ALTER FUNCTION sec.fn_rls_tenant_le (@TenantId bigint, @LegalEntityId bigint)
RETURNS TABLE WITH SCHEMABINDING
AS RETURN
    SELECT 1 AS ok
    WHERE ( @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)
            AND @LegalEntityId IN (SELECT TRY_CAST(s.value AS bigint)
                                   FROM STRING_SPLIT(CAST(SESSION_CONTEXT(N'LegalEntityIds') AS nvarchar(4000)), N',') s) )
       OR ( CAST(SESSION_CONTEXT(N'IsSystem') AS bit) = 1
            AND IS_ROLEMEMBER(N'landbase_system') = 1
            AND (SESSION_CONTEXT(N'TenantId') IS NULL OR @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)) );
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_core' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_core];
GO
CREATE SECURITY POLICY sec.[rls_core]
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[LegalEntity],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[LegalEntity] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[LegalEntity] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[LegalEntityOwnership],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[LegalEntityOwnership] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[LegalEntityOwnership] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[UserLegalEntity],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[UserLegalEntity] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[UserLegalEntity] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[Role],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[Role] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[Role] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[RolePermission],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[RolePermission] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[RolePermission] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[RoleAssignment],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[RoleAssignment] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[RoleAssignment] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [core].[SigningAuthority],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [core].[SigningAuthority] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [core].[SigningAuthority] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessRuleVersion],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessRuleVersion] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessRuleVersion] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessRuleEvaluation],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessRuleEvaluation] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessRuleEvaluation] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[RuleEngineEvaluation],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[RuleEngineEvaluation] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[RuleEngineEvaluation] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[CatalogueItem],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[CatalogueItem] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[CatalogueItem] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[OutboxMessage],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[OutboxMessage] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[OutboxMessage] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[InboxMessage],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[InboxMessage] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[InboxMessage] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AuditLog],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AuditLog] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AuditLog] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[Notification],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[Notification] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[Notification] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[MessageLog],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[MessageLog] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[MessageLog] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[MessageAutomation],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[MessageAutomation] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[MessageAutomation] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[MessageAutomationSent],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[MessageAutomationSent] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[MessageAutomationSent] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [core].[AutomationRule],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [core].[AutomationRule] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [core].[AutomationRule] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AutomationRuleVersion],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AutomationRuleVersion] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AutomationRuleVersion] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AutomationExecution],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AutomationExecution] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AutomationExecution] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[IdempotencyRecord],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[IdempotencyRecord] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[IdempotencyRecord] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[CustomFieldDefinition],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[CustomFieldDefinition] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[CustomFieldDefinition] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[TenantSetting],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[TenantSetting] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[TenantSetting] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessProfile],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessProfile] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessProfile] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessModuleSetting],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessModuleSetting] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessModuleSetting] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessConfigChange],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessConfigChange] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[BusinessConfigChange] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[CustomFieldOption],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[CustomFieldOption] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[CustomFieldOption] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[CustomFieldValue],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[CustomFieldValue] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[CustomFieldValue] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[FormulaVariable],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[FormulaVariable] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[FormulaVariable] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[Formula],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[Formula] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[Formula] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[FormulaVersion],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[FormulaVersion] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[FormulaVersion] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[FormulaEvaluation],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[FormulaEvaluation] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[FormulaEvaluation] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AdminUnitImport],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AdminUnitImport] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AdminUnitImport] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AdminUnitImportRow],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AdminUnitImportRow] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [core].[AdminUnitImportRow] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_wf' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_wf];
GO
CREATE SECURITY POLICY sec.[rls_wf]
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowDefinition],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowDefinition] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowDefinition] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowStep],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowStep] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowStep] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowInstance],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowInstance] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowInstance] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowTask],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowTask] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowTask] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowHistory],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowHistory] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[WorkflowHistory] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[ApprovalDelegation],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[ApprovalDelegation] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [wf].[ApprovalDelegation] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_doc' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_doc];
GO
CREATE SECURITY POLICY sec.[rls_doc]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [doc].[Document],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [doc].[Document] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [doc].[Document] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [doc].[DocumentVersion],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [doc].[DocumentVersion] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [doc].[DocumentVersion] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [doc].[ShareLinkAccess],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [doc].[ShareLinkAccess] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [doc].[ShareLinkAccess] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_ai' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_ai];
GO
CREATE SECURITY POLICY sec.[rls_ai]
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[Setting],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[Setting] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[Setting] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[Provider],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[Provider] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[Provider] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[ModelCatalog],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[ModelCatalog] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[ModelCatalog] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[ModelProfile],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[ModelProfile] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[ModelProfile] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[ModelProfileFallback],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[ModelProfileFallback] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[ModelProfileFallback] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[DataPolicy],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[DataPolicy] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[DataPolicy] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[UsageBudget],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[UsageBudget] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[UsageBudget] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[Conversation],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[Conversation] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[Conversation] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[Message],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[Message] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[Message] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[ToolExecution],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[ToolExecution] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[ToolExecution] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[UsageLog],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[UsageLog] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[UsageLog] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[AgentPrompt],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[AgentPrompt] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[AgentPrompt] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[GuardrailEvent],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[GuardrailEvent] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[GuardrailEvent] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[EvalRun],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[EvalRun] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[EvalRun] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[EvalResult],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[EvalResult] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ai].[EvalResult] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_hr' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_hr];
GO
CREATE SECURITY POLICY sec.[rls_hr]
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [hr].[Department],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hr].[Department] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hr].[Department] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [hr].[Position],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hr].[Position] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hr].[Position] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [hr].[EmployeeProfile],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hr].[EmployeeProfile] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hr].[EmployeeProfile] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_prj' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_prj];
GO
CREATE SECURITY POLICY sec.[rls_prj]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prj].[Project],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prj].[Project] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prj].[Project] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prj].[ProjectPhase],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prj].[ProjectPhase] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prj].[ProjectPhase] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prj].[Subdivision],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prj].[Subdivision] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prj].[Subdivision] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [prj].[ProjectMember],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prj].[ProjectMember] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prj].[ProjectMember] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prj].[ProjectStage],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prj].[ProjectStage] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prj].[ProjectStage] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [prj].[StageTemplate],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prj].[StageTemplate] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prj].[StageTemplate] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [prj].[ProjectStageCheck],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prj].[ProjectStageCheck] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prj].[ProjectStageCheck] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_lgl' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_lgl];
GO
CREATE SECURITY POLICY sec.[rls_lgl]
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [lgl].[LegalDocumentType],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [lgl].[LegalDocumentType] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [lgl].[LegalDocumentType] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [lgl].[LegalDocument],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [lgl].[LegalDocument] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [lgl].[LegalDocument] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [lgl].[SalesGateCheck],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [lgl].[SalesGateCheck] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [lgl].[SalesGateCheck] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [lgl].[SalesGateDecision],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [lgl].[SalesGateDecision] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [lgl].[SalesGateDecision] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [lgl].[LegalExpiryAlert],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [lgl].[LegalExpiryAlert] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [lgl].[LegalExpiryAlert] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [lgl].[LegalHold],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [lgl].[LegalHold] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [lgl].[LegalHold] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [lgl].[LegalHoldEvent],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [lgl].[LegalHoldEvent] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [lgl].[LegalHoldEvent] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_prop' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_prop];
GO
CREATE SECURITY POLICY sec.[rls_prop]
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [prop].[PropertyType],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prop].[PropertyType] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prop].[PropertyType] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[Property],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[Property] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[Property] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[PriceList],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[PriceList] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[PriceList] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[PriceListVersion],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[PriceListVersion] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[PriceListVersion] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [prop].[PriceListLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prop].[PriceListLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prop].[PriceListLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[SalesPolicy],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[SalesPolicy] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[SalesPolicy] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[PaymentPlanTemplate],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[PaymentPlanTemplate] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [prop].[PaymentPlanTemplate] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [prop].[PaymentPlanTemplateLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prop].[PaymentPlanTemplateLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prop].[PaymentPlanTemplateLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [prop].[PropertyStatusHistory],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prop].[PropertyStatusHistory] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [prop].[PropertyStatusHistory] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_crm' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_crm];
GO
CREATE SECURITY POLICY sec.[rls_crm]
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[Customer],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[Customer] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[Customer] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerIdentity],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerIdentity] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerIdentity] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerContactPoint],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerContactPoint] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerContactPoint] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerProjectLink],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerProjectLink] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerProjectLink] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerEntityLink],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerEntityLink] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerEntityLink] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[Consent],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[Consent] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[Consent] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [crm].[Lead],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [crm].[Lead] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [crm].[Lead] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [crm].[Opportunity],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [crm].[Opportunity] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [crm].[Opportunity] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [crm].[OpportunityInterest],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [crm].[OpportunityInterest] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [crm].[OpportunityInterest] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[LeadTag],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[LeadTag] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[LeadTag] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerTag],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerTag] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerTag] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [crm].[Activity],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [crm].[Activity] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [crm].[Activity] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[PiiReveal],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[PiiReveal] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[PiiReveal] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[DuplicateCandidate],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[DuplicateCandidate] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[DuplicateCandidate] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerMerge],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerMerge] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerMerge] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerProtection],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerProtection] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[CustomerProtection] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_sal' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_sal];
GO
CREATE SECURITY POLICY sec.[rls_sal]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Transaction],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Transaction] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Transaction] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [sal].[TransactionStatusHistory],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [sal].[TransactionStatusHistory] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [sal].[TransactionStatusHistory] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [sal].[TransactionParty],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [sal].[TransactionParty] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [sal].[TransactionParty] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Hold],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Hold] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Hold] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Quotation],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Quotation] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Quotation] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [sal].[QuotationPolicyLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [sal].[QuotationPolicyLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [sal].[QuotationPolicyLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[PromotionReservation],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[PromotionReservation] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[PromotionReservation] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Deposit],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Deposit] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Deposit] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Cancellation],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Cancellation] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[Cancellation] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[UnitSwap],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[UnitSwap] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [sal].[UnitSwap] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_ctr' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_ctr];
GO
CREATE SECURITY POLICY sec.[rls_ctr]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[ContractTemplate],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[ContractTemplate] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[ContractTemplate] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[GeneratedDocument],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[GeneratedDocument] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[GeneratedDocument] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[Contract],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[Contract] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[Contract] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[ContractVersion],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[ContractVersion] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[ContractVersion] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[ContractCheck],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[ContractCheck] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[ContractCheck] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[PaymentMethodChange],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[PaymentMethodChange] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ctr].[PaymentMethodChange] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_agy' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_agy];
GO
CREATE SECURITY POLICY sec.[rls_agy]
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [agy].[AgencyPartner],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [agy].[AgencyPartner] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [agy].[AgencyPartner] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[AgencyContract],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[AgencyContract] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[AgencyContract] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [agy].[DistributionAllocation],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [agy].[DistributionAllocation] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [agy].[DistributionAllocation] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[CommissionPolicy],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[CommissionPolicy] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[CommissionPolicy] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[CommissionStatement],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[CommissionStatement] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[CommissionStatement] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[CommissionLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[CommissionLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[CommissionLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[CommissionAccountingEvent],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[CommissionAccountingEvent] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [agy].[CommissionAccountingEvent] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_mkt' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_mkt];
GO
CREATE SECURITY POLICY sec.[rls_mkt]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [mkt].[Campaign],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [mkt].[Campaign] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [mkt].[Campaign] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [mkt].[CampaignCost],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [mkt].[CampaignCost] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [mkt].[CampaignCost] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_cs' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_cs];
GO
CREATE SECURITY POLICY sec.[rls_cs]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [cs].[Ticket],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [cs].[Ticket] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [cs].[Ticket] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [cs].[TicketActivity],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [cs].[TicketActivity] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [cs].[TicketActivity] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_gl' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_gl];
GO
CREATE SECURITY POLICY sec.[rls_gl]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [gl].[Account],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [gl].[Account] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [gl].[Account] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [gl].[FiscalPeriod],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [gl].[FiscalPeriod] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [gl].[FiscalPeriod] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [gl].[JournalEntry],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [gl].[JournalEntry] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [gl].[JournalEntry] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [gl].[PostingRule],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [gl].[PostingRule] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [gl].[PostingRule] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [gl].[JournalLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [gl].[JournalLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [gl].[JournalLine] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_fin' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_fin];
GO
CREATE SECURITY POLICY sec.[rls_fin]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[CashAccount],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[CashAccount] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[CashAccount] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[Refund],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[Refund] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[Refund] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[PaymentRequest],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[PaymentRequest] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[PaymentRequest] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [fin].[PaymentAllocation],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [fin].[PaymentAllocation] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [fin].[PaymentAllocation] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[Payment],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[Payment] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[Payment] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[BankStatement],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[BankStatement] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [fin].[BankStatement] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [fin].[BankStatementLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [fin].[BankStatementLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [fin].[BankStatementLine] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_pur' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_pur];
GO
CREATE SECURITY POLICY sec.[rls_pur]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[Supplier],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[Supplier] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[Supplier] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[SupplierBankChange],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[SupplierBankChange] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[SupplierBankChange] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[PurchaseRequest],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[PurchaseRequest] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[PurchaseRequest] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[PurchaseRequestLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[PurchaseRequestLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[PurchaseRequestLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[PurchaseOrder],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[PurchaseOrder] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[PurchaseOrder] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[PurchaseOrderLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[PurchaseOrderLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[PurchaseOrderLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[GoodsReceipt],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[GoodsReceipt] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[GoodsReceipt] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[GoodsReceiptLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[GoodsReceiptLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[GoodsReceiptLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[VendorOrderResponse],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[VendorOrderResponse] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[VendorOrderResponse] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[SupplierInvoice],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[SupplierInvoice] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[SupplierInvoice] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[ContractorContract],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[ContractorContract] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[ContractorContract] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[VariationOrder],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[VariationOrder] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[VariationOrder] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[ContractorContractLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[ContractorContractLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[ContractorContractLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[VariationOrderLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[VariationOrderLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[VariationOrderLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[WorkAcceptance],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[WorkAcceptance] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[WorkAcceptance] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[WorkAcceptanceLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[WorkAcceptanceLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [pur].[WorkAcceptanceLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[PaymentCertificate],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[PaymentCertificate] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pur].[PaymentCertificate] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_bud' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_bud];
GO
CREATE SECURITY POLICY sec.[rls_bud]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [bud].[Budget],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [bud].[Budget] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [bud].[Budget] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [bud].[BudgetLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [bud].[BudgetLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [bud].[BudgetLine] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_ast' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_ast];
GO
CREATE SECURITY POLICY sec.[rls_ast]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ast].[Asset],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ast].[Asset] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ast].[Asset] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ast].[DepreciationRun],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ast].[DepreciationRun] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ast].[DepreciationRun] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ast].[DepreciationLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ast].[DepreciationLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ast].[DepreciationLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ast].[AssetMovement],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ast].[AssetMovement] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ast].[AssetMovement] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_ops' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_ops];
GO
CREATE SECURITY POLICY sec.[rls_ops]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ops].[Milestone],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ops].[Milestone] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ops].[Milestone] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ops].[MilestoneStatusMap],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ops].[MilestoneStatusMap] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ops].[MilestoneStatusMap] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ops].[MilestoneStatusMapUnit],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ops].[MilestoneStatusMapUnit] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ops].[MilestoneStatusMapUnit] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_land' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_land];
GO
CREATE SECURITY POLICY sec.[rls_land]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [land].[Parcel],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [land].[Parcel] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [land].[Parcel] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_ivm' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_ivm];
GO
CREATE SECURITY POLICY sec.[rls_ivm]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ivm].[InvestmentCase],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ivm].[InvestmentCase] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [ivm].[InvestmentCase] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ivm].[CaseParcel],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ivm].[CaseParcel] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ivm].[CaseParcel] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ivm].[CashFlowLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ivm].[CashFlowLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ivm].[CashFlowLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [ivm].[AnalyticsSnapshot],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ivm].[AnalyticsSnapshot] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [ivm].[AnalyticsSnapshot] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_hdo' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_hdo];
GO
CREATE SECURITY POLICY sec.[rls_hdo]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[HandoverPlan],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[HandoverPlan] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[HandoverPlan] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[HandoverItem],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[HandoverItem] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[HandoverItem] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[HandoverItemStatusHistory],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[HandoverItemStatusHistory] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[HandoverItemStatusHistory] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[EligibilityCheck],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[EligibilityCheck] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[EligibilityCheck] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[EligibilityCheckResult],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[EligibilityCheckResult] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[EligibilityCheckResult] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[HandoverMinutes],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[HandoverMinutes] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[HandoverMinutes] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[DefectCategory],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[DefectCategory] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[DefectCategory] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[ChecklistTemplate],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[ChecklistTemplate] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[ChecklistTemplate] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[ChecklistTemplateItem],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[ChecklistTemplateItem] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[ChecklistTemplateItem] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[Inspection],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[Inspection] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[Inspection] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[InspectionResult],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[InspectionResult] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[InspectionResult] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[Defect],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[Defect] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [hdo].[Defect] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[DefectAction],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[DefectAction] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[DefectAction] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[Photo],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[Photo] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [hdo].[Photo] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_pay' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_pay];
GO
CREATE SECURITY POLICY sec.[rls_pay]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pay].[ReceiptVoucher],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pay].[ReceiptVoucher] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [pay].[ReceiptVoucher] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_col' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_col];
GO
CREATE SECURITY POLICY sec.[rls_col]
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[PaymentSchedule],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[PaymentSchedule] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[PaymentSchedule] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[Installment],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[Installment] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[Installment] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[InstallmentAllocation],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[InstallmentAllocation] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[InstallmentAllocation] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[PenaltyPolicy],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[PenaltyPolicy] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[PenaltyPolicy] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[PenaltyNotice],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[PenaltyNotice] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [col].[PenaltyNotice] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [col].[PenaltyNoticeLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [col].[PenaltyNoticeLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [col].[PenaltyNoticeLine] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_rpt' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_rpt];
GO
CREATE SECURITY POLICY sec.[rls_rpt]
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[SavedReport],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[SavedReport] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[SavedReport] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[Dashboard],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[Dashboard] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[Dashboard] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[DashboardWidget],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[DashboardWidget] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[DashboardWidget] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[DashboardShare],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[DashboardShare] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[DashboardShare] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[DashboardHome],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[DashboardHome] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[DashboardHome] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[ReportSchedule],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[ReportSchedule] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[ReportSchedule] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [rpt].[TargetPlan],
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [rpt].[TargetPlan] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON [rpt].[TargetPlan] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[TargetLine],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[TargetLine] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[TargetLine] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[ReportDelivery],
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[ReportDelivery] AFTER INSERT,
    ADD BLOCK PREDICATE sec.fn_rls_tenant(TenantId) ON [rpt].[ReportDelivery] AFTER UPDATE
WITH (STATE = ON, SCHEMABINDING = ON);
GO
IF OBJECT_ID(N'sec.RlsExemption', N'U') IS NULL CREATE TABLE sec.RlsExemption (TableName nvarchar(256) NOT NULL PRIMARY KEY, Reason nvarchar(500) NOT NULL);
GO
DELETE FROM sec.RlsExemption;
INSERT sec.RlsExemption (TableName, Reason) VALUES (N'core.AppUser', N'Đăng nhập phải tìm người dùng trước khi biết tenant; chỉ Platform.Identity truy vấn (05 §4.3)');
INSERT sec.RlsExemption (TableName, Reason) VALUES (N'core.UserSession', N'Refresh token được tra cứu trước khi biết tenant; chỉ Platform.Identity truy vấn (05 §4.3)');
INSERT sec.RlsExemption (TableName, Reason) VALUES (N'core.ApiClient', N'Khoá API được tra cứu trước khi biết tenant; chỉ Platform.Identity truy vấn (ADR-069)');
INSERT sec.RlsExemption (TableName, Reason) VALUES (N'doc.ShareLink', N'Link chia sẻ ra ngoài được tra cứu bằng băm token trước khi biết tenant (người nhận không đăng nhập); chỉ Platform.Documents truy vấn, luôn lọc TenantId (ADR-070)');
GO
