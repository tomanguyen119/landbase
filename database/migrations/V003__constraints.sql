-- =============================================================================
-- LANDBASE – V003 foreign keys, unique keys, indexes
-- GENERATED from database/model/landbase.model.mjs – DO NOT EDIT BY HAND
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_Tenant_1' AND object_id = OBJECT_ID(N'core.Tenant')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_Tenant_1] ON [core].[Tenant] ([TenantCode]);
GO
IF OBJECT_ID(N'core.FK_core_AppUser_TenantId', N'F') IS NULL ALTER TABLE [core].[AppUser] ADD CONSTRAINT [FK_core_AppUser_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_AppUser_CreatedBy', N'F') IS NULL ALTER TABLE [core].[AppUser] ADD CONSTRAINT [FK_core_AppUser_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_AppUser_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[AppUser] ADD CONSTRAINT [FK_core_AppUser_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_AppUser_1' AND object_id = OBJECT_ID(N'core.AppUser')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_AppUser_1] ON [core].[AppUser] ([TenantId], [UserName]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_AppUser_2' AND object_id = OBJECT_ID(N'core.AppUser')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_AppUser_2] ON [core].[AppUser] ([TenantId], [NormalizedEmail]) WHERE IsDeleted = 0;
GO
IF OBJECT_ID(N'core.FK_core_UserSession_TenantId', N'F') IS NULL ALTER TABLE [core].[UserSession] ADD CONSTRAINT [FK_core_UserSession_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_UserSession_UserId', N'F') IS NULL ALTER TABLE [core].[UserSession] ADD CONSTRAINT [FK_core_UserSession_UserId] FOREIGN KEY ([UserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_UserSession_CreatedBy', N'F') IS NULL ALTER TABLE [core].[UserSession] ADD CONSTRAINT [FK_core_UserSession_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_UserSession_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[UserSession] ADD CONSTRAINT [FK_core_UserSession_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_UserSession_1' AND object_id = OBJECT_ID(N'core.UserSession')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_UserSession_1] ON [core].[UserSession] ([RefreshTokenHash]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_UserSession_1' AND object_id = OBJECT_ID(N'core.UserSession')) CREATE NONCLUSTERED INDEX [IX_core_UserSession_1] ON [core].[UserSession] ([PreviousTokenHash]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_UserSession_2' AND object_id = OBJECT_ID(N'core.UserSession')) CREATE NONCLUSTERED INDEX [IX_core_UserSession_2] ON [core].[UserSession] ([UserId], [Status]);
GO
IF OBJECT_ID(N'core.FK_core_LegalEntity_TenantId', N'F') IS NULL ALTER TABLE [core].[LegalEntity] ADD CONSTRAINT [FK_core_LegalEntity_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_LegalEntity_CreatedBy', N'F') IS NULL ALTER TABLE [core].[LegalEntity] ADD CONSTRAINT [FK_core_LegalEntity_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_LegalEntity_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[LegalEntity] ADD CONSTRAINT [FK_core_LegalEntity_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_LegalEntity_1' AND object_id = OBJECT_ID(N'core.LegalEntity')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_LegalEntity_1] ON [core].[LegalEntity] ([TenantId], [LegalEntityCode]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_LegalEntity_2' AND object_id = OBJECT_ID(N'core.LegalEntity')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_LegalEntity_2] ON [core].[LegalEntity] ([TenantId], [TaxCode]) WHERE IsDeleted = 0 AND TaxCode IS NOT NULL;
GO
IF OBJECT_ID(N'core.FK_core_LegalEntityOwnership_TenantId', N'F') IS NULL ALTER TABLE [core].[LegalEntityOwnership] ADD CONSTRAINT [FK_core_LegalEntityOwnership_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_LegalEntityOwnership_ParentEntityId', N'F') IS NULL ALTER TABLE [core].[LegalEntityOwnership] ADD CONSTRAINT [FK_core_LegalEntityOwnership_ParentEntityId] FOREIGN KEY ([ParentEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'core.FK_core_LegalEntityOwnership_ChildEntityId', N'F') IS NULL ALTER TABLE [core].[LegalEntityOwnership] ADD CONSTRAINT [FK_core_LegalEntityOwnership_ChildEntityId] FOREIGN KEY ([ChildEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'core.FK_core_LegalEntityOwnership_CreatedBy', N'F') IS NULL ALTER TABLE [core].[LegalEntityOwnership] ADD CONSTRAINT [FK_core_LegalEntityOwnership_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_LegalEntityOwnership_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[LegalEntityOwnership] ADD CONSTRAINT [FK_core_LegalEntityOwnership_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_LegalEntityOwnership_ParentEntityId' AND object_id = OBJECT_ID(N'core.LegalEntityOwnership')) CREATE NONCLUSTERED INDEX [IX_core_LegalEntityOwnership_ParentEntityId] ON [core].[LegalEntityOwnership] ([ParentEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_LegalEntityOwnership_ChildEntityId' AND object_id = OBJECT_ID(N'core.LegalEntityOwnership')) CREATE NONCLUSTERED INDEX [IX_core_LegalEntityOwnership_ChildEntityId] ON [core].[LegalEntityOwnership] ([ChildEntityId]);
GO
IF OBJECT_ID(N'core.FK_core_UserLegalEntity_TenantId', N'F') IS NULL ALTER TABLE [core].[UserLegalEntity] ADD CONSTRAINT [FK_core_UserLegalEntity_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_UserLegalEntity_UserId', N'F') IS NULL ALTER TABLE [core].[UserLegalEntity] ADD CONSTRAINT [FK_core_UserLegalEntity_UserId] FOREIGN KEY ([UserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_UserLegalEntity_LegalEntityId', N'F') IS NULL ALTER TABLE [core].[UserLegalEntity] ADD CONSTRAINT [FK_core_UserLegalEntity_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'core.FK_core_UserLegalEntity_CreatedBy', N'F') IS NULL ALTER TABLE [core].[UserLegalEntity] ADD CONSTRAINT [FK_core_UserLegalEntity_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_UserLegalEntity_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[UserLegalEntity] ADD CONSTRAINT [FK_core_UserLegalEntity_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_UserLegalEntity_1' AND object_id = OBJECT_ID(N'core.UserLegalEntity')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_UserLegalEntity_1] ON [core].[UserLegalEntity] ([UserId], [LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_UserLegalEntity_LegalEntityId' AND object_id = OBJECT_ID(N'core.UserLegalEntity')) CREATE NONCLUSTERED INDEX [IX_core_UserLegalEntity_LegalEntityId] ON [core].[UserLegalEntity] ([LegalEntityId]);
GO
IF OBJECT_ID(N'core.FK_core_Role_TenantId', N'F') IS NULL ALTER TABLE [core].[Role] ADD CONSTRAINT [FK_core_Role_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_Role_CreatedBy', N'F') IS NULL ALTER TABLE [core].[Role] ADD CONSTRAINT [FK_core_Role_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_Role_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[Role] ADD CONSTRAINT [FK_core_Role_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_Role_1' AND object_id = OBJECT_ID(N'core.Role')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_Role_1] ON [core].[Role] ([TenantId], [RoleCode]) WHERE IsDeleted = 0;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_Permission_1' AND object_id = OBJECT_ID(N'core.Permission')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_Permission_1] ON [core].[Permission] ([PermissionCode]);
GO
IF OBJECT_ID(N'core.FK_core_RolePermission_TenantId', N'F') IS NULL ALTER TABLE [core].[RolePermission] ADD CONSTRAINT [FK_core_RolePermission_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_RolePermission_RoleId', N'F') IS NULL ALTER TABLE [core].[RolePermission] ADD CONSTRAINT [FK_core_RolePermission_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [core].[Role]([Id]);
IF OBJECT_ID(N'core.FK_core_RolePermission_PermissionId', N'F') IS NULL ALTER TABLE [core].[RolePermission] ADD CONSTRAINT [FK_core_RolePermission_PermissionId] FOREIGN KEY ([PermissionId]) REFERENCES [core].[Permission]([Id]);
IF OBJECT_ID(N'core.FK_core_RolePermission_CreatedBy', N'F') IS NULL ALTER TABLE [core].[RolePermission] ADD CONSTRAINT [FK_core_RolePermission_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_RolePermission_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[RolePermission] ADD CONSTRAINT [FK_core_RolePermission_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_RolePermission_1' AND object_id = OBJECT_ID(N'core.RolePermission')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_RolePermission_1] ON [core].[RolePermission] ([RoleId], [PermissionId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_RolePermission_PermissionId' AND object_id = OBJECT_ID(N'core.RolePermission')) CREATE NONCLUSTERED INDEX [IX_core_RolePermission_PermissionId] ON [core].[RolePermission] ([PermissionId]);
GO
IF OBJECT_ID(N'core.FK_core_RoleAssignment_TenantId', N'F') IS NULL ALTER TABLE [core].[RoleAssignment] ADD CONSTRAINT [FK_core_RoleAssignment_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_RoleAssignment_UserId', N'F') IS NULL ALTER TABLE [core].[RoleAssignment] ADD CONSTRAINT [FK_core_RoleAssignment_UserId] FOREIGN KEY ([UserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_RoleAssignment_RoleId', N'F') IS NULL ALTER TABLE [core].[RoleAssignment] ADD CONSTRAINT [FK_core_RoleAssignment_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [core].[Role]([Id]);
IF OBJECT_ID(N'core.FK_core_RoleAssignment_ScopeLegalEntityId', N'F') IS NULL ALTER TABLE [core].[RoleAssignment] ADD CONSTRAINT [FK_core_RoleAssignment_ScopeLegalEntityId] FOREIGN KEY ([ScopeLegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'core.FK_core_RoleAssignment_CreatedBy', N'F') IS NULL ALTER TABLE [core].[RoleAssignment] ADD CONSTRAINT [FK_core_RoleAssignment_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_RoleAssignment_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[RoleAssignment] ADD CONSTRAINT [FK_core_RoleAssignment_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_RoleAssignment_UserId' AND object_id = OBJECT_ID(N'core.RoleAssignment')) CREATE NONCLUSTERED INDEX [IX_core_RoleAssignment_UserId] ON [core].[RoleAssignment] ([UserId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_RoleAssignment_RoleId' AND object_id = OBJECT_ID(N'core.RoleAssignment')) CREATE NONCLUSTERED INDEX [IX_core_RoleAssignment_RoleId] ON [core].[RoleAssignment] ([RoleId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_RoleAssignment_ScopeLegalEntityId' AND object_id = OBJECT_ID(N'core.RoleAssignment')) CREATE NONCLUSTERED INDEX [IX_core_RoleAssignment_ScopeLegalEntityId] ON [core].[RoleAssignment] ([ScopeLegalEntityId]);
GO
IF OBJECT_ID(N'core.FK_core_SigningAuthority_TenantId', N'F') IS NULL ALTER TABLE [core].[SigningAuthority] ADD CONSTRAINT [FK_core_SigningAuthority_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_SigningAuthority_LegalEntityId', N'F') IS NULL ALTER TABLE [core].[SigningAuthority] ADD CONSTRAINT [FK_core_SigningAuthority_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'core.FK_core_SigningAuthority_UserId', N'F') IS NULL ALTER TABLE [core].[SigningAuthority] ADD CONSTRAINT [FK_core_SigningAuthority_UserId] FOREIGN KEY ([UserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_SigningAuthority_CreatedBy', N'F') IS NULL ALTER TABLE [core].[SigningAuthority] ADD CONSTRAINT [FK_core_SigningAuthority_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_SigningAuthority_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[SigningAuthority] ADD CONSTRAINT [FK_core_SigningAuthority_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_SigningAuthority_LegalEntityId' AND object_id = OBJECT_ID(N'core.SigningAuthority')) CREATE NONCLUSTERED INDEX [IX_core_SigningAuthority_LegalEntityId] ON [core].[SigningAuthority] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_SigningAuthority_UserId' AND object_id = OBJECT_ID(N'core.SigningAuthority')) CREATE NONCLUSTERED INDEX [IX_core_SigningAuthority_UserId] ON [core].[SigningAuthority] ([UserId]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_BusinessRuleDefinition_1' AND object_id = OBJECT_ID(N'core.BusinessRuleDefinition')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_BusinessRuleDefinition_1] ON [core].[BusinessRuleDefinition] ([RuleCode]);
GO
IF OBJECT_ID(N'core.FK_core_BusinessRuleVersion_TenantId', N'F') IS NULL ALTER TABLE [core].[BusinessRuleVersion] ADD CONSTRAINT [FK_core_BusinessRuleVersion_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_BusinessRuleVersion_DefinitionId', N'F') IS NULL ALTER TABLE [core].[BusinessRuleVersion] ADD CONSTRAINT [FK_core_BusinessRuleVersion_DefinitionId] FOREIGN KEY ([DefinitionId]) REFERENCES [core].[BusinessRuleDefinition]([Id]);
IF OBJECT_ID(N'core.FK_core_BusinessRuleVersion_ScopeLegalEntityId', N'F') IS NULL ALTER TABLE [core].[BusinessRuleVersion] ADD CONSTRAINT [FK_core_BusinessRuleVersion_ScopeLegalEntityId] FOREIGN KEY ([ScopeLegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'core.FK_core_BusinessRuleVersion_SubmittedBy', N'F') IS NULL ALTER TABLE [core].[BusinessRuleVersion] ADD CONSTRAINT [FK_core_BusinessRuleVersion_SubmittedBy] FOREIGN KEY ([SubmittedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_BusinessRuleVersion_ApprovedBy', N'F') IS NULL ALTER TABLE [core].[BusinessRuleVersion] ADD CONSTRAINT [FK_core_BusinessRuleVersion_ApprovedBy] FOREIGN KEY ([ApprovedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_BusinessRuleVersion_CreatedBy', N'F') IS NULL ALTER TABLE [core].[BusinessRuleVersion] ADD CONSTRAINT [FK_core_BusinessRuleVersion_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_BusinessRuleVersion_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[BusinessRuleVersion] ADD CONSTRAINT [FK_core_BusinessRuleVersion_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_BusinessRuleVersion_1' AND object_id = OBJECT_ID(N'core.BusinessRuleVersion')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_BusinessRuleVersion_1] ON [core].[BusinessRuleVersion] ([DefinitionId], [ScopeLegalEntityId], [ScopeProjectId], [ScopePropertyTypeId], [ScopeTransactionKind], [VersionNo]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_BusinessRuleVersion_1' AND object_id = OBJECT_ID(N'core.BusinessRuleVersion')) CREATE NONCLUSTERED INDEX [IX_core_BusinessRuleVersion_1] ON [core].[BusinessRuleVersion] ([DefinitionId], [Status], [EffectiveFrom]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_BusinessRuleVersion_ScopeLegalEntityId' AND object_id = OBJECT_ID(N'core.BusinessRuleVersion')) CREATE NONCLUSTERED INDEX [IX_core_BusinessRuleVersion_ScopeLegalEntityId] ON [core].[BusinessRuleVersion] ([ScopeLegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_BusinessRuleVersion_SubmittedBy' AND object_id = OBJECT_ID(N'core.BusinessRuleVersion')) CREATE NONCLUSTERED INDEX [IX_core_BusinessRuleVersion_SubmittedBy] ON [core].[BusinessRuleVersion] ([SubmittedBy]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_BusinessRuleVersion_ApprovedBy' AND object_id = OBJECT_ID(N'core.BusinessRuleVersion')) CREATE NONCLUSTERED INDEX [IX_core_BusinessRuleVersion_ApprovedBy] ON [core].[BusinessRuleVersion] ([ApprovedBy]);
GO
IF OBJECT_ID(N'core.FK_core_BusinessRuleEvaluation_TenantId', N'F') IS NULL ALTER TABLE [core].[BusinessRuleEvaluation] ADD CONSTRAINT [FK_core_BusinessRuleEvaluation_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_BusinessRuleEvaluation_VersionId', N'F') IS NULL ALTER TABLE [core].[BusinessRuleEvaluation] ADD CONSTRAINT [FK_core_BusinessRuleEvaluation_VersionId] FOREIGN KEY ([VersionId]) REFERENCES [core].[BusinessRuleVersion]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_BusinessRuleEvaluation_1' AND object_id = OBJECT_ID(N'core.BusinessRuleEvaluation')) CREATE NONCLUSTERED INDEX [IX_core_BusinessRuleEvaluation_1] ON [core].[BusinessRuleEvaluation] ([TenantId], [EntityType], [EntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_BusinessRuleEvaluation_VersionId' AND object_id = OBJECT_ID(N'core.BusinessRuleEvaluation')) CREATE NONCLUSTERED INDEX [IX_core_BusinessRuleEvaluation_VersionId] ON [core].[BusinessRuleEvaluation] ([VersionId]);
GO
IF OBJECT_ID(N'core.FK_core_OutboxMessage_TenantId', N'F') IS NULL ALTER TABLE [core].[OutboxMessage] ADD CONSTRAINT [FK_core_OutboxMessage_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_OutboxMessage_CreatedBy', N'F') IS NULL ALTER TABLE [core].[OutboxMessage] ADD CONSTRAINT [FK_core_OutboxMessage_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_OutboxMessage_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[OutboxMessage] ADD CONSTRAINT [FK_core_OutboxMessage_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_OutboxMessage_1' AND object_id = OBJECT_ID(N'core.OutboxMessage')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_OutboxMessage_1] ON [core].[OutboxMessage] ([EventId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_OutboxMessage_1' AND object_id = OBJECT_ID(N'core.OutboxMessage')) CREATE NONCLUSTERED INDEX [IX_core_OutboxMessage_1] ON [core].[OutboxMessage] ([Status], [NextAttemptAt]);
GO
IF OBJECT_ID(N'core.FK_core_InboxMessage_TenantId', N'F') IS NULL ALTER TABLE [core].[InboxMessage] ADD CONSTRAINT [FK_core_InboxMessage_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_InboxMessage_CreatedBy', N'F') IS NULL ALTER TABLE [core].[InboxMessage] ADD CONSTRAINT [FK_core_InboxMessage_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_InboxMessage_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[InboxMessage] ADD CONSTRAINT [FK_core_InboxMessage_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_InboxMessage_1' AND object_id = OBJECT_ID(N'core.InboxMessage')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_InboxMessage_1] ON [core].[InboxMessage] ([Handler], [EventId]);
GO
IF OBJECT_ID(N'core.FK_core_AuditLog_TenantId', N'F') IS NULL ALTER TABLE [core].[AuditLog] ADD CONSTRAINT [FK_core_AuditLog_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_AuditLog_1' AND object_id = OBJECT_ID(N'core.AuditLog')) CREATE NONCLUSTERED INDEX [IX_core_AuditLog_1] ON [core].[AuditLog] ([TenantId], [EntityName], [EntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_AuditLog_2' AND object_id = OBJECT_ID(N'core.AuditLog')) CREATE NONCLUSTERED INDEX [IX_core_AuditLog_2] ON [core].[AuditLog] ([TenantId], [CreatedAt]);
GO
IF OBJECT_ID(N'core.FK_core_IdempotencyRecord_TenantId', N'F') IS NULL ALTER TABLE [core].[IdempotencyRecord] ADD CONSTRAINT [FK_core_IdempotencyRecord_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_IdempotencyRecord_CreatedBy', N'F') IS NULL ALTER TABLE [core].[IdempotencyRecord] ADD CONSTRAINT [FK_core_IdempotencyRecord_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_IdempotencyRecord_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[IdempotencyRecord] ADD CONSTRAINT [FK_core_IdempotencyRecord_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_IdempotencyRecord_1' AND object_id = OBJECT_ID(N'core.IdempotencyRecord')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_IdempotencyRecord_1] ON [core].[IdempotencyRecord] ([TenantId], [UserId], [IdemKey]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_IdempotencyRecord_1' AND object_id = OBJECT_ID(N'core.IdempotencyRecord')) CREATE NONCLUSTERED INDEX [IX_core_IdempotencyRecord_1] ON [core].[IdempotencyRecord] ([ExpiresAt]);
GO
