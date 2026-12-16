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
IF OBJECT_ID(N'core.FK_core_RoleAssignment_ApprovedBy', N'F') IS NULL ALTER TABLE [core].[RoleAssignment] ADD CONSTRAINT [FK_core_RoleAssignment_ApprovedBy] FOREIGN KEY ([ApprovedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_RoleAssignment_CreatedBy', N'F') IS NULL ALTER TABLE [core].[RoleAssignment] ADD CONSTRAINT [FK_core_RoleAssignment_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_RoleAssignment_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[RoleAssignment] ADD CONSTRAINT [FK_core_RoleAssignment_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_RoleAssignment_1' AND object_id = OBJECT_ID(N'core.RoleAssignment')) CREATE NONCLUSTERED INDEX [IX_core_RoleAssignment_1] ON [core].[RoleAssignment] ([UserId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_RoleAssignment_RoleId' AND object_id = OBJECT_ID(N'core.RoleAssignment')) CREATE NONCLUSTERED INDEX [IX_core_RoleAssignment_RoleId] ON [core].[RoleAssignment] ([RoleId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_RoleAssignment_ScopeLegalEntityId' AND object_id = OBJECT_ID(N'core.RoleAssignment')) CREATE NONCLUSTERED INDEX [IX_core_RoleAssignment_ScopeLegalEntityId] ON [core].[RoleAssignment] ([ScopeLegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_RoleAssignment_ApprovedBy' AND object_id = OBJECT_ID(N'core.RoleAssignment')) CREATE NONCLUSTERED INDEX [IX_core_RoleAssignment_ApprovedBy] ON [core].[RoleAssignment] ([ApprovedBy]);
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
IF OBJECT_ID(N'core.FK_core_Notification_TenantId', N'F') IS NULL ALTER TABLE [core].[Notification] ADD CONSTRAINT [FK_core_Notification_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_Notification_UserId', N'F') IS NULL ALTER TABLE [core].[Notification] ADD CONSTRAINT [FK_core_Notification_UserId] FOREIGN KEY ([UserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_Notification_CreatedBy', N'F') IS NULL ALTER TABLE [core].[Notification] ADD CONSTRAINT [FK_core_Notification_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_Notification_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[Notification] ADD CONSTRAINT [FK_core_Notification_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_Notification_1' AND object_id = OBJECT_ID(N'core.Notification')) CREATE NONCLUSTERED INDEX [IX_core_Notification_1] ON [core].[Notification] ([UserId], [ReadAt]);
GO
IF OBJECT_ID(N'core.FK_core_IdempotencyRecord_TenantId', N'F') IS NULL ALTER TABLE [core].[IdempotencyRecord] ADD CONSTRAINT [FK_core_IdempotencyRecord_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'core.FK_core_IdempotencyRecord_CreatedBy', N'F') IS NULL ALTER TABLE [core].[IdempotencyRecord] ADD CONSTRAINT [FK_core_IdempotencyRecord_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'core.FK_core_IdempotencyRecord_UpdatedBy', N'F') IS NULL ALTER TABLE [core].[IdempotencyRecord] ADD CONSTRAINT [FK_core_IdempotencyRecord_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_IdempotencyRecord_1' AND object_id = OBJECT_ID(N'core.IdempotencyRecord')) CREATE UNIQUE NONCLUSTERED INDEX [UX_core_IdempotencyRecord_1] ON [core].[IdempotencyRecord] ([TenantId], [UserId], [IdemKey]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_IdempotencyRecord_1' AND object_id = OBJECT_ID(N'core.IdempotencyRecord')) CREATE NONCLUSTERED INDEX [IX_core_IdempotencyRecord_1] ON [core].[IdempotencyRecord] ([ExpiresAt]);
GO
IF OBJECT_ID(N'wf.FK_wf_WorkflowDefinition_TenantId', N'F') IS NULL ALTER TABLE [wf].[WorkflowDefinition] ADD CONSTRAINT [FK_wf_WorkflowDefinition_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowDefinition_LegalEntityId', N'F') IS NULL ALTER TABLE [wf].[WorkflowDefinition] ADD CONSTRAINT [FK_wf_WorkflowDefinition_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowDefinition_CreatedBy', N'F') IS NULL ALTER TABLE [wf].[WorkflowDefinition] ADD CONSTRAINT [FK_wf_WorkflowDefinition_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowDefinition_UpdatedBy', N'F') IS NULL ALTER TABLE [wf].[WorkflowDefinition] ADD CONSTRAINT [FK_wf_WorkflowDefinition_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_wf_WorkflowDefinition_1' AND object_id = OBJECT_ID(N'wf.WorkflowDefinition')) CREATE UNIQUE NONCLUSTERED INDEX [UX_wf_WorkflowDefinition_1] ON [wf].[WorkflowDefinition] ([TenantId], [WorkflowCode], [VersionNo]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowDefinition_1' AND object_id = OBJECT_ID(N'wf.WorkflowDefinition')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowDefinition_1] ON [wf].[WorkflowDefinition] ([TenantId], [DocumentType], [IsActive]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowDefinition_LegalEntityId' AND object_id = OBJECT_ID(N'wf.WorkflowDefinition')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowDefinition_LegalEntityId] ON [wf].[WorkflowDefinition] ([LegalEntityId]);
GO
IF OBJECT_ID(N'wf.FK_wf_WorkflowStep_TenantId', N'F') IS NULL ALTER TABLE [wf].[WorkflowStep] ADD CONSTRAINT [FK_wf_WorkflowStep_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowStep_DefinitionId', N'F') IS NULL ALTER TABLE [wf].[WorkflowStep] ADD CONSTRAINT [FK_wf_WorkflowStep_DefinitionId] FOREIGN KEY ([DefinitionId]) REFERENCES [wf].[WorkflowDefinition]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowStep_ApproverRoleId', N'F') IS NULL ALTER TABLE [wf].[WorkflowStep] ADD CONSTRAINT [FK_wf_WorkflowStep_ApproverRoleId] FOREIGN KEY ([ApproverRoleId]) REFERENCES [core].[Role]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowStep_ApproverUserId', N'F') IS NULL ALTER TABLE [wf].[WorkflowStep] ADD CONSTRAINT [FK_wf_WorkflowStep_ApproverUserId] FOREIGN KEY ([ApproverUserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowStep_CreatedBy', N'F') IS NULL ALTER TABLE [wf].[WorkflowStep] ADD CONSTRAINT [FK_wf_WorkflowStep_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowStep_UpdatedBy', N'F') IS NULL ALTER TABLE [wf].[WorkflowStep] ADD CONSTRAINT [FK_wf_WorkflowStep_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_wf_WorkflowStep_1' AND object_id = OBJECT_ID(N'wf.WorkflowStep')) CREATE UNIQUE NONCLUSTERED INDEX [UX_wf_WorkflowStep_1] ON [wf].[WorkflowStep] ([DefinitionId], [StepNo]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowStep_ApproverRoleId' AND object_id = OBJECT_ID(N'wf.WorkflowStep')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowStep_ApproverRoleId] ON [wf].[WorkflowStep] ([ApproverRoleId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowStep_ApproverUserId' AND object_id = OBJECT_ID(N'wf.WorkflowStep')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowStep_ApproverUserId] ON [wf].[WorkflowStep] ([ApproverUserId]);
GO
IF OBJECT_ID(N'wf.FK_wf_WorkflowInstance_TenantId', N'F') IS NULL ALTER TABLE [wf].[WorkflowInstance] ADD CONSTRAINT [FK_wf_WorkflowInstance_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowInstance_DefinitionId', N'F') IS NULL ALTER TABLE [wf].[WorkflowInstance] ADD CONSTRAINT [FK_wf_WorkflowInstance_DefinitionId] FOREIGN KEY ([DefinitionId]) REFERENCES [wf].[WorkflowDefinition]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowInstance_LegalEntityId', N'F') IS NULL ALTER TABLE [wf].[WorkflowInstance] ADD CONSTRAINT [FK_wf_WorkflowInstance_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowInstance_SubmittedBy', N'F') IS NULL ALTER TABLE [wf].[WorkflowInstance] ADD CONSTRAINT [FK_wf_WorkflowInstance_SubmittedBy] FOREIGN KEY ([SubmittedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowInstance_CreatedBy', N'F') IS NULL ALTER TABLE [wf].[WorkflowInstance] ADD CONSTRAINT [FK_wf_WorkflowInstance_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowInstance_UpdatedBy', N'F') IS NULL ALTER TABLE [wf].[WorkflowInstance] ADD CONSTRAINT [FK_wf_WorkflowInstance_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_wf_WorkflowInstance_1' AND object_id = OBJECT_ID(N'wf.WorkflowInstance')) CREATE UNIQUE NONCLUSTERED INDEX [UX_wf_WorkflowInstance_1] ON [wf].[WorkflowInstance] ([TenantId], [DocumentType], [DocumentId]) WHERE IsDeleted = 0 AND Status = 'PENDING';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowInstance_1' AND object_id = OBJECT_ID(N'wf.WorkflowInstance')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowInstance_1] ON [wf].[WorkflowInstance] ([TenantId], [DocumentType], [DocumentId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowInstance_DefinitionId' AND object_id = OBJECT_ID(N'wf.WorkflowInstance')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowInstance_DefinitionId] ON [wf].[WorkflowInstance] ([DefinitionId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowInstance_LegalEntityId' AND object_id = OBJECT_ID(N'wf.WorkflowInstance')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowInstance_LegalEntityId] ON [wf].[WorkflowInstance] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowInstance_SubmittedBy' AND object_id = OBJECT_ID(N'wf.WorkflowInstance')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowInstance_SubmittedBy] ON [wf].[WorkflowInstance] ([SubmittedBy]);
GO
IF OBJECT_ID(N'wf.FK_wf_WorkflowTask_TenantId', N'F') IS NULL ALTER TABLE [wf].[WorkflowTask] ADD CONSTRAINT [FK_wf_WorkflowTask_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowTask_InstanceId', N'F') IS NULL ALTER TABLE [wf].[WorkflowTask] ADD CONSTRAINT [FK_wf_WorkflowTask_InstanceId] FOREIGN KEY ([InstanceId]) REFERENCES [wf].[WorkflowInstance]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowTask_StepId', N'F') IS NULL ALTER TABLE [wf].[WorkflowTask] ADD CONSTRAINT [FK_wf_WorkflowTask_StepId] FOREIGN KEY ([StepId]) REFERENCES [wf].[WorkflowStep]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowTask_AssigneeUserId', N'F') IS NULL ALTER TABLE [wf].[WorkflowTask] ADD CONSTRAINT [FK_wf_WorkflowTask_AssigneeUserId] FOREIGN KEY ([AssigneeUserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowTask_DelegatedFromUserId', N'F') IS NULL ALTER TABLE [wf].[WorkflowTask] ADD CONSTRAINT [FK_wf_WorkflowTask_DelegatedFromUserId] FOREIGN KEY ([DelegatedFromUserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowTask_CreatedBy', N'F') IS NULL ALTER TABLE [wf].[WorkflowTask] ADD CONSTRAINT [FK_wf_WorkflowTask_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowTask_UpdatedBy', N'F') IS NULL ALTER TABLE [wf].[WorkflowTask] ADD CONSTRAINT [FK_wf_WorkflowTask_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowTask_1' AND object_id = OBJECT_ID(N'wf.WorkflowTask')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowTask_1] ON [wf].[WorkflowTask] ([AssigneeUserId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowTask_2' AND object_id = OBJECT_ID(N'wf.WorkflowTask')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowTask_2] ON [wf].[WorkflowTask] ([Status], [DueAt]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowTask_InstanceId' AND object_id = OBJECT_ID(N'wf.WorkflowTask')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowTask_InstanceId] ON [wf].[WorkflowTask] ([InstanceId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowTask_StepId' AND object_id = OBJECT_ID(N'wf.WorkflowTask')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowTask_StepId] ON [wf].[WorkflowTask] ([StepId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowTask_DelegatedFromUserId' AND object_id = OBJECT_ID(N'wf.WorkflowTask')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowTask_DelegatedFromUserId] ON [wf].[WorkflowTask] ([DelegatedFromUserId]);
GO
IF OBJECT_ID(N'wf.FK_wf_WorkflowHistory_TenantId', N'F') IS NULL ALTER TABLE [wf].[WorkflowHistory] ADD CONSTRAINT [FK_wf_WorkflowHistory_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowHistory_InstanceId', N'F') IS NULL ALTER TABLE [wf].[WorkflowHistory] ADD CONSTRAINT [FK_wf_WorkflowHistory_InstanceId] FOREIGN KEY ([InstanceId]) REFERENCES [wf].[WorkflowInstance]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowHistory_TaskId', N'F') IS NULL ALTER TABLE [wf].[WorkflowHistory] ADD CONSTRAINT [FK_wf_WorkflowHistory_TaskId] FOREIGN KEY ([TaskId]) REFERENCES [wf].[WorkflowTask]([Id]);
IF OBJECT_ID(N'wf.FK_wf_WorkflowHistory_ActorUserId', N'F') IS NULL ALTER TABLE [wf].[WorkflowHistory] ADD CONSTRAINT [FK_wf_WorkflowHistory_ActorUserId] FOREIGN KEY ([ActorUserId]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowHistory_InstanceId' AND object_id = OBJECT_ID(N'wf.WorkflowHistory')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowHistory_InstanceId] ON [wf].[WorkflowHistory] ([InstanceId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowHistory_TaskId' AND object_id = OBJECT_ID(N'wf.WorkflowHistory')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowHistory_TaskId] ON [wf].[WorkflowHistory] ([TaskId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowHistory_ActorUserId' AND object_id = OBJECT_ID(N'wf.WorkflowHistory')) CREATE NONCLUSTERED INDEX [IX_wf_WorkflowHistory_ActorUserId] ON [wf].[WorkflowHistory] ([ActorUserId]);
GO
IF OBJECT_ID(N'wf.FK_wf_ApprovalDelegation_TenantId', N'F') IS NULL ALTER TABLE [wf].[ApprovalDelegation] ADD CONSTRAINT [FK_wf_ApprovalDelegation_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'wf.FK_wf_ApprovalDelegation_FromUserId', N'F') IS NULL ALTER TABLE [wf].[ApprovalDelegation] ADD CONSTRAINT [FK_wf_ApprovalDelegation_FromUserId] FOREIGN KEY ([FromUserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'wf.FK_wf_ApprovalDelegation_ToUserId', N'F') IS NULL ALTER TABLE [wf].[ApprovalDelegation] ADD CONSTRAINT [FK_wf_ApprovalDelegation_ToUserId] FOREIGN KEY ([ToUserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'wf.FK_wf_ApprovalDelegation_CreatedBy', N'F') IS NULL ALTER TABLE [wf].[ApprovalDelegation] ADD CONSTRAINT [FK_wf_ApprovalDelegation_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'wf.FK_wf_ApprovalDelegation_UpdatedBy', N'F') IS NULL ALTER TABLE [wf].[ApprovalDelegation] ADD CONSTRAINT [FK_wf_ApprovalDelegation_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_ApprovalDelegation_1' AND object_id = OBJECT_ID(N'wf.ApprovalDelegation')) CREATE NONCLUSTERED INDEX [IX_wf_ApprovalDelegation_1] ON [wf].[ApprovalDelegation] ([FromUserId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_ApprovalDelegation_ToUserId' AND object_id = OBJECT_ID(N'wf.ApprovalDelegation')) CREATE NONCLUSTERED INDEX [IX_wf_ApprovalDelegation_ToUserId] ON [wf].[ApprovalDelegation] ([ToUserId]);
GO
IF OBJECT_ID(N'doc.FK_doc_Document_TenantId', N'F') IS NULL ALTER TABLE [doc].[Document] ADD CONSTRAINT [FK_doc_Document_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'doc.FK_doc_Document_LegalEntityId', N'F') IS NULL ALTER TABLE [doc].[Document] ADD CONSTRAINT [FK_doc_Document_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'doc.FK_doc_Document_CreatedBy', N'F') IS NULL ALTER TABLE [doc].[Document] ADD CONSTRAINT [FK_doc_Document_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'doc.FK_doc_Document_UpdatedBy', N'F') IS NULL ALTER TABLE [doc].[Document] ADD CONSTRAINT [FK_doc_Document_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_doc_Document_1' AND object_id = OBJECT_ID(N'doc.Document')) CREATE NONCLUSTERED INDEX [IX_doc_Document_1] ON [doc].[Document] ([TenantId], [LegalEntityId], [Category]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_doc_Document_LegalEntityId' AND object_id = OBJECT_ID(N'doc.Document')) CREATE NONCLUSTERED INDEX [IX_doc_Document_LegalEntityId] ON [doc].[Document] ([LegalEntityId]);
GO
IF OBJECT_ID(N'doc.FK_doc_DocumentVersion_TenantId', N'F') IS NULL ALTER TABLE [doc].[DocumentVersion] ADD CONSTRAINT [FK_doc_DocumentVersion_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'doc.FK_doc_DocumentVersion_DocumentId', N'F') IS NULL ALTER TABLE [doc].[DocumentVersion] ADD CONSTRAINT [FK_doc_DocumentVersion_DocumentId] FOREIGN KEY ([DocumentId]) REFERENCES [doc].[Document]([Id]);
IF OBJECT_ID(N'doc.FK_doc_DocumentVersion_UploadedBy', N'F') IS NULL ALTER TABLE [doc].[DocumentVersion] ADD CONSTRAINT [FK_doc_DocumentVersion_UploadedBy] FOREIGN KEY ([UploadedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_doc_DocumentVersion_1' AND object_id = OBJECT_ID(N'doc.DocumentVersion')) CREATE UNIQUE NONCLUSTERED INDEX [UX_doc_DocumentVersion_1] ON [doc].[DocumentVersion] ([DocumentId], [VersionNo]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_doc_DocumentVersion_UploadedBy' AND object_id = OBJECT_ID(N'doc.DocumentVersion')) CREATE NONCLUSTERED INDEX [IX_doc_DocumentVersion_UploadedBy] ON [doc].[DocumentVersion] ([UploadedBy]);
GO
IF OBJECT_ID(N'ai.FK_ai_Setting_TenantId', N'F') IS NULL ALTER TABLE [ai].[Setting] ADD CONSTRAINT [FK_ai_Setting_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'ai.FK_ai_Setting_CreatedBy', N'F') IS NULL ALTER TABLE [ai].[Setting] ADD CONSTRAINT [FK_ai_Setting_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'ai.FK_ai_Setting_UpdatedBy', N'F') IS NULL ALTER TABLE [ai].[Setting] ADD CONSTRAINT [FK_ai_Setting_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_Setting_1' AND object_id = OBJECT_ID(N'ai.Setting')) CREATE UNIQUE NONCLUSTERED INDEX [UX_ai_Setting_1] ON [ai].[Setting] ([TenantId]) WHERE IsDeleted = 0;
GO
IF OBJECT_ID(N'ai.FK_ai_Provider_TenantId', N'F') IS NULL ALTER TABLE [ai].[Provider] ADD CONSTRAINT [FK_ai_Provider_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'ai.FK_ai_Provider_CreatedBy', N'F') IS NULL ALTER TABLE [ai].[Provider] ADD CONSTRAINT [FK_ai_Provider_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'ai.FK_ai_Provider_UpdatedBy', N'F') IS NULL ALTER TABLE [ai].[Provider] ADD CONSTRAINT [FK_ai_Provider_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_Provider_1' AND object_id = OBJECT_ID(N'ai.Provider')) CREATE UNIQUE NONCLUSTERED INDEX [UX_ai_Provider_1] ON [ai].[Provider] ([TenantId], [DisplayName]) WHERE IsDeleted = 0;
GO
IF OBJECT_ID(N'ai.FK_ai_ModelCatalog_TenantId', N'F') IS NULL ALTER TABLE [ai].[ModelCatalog] ADD CONSTRAINT [FK_ai_ModelCatalog_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'ai.FK_ai_ModelCatalog_ProviderId', N'F') IS NULL ALTER TABLE [ai].[ModelCatalog] ADD CONSTRAINT [FK_ai_ModelCatalog_ProviderId] FOREIGN KEY ([ProviderId]) REFERENCES [ai].[Provider]([Id]);
IF OBJECT_ID(N'ai.FK_ai_ModelCatalog_CreatedBy', N'F') IS NULL ALTER TABLE [ai].[ModelCatalog] ADD CONSTRAINT [FK_ai_ModelCatalog_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'ai.FK_ai_ModelCatalog_UpdatedBy', N'F') IS NULL ALTER TABLE [ai].[ModelCatalog] ADD CONSTRAINT [FK_ai_ModelCatalog_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_ModelCatalog_1' AND object_id = OBJECT_ID(N'ai.ModelCatalog')) CREATE UNIQUE NONCLUSTERED INDEX [UX_ai_ModelCatalog_1] ON [ai].[ModelCatalog] ([ProviderId], [ModelKey]) WHERE IsDeleted = 0;
GO
IF OBJECT_ID(N'ai.FK_ai_ModelProfile_TenantId', N'F') IS NULL ALTER TABLE [ai].[ModelProfile] ADD CONSTRAINT [FK_ai_ModelProfile_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'ai.FK_ai_ModelProfile_PrimaryModelId', N'F') IS NULL ALTER TABLE [ai].[ModelProfile] ADD CONSTRAINT [FK_ai_ModelProfile_PrimaryModelId] FOREIGN KEY ([PrimaryModelId]) REFERENCES [ai].[ModelCatalog]([Id]);
IF OBJECT_ID(N'ai.FK_ai_ModelProfile_CreatedBy', N'F') IS NULL ALTER TABLE [ai].[ModelProfile] ADD CONSTRAINT [FK_ai_ModelProfile_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'ai.FK_ai_ModelProfile_UpdatedBy', N'F') IS NULL ALTER TABLE [ai].[ModelProfile] ADD CONSTRAINT [FK_ai_ModelProfile_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_ModelProfile_1' AND object_id = OBJECT_ID(N'ai.ModelProfile')) CREATE UNIQUE NONCLUSTERED INDEX [UX_ai_ModelProfile_1] ON [ai].[ModelProfile] ([TenantId], [ProfileCode]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ModelProfile_PrimaryModelId' AND object_id = OBJECT_ID(N'ai.ModelProfile')) CREATE NONCLUSTERED INDEX [IX_ai_ModelProfile_PrimaryModelId] ON [ai].[ModelProfile] ([PrimaryModelId]);
GO
IF OBJECT_ID(N'ai.FK_ai_ModelProfileFallback_TenantId', N'F') IS NULL ALTER TABLE [ai].[ModelProfileFallback] ADD CONSTRAINT [FK_ai_ModelProfileFallback_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'ai.FK_ai_ModelProfileFallback_ProfileId', N'F') IS NULL ALTER TABLE [ai].[ModelProfileFallback] ADD CONSTRAINT [FK_ai_ModelProfileFallback_ProfileId] FOREIGN KEY ([ProfileId]) REFERENCES [ai].[ModelProfile]([Id]);
IF OBJECT_ID(N'ai.FK_ai_ModelProfileFallback_ModelId', N'F') IS NULL ALTER TABLE [ai].[ModelProfileFallback] ADD CONSTRAINT [FK_ai_ModelProfileFallback_ModelId] FOREIGN KEY ([ModelId]) REFERENCES [ai].[ModelCatalog]([Id]);
IF OBJECT_ID(N'ai.FK_ai_ModelProfileFallback_CreatedBy', N'F') IS NULL ALTER TABLE [ai].[ModelProfileFallback] ADD CONSTRAINT [FK_ai_ModelProfileFallback_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'ai.FK_ai_ModelProfileFallback_UpdatedBy', N'F') IS NULL ALTER TABLE [ai].[ModelProfileFallback] ADD CONSTRAINT [FK_ai_ModelProfileFallback_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_ModelProfileFallback_1' AND object_id = OBJECT_ID(N'ai.ModelProfileFallback')) CREATE UNIQUE NONCLUSTERED INDEX [UX_ai_ModelProfileFallback_1] ON [ai].[ModelProfileFallback] ([ProfileId], [SeqNo]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ModelProfileFallback_ModelId' AND object_id = OBJECT_ID(N'ai.ModelProfileFallback')) CREATE NONCLUSTERED INDEX [IX_ai_ModelProfileFallback_ModelId] ON [ai].[ModelProfileFallback] ([ModelId]);
GO
IF OBJECT_ID(N'ai.FK_ai_DataPolicy_TenantId', N'F') IS NULL ALTER TABLE [ai].[DataPolicy] ADD CONSTRAINT [FK_ai_DataPolicy_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'ai.FK_ai_DataPolicy_SubmittedBy', N'F') IS NULL ALTER TABLE [ai].[DataPolicy] ADD CONSTRAINT [FK_ai_DataPolicy_SubmittedBy] FOREIGN KEY ([SubmittedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'ai.FK_ai_DataPolicy_ApprovedBy', N'F') IS NULL ALTER TABLE [ai].[DataPolicy] ADD CONSTRAINT [FK_ai_DataPolicy_ApprovedBy] FOREIGN KEY ([ApprovedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'ai.FK_ai_DataPolicy_CreatedBy', N'F') IS NULL ALTER TABLE [ai].[DataPolicy] ADD CONSTRAINT [FK_ai_DataPolicy_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'ai.FK_ai_DataPolicy_UpdatedBy', N'F') IS NULL ALTER TABLE [ai].[DataPolicy] ADD CONSTRAINT [FK_ai_DataPolicy_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_DataPolicy_1' AND object_id = OBJECT_ID(N'ai.DataPolicy')) CREATE UNIQUE NONCLUSTERED INDEX [UX_ai_DataPolicy_1] ON [ai].[DataPolicy] ([TenantId], [DataClass]) WHERE IsDeleted = 0 AND Status = 'APPROVED';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_DataPolicy_SubmittedBy' AND object_id = OBJECT_ID(N'ai.DataPolicy')) CREATE NONCLUSTERED INDEX [IX_ai_DataPolicy_SubmittedBy] ON [ai].[DataPolicy] ([SubmittedBy]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_DataPolicy_ApprovedBy' AND object_id = OBJECT_ID(N'ai.DataPolicy')) CREATE NONCLUSTERED INDEX [IX_ai_DataPolicy_ApprovedBy] ON [ai].[DataPolicy] ([ApprovedBy]);
GO
IF OBJECT_ID(N'ai.FK_ai_UsageBudget_TenantId', N'F') IS NULL ALTER TABLE [ai].[UsageBudget] ADD CONSTRAINT [FK_ai_UsageBudget_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'ai.FK_ai_UsageBudget_CreatedBy', N'F') IS NULL ALTER TABLE [ai].[UsageBudget] ADD CONSTRAINT [FK_ai_UsageBudget_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'ai.FK_ai_UsageBudget_UpdatedBy', N'F') IS NULL ALTER TABLE [ai].[UsageBudget] ADD CONSTRAINT [FK_ai_UsageBudget_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_UsageBudget_1' AND object_id = OBJECT_ID(N'ai.UsageBudget')) CREATE UNIQUE NONCLUSTERED INDEX [UX_ai_UsageBudget_1] ON [ai].[UsageBudget] ([TenantId], [PeriodMonth]) WHERE IsDeleted = 0;
GO
IF OBJECT_ID(N'ai.FK_ai_Conversation_TenantId', N'F') IS NULL ALTER TABLE [ai].[Conversation] ADD CONSTRAINT [FK_ai_Conversation_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'ai.FK_ai_Conversation_UserId', N'F') IS NULL ALTER TABLE [ai].[Conversation] ADD CONSTRAINT [FK_ai_Conversation_UserId] FOREIGN KEY ([UserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'ai.FK_ai_Conversation_LegalEntityId', N'F') IS NULL ALTER TABLE [ai].[Conversation] ADD CONSTRAINT [FK_ai_Conversation_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'ai.FK_ai_Conversation_CreatedBy', N'F') IS NULL ALTER TABLE [ai].[Conversation] ADD CONSTRAINT [FK_ai_Conversation_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'ai.FK_ai_Conversation_UpdatedBy', N'F') IS NULL ALTER TABLE [ai].[Conversation] ADD CONSTRAINT [FK_ai_Conversation_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_Conversation_1' AND object_id = OBJECT_ID(N'ai.Conversation')) CREATE NONCLUSTERED INDEX [IX_ai_Conversation_1] ON [ai].[Conversation] ([TenantId], [UserId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_Conversation_UserId' AND object_id = OBJECT_ID(N'ai.Conversation')) CREATE NONCLUSTERED INDEX [IX_ai_Conversation_UserId] ON [ai].[Conversation] ([UserId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_Conversation_LegalEntityId' AND object_id = OBJECT_ID(N'ai.Conversation')) CREATE NONCLUSTERED INDEX [IX_ai_Conversation_LegalEntityId] ON [ai].[Conversation] ([LegalEntityId]);
GO
IF OBJECT_ID(N'ai.FK_ai_Message_TenantId', N'F') IS NULL ALTER TABLE [ai].[Message] ADD CONSTRAINT [FK_ai_Message_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'ai.FK_ai_Message_ConversationId', N'F') IS NULL ALTER TABLE [ai].[Message] ADD CONSTRAINT [FK_ai_Message_ConversationId] FOREIGN KEY ([ConversationId]) REFERENCES [ai].[Conversation]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_Message_1' AND object_id = OBJECT_ID(N'ai.Message')) CREATE NONCLUSTERED INDEX [IX_ai_Message_1] ON [ai].[Message] ([ConversationId]);
GO
IF OBJECT_ID(N'ai.FK_ai_ToolExecution_TenantId', N'F') IS NULL ALTER TABLE [ai].[ToolExecution] ADD CONSTRAINT [FK_ai_ToolExecution_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'ai.FK_ai_ToolExecution_ConversationId', N'F') IS NULL ALTER TABLE [ai].[ToolExecution] ADD CONSTRAINT [FK_ai_ToolExecution_ConversationId] FOREIGN KEY ([ConversationId]) REFERENCES [ai].[Conversation]([Id]);
IF OBJECT_ID(N'ai.FK_ai_ToolExecution_OnBehalfOfUserId', N'F') IS NULL ALTER TABLE [ai].[ToolExecution] ADD CONSTRAINT [FK_ai_ToolExecution_OnBehalfOfUserId] FOREIGN KEY ([OnBehalfOfUserId]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ToolExecution_1' AND object_id = OBJECT_ID(N'ai.ToolExecution')) CREATE NONCLUSTERED INDEX [IX_ai_ToolExecution_1] ON [ai].[ToolExecution] ([TenantId], [CreatedAt]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ToolExecution_ConversationId' AND object_id = OBJECT_ID(N'ai.ToolExecution')) CREATE NONCLUSTERED INDEX [IX_ai_ToolExecution_ConversationId] ON [ai].[ToolExecution] ([ConversationId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ToolExecution_OnBehalfOfUserId' AND object_id = OBJECT_ID(N'ai.ToolExecution')) CREATE NONCLUSTERED INDEX [IX_ai_ToolExecution_OnBehalfOfUserId] ON [ai].[ToolExecution] ([OnBehalfOfUserId]);
GO
IF OBJECT_ID(N'ai.FK_ai_UsageLog_TenantId', N'F') IS NULL ALTER TABLE [ai].[UsageLog] ADD CONSTRAINT [FK_ai_UsageLog_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_UsageLog_1' AND object_id = OBJECT_ID(N'ai.UsageLog')) CREATE NONCLUSTERED INDEX [IX_ai_UsageLog_1] ON [ai].[UsageLog] ([TenantId], [CreatedAt]);
GO
IF OBJECT_ID(N'ai.FK_ai_GuardrailEvent_TenantId', N'F') IS NULL ALTER TABLE [ai].[GuardrailEvent] ADD CONSTRAINT [FK_ai_GuardrailEvent_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_GuardrailEvent_1' AND object_id = OBJECT_ID(N'ai.GuardrailEvent')) CREATE NONCLUSTERED INDEX [IX_ai_GuardrailEvent_1] ON [ai].[GuardrailEvent] ([TenantId], [CreatedAt]);
GO
IF OBJECT_ID(N'prj.FK_prj_Project_TenantId', N'F') IS NULL ALTER TABLE [prj].[Project] ADD CONSTRAINT [FK_prj_Project_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prj.FK_prj_Project_LegalEntityId', N'F') IS NULL ALTER TABLE [prj].[Project] ADD CONSTRAINT [FK_prj_Project_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'prj.FK_prj_Project_ProjectDirectorUserId', N'F') IS NULL ALTER TABLE [prj].[Project] ADD CONSTRAINT [FK_prj_Project_ProjectDirectorUserId] FOREIGN KEY ([ProjectDirectorUserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prj.FK_prj_Project_CreatedBy', N'F') IS NULL ALTER TABLE [prj].[Project] ADD CONSTRAINT [FK_prj_Project_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prj.FK_prj_Project_UpdatedBy', N'F') IS NULL ALTER TABLE [prj].[Project] ADD CONSTRAINT [FK_prj_Project_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_Project_1' AND object_id = OBJECT_ID(N'prj.Project')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prj_Project_1] ON [prj].[Project] ([TenantId], [ProjectCode]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Project_1' AND object_id = OBJECT_ID(N'prj.Project')) CREATE NONCLUSTERED INDEX [IX_prj_Project_1] ON [prj].[Project] ([TenantId], [LegalEntityId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Project_LegalEntityId' AND object_id = OBJECT_ID(N'prj.Project')) CREATE NONCLUSTERED INDEX [IX_prj_Project_LegalEntityId] ON [prj].[Project] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Project_ProjectDirectorUserId' AND object_id = OBJECT_ID(N'prj.Project')) CREATE NONCLUSTERED INDEX [IX_prj_Project_ProjectDirectorUserId] ON [prj].[Project] ([ProjectDirectorUserId]);
GO
IF OBJECT_ID(N'prj.FK_prj_ProjectPhase_TenantId', N'F') IS NULL ALTER TABLE [prj].[ProjectPhase] ADD CONSTRAINT [FK_prj_ProjectPhase_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prj.FK_prj_ProjectPhase_LegalEntityId', N'F') IS NULL ALTER TABLE [prj].[ProjectPhase] ADD CONSTRAINT [FK_prj_ProjectPhase_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'prj.FK_prj_ProjectPhase_ProjectId', N'F') IS NULL ALTER TABLE [prj].[ProjectPhase] ADD CONSTRAINT [FK_prj_ProjectPhase_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'prj.FK_prj_ProjectPhase_CreatedBy', N'F') IS NULL ALTER TABLE [prj].[ProjectPhase] ADD CONSTRAINT [FK_prj_ProjectPhase_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prj.FK_prj_ProjectPhase_UpdatedBy', N'F') IS NULL ALTER TABLE [prj].[ProjectPhase] ADD CONSTRAINT [FK_prj_ProjectPhase_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_ProjectPhase_1' AND object_id = OBJECT_ID(N'prj.ProjectPhase')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prj_ProjectPhase_1] ON [prj].[ProjectPhase] ([ProjectId], [PhaseCode]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectPhase_LegalEntityId' AND object_id = OBJECT_ID(N'prj.ProjectPhase')) CREATE NONCLUSTERED INDEX [IX_prj_ProjectPhase_LegalEntityId] ON [prj].[ProjectPhase] ([LegalEntityId]);
GO
IF OBJECT_ID(N'prj.FK_prj_Subdivision_TenantId', N'F') IS NULL ALTER TABLE [prj].[Subdivision] ADD CONSTRAINT [FK_prj_Subdivision_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prj.FK_prj_Subdivision_LegalEntityId', N'F') IS NULL ALTER TABLE [prj].[Subdivision] ADD CONSTRAINT [FK_prj_Subdivision_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'prj.FK_prj_Subdivision_ProjectId', N'F') IS NULL ALTER TABLE [prj].[Subdivision] ADD CONSTRAINT [FK_prj_Subdivision_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'prj.FK_prj_Subdivision_PhaseId', N'F') IS NULL ALTER TABLE [prj].[Subdivision] ADD CONSTRAINT [FK_prj_Subdivision_PhaseId] FOREIGN KEY ([PhaseId]) REFERENCES [prj].[ProjectPhase]([Id]);
IF OBJECT_ID(N'prj.FK_prj_Subdivision_ParentSubdivisionId', N'F') IS NULL ALTER TABLE [prj].[Subdivision] ADD CONSTRAINT [FK_prj_Subdivision_ParentSubdivisionId] FOREIGN KEY ([ParentSubdivisionId]) REFERENCES [prj].[Subdivision]([Id]);
IF OBJECT_ID(N'prj.FK_prj_Subdivision_CreatedBy', N'F') IS NULL ALTER TABLE [prj].[Subdivision] ADD CONSTRAINT [FK_prj_Subdivision_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prj.FK_prj_Subdivision_UpdatedBy', N'F') IS NULL ALTER TABLE [prj].[Subdivision] ADD CONSTRAINT [FK_prj_Subdivision_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_Subdivision_1' AND object_id = OBJECT_ID(N'prj.Subdivision')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prj_Subdivision_1] ON [prj].[Subdivision] ([ProjectId], [SubdivisionCode]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Subdivision_LegalEntityId' AND object_id = OBJECT_ID(N'prj.Subdivision')) CREATE NONCLUSTERED INDEX [IX_prj_Subdivision_LegalEntityId] ON [prj].[Subdivision] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Subdivision_PhaseId' AND object_id = OBJECT_ID(N'prj.Subdivision')) CREATE NONCLUSTERED INDEX [IX_prj_Subdivision_PhaseId] ON [prj].[Subdivision] ([PhaseId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Subdivision_ParentSubdivisionId' AND object_id = OBJECT_ID(N'prj.Subdivision')) CREATE NONCLUSTERED INDEX [IX_prj_Subdivision_ParentSubdivisionId] ON [prj].[Subdivision] ([ParentSubdivisionId]);
GO
IF OBJECT_ID(N'prj.FK_prj_ProjectMember_TenantId', N'F') IS NULL ALTER TABLE [prj].[ProjectMember] ADD CONSTRAINT [FK_prj_ProjectMember_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prj.FK_prj_ProjectMember_ProjectId', N'F') IS NULL ALTER TABLE [prj].[ProjectMember] ADD CONSTRAINT [FK_prj_ProjectMember_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'prj.FK_prj_ProjectMember_UserId', N'F') IS NULL ALTER TABLE [prj].[ProjectMember] ADD CONSTRAINT [FK_prj_ProjectMember_UserId] FOREIGN KEY ([UserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prj.FK_prj_ProjectMember_CreatedBy', N'F') IS NULL ALTER TABLE [prj].[ProjectMember] ADD CONSTRAINT [FK_prj_ProjectMember_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prj.FK_prj_ProjectMember_UpdatedBy', N'F') IS NULL ALTER TABLE [prj].[ProjectMember] ADD CONSTRAINT [FK_prj_ProjectMember_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_ProjectMember_1' AND object_id = OBJECT_ID(N'prj.ProjectMember')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prj_ProjectMember_1] ON [prj].[ProjectMember] ([ProjectId], [UserId], [ProjectRole], [ValidFrom]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectMember_1' AND object_id = OBJECT_ID(N'prj.ProjectMember')) CREATE NONCLUSTERED INDEX [IX_prj_ProjectMember_1] ON [prj].[ProjectMember] ([UserId], [ProjectId]);
GO
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocumentType_TenantId', N'F') IS NULL ALTER TABLE [lgl].[LegalDocumentType] ADD CONSTRAINT [FK_lgl_LegalDocumentType_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocumentType_CreatedBy', N'F') IS NULL ALTER TABLE [lgl].[LegalDocumentType] ADD CONSTRAINT [FK_lgl_LegalDocumentType_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocumentType_UpdatedBy', N'F') IS NULL ALTER TABLE [lgl].[LegalDocumentType] ADD CONSTRAINT [FK_lgl_LegalDocumentType_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_lgl_LegalDocumentType_1' AND object_id = OBJECT_ID(N'lgl.LegalDocumentType')) CREATE UNIQUE NONCLUSTERED INDEX [UX_lgl_LegalDocumentType_1] ON [lgl].[LegalDocumentType] ([TenantId], [TypeCode]) WHERE IsDeleted = 0;
GO
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocument_TenantId', N'F') IS NULL ALTER TABLE [lgl].[LegalDocument] ADD CONSTRAINT [FK_lgl_LegalDocument_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocument_LegalEntityId', N'F') IS NULL ALTER TABLE [lgl].[LegalDocument] ADD CONSTRAINT [FK_lgl_LegalDocument_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocument_ProjectId', N'F') IS NULL ALTER TABLE [lgl].[LegalDocument] ADD CONSTRAINT [FK_lgl_LegalDocument_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocument_SubdivisionId', N'F') IS NULL ALTER TABLE [lgl].[LegalDocument] ADD CONSTRAINT [FK_lgl_LegalDocument_SubdivisionId] FOREIGN KEY ([SubdivisionId]) REFERENCES [prj].[Subdivision]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocument_TypeId', N'F') IS NULL ALTER TABLE [lgl].[LegalDocument] ADD CONSTRAINT [FK_lgl_LegalDocument_TypeId] FOREIGN KEY ([TypeId]) REFERENCES [lgl].[LegalDocumentType]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocument_DocumentId', N'F') IS NULL ALTER TABLE [lgl].[LegalDocument] ADD CONSTRAINT [FK_lgl_LegalDocument_DocumentId] FOREIGN KEY ([DocumentId]) REFERENCES [doc].[Document]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocument_VerifiedBy', N'F') IS NULL ALTER TABLE [lgl].[LegalDocument] ADD CONSTRAINT [FK_lgl_LegalDocument_VerifiedBy] FOREIGN KEY ([VerifiedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocument_SupersededById', N'F') IS NULL ALTER TABLE [lgl].[LegalDocument] ADD CONSTRAINT [FK_lgl_LegalDocument_SupersededById] FOREIGN KEY ([SupersededById]) REFERENCES [lgl].[LegalDocument]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocument_CreatedBy', N'F') IS NULL ALTER TABLE [lgl].[LegalDocument] ADD CONSTRAINT [FK_lgl_LegalDocument_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_LegalDocument_UpdatedBy', N'F') IS NULL ALTER TABLE [lgl].[LegalDocument] ADD CONSTRAINT [FK_lgl_LegalDocument_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_LegalDocument_1' AND object_id = OBJECT_ID(N'lgl.LegalDocument')) CREATE NONCLUSTERED INDEX [IX_lgl_LegalDocument_1] ON [lgl].[LegalDocument] ([TenantId], [ProjectId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_LegalDocument_2' AND object_id = OBJECT_ID(N'lgl.LegalDocument')) CREATE NONCLUSTERED INDEX [IX_lgl_LegalDocument_2] ON [lgl].[LegalDocument] ([TenantId], [Status], [ExpiryDate]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_LegalDocument_LegalEntityId' AND object_id = OBJECT_ID(N'lgl.LegalDocument')) CREATE NONCLUSTERED INDEX [IX_lgl_LegalDocument_LegalEntityId] ON [lgl].[LegalDocument] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_LegalDocument_ProjectId' AND object_id = OBJECT_ID(N'lgl.LegalDocument')) CREATE NONCLUSTERED INDEX [IX_lgl_LegalDocument_ProjectId] ON [lgl].[LegalDocument] ([ProjectId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_LegalDocument_SubdivisionId' AND object_id = OBJECT_ID(N'lgl.LegalDocument')) CREATE NONCLUSTERED INDEX [IX_lgl_LegalDocument_SubdivisionId] ON [lgl].[LegalDocument] ([SubdivisionId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_LegalDocument_TypeId' AND object_id = OBJECT_ID(N'lgl.LegalDocument')) CREATE NONCLUSTERED INDEX [IX_lgl_LegalDocument_TypeId] ON [lgl].[LegalDocument] ([TypeId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_LegalDocument_DocumentId' AND object_id = OBJECT_ID(N'lgl.LegalDocument')) CREATE NONCLUSTERED INDEX [IX_lgl_LegalDocument_DocumentId] ON [lgl].[LegalDocument] ([DocumentId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_LegalDocument_VerifiedBy' AND object_id = OBJECT_ID(N'lgl.LegalDocument')) CREATE NONCLUSTERED INDEX [IX_lgl_LegalDocument_VerifiedBy] ON [lgl].[LegalDocument] ([VerifiedBy]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_LegalDocument_SupersededById' AND object_id = OBJECT_ID(N'lgl.LegalDocument')) CREATE NONCLUSTERED INDEX [IX_lgl_LegalDocument_SupersededById] ON [lgl].[LegalDocument] ([SupersededById]);
GO
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateCheck_TenantId', N'F') IS NULL ALTER TABLE [lgl].[SalesGateCheck] ADD CONSTRAINT [FK_lgl_SalesGateCheck_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateCheck_LegalEntityId', N'F') IS NULL ALTER TABLE [lgl].[SalesGateCheck] ADD CONSTRAINT [FK_lgl_SalesGateCheck_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateCheck_ProjectId', N'F') IS NULL ALTER TABLE [lgl].[SalesGateCheck] ADD CONSTRAINT [FK_lgl_SalesGateCheck_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateCheck_SubdivisionId', N'F') IS NULL ALTER TABLE [lgl].[SalesGateCheck] ADD CONSTRAINT [FK_lgl_SalesGateCheck_SubdivisionId] FOREIGN KEY ([SubdivisionId]) REFERENCES [prj].[Subdivision]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateCheck_LegalDocumentId', N'F') IS NULL ALTER TABLE [lgl].[SalesGateCheck] ADD CONSTRAINT [FK_lgl_SalesGateCheck_LegalDocumentId] FOREIGN KEY ([LegalDocumentId]) REFERENCES [lgl].[LegalDocument]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateCheck_PreparedBy', N'F') IS NULL ALTER TABLE [lgl].[SalesGateCheck] ADD CONSTRAINT [FK_lgl_SalesGateCheck_PreparedBy] FOREIGN KEY ([PreparedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateCheck_ConfirmedBy', N'F') IS NULL ALTER TABLE [lgl].[SalesGateCheck] ADD CONSTRAINT [FK_lgl_SalesGateCheck_ConfirmedBy] FOREIGN KEY ([ConfirmedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateCheck_CreatedBy', N'F') IS NULL ALTER TABLE [lgl].[SalesGateCheck] ADD CONSTRAINT [FK_lgl_SalesGateCheck_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateCheck_UpdatedBy', N'F') IS NULL ALTER TABLE [lgl].[SalesGateCheck] ADD CONSTRAINT [FK_lgl_SalesGateCheck_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_lgl_SalesGateCheck_1' AND object_id = OBJECT_ID(N'lgl.SalesGateCheck')) CREATE UNIQUE NONCLUSTERED INDEX [UX_lgl_SalesGateCheck_1] ON [lgl].[SalesGateCheck] ([SubdivisionId], [GateLevel], [RequirementCode]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_SalesGateCheck_LegalEntityId' AND object_id = OBJECT_ID(N'lgl.SalesGateCheck')) CREATE NONCLUSTERED INDEX [IX_lgl_SalesGateCheck_LegalEntityId] ON [lgl].[SalesGateCheck] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_SalesGateCheck_ProjectId' AND object_id = OBJECT_ID(N'lgl.SalesGateCheck')) CREATE NONCLUSTERED INDEX [IX_lgl_SalesGateCheck_ProjectId] ON [lgl].[SalesGateCheck] ([ProjectId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_SalesGateCheck_LegalDocumentId' AND object_id = OBJECT_ID(N'lgl.SalesGateCheck')) CREATE NONCLUSTERED INDEX [IX_lgl_SalesGateCheck_LegalDocumentId] ON [lgl].[SalesGateCheck] ([LegalDocumentId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_SalesGateCheck_PreparedBy' AND object_id = OBJECT_ID(N'lgl.SalesGateCheck')) CREATE NONCLUSTERED INDEX [IX_lgl_SalesGateCheck_PreparedBy] ON [lgl].[SalesGateCheck] ([PreparedBy]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_SalesGateCheck_ConfirmedBy' AND object_id = OBJECT_ID(N'lgl.SalesGateCheck')) CREATE NONCLUSTERED INDEX [IX_lgl_SalesGateCheck_ConfirmedBy] ON [lgl].[SalesGateCheck] ([ConfirmedBy]);
GO
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateDecision_TenantId', N'F') IS NULL ALTER TABLE [lgl].[SalesGateDecision] ADD CONSTRAINT [FK_lgl_SalesGateDecision_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateDecision_LegalEntityId', N'F') IS NULL ALTER TABLE [lgl].[SalesGateDecision] ADD CONSTRAINT [FK_lgl_SalesGateDecision_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateDecision_ProjectId', N'F') IS NULL ALTER TABLE [lgl].[SalesGateDecision] ADD CONSTRAINT [FK_lgl_SalesGateDecision_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateDecision_SubdivisionId', N'F') IS NULL ALTER TABLE [lgl].[SalesGateDecision] ADD CONSTRAINT [FK_lgl_SalesGateDecision_SubdivisionId] FOREIGN KEY ([SubdivisionId]) REFERENCES [prj].[Subdivision]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateDecision_RuleVersionId', N'F') IS NULL ALTER TABLE [lgl].[SalesGateDecision] ADD CONSTRAINT [FK_lgl_SalesGateDecision_RuleVersionId] FOREIGN KEY ([RuleVersionId]) REFERENCES [core].[BusinessRuleVersion]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateDecision_DecidedBy', N'F') IS NULL ALTER TABLE [lgl].[SalesGateDecision] ADD CONSTRAINT [FK_lgl_SalesGateDecision_DecidedBy] FOREIGN KEY ([DecidedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateDecision_CreatedBy', N'F') IS NULL ALTER TABLE [lgl].[SalesGateDecision] ADD CONSTRAINT [FK_lgl_SalesGateDecision_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'lgl.FK_lgl_SalesGateDecision_UpdatedBy', N'F') IS NULL ALTER TABLE [lgl].[SalesGateDecision] ADD CONSTRAINT [FK_lgl_SalesGateDecision_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_lgl_SalesGateDecision_1' AND object_id = OBJECT_ID(N'lgl.SalesGateDecision')) CREATE UNIQUE NONCLUSTERED INDEX [UX_lgl_SalesGateDecision_1] ON [lgl].[SalesGateDecision] ([SubdivisionId]) WHERE IsDeleted = 0 AND Status = 'PENDING_APPROVAL';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_SalesGateDecision_1' AND object_id = OBJECT_ID(N'lgl.SalesGateDecision')) CREATE NONCLUSTERED INDEX [IX_lgl_SalesGateDecision_1] ON [lgl].[SalesGateDecision] ([SubdivisionId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_SalesGateDecision_LegalEntityId' AND object_id = OBJECT_ID(N'lgl.SalesGateDecision')) CREATE NONCLUSTERED INDEX [IX_lgl_SalesGateDecision_LegalEntityId] ON [lgl].[SalesGateDecision] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_SalesGateDecision_ProjectId' AND object_id = OBJECT_ID(N'lgl.SalesGateDecision')) CREATE NONCLUSTERED INDEX [IX_lgl_SalesGateDecision_ProjectId] ON [lgl].[SalesGateDecision] ([ProjectId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_SalesGateDecision_RuleVersionId' AND object_id = OBJECT_ID(N'lgl.SalesGateDecision')) CREATE NONCLUSTERED INDEX [IX_lgl_SalesGateDecision_RuleVersionId] ON [lgl].[SalesGateDecision] ([RuleVersionId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lgl_SalesGateDecision_DecidedBy' AND object_id = OBJECT_ID(N'lgl.SalesGateDecision')) CREATE NONCLUSTERED INDEX [IX_lgl_SalesGateDecision_DecidedBy] ON [lgl].[SalesGateDecision] ([DecidedBy]);
GO
IF OBJECT_ID(N'prop.FK_prop_PropertyType_TenantId', N'F') IS NULL ALTER TABLE [prop].[PropertyType] ADD CONSTRAINT [FK_prop_PropertyType_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PropertyType_CreatedBy', N'F') IS NULL ALTER TABLE [prop].[PropertyType] ADD CONSTRAINT [FK_prop_PropertyType_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PropertyType_UpdatedBy', N'F') IS NULL ALTER TABLE [prop].[PropertyType] ADD CONSTRAINT [FK_prop_PropertyType_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prop_PropertyType_1' AND object_id = OBJECT_ID(N'prop.PropertyType')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prop_PropertyType_1] ON [prop].[PropertyType] ([TenantId], [TypeCode]) WHERE IsDeleted = 0;
GO
IF OBJECT_ID(N'prop.FK_prop_Property_TenantId', N'F') IS NULL ALTER TABLE [prop].[Property] ADD CONSTRAINT [FK_prop_Property_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prop.FK_prop_Property_LegalEntityId', N'F') IS NULL ALTER TABLE [prop].[Property] ADD CONSTRAINT [FK_prop_Property_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'prop.FK_prop_Property_ProjectId', N'F') IS NULL ALTER TABLE [prop].[Property] ADD CONSTRAINT [FK_prop_Property_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'prop.FK_prop_Property_PhaseId', N'F') IS NULL ALTER TABLE [prop].[Property] ADD CONSTRAINT [FK_prop_Property_PhaseId] FOREIGN KEY ([PhaseId]) REFERENCES [prj].[ProjectPhase]([Id]);
IF OBJECT_ID(N'prop.FK_prop_Property_SubdivisionId', N'F') IS NULL ALTER TABLE [prop].[Property] ADD CONSTRAINT [FK_prop_Property_SubdivisionId] FOREIGN KEY ([SubdivisionId]) REFERENCES [prj].[Subdivision]([Id]);
IF OBJECT_ID(N'prop.FK_prop_Property_PropertyTypeId', N'F') IS NULL ALTER TABLE [prop].[Property] ADD CONSTRAINT [FK_prop_Property_PropertyTypeId] FOREIGN KEY ([PropertyTypeId]) REFERENCES [prop].[PropertyType]([Id]);
IF OBJECT_ID(N'prop.FK_prop_Property_LockedBy', N'F') IS NULL ALTER TABLE [prop].[Property] ADD CONSTRAINT [FK_prop_Property_LockedBy] FOREIGN KEY ([LockedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_Property_CreatedBy', N'F') IS NULL ALTER TABLE [prop].[Property] ADD CONSTRAINT [FK_prop_Property_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_Property_UpdatedBy', N'F') IS NULL ALTER TABLE [prop].[Property] ADD CONSTRAINT [FK_prop_Property_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prop_Property_1' AND object_id = OBJECT_ID(N'prop.Property')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prop_Property_1] ON [prop].[Property] ([ProjectId], [PropertyCode]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_Property_1' AND object_id = OBJECT_ID(N'prop.Property')) CREATE NONCLUSTERED INDEX [IX_prop_Property_1] ON [prop].[Property] ([TenantId], [ProjectId], [SubdivisionId], [SalesStatus]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_Property_2' AND object_id = OBJECT_ID(N'prop.Property')) CREATE NONCLUSTERED INDEX [IX_prop_Property_2] ON [prop].[Property] ([TenantId], [ProjectId], [HandoverStatus]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_Property_3' AND object_id = OBJECT_ID(N'prop.Property')) CREATE NONCLUSTERED INDEX [IX_prop_Property_3] ON [prop].[Property] ([TenantId], [ProjectId], [PaymentStatus]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_Property_LegalEntityId' AND object_id = OBJECT_ID(N'prop.Property')) CREATE NONCLUSTERED INDEX [IX_prop_Property_LegalEntityId] ON [prop].[Property] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_Property_PhaseId' AND object_id = OBJECT_ID(N'prop.Property')) CREATE NONCLUSTERED INDEX [IX_prop_Property_PhaseId] ON [prop].[Property] ([PhaseId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_Property_SubdivisionId' AND object_id = OBJECT_ID(N'prop.Property')) CREATE NONCLUSTERED INDEX [IX_prop_Property_SubdivisionId] ON [prop].[Property] ([SubdivisionId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_Property_PropertyTypeId' AND object_id = OBJECT_ID(N'prop.Property')) CREATE NONCLUSTERED INDEX [IX_prop_Property_PropertyTypeId] ON [prop].[Property] ([PropertyTypeId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_Property_LockedBy' AND object_id = OBJECT_ID(N'prop.Property')) CREATE NONCLUSTERED INDEX [IX_prop_Property_LockedBy] ON [prop].[Property] ([LockedBy]);
GO
IF OBJECT_ID(N'prop.FK_prop_PriceList_TenantId', N'F') IS NULL ALTER TABLE [prop].[PriceList] ADD CONSTRAINT [FK_prop_PriceList_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceList_LegalEntityId', N'F') IS NULL ALTER TABLE [prop].[PriceList] ADD CONSTRAINT [FK_prop_PriceList_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceList_ProjectId', N'F') IS NULL ALTER TABLE [prop].[PriceList] ADD CONSTRAINT [FK_prop_PriceList_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceList_SubdivisionId', N'F') IS NULL ALTER TABLE [prop].[PriceList] ADD CONSTRAINT [FK_prop_PriceList_SubdivisionId] FOREIGN KEY ([SubdivisionId]) REFERENCES [prj].[Subdivision]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceList_CreatedBy', N'F') IS NULL ALTER TABLE [prop].[PriceList] ADD CONSTRAINT [FK_prop_PriceList_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceList_UpdatedBy', N'F') IS NULL ALTER TABLE [prop].[PriceList] ADD CONSTRAINT [FK_prop_PriceList_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prop_PriceList_1' AND object_id = OBJECT_ID(N'prop.PriceList')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prop_PriceList_1] ON [prop].[PriceList] ([ProjectId], [PriceListCode]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PriceList_LegalEntityId' AND object_id = OBJECT_ID(N'prop.PriceList')) CREATE NONCLUSTERED INDEX [IX_prop_PriceList_LegalEntityId] ON [prop].[PriceList] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PriceList_SubdivisionId' AND object_id = OBJECT_ID(N'prop.PriceList')) CREATE NONCLUSTERED INDEX [IX_prop_PriceList_SubdivisionId] ON [prop].[PriceList] ([SubdivisionId]);
GO
IF OBJECT_ID(N'prop.FK_prop_PriceListVersion_TenantId', N'F') IS NULL ALTER TABLE [prop].[PriceListVersion] ADD CONSTRAINT [FK_prop_PriceListVersion_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceListVersion_LegalEntityId', N'F') IS NULL ALTER TABLE [prop].[PriceListVersion] ADD CONSTRAINT [FK_prop_PriceListVersion_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceListVersion_PriceListId', N'F') IS NULL ALTER TABLE [prop].[PriceListVersion] ADD CONSTRAINT [FK_prop_PriceListVersion_PriceListId] FOREIGN KEY ([PriceListId]) REFERENCES [prop].[PriceList]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceListVersion_ProjectId', N'F') IS NULL ALTER TABLE [prop].[PriceListVersion] ADD CONSTRAINT [FK_prop_PriceListVersion_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceListVersion_SubmittedBy', N'F') IS NULL ALTER TABLE [prop].[PriceListVersion] ADD CONSTRAINT [FK_prop_PriceListVersion_SubmittedBy] FOREIGN KEY ([SubmittedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceListVersion_ApprovedBy', N'F') IS NULL ALTER TABLE [prop].[PriceListVersion] ADD CONSTRAINT [FK_prop_PriceListVersion_ApprovedBy] FOREIGN KEY ([ApprovedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceListVersion_CreatedBy', N'F') IS NULL ALTER TABLE [prop].[PriceListVersion] ADD CONSTRAINT [FK_prop_PriceListVersion_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceListVersion_UpdatedBy', N'F') IS NULL ALTER TABLE [prop].[PriceListVersion] ADD CONSTRAINT [FK_prop_PriceListVersion_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prop_PriceListVersion_1' AND object_id = OBJECT_ID(N'prop.PriceListVersion')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prop_PriceListVersion_1] ON [prop].[PriceListVersion] ([PriceListId], [VersionNo]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prop_PriceListVersion_2' AND object_id = OBJECT_ID(N'prop.PriceListVersion')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prop_PriceListVersion_2] ON [prop].[PriceListVersion] ([PriceListId]) WHERE IsDeleted = 0 AND Status = 'ACTIVE';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PriceListVersion_1' AND object_id = OBJECT_ID(N'prop.PriceListVersion')) CREATE NONCLUSTERED INDEX [IX_prop_PriceListVersion_1] ON [prop].[PriceListVersion] ([TenantId], [Status], [EffectiveFrom]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PriceListVersion_LegalEntityId' AND object_id = OBJECT_ID(N'prop.PriceListVersion')) CREATE NONCLUSTERED INDEX [IX_prop_PriceListVersion_LegalEntityId] ON [prop].[PriceListVersion] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PriceListVersion_ProjectId' AND object_id = OBJECT_ID(N'prop.PriceListVersion')) CREATE NONCLUSTERED INDEX [IX_prop_PriceListVersion_ProjectId] ON [prop].[PriceListVersion] ([ProjectId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PriceListVersion_SubmittedBy' AND object_id = OBJECT_ID(N'prop.PriceListVersion')) CREATE NONCLUSTERED INDEX [IX_prop_PriceListVersion_SubmittedBy] ON [prop].[PriceListVersion] ([SubmittedBy]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PriceListVersion_ApprovedBy' AND object_id = OBJECT_ID(N'prop.PriceListVersion')) CREATE NONCLUSTERED INDEX [IX_prop_PriceListVersion_ApprovedBy] ON [prop].[PriceListVersion] ([ApprovedBy]);
GO
IF OBJECT_ID(N'prop.FK_prop_PriceListLine_TenantId', N'F') IS NULL ALTER TABLE [prop].[PriceListLine] ADD CONSTRAINT [FK_prop_PriceListLine_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceListLine_PriceListVersionId', N'F') IS NULL ALTER TABLE [prop].[PriceListLine] ADD CONSTRAINT [FK_prop_PriceListLine_PriceListVersionId] FOREIGN KEY ([PriceListVersionId]) REFERENCES [prop].[PriceListVersion]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceListLine_PropertyId', N'F') IS NULL ALTER TABLE [prop].[PriceListLine] ADD CONSTRAINT [FK_prop_PriceListLine_PropertyId] FOREIGN KEY ([PropertyId]) REFERENCES [prop].[Property]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceListLine_CreatedBy', N'F') IS NULL ALTER TABLE [prop].[PriceListLine] ADD CONSTRAINT [FK_prop_PriceListLine_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PriceListLine_UpdatedBy', N'F') IS NULL ALTER TABLE [prop].[PriceListLine] ADD CONSTRAINT [FK_prop_PriceListLine_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prop_PriceListLine_1' AND object_id = OBJECT_ID(N'prop.PriceListLine')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prop_PriceListLine_1] ON [prop].[PriceListLine] ([PriceListVersionId], [PropertyId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PriceListLine_1' AND object_id = OBJECT_ID(N'prop.PriceListLine')) CREATE NONCLUSTERED INDEX [IX_prop_PriceListLine_1] ON [prop].[PriceListLine] ([PropertyId]);
GO
IF OBJECT_ID(N'prop.FK_prop_SalesPolicy_TenantId', N'F') IS NULL ALTER TABLE [prop].[SalesPolicy] ADD CONSTRAINT [FK_prop_SalesPolicy_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prop.FK_prop_SalesPolicy_LegalEntityId', N'F') IS NULL ALTER TABLE [prop].[SalesPolicy] ADD CONSTRAINT [FK_prop_SalesPolicy_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'prop.FK_prop_SalesPolicy_ProjectId', N'F') IS NULL ALTER TABLE [prop].[SalesPolicy] ADD CONSTRAINT [FK_prop_SalesPolicy_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'prop.FK_prop_SalesPolicy_SubmittedBy', N'F') IS NULL ALTER TABLE [prop].[SalesPolicy] ADD CONSTRAINT [FK_prop_SalesPolicy_SubmittedBy] FOREIGN KEY ([SubmittedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_SalesPolicy_ApprovedBy', N'F') IS NULL ALTER TABLE [prop].[SalesPolicy] ADD CONSTRAINT [FK_prop_SalesPolicy_ApprovedBy] FOREIGN KEY ([ApprovedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_SalesPolicy_RetiredBy', N'F') IS NULL ALTER TABLE [prop].[SalesPolicy] ADD CONSTRAINT [FK_prop_SalesPolicy_RetiredBy] FOREIGN KEY ([RetiredBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_SalesPolicy_CreatedBy', N'F') IS NULL ALTER TABLE [prop].[SalesPolicy] ADD CONSTRAINT [FK_prop_SalesPolicy_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_SalesPolicy_UpdatedBy', N'F') IS NULL ALTER TABLE [prop].[SalesPolicy] ADD CONSTRAINT [FK_prop_SalesPolicy_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prop_SalesPolicy_1' AND object_id = OBJECT_ID(N'prop.SalesPolicy')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prop_SalesPolicy_1] ON [prop].[SalesPolicy] ([ProjectId], [PolicyCode], [VersionNo]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_SalesPolicy_1' AND object_id = OBJECT_ID(N'prop.SalesPolicy')) CREATE NONCLUSTERED INDEX [IX_prop_SalesPolicy_1] ON [prop].[SalesPolicy] ([ProjectId], [Status], [EffectiveFrom]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_SalesPolicy_LegalEntityId' AND object_id = OBJECT_ID(N'prop.SalesPolicy')) CREATE NONCLUSTERED INDEX [IX_prop_SalesPolicy_LegalEntityId] ON [prop].[SalesPolicy] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_SalesPolicy_SubmittedBy' AND object_id = OBJECT_ID(N'prop.SalesPolicy')) CREATE NONCLUSTERED INDEX [IX_prop_SalesPolicy_SubmittedBy] ON [prop].[SalesPolicy] ([SubmittedBy]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_SalesPolicy_ApprovedBy' AND object_id = OBJECT_ID(N'prop.SalesPolicy')) CREATE NONCLUSTERED INDEX [IX_prop_SalesPolicy_ApprovedBy] ON [prop].[SalesPolicy] ([ApprovedBy]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_SalesPolicy_RetiredBy' AND object_id = OBJECT_ID(N'prop.SalesPolicy')) CREATE NONCLUSTERED INDEX [IX_prop_SalesPolicy_RetiredBy] ON [prop].[SalesPolicy] ([RetiredBy]);
GO
IF OBJECT_ID(N'prop.FK_prop_PaymentPlanTemplate_TenantId', N'F') IS NULL ALTER TABLE [prop].[PaymentPlanTemplate] ADD CONSTRAINT [FK_prop_PaymentPlanTemplate_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PaymentPlanTemplate_LegalEntityId', N'F') IS NULL ALTER TABLE [prop].[PaymentPlanTemplate] ADD CONSTRAINT [FK_prop_PaymentPlanTemplate_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PaymentPlanTemplate_ProjectId', N'F') IS NULL ALTER TABLE [prop].[PaymentPlanTemplate] ADD CONSTRAINT [FK_prop_PaymentPlanTemplate_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PaymentPlanTemplate_SubmittedBy', N'F') IS NULL ALTER TABLE [prop].[PaymentPlanTemplate] ADD CONSTRAINT [FK_prop_PaymentPlanTemplate_SubmittedBy] FOREIGN KEY ([SubmittedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PaymentPlanTemplate_ApprovedBy', N'F') IS NULL ALTER TABLE [prop].[PaymentPlanTemplate] ADD CONSTRAINT [FK_prop_PaymentPlanTemplate_ApprovedBy] FOREIGN KEY ([ApprovedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PaymentPlanTemplate_RetiredBy', N'F') IS NULL ALTER TABLE [prop].[PaymentPlanTemplate] ADD CONSTRAINT [FK_prop_PaymentPlanTemplate_RetiredBy] FOREIGN KEY ([RetiredBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PaymentPlanTemplate_CreatedBy', N'F') IS NULL ALTER TABLE [prop].[PaymentPlanTemplate] ADD CONSTRAINT [FK_prop_PaymentPlanTemplate_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PaymentPlanTemplate_UpdatedBy', N'F') IS NULL ALTER TABLE [prop].[PaymentPlanTemplate] ADD CONSTRAINT [FK_prop_PaymentPlanTemplate_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prop_PaymentPlanTemplate_1' AND object_id = OBJECT_ID(N'prop.PaymentPlanTemplate')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prop_PaymentPlanTemplate_1] ON [prop].[PaymentPlanTemplate] ([ProjectId], [PlanCode], [VersionNo]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PaymentPlanTemplate_1' AND object_id = OBJECT_ID(N'prop.PaymentPlanTemplate')) CREATE NONCLUSTERED INDEX [IX_prop_PaymentPlanTemplate_1] ON [prop].[PaymentPlanTemplate] ([ProjectId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PaymentPlanTemplate_LegalEntityId' AND object_id = OBJECT_ID(N'prop.PaymentPlanTemplate')) CREATE NONCLUSTERED INDEX [IX_prop_PaymentPlanTemplate_LegalEntityId] ON [prop].[PaymentPlanTemplate] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PaymentPlanTemplate_SubmittedBy' AND object_id = OBJECT_ID(N'prop.PaymentPlanTemplate')) CREATE NONCLUSTERED INDEX [IX_prop_PaymentPlanTemplate_SubmittedBy] ON [prop].[PaymentPlanTemplate] ([SubmittedBy]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PaymentPlanTemplate_ApprovedBy' AND object_id = OBJECT_ID(N'prop.PaymentPlanTemplate')) CREATE NONCLUSTERED INDEX [IX_prop_PaymentPlanTemplate_ApprovedBy] ON [prop].[PaymentPlanTemplate] ([ApprovedBy]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PaymentPlanTemplate_RetiredBy' AND object_id = OBJECT_ID(N'prop.PaymentPlanTemplate')) CREATE NONCLUSTERED INDEX [IX_prop_PaymentPlanTemplate_RetiredBy] ON [prop].[PaymentPlanTemplate] ([RetiredBy]);
GO
IF OBJECT_ID(N'prop.FK_prop_PaymentPlanTemplateLine_TenantId', N'F') IS NULL ALTER TABLE [prop].[PaymentPlanTemplateLine] ADD CONSTRAINT [FK_prop_PaymentPlanTemplateLine_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PaymentPlanTemplateLine_TemplateId', N'F') IS NULL ALTER TABLE [prop].[PaymentPlanTemplateLine] ADD CONSTRAINT [FK_prop_PaymentPlanTemplateLine_TemplateId] FOREIGN KEY ([TemplateId]) REFERENCES [prop].[PaymentPlanTemplate]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PaymentPlanTemplateLine_CreatedBy', N'F') IS NULL ALTER TABLE [prop].[PaymentPlanTemplateLine] ADD CONSTRAINT [FK_prop_PaymentPlanTemplateLine_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PaymentPlanTemplateLine_UpdatedBy', N'F') IS NULL ALTER TABLE [prop].[PaymentPlanTemplateLine] ADD CONSTRAINT [FK_prop_PaymentPlanTemplateLine_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prop_PaymentPlanTemplateLine_1' AND object_id = OBJECT_ID(N'prop.PaymentPlanTemplateLine')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prop_PaymentPlanTemplateLine_1] ON [prop].[PaymentPlanTemplateLine] ([TemplateId], [SeqNo]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prop_PropertyStatusDimension_1' AND object_id = OBJECT_ID(N'prop.PropertyStatusDimension')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prop_PropertyStatusDimension_1] ON [prop].[PropertyStatusDimension] ([DimensionCode]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prop_PropertyStatusCode_1' AND object_id = OBJECT_ID(N'prop.PropertyStatusCode')) CREATE UNIQUE NONCLUSTERED INDEX [UX_prop_PropertyStatusCode_1] ON [prop].[PropertyStatusCode] ([DimensionCode], [StatusCode]);
GO
IF OBJECT_ID(N'prop.FK_prop_PropertyStatusHistory_TenantId', N'F') IS NULL ALTER TABLE [prop].[PropertyStatusHistory] ADD CONSTRAINT [FK_prop_PropertyStatusHistory_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'prop.FK_prop_PropertyStatusHistory_PropertyId', N'F') IS NULL ALTER TABLE [prop].[PropertyStatusHistory] ADD CONSTRAINT [FK_prop_PropertyStatusHistory_PropertyId] FOREIGN KEY ([PropertyId]) REFERENCES [prop].[Property]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PropertyStatusHistory_1' AND object_id = OBJECT_ID(N'prop.PropertyStatusHistory')) CREATE NONCLUSTERED INDEX [IX_prop_PropertyStatusHistory_1] ON [prop].[PropertyStatusHistory] ([PropertyId], [DimensionCode]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prop_PropertyStatusHistory_2' AND object_id = OBJECT_ID(N'prop.PropertyStatusHistory')) CREATE NONCLUSTERED INDEX [IX_prop_PropertyStatusHistory_2] ON [prop].[PropertyStatusHistory] ([TenantId], [DimensionCode], [ToStatus], [EffectiveAt]);
GO
IF OBJECT_ID(N'crm.FK_crm_Customer_TenantId', N'F') IS NULL ALTER TABLE [crm].[Customer] ADD CONSTRAINT [FK_crm_Customer_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Customer_OwnerUserId', N'F') IS NULL ALTER TABLE [crm].[Customer] ADD CONSTRAINT [FK_crm_Customer_OwnerUserId] FOREIGN KEY ([OwnerUserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Customer_MergedIntoCustomerId', N'F') IS NULL ALTER TABLE [crm].[Customer] ADD CONSTRAINT [FK_crm_Customer_MergedIntoCustomerId] FOREIGN KEY ([MergedIntoCustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Customer_CreatedBy', N'F') IS NULL ALTER TABLE [crm].[Customer] ADD CONSTRAINT [FK_crm_Customer_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Customer_UpdatedBy', N'F') IS NULL ALTER TABLE [crm].[Customer] ADD CONSTRAINT [FK_crm_Customer_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_crm_Customer_1' AND object_id = OBJECT_ID(N'crm.Customer')) CREATE UNIQUE NONCLUSTERED INDEX [UX_crm_Customer_1] ON [crm].[Customer] ([TenantId], [CustomerCode]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Customer_1' AND object_id = OBJECT_ID(N'crm.Customer')) CREATE NONCLUSTERED INDEX [IX_crm_Customer_1] ON [crm].[Customer] ([TenantId], [FullNameNormalized]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Customer_OwnerUserId' AND object_id = OBJECT_ID(N'crm.Customer')) CREATE NONCLUSTERED INDEX [IX_crm_Customer_OwnerUserId] ON [crm].[Customer] ([OwnerUserId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Customer_MergedIntoCustomerId' AND object_id = OBJECT_ID(N'crm.Customer')) CREATE NONCLUSTERED INDEX [IX_crm_Customer_MergedIntoCustomerId] ON [crm].[Customer] ([MergedIntoCustomerId]);
GO
IF OBJECT_ID(N'crm.FK_crm_CustomerIdentity_TenantId', N'F') IS NULL ALTER TABLE [crm].[CustomerIdentity] ADD CONSTRAINT [FK_crm_CustomerIdentity_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerIdentity_CustomerId', N'F') IS NULL ALTER TABLE [crm].[CustomerIdentity] ADD CONSTRAINT [FK_crm_CustomerIdentity_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerIdentity_DocumentId', N'F') IS NULL ALTER TABLE [crm].[CustomerIdentity] ADD CONSTRAINT [FK_crm_CustomerIdentity_DocumentId] FOREIGN KEY ([DocumentId]) REFERENCES [doc].[Document]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerIdentity_CreatedBy', N'F') IS NULL ALTER TABLE [crm].[CustomerIdentity] ADD CONSTRAINT [FK_crm_CustomerIdentity_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerIdentity_UpdatedBy', N'F') IS NULL ALTER TABLE [crm].[CustomerIdentity] ADD CONSTRAINT [FK_crm_CustomerIdentity_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_crm_CustomerIdentity_1' AND object_id = OBJECT_ID(N'crm.CustomerIdentity')) CREATE UNIQUE NONCLUSTERED INDEX [UX_crm_CustomerIdentity_1] ON [crm].[CustomerIdentity] ([TenantId], [IdType], [IdNumberHash]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_CustomerIdentity_CustomerId' AND object_id = OBJECT_ID(N'crm.CustomerIdentity')) CREATE NONCLUSTERED INDEX [IX_crm_CustomerIdentity_CustomerId] ON [crm].[CustomerIdentity] ([CustomerId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_CustomerIdentity_DocumentId' AND object_id = OBJECT_ID(N'crm.CustomerIdentity')) CREATE NONCLUSTERED INDEX [IX_crm_CustomerIdentity_DocumentId] ON [crm].[CustomerIdentity] ([DocumentId]);
GO
IF OBJECT_ID(N'crm.FK_crm_CustomerContactPoint_TenantId', N'F') IS NULL ALTER TABLE [crm].[CustomerContactPoint] ADD CONSTRAINT [FK_crm_CustomerContactPoint_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerContactPoint_CustomerId', N'F') IS NULL ALTER TABLE [crm].[CustomerContactPoint] ADD CONSTRAINT [FK_crm_CustomerContactPoint_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerContactPoint_CreatedBy', N'F') IS NULL ALTER TABLE [crm].[CustomerContactPoint] ADD CONSTRAINT [FK_crm_CustomerContactPoint_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerContactPoint_UpdatedBy', N'F') IS NULL ALTER TABLE [crm].[CustomerContactPoint] ADD CONSTRAINT [FK_crm_CustomerContactPoint_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_CustomerContactPoint_1' AND object_id = OBJECT_ID(N'crm.CustomerContactPoint')) CREATE NONCLUSTERED INDEX [IX_crm_CustomerContactPoint_1] ON [crm].[CustomerContactPoint] ([TenantId], [Channel], [ValueHash]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_CustomerContactPoint_2' AND object_id = OBJECT_ID(N'crm.CustomerContactPoint')) CREATE NONCLUSTERED INDEX [IX_crm_CustomerContactPoint_2] ON [crm].[CustomerContactPoint] ([CustomerId], [Channel]);
GO
IF OBJECT_ID(N'crm.FK_crm_CustomerProjectLink_TenantId', N'F') IS NULL ALTER TABLE [crm].[CustomerProjectLink] ADD CONSTRAINT [FK_crm_CustomerProjectLink_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerProjectLink_CustomerId', N'F') IS NULL ALTER TABLE [crm].[CustomerProjectLink] ADD CONSTRAINT [FK_crm_CustomerProjectLink_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerProjectLink_ProjectId', N'F') IS NULL ALTER TABLE [crm].[CustomerProjectLink] ADD CONSTRAINT [FK_crm_CustomerProjectLink_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerProjectLink_LegalEntityId', N'F') IS NULL ALTER TABLE [crm].[CustomerProjectLink] ADD CONSTRAINT [FK_crm_CustomerProjectLink_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerProjectLink_CreatedBy', N'F') IS NULL ALTER TABLE [crm].[CustomerProjectLink] ADD CONSTRAINT [FK_crm_CustomerProjectLink_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerProjectLink_UpdatedBy', N'F') IS NULL ALTER TABLE [crm].[CustomerProjectLink] ADD CONSTRAINT [FK_crm_CustomerProjectLink_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_crm_CustomerProjectLink_1' AND object_id = OBJECT_ID(N'crm.CustomerProjectLink')) CREATE UNIQUE NONCLUSTERED INDEX [UX_crm_CustomerProjectLink_1] ON [crm].[CustomerProjectLink] ([CustomerId], [ProjectId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_CustomerProjectLink_ProjectId' AND object_id = OBJECT_ID(N'crm.CustomerProjectLink')) CREATE NONCLUSTERED INDEX [IX_crm_CustomerProjectLink_ProjectId] ON [crm].[CustomerProjectLink] ([ProjectId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_CustomerProjectLink_LegalEntityId' AND object_id = OBJECT_ID(N'crm.CustomerProjectLink')) CREATE NONCLUSTERED INDEX [IX_crm_CustomerProjectLink_LegalEntityId] ON [crm].[CustomerProjectLink] ([LegalEntityId]);
GO
IF OBJECT_ID(N'crm.FK_crm_CustomerEntityLink_TenantId', N'F') IS NULL ALTER TABLE [crm].[CustomerEntityLink] ADD CONSTRAINT [FK_crm_CustomerEntityLink_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerEntityLink_CustomerId', N'F') IS NULL ALTER TABLE [crm].[CustomerEntityLink] ADD CONSTRAINT [FK_crm_CustomerEntityLink_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerEntityLink_LegalEntityId', N'F') IS NULL ALTER TABLE [crm].[CustomerEntityLink] ADD CONSTRAINT [FK_crm_CustomerEntityLink_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerEntityLink_CreatedBy', N'F') IS NULL ALTER TABLE [crm].[CustomerEntityLink] ADD CONSTRAINT [FK_crm_CustomerEntityLink_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_CustomerEntityLink_UpdatedBy', N'F') IS NULL ALTER TABLE [crm].[CustomerEntityLink] ADD CONSTRAINT [FK_crm_CustomerEntityLink_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_crm_CustomerEntityLink_1' AND object_id = OBJECT_ID(N'crm.CustomerEntityLink')) CREATE UNIQUE NONCLUSTERED INDEX [UX_crm_CustomerEntityLink_1] ON [crm].[CustomerEntityLink] ([CustomerId], [LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_CustomerEntityLink_1' AND object_id = OBJECT_ID(N'crm.CustomerEntityLink')) CREATE NONCLUSTERED INDEX [IX_crm_CustomerEntityLink_1] ON [crm].[CustomerEntityLink] ([LegalEntityId], [CustomerId]);
GO
IF OBJECT_ID(N'crm.FK_crm_Consent_TenantId', N'F') IS NULL ALTER TABLE [crm].[Consent] ADD CONSTRAINT [FK_crm_Consent_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Consent_CustomerId', N'F') IS NULL ALTER TABLE [crm].[Consent] ADD CONSTRAINT [FK_crm_Consent_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Consent_EvidenceDocumentId', N'F') IS NULL ALTER TABLE [crm].[Consent] ADD CONSTRAINT [FK_crm_Consent_EvidenceDocumentId] FOREIGN KEY ([EvidenceDocumentId]) REFERENCES [doc].[Document]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Consent_CreatedBy', N'F') IS NULL ALTER TABLE [crm].[Consent] ADD CONSTRAINT [FK_crm_Consent_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Consent_UpdatedBy', N'F') IS NULL ALTER TABLE [crm].[Consent] ADD CONSTRAINT [FK_crm_Consent_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Consent_1' AND object_id = OBJECT_ID(N'crm.Consent')) CREATE NONCLUSTERED INDEX [IX_crm_Consent_1] ON [crm].[Consent] ([CustomerId], [PurposeCode]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Consent_EvidenceDocumentId' AND object_id = OBJECT_ID(N'crm.Consent')) CREATE NONCLUSTERED INDEX [IX_crm_Consent_EvidenceDocumentId] ON [crm].[Consent] ([EvidenceDocumentId]);
GO
IF OBJECT_ID(N'crm.FK_crm_Lead_TenantId', N'F') IS NULL ALTER TABLE [crm].[Lead] ADD CONSTRAINT [FK_crm_Lead_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Lead_LegalEntityId', N'F') IS NULL ALTER TABLE [crm].[Lead] ADD CONSTRAINT [FK_crm_Lead_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Lead_ProjectId', N'F') IS NULL ALTER TABLE [crm].[Lead] ADD CONSTRAINT [FK_crm_Lead_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Lead_CustomerId', N'F') IS NULL ALTER TABLE [crm].[Lead] ADD CONSTRAINT [FK_crm_Lead_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Lead_AssignedUserId', N'F') IS NULL ALTER TABLE [crm].[Lead] ADD CONSTRAINT [FK_crm_Lead_AssignedUserId] FOREIGN KEY ([AssignedUserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Lead_DuplicateOfLeadId', N'F') IS NULL ALTER TABLE [crm].[Lead] ADD CONSTRAINT [FK_crm_Lead_DuplicateOfLeadId] FOREIGN KEY ([DuplicateOfLeadId]) REFERENCES [crm].[Lead]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Lead_CreatedBy', N'F') IS NULL ALTER TABLE [crm].[Lead] ADD CONSTRAINT [FK_crm_Lead_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Lead_UpdatedBy', N'F') IS NULL ALTER TABLE [crm].[Lead] ADD CONSTRAINT [FK_crm_Lead_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_crm_Lead_1' AND object_id = OBJECT_ID(N'crm.Lead')) CREATE UNIQUE NONCLUSTERED INDEX [UX_crm_Lead_1] ON [crm].[Lead] ([TenantId], [LeadCode]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_crm_Lead_2' AND object_id = OBJECT_ID(N'crm.Lead')) CREATE UNIQUE NONCLUSTERED INDEX [UX_crm_Lead_2] ON [crm].[Lead] ([TenantId], [ExternalSource], [ExternalRef]) WHERE ExternalSource IS NOT NULL AND ExternalRef IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Lead_1' AND object_id = OBJECT_ID(N'crm.Lead')) CREATE NONCLUSTERED INDEX [IX_crm_Lead_1] ON [crm].[Lead] ([TenantId], [PhoneHash]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Lead_2' AND object_id = OBJECT_ID(N'crm.Lead')) CREATE NONCLUSTERED INDEX [IX_crm_Lead_2] ON [crm].[Lead] ([TenantId], [EmailHash]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Lead_3' AND object_id = OBJECT_ID(N'crm.Lead')) CREATE NONCLUSTERED INDEX [IX_crm_Lead_3] ON [crm].[Lead] ([TenantId], [LegalEntityId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Lead_4' AND object_id = OBJECT_ID(N'crm.Lead')) CREATE NONCLUSTERED INDEX [IX_crm_Lead_4] ON [crm].[Lead] ([AssignedUserId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Lead_LegalEntityId' AND object_id = OBJECT_ID(N'crm.Lead')) CREATE NONCLUSTERED INDEX [IX_crm_Lead_LegalEntityId] ON [crm].[Lead] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Lead_ProjectId' AND object_id = OBJECT_ID(N'crm.Lead')) CREATE NONCLUSTERED INDEX [IX_crm_Lead_ProjectId] ON [crm].[Lead] ([ProjectId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Lead_CustomerId' AND object_id = OBJECT_ID(N'crm.Lead')) CREATE NONCLUSTERED INDEX [IX_crm_Lead_CustomerId] ON [crm].[Lead] ([CustomerId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Lead_DuplicateOfLeadId' AND object_id = OBJECT_ID(N'crm.Lead')) CREATE NONCLUSTERED INDEX [IX_crm_Lead_DuplicateOfLeadId] ON [crm].[Lead] ([DuplicateOfLeadId]);
GO
IF OBJECT_ID(N'crm.FK_crm_Opportunity_TenantId', N'F') IS NULL ALTER TABLE [crm].[Opportunity] ADD CONSTRAINT [FK_crm_Opportunity_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Opportunity_LegalEntityId', N'F') IS NULL ALTER TABLE [crm].[Opportunity] ADD CONSTRAINT [FK_crm_Opportunity_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Opportunity_CustomerId', N'F') IS NULL ALTER TABLE [crm].[Opportunity] ADD CONSTRAINT [FK_crm_Opportunity_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Opportunity_ProjectId', N'F') IS NULL ALTER TABLE [crm].[Opportunity] ADD CONSTRAINT [FK_crm_Opportunity_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Opportunity_LeadId', N'F') IS NULL ALTER TABLE [crm].[Opportunity] ADD CONSTRAINT [FK_crm_Opportunity_LeadId] FOREIGN KEY ([LeadId]) REFERENCES [crm].[Lead]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Opportunity_OwnerUserId', N'F') IS NULL ALTER TABLE [crm].[Opportunity] ADD CONSTRAINT [FK_crm_Opportunity_OwnerUserId] FOREIGN KEY ([OwnerUserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Opportunity_CreatedBy', N'F') IS NULL ALTER TABLE [crm].[Opportunity] ADD CONSTRAINT [FK_crm_Opportunity_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Opportunity_UpdatedBy', N'F') IS NULL ALTER TABLE [crm].[Opportunity] ADD CONSTRAINT [FK_crm_Opportunity_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_crm_Opportunity_1' AND object_id = OBJECT_ID(N'crm.Opportunity')) CREATE UNIQUE NONCLUSTERED INDEX [UX_crm_Opportunity_1] ON [crm].[Opportunity] ([TenantId], [OpportunityCode]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Opportunity_1' AND object_id = OBJECT_ID(N'crm.Opportunity')) CREATE NONCLUSTERED INDEX [IX_crm_Opportunity_1] ON [crm].[Opportunity] ([CustomerId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Opportunity_2' AND object_id = OBJECT_ID(N'crm.Opportunity')) CREATE NONCLUSTERED INDEX [IX_crm_Opportunity_2] ON [crm].[Opportunity] ([OwnerUserId], [Stage]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Opportunity_LegalEntityId' AND object_id = OBJECT_ID(N'crm.Opportunity')) CREATE NONCLUSTERED INDEX [IX_crm_Opportunity_LegalEntityId] ON [crm].[Opportunity] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Opportunity_ProjectId' AND object_id = OBJECT_ID(N'crm.Opportunity')) CREATE NONCLUSTERED INDEX [IX_crm_Opportunity_ProjectId] ON [crm].[Opportunity] ([ProjectId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Opportunity_LeadId' AND object_id = OBJECT_ID(N'crm.Opportunity')) CREATE NONCLUSTERED INDEX [IX_crm_Opportunity_LeadId] ON [crm].[Opportunity] ([LeadId]);
GO
IF OBJECT_ID(N'crm.FK_crm_Activity_TenantId', N'F') IS NULL ALTER TABLE [crm].[Activity] ADD CONSTRAINT [FK_crm_Activity_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Activity_LegalEntityId', N'F') IS NULL ALTER TABLE [crm].[Activity] ADD CONSTRAINT [FK_crm_Activity_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Activity_CustomerId', N'F') IS NULL ALTER TABLE [crm].[Activity] ADD CONSTRAINT [FK_crm_Activity_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Activity_LeadId', N'F') IS NULL ALTER TABLE [crm].[Activity] ADD CONSTRAINT [FK_crm_Activity_LeadId] FOREIGN KEY ([LeadId]) REFERENCES [crm].[Lead]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Activity_OpportunityId', N'F') IS NULL ALTER TABLE [crm].[Activity] ADD CONSTRAINT [FK_crm_Activity_OpportunityId] FOREIGN KEY ([OpportunityId]) REFERENCES [crm].[Opportunity]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Activity_OwnerUserId', N'F') IS NULL ALTER TABLE [crm].[Activity] ADD CONSTRAINT [FK_crm_Activity_OwnerUserId] FOREIGN KEY ([OwnerUserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Activity_CreatedBy', N'F') IS NULL ALTER TABLE [crm].[Activity] ADD CONSTRAINT [FK_crm_Activity_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_Activity_UpdatedBy', N'F') IS NULL ALTER TABLE [crm].[Activity] ADD CONSTRAINT [FK_crm_Activity_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Activity_1' AND object_id = OBJECT_ID(N'crm.Activity')) CREATE NONCLUSTERED INDEX [IX_crm_Activity_1] ON [crm].[Activity] ([OwnerUserId], [DueAt]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Activity_LegalEntityId' AND object_id = OBJECT_ID(N'crm.Activity')) CREATE NONCLUSTERED INDEX [IX_crm_Activity_LegalEntityId] ON [crm].[Activity] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Activity_CustomerId' AND object_id = OBJECT_ID(N'crm.Activity')) CREATE NONCLUSTERED INDEX [IX_crm_Activity_CustomerId] ON [crm].[Activity] ([CustomerId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Activity_LeadId' AND object_id = OBJECT_ID(N'crm.Activity')) CREATE NONCLUSTERED INDEX [IX_crm_Activity_LeadId] ON [crm].[Activity] ([LeadId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_Activity_OpportunityId' AND object_id = OBJECT_ID(N'crm.Activity')) CREATE NONCLUSTERED INDEX [IX_crm_Activity_OpportunityId] ON [crm].[Activity] ([OpportunityId]);
GO
IF OBJECT_ID(N'crm.FK_crm_PiiReveal_TenantId', N'F') IS NULL ALTER TABLE [crm].[PiiReveal] ADD CONSTRAINT [FK_crm_PiiReveal_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'crm.FK_crm_PiiReveal_CustomerId', N'F') IS NULL ALTER TABLE [crm].[PiiReveal] ADD CONSTRAINT [FK_crm_PiiReveal_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'crm.FK_crm_PiiReveal_UserId', N'F') IS NULL ALTER TABLE [crm].[PiiReveal] ADD CONSTRAINT [FK_crm_PiiReveal_UserId] FOREIGN KEY ([UserId]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_PiiReveal_1' AND object_id = OBJECT_ID(N'crm.PiiReveal')) CREATE NONCLUSTERED INDEX [IX_crm_PiiReveal_1] ON [crm].[PiiReveal] ([UserId], [CreatedAt]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_crm_PiiReveal_CustomerId' AND object_id = OBJECT_ID(N'crm.PiiReveal')) CREATE NONCLUSTERED INDEX [IX_crm_PiiReveal_CustomerId] ON [crm].[PiiReveal] ([CustomerId]);
GO
IF OBJECT_ID(N'crm.FK_crm_DuplicateCandidate_TenantId', N'F') IS NULL ALTER TABLE [crm].[DuplicateCandidate] ADD CONSTRAINT [FK_crm_DuplicateCandidate_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'crm.FK_crm_DuplicateCandidate_CreatedBy', N'F') IS NULL ALTER TABLE [crm].[DuplicateCandidate] ADD CONSTRAINT [FK_crm_DuplicateCandidate_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'crm.FK_crm_DuplicateCandidate_UpdatedBy', N'F') IS NULL ALTER TABLE [crm].[DuplicateCandidate] ADD CONSTRAINT [FK_crm_DuplicateCandidate_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_crm_DuplicateCandidate_1' AND object_id = OBJECT_ID(N'crm.DuplicateCandidate')) CREATE UNIQUE NONCLUSTERED INDEX [UX_crm_DuplicateCandidate_1] ON [crm].[DuplicateCandidate] ([TenantId], [EntityType], [LeftId], [RightId]) WHERE IsDeleted = 0;
GO
IF OBJECT_ID(N'sal.FK_sal_Transaction_TenantId', N'F') IS NULL ALTER TABLE [sal].[Transaction] ADD CONSTRAINT [FK_sal_Transaction_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Transaction_LegalEntityId', N'F') IS NULL ALTER TABLE [sal].[Transaction] ADD CONSTRAINT [FK_sal_Transaction_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Transaction_ProjectId', N'F') IS NULL ALTER TABLE [sal].[Transaction] ADD CONSTRAINT [FK_sal_Transaction_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Transaction_SubdivisionId', N'F') IS NULL ALTER TABLE [sal].[Transaction] ADD CONSTRAINT [FK_sal_Transaction_SubdivisionId] FOREIGN KEY ([SubdivisionId]) REFERENCES [prj].[Subdivision]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Transaction_PropertyId', N'F') IS NULL ALTER TABLE [sal].[Transaction] ADD CONSTRAINT [FK_sal_Transaction_PropertyId] FOREIGN KEY ([PropertyId]) REFERENCES [prop].[Property]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Transaction_PrimaryCustomerId', N'F') IS NULL ALTER TABLE [sal].[Transaction] ADD CONSTRAINT [FK_sal_Transaction_PrimaryCustomerId] FOREIGN KEY ([PrimaryCustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Transaction_SalesUserId', N'F') IS NULL ALTER TABLE [sal].[Transaction] ADD CONSTRAINT [FK_sal_Transaction_SalesUserId] FOREIGN KEY ([SalesUserId]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Transaction_PriceListLineId', N'F') IS NULL ALTER TABLE [sal].[Transaction] ADD CONSTRAINT [FK_sal_Transaction_PriceListLineId] FOREIGN KEY ([PriceListLineId]) REFERENCES [prop].[PriceListLine]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Transaction_SwappedFromTransactionId', N'F') IS NULL ALTER TABLE [sal].[Transaction] ADD CONSTRAINT [FK_sal_Transaction_SwappedFromTransactionId] FOREIGN KEY ([SwappedFromTransactionId]) REFERENCES [sal].[Transaction]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Transaction_CreatedBy', N'F') IS NULL ALTER TABLE [sal].[Transaction] ADD CONSTRAINT [FK_sal_Transaction_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Transaction_UpdatedBy', N'F') IS NULL ALTER TABLE [sal].[Transaction] ADD CONSTRAINT [FK_sal_Transaction_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_Transaction_1' AND object_id = OBJECT_ID(N'sal.Transaction')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_Transaction_1] ON [sal].[Transaction] ([TenantId], [TransactionNo]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_Transaction_2' AND object_id = OBJECT_ID(N'sal.Transaction')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_Transaction_2] ON [sal].[Transaction] ([PropertyId]) WHERE IsActive = 1 AND IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Transaction_1' AND object_id = OBJECT_ID(N'sal.Transaction')) CREATE NONCLUSTERED INDEX [IX_sal_Transaction_1] ON [sal].[Transaction] ([TenantId], [ProjectId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Transaction_2' AND object_id = OBJECT_ID(N'sal.Transaction')) CREATE NONCLUSTERED INDEX [IX_sal_Transaction_2] ON [sal].[Transaction] ([PrimaryCustomerId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Transaction_3' AND object_id = OBJECT_ID(N'sal.Transaction')) CREATE NONCLUSTERED INDEX [IX_sal_Transaction_3] ON [sal].[Transaction] ([SalesUserId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Transaction_LegalEntityId' AND object_id = OBJECT_ID(N'sal.Transaction')) CREATE NONCLUSTERED INDEX [IX_sal_Transaction_LegalEntityId] ON [sal].[Transaction] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Transaction_ProjectId' AND object_id = OBJECT_ID(N'sal.Transaction')) CREATE NONCLUSTERED INDEX [IX_sal_Transaction_ProjectId] ON [sal].[Transaction] ([ProjectId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Transaction_SubdivisionId' AND object_id = OBJECT_ID(N'sal.Transaction')) CREATE NONCLUSTERED INDEX [IX_sal_Transaction_SubdivisionId] ON [sal].[Transaction] ([SubdivisionId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Transaction_PriceListLineId' AND object_id = OBJECT_ID(N'sal.Transaction')) CREATE NONCLUSTERED INDEX [IX_sal_Transaction_PriceListLineId] ON [sal].[Transaction] ([PriceListLineId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Transaction_SwappedFromTransactionId' AND object_id = OBJECT_ID(N'sal.Transaction')) CREATE NONCLUSTERED INDEX [IX_sal_Transaction_SwappedFromTransactionId] ON [sal].[Transaction] ([SwappedFromTransactionId]);
GO
IF OBJECT_ID(N'sal.FK_sal_TransactionStatusHistory_TenantId', N'F') IS NULL ALTER TABLE [sal].[TransactionStatusHistory] ADD CONSTRAINT [FK_sal_TransactionStatusHistory_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'sal.FK_sal_TransactionStatusHistory_TransactionId', N'F') IS NULL ALTER TABLE [sal].[TransactionStatusHistory] ADD CONSTRAINT [FK_sal_TransactionStatusHistory_TransactionId] FOREIGN KEY ([TransactionId]) REFERENCES [sal].[Transaction]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_TransactionStatusHistory_1' AND object_id = OBJECT_ID(N'sal.TransactionStatusHistory')) CREATE NONCLUSTERED INDEX [IX_sal_TransactionStatusHistory_1] ON [sal].[TransactionStatusHistory] ([TransactionId]);
GO
IF OBJECT_ID(N'sal.FK_sal_TransactionParty_TenantId', N'F') IS NULL ALTER TABLE [sal].[TransactionParty] ADD CONSTRAINT [FK_sal_TransactionParty_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'sal.FK_sal_TransactionParty_TransactionId', N'F') IS NULL ALTER TABLE [sal].[TransactionParty] ADD CONSTRAINT [FK_sal_TransactionParty_TransactionId] FOREIGN KEY ([TransactionId]) REFERENCES [sal].[Transaction]([Id]);
IF OBJECT_ID(N'sal.FK_sal_TransactionParty_CustomerId', N'F') IS NULL ALTER TABLE [sal].[TransactionParty] ADD CONSTRAINT [FK_sal_TransactionParty_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'sal.FK_sal_TransactionParty_CreatedBy', N'F') IS NULL ALTER TABLE [sal].[TransactionParty] ADD CONSTRAINT [FK_sal_TransactionParty_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'sal.FK_sal_TransactionParty_UpdatedBy', N'F') IS NULL ALTER TABLE [sal].[TransactionParty] ADD CONSTRAINT [FK_sal_TransactionParty_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_TransactionParty_1' AND object_id = OBJECT_ID(N'sal.TransactionParty')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_TransactionParty_1] ON [sal].[TransactionParty] ([TransactionId], [CustomerId], [PartyRole]) WHERE ValidTo IS NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_TransactionParty_1' AND object_id = OBJECT_ID(N'sal.TransactionParty')) CREATE NONCLUSTERED INDEX [IX_sal_TransactionParty_1] ON [sal].[TransactionParty] ([CustomerId]);
GO
IF OBJECT_ID(N'sal.FK_sal_Hold_TenantId', N'F') IS NULL ALTER TABLE [sal].[Hold] ADD CONSTRAINT [FK_sal_Hold_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Hold_LegalEntityId', N'F') IS NULL ALTER TABLE [sal].[Hold] ADD CONSTRAINT [FK_sal_Hold_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Hold_TransactionId', N'F') IS NULL ALTER TABLE [sal].[Hold] ADD CONSTRAINT [FK_sal_Hold_TransactionId] FOREIGN KEY ([TransactionId]) REFERENCES [sal].[Transaction]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Hold_CreatedBy', N'F') IS NULL ALTER TABLE [sal].[Hold] ADD CONSTRAINT [FK_sal_Hold_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Hold_UpdatedBy', N'F') IS NULL ALTER TABLE [sal].[Hold] ADD CONSTRAINT [FK_sal_Hold_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_Hold_1' AND object_id = OBJECT_ID(N'sal.Hold')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_Hold_1] ON [sal].[Hold] ([TenantId], [HoldNo]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_Hold_2' AND object_id = OBJECT_ID(N'sal.Hold')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_Hold_2] ON [sal].[Hold] ([TransactionId]) WHERE Status = 'ACTIVE' AND IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Hold_1' AND object_id = OBJECT_ID(N'sal.Hold')) CREATE NONCLUSTERED INDEX [IX_sal_Hold_1] ON [sal].[Hold] ([Status], [ExpiresAt]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Hold_LegalEntityId' AND object_id = OBJECT_ID(N'sal.Hold')) CREATE NONCLUSTERED INDEX [IX_sal_Hold_LegalEntityId] ON [sal].[Hold] ([LegalEntityId]);
GO
IF OBJECT_ID(N'sal.FK_sal_Quotation_TenantId', N'F') IS NULL ALTER TABLE [sal].[Quotation] ADD CONSTRAINT [FK_sal_Quotation_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Quotation_LegalEntityId', N'F') IS NULL ALTER TABLE [sal].[Quotation] ADD CONSTRAINT [FK_sal_Quotation_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Quotation_TransactionId', N'F') IS NULL ALTER TABLE [sal].[Quotation] ADD CONSTRAINT [FK_sal_Quotation_TransactionId] FOREIGN KEY ([TransactionId]) REFERENCES [sal].[Transaction]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Quotation_ProjectId', N'F') IS NULL ALTER TABLE [sal].[Quotation] ADD CONSTRAINT [FK_sal_Quotation_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [prj].[Project]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Quotation_PropertyId', N'F') IS NULL ALTER TABLE [sal].[Quotation] ADD CONSTRAINT [FK_sal_Quotation_PropertyId] FOREIGN KEY ([PropertyId]) REFERENCES [prop].[Property]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Quotation_CustomerId', N'F') IS NULL ALTER TABLE [sal].[Quotation] ADD CONSTRAINT [FK_sal_Quotation_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [crm].[Customer]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Quotation_PriceListLineId', N'F') IS NULL ALTER TABLE [sal].[Quotation] ADD CONSTRAINT [FK_sal_Quotation_PriceListLineId] FOREIGN KEY ([PriceListLineId]) REFERENCES [prop].[PriceListLine]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Quotation_PaymentPlanTemplateId', N'F') IS NULL ALTER TABLE [sal].[Quotation] ADD CONSTRAINT [FK_sal_Quotation_PaymentPlanTemplateId] FOREIGN KEY ([PaymentPlanTemplateId]) REFERENCES [prop].[PaymentPlanTemplate]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Quotation_AcceptanceEvidenceDocumentId', N'F') IS NULL ALTER TABLE [sal].[Quotation] ADD CONSTRAINT [FK_sal_Quotation_AcceptanceEvidenceDocumentId] FOREIGN KEY ([AcceptanceEvidenceDocumentId]) REFERENCES [doc].[Document]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Quotation_CreatedBy', N'F') IS NULL ALTER TABLE [sal].[Quotation] ADD CONSTRAINT [FK_sal_Quotation_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Quotation_UpdatedBy', N'F') IS NULL ALTER TABLE [sal].[Quotation] ADD CONSTRAINT [FK_sal_Quotation_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_Quotation_1' AND object_id = OBJECT_ID(N'sal.Quotation')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_Quotation_1] ON [sal].[Quotation] ([TenantId], [QuotationNo]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_Quotation_2' AND object_id = OBJECT_ID(N'sal.Quotation')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_Quotation_2] ON [sal].[Quotation] ([TransactionId]) WHERE Status = 'ACCEPTED' AND IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Quotation_1' AND object_id = OBJECT_ID(N'sal.Quotation')) CREATE NONCLUSTERED INDEX [IX_sal_Quotation_1] ON [sal].[Quotation] ([TransactionId], [Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Quotation_2' AND object_id = OBJECT_ID(N'sal.Quotation')) CREATE NONCLUSTERED INDEX [IX_sal_Quotation_2] ON [sal].[Quotation] ([PropertyId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Quotation_LegalEntityId' AND object_id = OBJECT_ID(N'sal.Quotation')) CREATE NONCLUSTERED INDEX [IX_sal_Quotation_LegalEntityId] ON [sal].[Quotation] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Quotation_ProjectId' AND object_id = OBJECT_ID(N'sal.Quotation')) CREATE NONCLUSTERED INDEX [IX_sal_Quotation_ProjectId] ON [sal].[Quotation] ([ProjectId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Quotation_CustomerId' AND object_id = OBJECT_ID(N'sal.Quotation')) CREATE NONCLUSTERED INDEX [IX_sal_Quotation_CustomerId] ON [sal].[Quotation] ([CustomerId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Quotation_PriceListLineId' AND object_id = OBJECT_ID(N'sal.Quotation')) CREATE NONCLUSTERED INDEX [IX_sal_Quotation_PriceListLineId] ON [sal].[Quotation] ([PriceListLineId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Quotation_PaymentPlanTemplateId' AND object_id = OBJECT_ID(N'sal.Quotation')) CREATE NONCLUSTERED INDEX [IX_sal_Quotation_PaymentPlanTemplateId] ON [sal].[Quotation] ([PaymentPlanTemplateId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Quotation_AcceptanceEvidenceDocumentId' AND object_id = OBJECT_ID(N'sal.Quotation')) CREATE NONCLUSTERED INDEX [IX_sal_Quotation_AcceptanceEvidenceDocumentId] ON [sal].[Quotation] ([AcceptanceEvidenceDocumentId]);
GO
IF OBJECT_ID(N'sal.FK_sal_QuotationPolicyLine_TenantId', N'F') IS NULL ALTER TABLE [sal].[QuotationPolicyLine] ADD CONSTRAINT [FK_sal_QuotationPolicyLine_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'sal.FK_sal_QuotationPolicyLine_QuotationId', N'F') IS NULL ALTER TABLE [sal].[QuotationPolicyLine] ADD CONSTRAINT [FK_sal_QuotationPolicyLine_QuotationId] FOREIGN KEY ([QuotationId]) REFERENCES [sal].[Quotation]([Id]);
IF OBJECT_ID(N'sal.FK_sal_QuotationPolicyLine_SalesPolicyId', N'F') IS NULL ALTER TABLE [sal].[QuotationPolicyLine] ADD CONSTRAINT [FK_sal_QuotationPolicyLine_SalesPolicyId] FOREIGN KEY ([SalesPolicyId]) REFERENCES [prop].[SalesPolicy]([Id]);
IF OBJECT_ID(N'sal.FK_sal_QuotationPolicyLine_CreatedBy', N'F') IS NULL ALTER TABLE [sal].[QuotationPolicyLine] ADD CONSTRAINT [FK_sal_QuotationPolicyLine_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'sal.FK_sal_QuotationPolicyLine_UpdatedBy', N'F') IS NULL ALTER TABLE [sal].[QuotationPolicyLine] ADD CONSTRAINT [FK_sal_QuotationPolicyLine_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_QuotationPolicyLine_1' AND object_id = OBJECT_ID(N'sal.QuotationPolicyLine')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_QuotationPolicyLine_1] ON [sal].[QuotationPolicyLine] ([QuotationId], [SalesPolicyId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_QuotationPolicyLine_SalesPolicyId' AND object_id = OBJECT_ID(N'sal.QuotationPolicyLine')) CREATE NONCLUSTERED INDEX [IX_sal_QuotationPolicyLine_SalesPolicyId] ON [sal].[QuotationPolicyLine] ([SalesPolicyId]);
GO
IF OBJECT_ID(N'sal.FK_sal_Deposit_TenantId', N'F') IS NULL ALTER TABLE [sal].[Deposit] ADD CONSTRAINT [FK_sal_Deposit_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Deposit_LegalEntityId', N'F') IS NULL ALTER TABLE [sal].[Deposit] ADD CONSTRAINT [FK_sal_Deposit_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Deposit_TransactionId', N'F') IS NULL ALTER TABLE [sal].[Deposit] ADD CONSTRAINT [FK_sal_Deposit_TransactionId] FOREIGN KEY ([TransactionId]) REFERENCES [sal].[Transaction]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Deposit_QuotationId', N'F') IS NULL ALTER TABLE [sal].[Deposit] ADD CONSTRAINT [FK_sal_Deposit_QuotationId] FOREIGN KEY ([QuotationId]) REFERENCES [sal].[Quotation]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Deposit_CreatedBy', N'F') IS NULL ALTER TABLE [sal].[Deposit] ADD CONSTRAINT [FK_sal_Deposit_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Deposit_UpdatedBy', N'F') IS NULL ALTER TABLE [sal].[Deposit] ADD CONSTRAINT [FK_sal_Deposit_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_Deposit_1' AND object_id = OBJECT_ID(N'sal.Deposit')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_Deposit_1] ON [sal].[Deposit] ([TenantId], [DepositNo]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_Deposit_2' AND object_id = OBJECT_ID(N'sal.Deposit')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_Deposit_2] ON [sal].[Deposit] ([TransactionId]) WHERE Status IN ('PENDING_PAYMENT','PAID') AND IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Deposit_1' AND object_id = OBJECT_ID(N'sal.Deposit')) CREATE NONCLUSTERED INDEX [IX_sal_Deposit_1] ON [sal].[Deposit] ([Status], [DueDate]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Deposit_LegalEntityId' AND object_id = OBJECT_ID(N'sal.Deposit')) CREATE NONCLUSTERED INDEX [IX_sal_Deposit_LegalEntityId] ON [sal].[Deposit] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Deposit_QuotationId' AND object_id = OBJECT_ID(N'sal.Deposit')) CREATE NONCLUSTERED INDEX [IX_sal_Deposit_QuotationId] ON [sal].[Deposit] ([QuotationId]);
GO
IF OBJECT_ID(N'sal.FK_sal_Cancellation_TenantId', N'F') IS NULL ALTER TABLE [sal].[Cancellation] ADD CONSTRAINT [FK_sal_Cancellation_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Cancellation_LegalEntityId', N'F') IS NULL ALTER TABLE [sal].[Cancellation] ADD CONSTRAINT [FK_sal_Cancellation_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Cancellation_TransactionId', N'F') IS NULL ALTER TABLE [sal].[Cancellation] ADD CONSTRAINT [FK_sal_Cancellation_TransactionId] FOREIGN KEY ([TransactionId]) REFERENCES [sal].[Transaction]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Cancellation_CreatedBy', N'F') IS NULL ALTER TABLE [sal].[Cancellation] ADD CONSTRAINT [FK_sal_Cancellation_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'sal.FK_sal_Cancellation_UpdatedBy', N'F') IS NULL ALTER TABLE [sal].[Cancellation] ADD CONSTRAINT [FK_sal_Cancellation_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_Cancellation_1' AND object_id = OBJECT_ID(N'sal.Cancellation')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_Cancellation_1] ON [sal].[Cancellation] ([TenantId], [CancellationNo]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_Cancellation_2' AND object_id = OBJECT_ID(N'sal.Cancellation')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_Cancellation_2] ON [sal].[Cancellation] ([TransactionId]) WHERE Status IN ('DRAFT','PENDING_APPROVAL') AND IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Cancellation_1' AND object_id = OBJECT_ID(N'sal.Cancellation')) CREATE NONCLUSTERED INDEX [IX_sal_Cancellation_1] ON [sal].[Cancellation] ([Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_Cancellation_LegalEntityId' AND object_id = OBJECT_ID(N'sal.Cancellation')) CREATE NONCLUSTERED INDEX [IX_sal_Cancellation_LegalEntityId] ON [sal].[Cancellation] ([LegalEntityId]);
GO
IF OBJECT_ID(N'sal.FK_sal_UnitSwap_TenantId', N'F') IS NULL ALTER TABLE [sal].[UnitSwap] ADD CONSTRAINT [FK_sal_UnitSwap_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [core].[Tenant]([Id]);
IF OBJECT_ID(N'sal.FK_sal_UnitSwap_LegalEntityId', N'F') IS NULL ALTER TABLE [sal].[UnitSwap] ADD CONSTRAINT [FK_sal_UnitSwap_LegalEntityId] FOREIGN KEY ([LegalEntityId]) REFERENCES [core].[LegalEntity]([Id]);
IF OBJECT_ID(N'sal.FK_sal_UnitSwap_FromTransactionId', N'F') IS NULL ALTER TABLE [sal].[UnitSwap] ADD CONSTRAINT [FK_sal_UnitSwap_FromTransactionId] FOREIGN KEY ([FromTransactionId]) REFERENCES [sal].[Transaction]([Id]);
IF OBJECT_ID(N'sal.FK_sal_UnitSwap_ToTransactionId', N'F') IS NULL ALTER TABLE [sal].[UnitSwap] ADD CONSTRAINT [FK_sal_UnitSwap_ToTransactionId] FOREIGN KEY ([ToTransactionId]) REFERENCES [sal].[Transaction]([Id]);
IF OBJECT_ID(N'sal.FK_sal_UnitSwap_FromPropertyId', N'F') IS NULL ALTER TABLE [sal].[UnitSwap] ADD CONSTRAINT [FK_sal_UnitSwap_FromPropertyId] FOREIGN KEY ([FromPropertyId]) REFERENCES [prop].[Property]([Id]);
IF OBJECT_ID(N'sal.FK_sal_UnitSwap_ToPropertyId', N'F') IS NULL ALTER TABLE [sal].[UnitSwap] ADD CONSTRAINT [FK_sal_UnitSwap_ToPropertyId] FOREIGN KEY ([ToPropertyId]) REFERENCES [prop].[Property]([Id]);
IF OBJECT_ID(N'sal.FK_sal_UnitSwap_ToQuotationId', N'F') IS NULL ALTER TABLE [sal].[UnitSwap] ADD CONSTRAINT [FK_sal_UnitSwap_ToQuotationId] FOREIGN KEY ([ToQuotationId]) REFERENCES [sal].[Quotation]([Id]);
IF OBJECT_ID(N'sal.FK_sal_UnitSwap_CreatedBy', N'F') IS NULL ALTER TABLE [sal].[UnitSwap] ADD CONSTRAINT [FK_sal_UnitSwap_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [core].[AppUser]([Id]);
IF OBJECT_ID(N'sal.FK_sal_UnitSwap_UpdatedBy', N'F') IS NULL ALTER TABLE [sal].[UnitSwap] ADD CONSTRAINT [FK_sal_UnitSwap_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [core].[AppUser]([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_UnitSwap_1' AND object_id = OBJECT_ID(N'sal.UnitSwap')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_UnitSwap_1] ON [sal].[UnitSwap] ([TenantId], [SwapNo]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_UnitSwap_2' AND object_id = OBJECT_ID(N'sal.UnitSwap')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_UnitSwap_2] ON [sal].[UnitSwap] ([ToTransactionId]) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sal_UnitSwap_3' AND object_id = OBJECT_ID(N'sal.UnitSwap')) CREATE UNIQUE NONCLUSTERED INDEX [UX_sal_UnitSwap_3] ON [sal].[UnitSwap] ([FromTransactionId]) WHERE Status IN ('DRAFT','PENDING_APPROVAL') AND IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_UnitSwap_1' AND object_id = OBJECT_ID(N'sal.UnitSwap')) CREATE NONCLUSTERED INDEX [IX_sal_UnitSwap_1] ON [sal].[UnitSwap] ([Status]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_UnitSwap_LegalEntityId' AND object_id = OBJECT_ID(N'sal.UnitSwap')) CREATE NONCLUSTERED INDEX [IX_sal_UnitSwap_LegalEntityId] ON [sal].[UnitSwap] ([LegalEntityId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_UnitSwap_FromPropertyId' AND object_id = OBJECT_ID(N'sal.UnitSwap')) CREATE NONCLUSTERED INDEX [IX_sal_UnitSwap_FromPropertyId] ON [sal].[UnitSwap] ([FromPropertyId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_UnitSwap_ToPropertyId' AND object_id = OBJECT_ID(N'sal.UnitSwap')) CREATE NONCLUSTERED INDEX [IX_sal_UnitSwap_ToPropertyId] ON [sal].[UnitSwap] ([ToPropertyId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sal_UnitSwap_ToQuotationId' AND object_id = OBJECT_ID(N'sal.UnitSwap')) CREATE NONCLUSTERED INDEX [IX_sal_UnitSwap_ToQuotationId] ON [sal].[UnitSwap] ([ToQuotationId]);
GO
