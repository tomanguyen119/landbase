-- =============================================================================
-- LANDBASE – V002 tables
-- GENERATED from database/model/landbase.model.mjs – DO NOT EDIT BY HAND
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'core.Tenant', N'U') IS NULL
CREATE TABLE [core].[Tenant] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Tenant] PRIMARY KEY CLUSTERED,
    [TenantCode] nvarchar(50) NOT NULL,
    [TenantName] nvarchar(255) NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_Tenant_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_Tenant_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_core_Tenant_Status] CHECK ([Status] IN (N'ACTIVE', N'SUSPENDED', N'CLOSED'))
);
GO
IF OBJECT_ID(N'core.AppUser', N'U') IS NULL
CREATE TABLE [core].[AppUser] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_AppUser] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserName] nvarchar(100) NOT NULL,
    [Email] nvarchar(255) NOT NULL,
    [NormalizedEmail] nvarchar(255) NOT NULL,
    [PasswordHash] nvarchar(500) NULL,
    [FullName] nvarchar(150) NOT NULL,
    [Phone] nvarchar(30) NULL,
    [UserType] nvarchar(30) NOT NULL CONSTRAINT [DF_core_AppUser_UserType] DEFAULT ('INTERNAL'),
    [PartnerId] bigint NULL,
    [CustomerId] bigint NULL,
    [IsTenantAdmin] bit NOT NULL CONSTRAINT [DF_core_AppUser_IsTenantAdmin] DEFAULT (0),
    [IsLocked] bit NOT NULL CONSTRAINT [DF_core_AppUser_IsLocked] DEFAULT (0),
    [FailedLoginCount] int NOT NULL CONSTRAINT [DF_core_AppUser_FailedLoginCount] DEFAULT (0),
    [LockoutEndAt] datetime2(3) NULL,
    [LastLoginAt] datetime2(3) NULL,
    [MustChangePassword] bit NOT NULL CONSTRAINT [DF_core_AppUser_MustChangePassword] DEFAULT (0),
    [PasswordChangedAt] datetime2(3) NULL,
    [SecurityStamp] uniqueidentifier NOT NULL CONSTRAINT [DF_core_AppUser_SecurityStamp] DEFAULT (newid()),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_AppUser_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_AppUser_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_AppUser_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_AppUser_UserType] CHECK ([UserType] IN (N'INTERNAL', N'AGENCY', N'CUSTOMER', N'VENDOR', N'SYSTEM')),
    CONSTRAINT [CK_core_AppUser_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE')),
    CONSTRAINT [CK_core_AppUser_1] CHECK (UserType NOT IN ('AGENCY','VENDOR') OR PartnerId IS NOT NULL),
    CONSTRAINT [CK_core_AppUser_2] CHECK (UserType <> 'CUSTOMER' OR CustomerId IS NOT NULL)
);
GO
IF OBJECT_ID(N'core.UserSession', N'U') IS NULL
CREATE TABLE [core].[UserSession] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_UserSession] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [RefreshTokenHash] varbinary(32) NOT NULL,
    [PreviousTokenHash] varbinary(32) NULL,
    [RefreshExpiresAt] datetime2(3) NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_UserSession_Status] DEFAULT ('ACTIVE'),
    [SecurityStamp] uniqueidentifier NOT NULL,
    [StepUpUntil] datetime2(3) NULL,
    [LastSeenAt] datetime2(3) NULL,
    [RotatedAt] datetime2(3) NULL,
    [RevokedAt] datetime2(3) NULL,
    [RevokeReason] nvarchar(100) NULL,
    [IpAddress] nvarchar(64) NULL,
    [UserAgent] nvarchar(300) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_UserSession_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_UserSession_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_UserSession_Status] CHECK ([Status] IN (N'ACTIVE', N'REVOKED'))
);
GO
IF OBJECT_ID(N'core.LegalEntity', N'U') IS NULL
CREATE TABLE [core].[LegalEntity] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_LegalEntity] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityCode] nvarchar(50) NOT NULL,
    [LegalName] nvarchar(255) NOT NULL,
    [ShortName] nvarchar(100) NULL,
    [TaxCode] nvarchar(20) NULL,
    [EnterpriseRegNo] nvarchar(50) NULL,
    [RegisteredAddress] nvarchar(500) NULL,
    [LegalRepName] nvarchar(150) NULL,
    [LegalRepTitle] nvarchar(100) NULL,
    [BaseCurrencyCode] nvarchar(3) NOT NULL CONSTRAINT [DF_core_LegalEntity_BaseCurrencyCode] DEFAULT ('VND'),
    [EntityType] nvarchar(30) NOT NULL,
    [IsDeveloper] bit NOT NULL CONSTRAINT [DF_core_LegalEntity_IsDeveloper] DEFAULT (0),
    [HasForeignInvestment] bit NOT NULL CONSTRAINT [DF_core_LegalEntity_HasForeignInvestment] DEFAULT (0),
    [AccountingRegime] nvarchar(30) NOT NULL CONSTRAINT [DF_core_LegalEntity_AccountingRegime] DEFAULT ('TT99'),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_LegalEntity_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_LegalEntity_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_LegalEntity_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_LegalEntity_EntityType] CHECK ([EntityType] IN (N'HOLDING', N'PROJECT_COMPANY', N'DISTRIBUTION', N'OPERATIONS', N'CONSTRUCTION', N'OTHER')),
    CONSTRAINT [CK_core_LegalEntity_AccountingRegime] CHECK ([AccountingRegime] IN (N'TT99')),
    CONSTRAINT [CK_core_LegalEntity_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE'))
);
GO
IF OBJECT_ID(N'core.LegalEntityOwnership', N'U') IS NULL
CREATE TABLE [core].[LegalEntityOwnership] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_LegalEntityOwnership] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ParentEntityId] bigint NOT NULL,
    [ChildEntityId] bigint NOT NULL,
    [OwnershipPct] decimal(9,4) NOT NULL,
    [VotingPct] decimal(9,4) NOT NULL,
    [ConsolidationMethod] nvarchar(30) NOT NULL,
    [EffectiveFrom] date NOT NULL,
    [EffectiveTo] date NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_LegalEntityOwnership_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_LegalEntityOwnership_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_LegalEntityOwnership_ConsolidationMethod] CHECK ([ConsolidationMethod] IN (N'FULL', N'EQUITY', N'NONE')),
    CONSTRAINT [CK_core_LegalEntityOwnership_1] CHECK (ParentEntityId <> ChildEntityId),
    CONSTRAINT [CK_core_LegalEntityOwnership_2] CHECK (OwnershipPct BETWEEN 0 AND 100),
    CONSTRAINT [CK_core_LegalEntityOwnership_3] CHECK (VotingPct BETWEEN 0 AND 100),
    CONSTRAINT [CK_core_LegalEntityOwnership_4] CHECK (EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom)
);
GO
IF OBJECT_ID(N'core.UserLegalEntity', N'U') IS NULL
CREATE TABLE [core].[UserLegalEntity] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_UserLegalEntity] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [IsDefault] bit NOT NULL CONSTRAINT [DF_core_UserLegalEntity_IsDefault] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_UserLegalEntity_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.Role', N'U') IS NULL
CREATE TABLE [core].[Role] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Role] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [RoleCode] nvarchar(50) NOT NULL,
    [RoleName] nvarchar(255) NOT NULL,
    [Description] nvarchar(500) NULL,
    [IsSystem] bit NOT NULL CONSTRAINT [DF_core_Role_IsSystem] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_Role_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_Role_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.Permission', N'U') IS NULL
CREATE TABLE [core].[Permission] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Permission] PRIMARY KEY CLUSTERED,
    [PermissionCode] nvarchar(150) NOT NULL,
    [ModuleCode] nvarchar(50) NOT NULL,
    [Risk] nvarchar(30) NOT NULL CONSTRAINT [DF_core_Permission_Risk] DEFAULT ('NORMAL'),
    [RequiresStepUp] bit NOT NULL CONSTRAINT [DF_core_Permission_RequiresStepUp] DEFAULT (0),
    [AllowedUserTypes] nvarchar(100) NOT NULL CONSTRAINT [DF_core_Permission_AllowedUserTypes] DEFAULT ('INTERNAL,SYSTEM'),
    [HumanOnly] bit NOT NULL CONSTRAINT [DF_core_Permission_HumanOnly] DEFAULT (0),
    [Description] nvarchar(500) NULL,
    [RegisteredAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_Permission_RegisteredAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_core_Permission_Risk] CHECK ([Risk] IN (N'NORMAL', N'SENSITIVE', N'CRITICAL'))
);
GO
IF OBJECT_ID(N'core.RolePermission', N'U') IS NULL
CREATE TABLE [core].[RolePermission] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_RolePermission] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [RoleId] bigint NOT NULL,
    [PermissionId] bigint NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_RolePermission_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.RoleAssignment', N'U') IS NULL
CREATE TABLE [core].[RoleAssignment] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_RoleAssignment] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [RoleId] bigint NOT NULL,
    [ScopeJson] nvarchar(max) NOT NULL,
    [ScopeLegalEntityId] bigint NULL,
    [ScopeProjectId] bigint NULL,
    [ValidFrom] date NULL,
    [ValidTo] date NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_RoleAssignment_Status] DEFAULT ('ACTIVE'),
    [ApprovedBy] bigint NULL,
    [ApprovedAt] datetime2(3) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_RoleAssignment_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_RoleAssignment_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_RoleAssignment_Status] CHECK ([Status] IN (N'PENDING_APPROVAL', N'ACTIVE', N'REJECTED', N'CANCELLED')),
    CONSTRAINT [CK_core_RoleAssignment_ScopeJson_json] CHECK (ISJSON([ScopeJson]) = 1),
    CONSTRAINT [CK_core_RoleAssignment_1] CHECK (ValidTo IS NULL OR ValidFrom IS NULL OR ValidTo >= ValidFrom),
    CONSTRAINT [CK_core_RoleAssignment_2] CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy),
    CONSTRAINT [CK_core_RoleAssignment_3] CHECK (ApprovedBy IS NULL OR ApprovedBy <> UserId)
);
GO
IF OBJECT_ID(N'core.SigningAuthority', N'U') IS NULL
CREATE TABLE [core].[SigningAuthority] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_SigningAuthority] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [DocumentScope] nvarchar(30) NOT NULL,
    [MaxAmount] decimal(19,4) NULL,
    [ProjectId] bigint NULL,
    [AuthorizationDocNo] nvarchar(100) NULL,
    [DocumentId] bigint NULL,
    [ValidFrom] date NOT NULL,
    [ValidTo] date NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_SigningAuthority_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_SigningAuthority_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_SigningAuthority_DocumentScope] CHECK ([DocumentScope] IN (N'SALE_CONTRACT', N'DEPOSIT_AGREEMENT', N'PURCHASE_CONTRACT', N'HANDOVER_MINUTES', N'ALL')),
    CONSTRAINT [CK_core_SigningAuthority_1] CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom),
    CONSTRAINT [CK_core_SigningAuthority_2] CHECK (MaxAmount IS NULL OR MaxAmount > 0)
);
GO
IF OBJECT_ID(N'core.BusinessRuleDefinition', N'U') IS NULL
CREATE TABLE [core].[BusinessRuleDefinition] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_BusinessRuleDefinition] PRIMARY KEY CLUSTERED,
    [RuleCode] nvarchar(50) NOT NULL,
    [Category] nvarchar(30) NOT NULL,
    [Name] nvarchar(255) NOT NULL,
    [Description] nvarchar(max) NOT NULL,
    [ValueSchemaJson] nvarchar(max) NOT NULL,
    [AllowedScopes] nvarchar(200) NOT NULL,
    [OwnerModule] nvarchar(50) NOT NULL,
    [BlockingWhenMissing] bit NOT NULL CONSTRAINT [DF_core_BusinessRuleDefinition_BlockingWhenMissing] DEFAULT (1),
    [RegisteredAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_BusinessRuleDefinition_RegisteredAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_core_BusinessRuleDefinition_Category] CHECK ([Category] IN (N'LEGAL', N'TAX', N'ACCOUNTING', N'SALES', N'COLLECTION', N'CRM', N'HANDOVER', N'PROPERTY', N'SYSTEM')),
    CONSTRAINT [CK_core_BusinessRuleDefinition_ValueSchemaJson_json] CHECK (ISJSON([ValueSchemaJson]) = 1)
);
GO
IF OBJECT_ID(N'core.BusinessRuleVersion', N'U') IS NULL
CREATE TABLE [core].[BusinessRuleVersion] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_BusinessRuleVersion] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DefinitionId] bigint NOT NULL,
    [ScopeLegalEntityId] bigint NULL,
    [ScopeProjectId] bigint NULL,
    [ScopePropertyTypeId] bigint NULL,
    [ScopeTransactionKind] nvarchar(50) NULL,
    [ValueJson] nvarchar(max) NOT NULL,
    [LegalReference] nvarchar(500) NULL,
    [VersionNo] int NOT NULL,
    [EffectiveFrom] date NOT NULL,
    [EffectiveTo] date NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_BusinessRuleVersion_Status] DEFAULT ('DRAFT'),
    [SubmittedBy] bigint NULL,
    [SubmittedAt] datetime2(3) NULL,
    [ApprovedBy] bigint NULL,
    [ApprovedAt] datetime2(3) NULL,
    [ChangeNote] nvarchar(1000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_BusinessRuleVersion_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_BusinessRuleVersion_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_BusinessRuleVersion_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'RETIRED')),
    CONSTRAINT [CK_core_BusinessRuleVersion_ValueJson_json] CHECK (ISJSON([ValueJson]) = 1),
    CONSTRAINT [CK_core_BusinessRuleVersion_1] CHECK (EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom),
    CONSTRAINT [CK_core_BusinessRuleVersion_2] CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy),
    CONSTRAINT [CK_core_BusinessRuleVersion_3] CHECK (Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)),
    CONSTRAINT [CK_core_BusinessRuleVersion_4] CHECK (VersionNo > 0)
);
GO
IF OBJECT_ID(N'core.BusinessRuleEvaluation', N'U') IS NULL
CREATE TABLE [core].[BusinessRuleEvaluation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_BusinessRuleEvaluation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [RuleCode] nvarchar(50) NOT NULL,
    [VersionId] bigint NOT NULL,
    [EntityType] nvarchar(100) NOT NULL,
    [EntityId] bigint NOT NULL,
    [ContextJson] nvarchar(max) NOT NULL,
    [ResultJson] nvarchar(max) NOT NULL,
    [EvaluatedBy] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_BusinessRuleEvaluation_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_core_BusinessRuleEvaluation_ContextJson_json] CHECK (ISJSON([ContextJson]) = 1),
    CONSTRAINT [CK_core_BusinessRuleEvaluation_ResultJson_json] CHECK (ISJSON([ResultJson]) = 1)
);
GO
IF OBJECT_ID(N'core.OutboxMessage', N'U') IS NULL
CREATE TABLE [core].[OutboxMessage] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_OutboxMessage] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [EventId] uniqueidentifier NOT NULL,
    [EventType] nvarchar(150) NOT NULL,
    [EventVersion] int NOT NULL,
    [LegalEntityId] bigint NULL,
    [PayloadJson] nvarchar(max) NOT NULL,
    [CorrelationId] nvarchar(64) NULL,
    [OccurredAt] datetime2(3) NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_OutboxMessage_Status] DEFAULT ('PENDING'),
    [Attempts] int NOT NULL CONSTRAINT [DF_core_OutboxMessage_Attempts] DEFAULT (0),
    [NextAttemptAt] datetime2(3) NULL,
    [PublishedAt] datetime2(3) NULL,
    [LastError] nvarchar(2000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_OutboxMessage_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_OutboxMessage_Status] CHECK ([Status] IN (N'PENDING', N'PUBLISHED', N'FAILED')),
    CONSTRAINT [CK_core_OutboxMessage_PayloadJson_json] CHECK (ISJSON([PayloadJson]) = 1)
);
GO
IF OBJECT_ID(N'core.InboxMessage', N'U') IS NULL
CREATE TABLE [core].[InboxMessage] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_InboxMessage] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [EventId] uniqueidentifier NOT NULL,
    [Handler] nvarchar(200) NOT NULL,
    [ProcessedAt] datetime2(3) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_InboxMessage_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.AuditLog', N'U') IS NULL
CREATE TABLE [core].[AuditLog] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_AuditLog] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NULL,
    [UserId] bigint NULL,
    [Action] nvarchar(50) NOT NULL,
    [EntityName] nvarchar(100) NOT NULL,
    [EntityId] bigint NULL,
    [BeforeJson] nvarchar(max) NULL,
    [AfterJson] nvarchar(max) NULL,
    [IpAddress] nvarchar(64) NULL,
    [CorrelationId] nvarchar(64) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_AuditLog_CreatedAt] DEFAULT (sysutcdatetime())
);
GO
IF OBJECT_ID(N'core.Notification', N'U') IS NULL
CREATE TABLE [core].[Notification] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Notification] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [Category] nvarchar(50) NOT NULL,
    [Title] nvarchar(300) NOT NULL,
    [Body] nvarchar(2000) NULL,
    [EntityType] nvarchar(100) NULL,
    [EntityId] bigint NULL,
    [ReadAt] datetime2(3) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_Notification_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_Notification_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.IdempotencyRecord', N'U') IS NULL
CREATE TABLE [core].[IdempotencyRecord] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_IdempotencyRecord] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [IdemKey] nvarchar(100) NOT NULL,
    [UserId] bigint NOT NULL,
    [Method] nvarchar(10) NOT NULL,
    [Path] nvarchar(300) NOT NULL,
    [RequestHash] varbinary(32) NOT NULL,
    [StatusCode] smallint NOT NULL,
    [ResponseJson] nvarchar(max) NULL,
    [ExpiresAt] datetime2(3) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_IdempotencyRecord_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_IdempotencyRecord_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_IdempotencyRecord_ResponseJson_json] CHECK ([ResponseJson] IS NULL OR ISJSON([ResponseJson]) = 1)
);
GO
IF OBJECT_ID(N'wf.WorkflowDefinition', N'U') IS NULL
CREATE TABLE [wf].[WorkflowDefinition] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_wf_WorkflowDefinition] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [WorkflowCode] nvarchar(50) NOT NULL,
    [WorkflowName] nvarchar(255) NOT NULL,
    [DocumentType] nvarchar(50) NOT NULL,
    [Variant] nvarchar(50) NULL,
    [LegalEntityId] bigint NULL,
    [MinAmount] decimal(19,4) NULL,
    [MaxAmount] decimal(19,4) NULL,
    [Priority] int NOT NULL CONSTRAINT [DF_wf_WorkflowDefinition_Priority] DEFAULT (0),
    [VersionNo] int NOT NULL,
    [IsActive] bit NOT NULL CONSTRAINT [DF_wf_WorkflowDefinition_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_wf_WorkflowDefinition_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_wf_WorkflowDefinition_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_wf_WorkflowDefinition_1] CHECK (MinAmount IS NULL OR MaxAmount IS NULL OR MaxAmount >= MinAmount),
    CONSTRAINT [CK_wf_WorkflowDefinition_2] CHECK (VersionNo > 0),
    CONSTRAINT [CK_wf_WorkflowDefinition_3] CHECK (Priority BETWEEN 0 AND 1000)
);
GO
IF OBJECT_ID(N'wf.WorkflowStep', N'U') IS NULL
CREATE TABLE [wf].[WorkflowStep] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_wf_WorkflowStep] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DefinitionId] bigint NOT NULL,
    [StepNo] int NOT NULL,
    [StepName] nvarchar(255) NOT NULL,
    [ApprovalMode] nvarchar(30) NOT NULL CONSTRAINT [DF_wf_WorkflowStep_ApprovalMode] DEFAULT ('ANY'),
    [ApproverType] nvarchar(30) NOT NULL,
    [ApproverRoleId] bigint NULL,
    [ApproverUserId] bigint NULL,
    [MinAmount] decimal(19,4) NULL,
    [SlaHours] int NULL,
    [AllowDelegate] bit NOT NULL CONSTRAINT [DF_wf_WorkflowStep_AllowDelegate] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_wf_WorkflowStep_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_wf_WorkflowStep_ApprovalMode] CHECK ([ApprovalMode] IN (N'ANY', N'ALL')),
    CONSTRAINT [CK_wf_WorkflowStep_ApproverType] CHECK ([ApproverType] IN (N'ROLE', N'USER', N'TENANT_ADMIN')),
    CONSTRAINT [CK_wf_WorkflowStep_1] CHECK (ApproverType <> 'ROLE' OR ApproverRoleId IS NOT NULL),
    CONSTRAINT [CK_wf_WorkflowStep_2] CHECK (ApproverType <> 'USER' OR ApproverUserId IS NOT NULL),
    CONSTRAINT [CK_wf_WorkflowStep_3] CHECK (StepNo > 0),
    CONSTRAINT [CK_wf_WorkflowStep_4] CHECK (SlaHours IS NULL OR SlaHours > 0)
);
GO
IF OBJECT_ID(N'wf.WorkflowInstance', N'U') IS NULL
CREATE TABLE [wf].[WorkflowInstance] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_wf_WorkflowInstance] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DefinitionId] bigint NOT NULL,
    [DocumentType] nvarchar(50) NOT NULL,
    [DocumentId] bigint NOT NULL,
    [DocumentNo] nvarchar(50) NULL,
    [Title] nvarchar(300) NOT NULL,
    [Amount] decimal(19,4) NULL,
    [LegalEntityId] bigint NULL,
    [Variant] nvarchar(50) NULL,
    [ExcludedUserIdsJson] nvarchar(max) NULL,
    [CurrentStepNo] int NOT NULL CONSTRAINT [DF_wf_WorkflowInstance_CurrentStepNo] DEFAULT (0),
    [SubmittedBy] bigint NOT NULL,
    [SubmittedAt] datetime2(3) NOT NULL,
    [CompletedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_wf_WorkflowInstance_Status] DEFAULT ('PENDING'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_wf_WorkflowInstance_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_wf_WorkflowInstance_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_wf_WorkflowInstance_Status] CHECK ([Status] IN (N'PENDING', N'APPROVED', N'REJECTED', N'RETURNED', N'CANCELLED')),
    CONSTRAINT [CK_wf_WorkflowInstance_ExcludedUserIdsJson_json] CHECK ([ExcludedUserIdsJson] IS NULL OR ISJSON([ExcludedUserIdsJson]) = 1)
);
GO
IF OBJECT_ID(N'wf.WorkflowTask', N'U') IS NULL
CREATE TABLE [wf].[WorkflowTask] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_wf_WorkflowTask] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [InstanceId] bigint NOT NULL,
    [StepId] bigint NOT NULL,
    [StepNo] int NOT NULL,
    [AssigneeUserId] bigint NOT NULL,
    [DelegatedFromUserId] bigint NULL,
    [DueAt] datetime2(3) NULL,
    [ActedAt] datetime2(3) NULL,
    [Comment] nvarchar(2000) NULL,
    [RemindedAt] datetime2(3) NULL,
    [EscalatedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_wf_WorkflowTask_Status] DEFAULT ('PENDING'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_wf_WorkflowTask_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_wf_WorkflowTask_Status] CHECK ([Status] IN (N'PENDING', N'APPROVED', N'REJECTED', N'RETURNED', N'DELEGATED', N'SKIPPED', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'wf.WorkflowHistory', N'U') IS NULL
CREATE TABLE [wf].[WorkflowHistory] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_wf_WorkflowHistory] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [InstanceId] bigint NOT NULL,
    [TaskId] bigint NULL,
    [Action] nvarchar(30) NOT NULL,
    [ActorUserId] bigint NULL,
    [Comment] nvarchar(2000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_wf_WorkflowHistory_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_wf_WorkflowHistory_Action] CHECK ([Action] IN (N'SUBMIT', N'APPROVE', N'REJECT', N'RETURN', N'DELEGATE', N'CANCEL', N'WITHDRAW', N'COMPLETE', N'REMIND', N'ESCALATE'))
);
GO
IF OBJECT_ID(N'wf.ApprovalDelegation', N'U') IS NULL
CREATE TABLE [wf].[ApprovalDelegation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_wf_ApprovalDelegation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [FromUserId] bigint NOT NULL,
    [ToUserId] bigint NOT NULL,
    [DocumentType] nvarchar(50) NULL,
    [StartDate] date NOT NULL,
    [EndDate] date NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_wf_ApprovalDelegation_Status] DEFAULT ('ACTIVE'),
    [Reason] nvarchar(500) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_wf_ApprovalDelegation_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_wf_ApprovalDelegation_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_wf_ApprovalDelegation_Status] CHECK ([Status] IN (N'ACTIVE', N'CANCELLED')),
    CONSTRAINT [CK_wf_ApprovalDelegation_1] CHECK (EndDate >= StartDate),
    CONSTRAINT [CK_wf_ApprovalDelegation_2] CHECK (FromUserId <> ToUserId)
);
GO
IF OBJECT_ID(N'doc.Document', N'U') IS NULL
CREATE TABLE [doc].[Document] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_doc_Document] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [Title] nvarchar(300) NOT NULL,
    [Category] nvarchar(30) NOT NULL,
    [Confidentiality] nvarchar(30) NOT NULL CONSTRAINT [DF_doc_Document_Confidentiality] DEFAULT ('INTERNAL'),
    [Description] nvarchar(2000) NULL,
    [CurrentVersionNo] int NOT NULL CONSTRAINT [DF_doc_Document_CurrentVersionNo] DEFAULT (0),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_doc_Document_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_doc_Document_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_doc_Document_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_doc_Document_Category] CHECK ([Category] IN (N'LEGAL', N'CONTRACT', N'IDENTITY', N'PROPERTY', N'HANDOVER', N'TEMPLATE', N'FINANCE', N'EVIDENCE', N'OTHER')),
    CONSTRAINT [CK_doc_Document_Confidentiality] CHECK ([Confidentiality] IN (N'INTERNAL', N'PII', N'LEGAL_CONFIDENTIAL')),
    CONSTRAINT [CK_doc_Document_Status] CHECK ([Status] IN (N'ACTIVE', N'ARCHIVED')),
    CONSTRAINT [CK_doc_Document_1] CHECK (CurrentVersionNo >= 0)
);
GO
IF OBJECT_ID(N'doc.DocumentVersion', N'U') IS NULL
CREATE TABLE [doc].[DocumentVersion] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_doc_DocumentVersion] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DocumentId] bigint NOT NULL,
    [VersionNo] int NOT NULL,
    [FileName] nvarchar(255) NOT NULL,
    [ContentType] nvarchar(100) NOT NULL,
    [FileSize] bigint NOT NULL,
    [StorageKey] nvarchar(500) NOT NULL,
    [Sha256] varbinary(32) NOT NULL,
    [ScanStatus] nvarchar(30) NOT NULL CONSTRAINT [DF_doc_DocumentVersion_ScanStatus] DEFAULT ('NOT_SCANNED'),
    [ChangeNote] nvarchar(500) NULL,
    [UploadedBy] bigint NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_doc_DocumentVersion_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_doc_DocumentVersion_ScanStatus] CHECK ([ScanStatus] IN (N'NOT_SCANNED', N'CLEAN')),
    CONSTRAINT [CK_doc_DocumentVersion_1] CHECK (FileSize > 0),
    CONSTRAINT [CK_doc_DocumentVersion_2] CHECK (VersionNo > 0)
);
GO
IF OBJECT_ID(N'ai.Setting', N'U') IS NULL
CREATE TABLE [ai].[Setting] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_Setting] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [AiEnabled] bit NOT NULL CONSTRAINT [DF_ai_Setting_AiEnabled] DEFAULT (0),
    [DisabledReason] nvarchar(500) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_Setting_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ai_Setting_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'ai.Provider', N'U') IS NULL
CREATE TABLE [ai].[Provider] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_Provider] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProviderCode] nvarchar(30) NOT NULL,
    [DisplayName] nvarchar(255) NOT NULL,
    [BaseUrl] nvarchar(500) NULL,
    [ApiKeySecretName] nvarchar(100) NOT NULL,
    [DataResidency] nvarchar(30) NOT NULL,
    [IsActive] bit NOT NULL CONSTRAINT [DF_ai_Provider_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_Provider_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ai_Provider_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ai_Provider_ProviderCode] CHECK ([ProviderCode] IN (N'ANTHROPIC')),
    CONSTRAINT [CK_ai_Provider_DataResidency] CHECK ([DataResidency] IN (N'VN', N'FOREIGN', N'SELF_HOSTED'))
);
GO
IF OBJECT_ID(N'ai.ModelCatalog', N'U') IS NULL
CREATE TABLE [ai].[ModelCatalog] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_ModelCatalog] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProviderId] bigint NOT NULL,
    [ModelKey] nvarchar(100) NOT NULL,
    [DisplayName] nvarchar(255) NOT NULL,
    [CapabilitiesJson] nvarchar(max) NOT NULL,
    [MaxOutputTokens] int NOT NULL,
    [InputCostPerMTok] decimal(19,4) NOT NULL,
    [OutputCostPerMTok] decimal(19,4) NOT NULL,
    [CacheReadCostPerMTok] decimal(19,4) NULL,
    [CacheWriteCostPerMTok] decimal(19,4) NULL,
    [BillingCurrency] nvarchar(3) NOT NULL CONSTRAINT [DF_ai_ModelCatalog_BillingCurrency] DEFAULT ('USD'),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ai_ModelCatalog_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_ModelCatalog_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ai_ModelCatalog_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ai_ModelCatalog_Status] CHECK ([Status] IN (N'ACTIVE', N'RETIRED')),
    CONSTRAINT [CK_ai_ModelCatalog_CapabilitiesJson_json] CHECK (ISJSON([CapabilitiesJson]) = 1),
    CONSTRAINT [CK_ai_ModelCatalog_1] CHECK (MaxOutputTokens > 0),
    CONSTRAINT [CK_ai_ModelCatalog_2] CHECK (InputCostPerMTok >= 0),
    CONSTRAINT [CK_ai_ModelCatalog_3] CHECK (OutputCostPerMTok >= 0)
);
GO
IF OBJECT_ID(N'ai.ModelProfile', N'U') IS NULL
CREATE TABLE [ai].[ModelProfile] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_ModelProfile] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProfileCode] nvarchar(50) NOT NULL,
    [PrimaryModelId] bigint NOT NULL,
    [Effort] nvarchar(30) NULL,
    [MaxOutputTokens] int NOT NULL,
    [TimeoutSeconds] int NOT NULL CONSTRAINT [DF_ai_ModelProfile_TimeoutSeconds] DEFAULT (60),
    [MaxDataClass] nvarchar(30) NOT NULL CONSTRAINT [DF_ai_ModelProfile_MaxDataClass] DEFAULT ('INTERNAL'),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ai_ModelProfile_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_ModelProfile_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ai_ModelProfile_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ai_ModelProfile_Effort] CHECK ([Effort] IN (N'low', N'medium', N'high', N'xhigh', N'max')),
    CONSTRAINT [CK_ai_ModelProfile_MaxDataClass] CHECK ([MaxDataClass] IN (N'PUBLIC', N'INTERNAL', N'CONFIDENTIAL', N'SECRET')),
    CONSTRAINT [CK_ai_ModelProfile_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE')),
    CONSTRAINT [CK_ai_ModelProfile_1] CHECK (MaxOutputTokens > 0),
    CONSTRAINT [CK_ai_ModelProfile_2] CHECK (TimeoutSeconds BETWEEN 5 AND 600)
);
GO
IF OBJECT_ID(N'ai.ModelProfileFallback', N'U') IS NULL
CREATE TABLE [ai].[ModelProfileFallback] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_ModelProfileFallback] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProfileId] bigint NOT NULL,
    [SeqNo] smallint NOT NULL,
    [ModelId] bigint NOT NULL,
    [OnConditions] nvarchar(200) NOT NULL CONSTRAINT [DF_ai_ModelProfileFallback_OnConditions] DEFAULT ('TRANSIENT,RATE_LIMIT,REFUSAL'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_ModelProfileFallback_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ai_ModelProfileFallback_1] CHECK (SeqNo > 0)
);
GO
IF OBJECT_ID(N'ai.DataPolicy', N'U') IS NULL
CREATE TABLE [ai].[DataPolicy] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_DataPolicy] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DataClass] nvarchar(30) NOT NULL,
    [AllowedResidency] nvarchar(100) NOT NULL,
    [PiiHandling] nvarchar(30) NOT NULL,
    [ContentLogging] nvarchar(30) NOT NULL CONSTRAINT [DF_ai_DataPolicy_ContentLogging] DEFAULT ('REDACTED'),
    [ConversationRetentionDays] int NOT NULL CONSTRAINT [DF_ai_DataPolicy_ConversationRetentionDays] DEFAULT (365),
    [Note] nvarchar(1000) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ai_DataPolicy_Status] DEFAULT ('DRAFT'),
    [SubmittedBy] bigint NULL,
    [SubmittedAt] datetime2(3) NULL,
    [ApprovedBy] bigint NULL,
    [ApprovedAt] datetime2(3) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_DataPolicy_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ai_DataPolicy_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ai_DataPolicy_DataClass] CHECK ([DataClass] IN (N'PUBLIC', N'INTERNAL', N'CONFIDENTIAL', N'SECRET')),
    CONSTRAINT [CK_ai_DataPolicy_PiiHandling] CHECK ([PiiHandling] IN (N'BLOCK', N'REDACT', N'ALLOW')),
    CONSTRAINT [CK_ai_DataPolicy_ContentLogging] CHECK ([ContentLogging] IN (N'NONE', N'REDACTED', N'FULL')),
    CONSTRAINT [CK_ai_DataPolicy_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'RETIRED')),
    CONSTRAINT [CK_ai_DataPolicy_1] CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy),
    CONSTRAINT [CK_ai_DataPolicy_2] CHECK (Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)),
    CONSTRAINT [CK_ai_DataPolicy_3] CHECK (ConversationRetentionDays BETWEEN 1 AND 3650)
);
GO
IF OBJECT_ID(N'ai.UsageBudget', N'U') IS NULL
CREATE TABLE [ai].[UsageBudget] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_UsageBudget] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PeriodMonth] nvarchar(7) NOT NULL,
    [CostLimit] decimal(19,4) NOT NULL,
    [UsedCost] decimal(19,4) NOT NULL CONSTRAINT [DF_ai_UsageBudget_UsedCost] DEFAULT (0),
    [ReservedCost] decimal(19,4) NOT NULL CONSTRAINT [DF_ai_UsageBudget_ReservedCost] DEFAULT (0),
    [SoftLimitPct] decimal(9,4) NOT NULL CONSTRAINT [DF_ai_UsageBudget_SoftLimitPct] DEFAULT (80),
    [Currency] nvarchar(3) NOT NULL CONSTRAINT [DF_ai_UsageBudget_Currency] DEFAULT ('USD'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_UsageBudget_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ai_UsageBudget_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ai_UsageBudget_1] CHECK (CostLimit >= 0),
    CONSTRAINT [CK_ai_UsageBudget_2] CHECK (UsedCost >= 0),
    CONSTRAINT [CK_ai_UsageBudget_3] CHECK (ReservedCost >= 0)
);
GO
IF OBJECT_ID(N'ai.Conversation', N'U') IS NULL
CREATE TABLE [ai].[Conversation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_Conversation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [LegalEntityId] bigint NULL,
    [Channel] nvarchar(30) NOT NULL CONSTRAINT [DF_ai_Conversation_Channel] DEFAULT ('WEB_PANEL'),
    [Title] nvarchar(300) NOT NULL,
    [ContextJson] nvarchar(max) NULL,
    [ContextHash] varbinary(32) NULL,
    [ContextStatus] nvarchar(30) NOT NULL CONSTRAINT [DF_ai_Conversation_ContextStatus] DEFAULT ('NONE'),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ai_Conversation_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_Conversation_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ai_Conversation_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ai_Conversation_Channel] CHECK ([Channel] IN (N'WEB_PANEL', N'CONTEXT_ACTION', N'API')),
    CONSTRAINT [CK_ai_Conversation_ContextStatus] CHECK ([ContextStatus] IN (N'NONE', N'VERIFIED', N'DROPPED_NO_ACCESS', N'DROPPED_INVALID')),
    CONSTRAINT [CK_ai_Conversation_Status] CHECK ([Status] IN (N'ACTIVE', N'ARCHIVED')),
    CONSTRAINT [CK_ai_Conversation_ContextJson_json] CHECK ([ContextJson] IS NULL OR ISJSON([ContextJson]) = 1)
);
GO
IF OBJECT_ID(N'ai.Message', N'U') IS NULL
CREATE TABLE [ai].[Message] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_Message] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ConversationId] bigint NOT NULL,
    [Role] nvarchar(30) NOT NULL,
    [Content] nvarchar(max) NULL,
    [ContentRedacted] bit NOT NULL CONSTRAINT [DF_ai_Message_ContentRedacted] DEFAULT (0),
    [ContextHash] varbinary(32) NULL,
    [ModelProfileCode] nvarchar(50) NULL,
    [Model] nvarchar(100) NULL,
    [FallbackUsed] bit NOT NULL CONSTRAINT [DF_ai_Message_FallbackUsed] DEFAULT (0),
    [StopReason] nvarchar(30) NULL,
    [GroundingStatus] nvarchar(30) NOT NULL CONSTRAINT [DF_ai_Message_GroundingStatus] DEFAULT ('NOT_APPLICABLE'),
    [TraceId] nvarchar(64) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_Message_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_ai_Message_Role] CHECK ([Role] IN (N'USER', N'ASSISTANT')),
    CONSTRAINT [CK_ai_Message_GroundingStatus] CHECK ([GroundingStatus] IN (N'NOT_APPLICABLE', N'PASSED', N'FAILED'))
);
GO
IF OBJECT_ID(N'ai.ToolExecution', N'U') IS NULL
CREATE TABLE [ai].[ToolExecution] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_ToolExecution] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ConversationId] bigint NULL,
    [ToolCode] nvarchar(100) NOT NULL,
    [OnBehalfOfUserId] bigint NOT NULL,
    [LegalEntityId] bigint NULL,
    [Status] nvarchar(30) NOT NULL,
    [PolicyCode] nvarchar(50) NULL,
    [InputSha256] varbinary(32) NOT NULL,
    [ResultSha256] varbinary(32) NULL,
    [DurationMs] int NOT NULL,
    [TraceId] nvarchar(64) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_ToolExecution_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_ai_ToolExecution_Status] CHECK ([Status] IN (N'SUCCEEDED', N'DENIED', N'FAILED'))
);
GO
IF OBJECT_ID(N'ai.UsageLog', N'U') IS NULL
CREATE TABLE [ai].[UsageLog] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_UsageLog] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserId] bigint NULL,
    [LegalEntityId] bigint NULL,
    [ConversationId] bigint NULL,
    [Feature] nvarchar(50) NOT NULL,
    [ModelProfileCode] nvarchar(50) NOT NULL,
    [ProviderCode] nvarchar(50) NOT NULL,
    [Model] nvarchar(100) NOT NULL,
    [FallbackFromModel] nvarchar(100) NULL,
    [FallbackReason] nvarchar(50) NULL,
    [TokensIn] int NOT NULL,
    [TokensOut] int NOT NULL,
    [CacheReadTokens] int NOT NULL CONSTRAINT [DF_ai_UsageLog_CacheReadTokens] DEFAULT (0),
    [CacheWriteTokens] int NOT NULL CONSTRAINT [DF_ai_UsageLog_CacheWriteTokens] DEFAULT (0),
    [Cost] decimal(19,4) NOT NULL,
    [LatencyMs] int NOT NULL,
    [StopReason] nvarchar(30) NOT NULL,
    [TraceId] nvarchar(64) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_UsageLog_CreatedAt] DEFAULT (sysutcdatetime())
);
GO
IF OBJECT_ID(N'ai.GuardrailEvent', N'U') IS NULL
CREATE TABLE [ai].[GuardrailEvent] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_GuardrailEvent] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ConversationId] bigint NULL,
    [UserId] bigint NULL,
    [RuleCode] nvarchar(50) NOT NULL,
    [Action] nvarchar(30) NOT NULL,
    [Detail] nvarchar(500) NULL,
    [TraceId] nvarchar(64) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_GuardrailEvent_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_ai_GuardrailEvent_Action] CHECK ([Action] IN (N'BLOCK', N'REDACT', N'FLAG'))
);
GO
IF OBJECT_ID(N'prj.Project', N'U') IS NULL
CREATE TABLE [prj].[Project] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prj_Project] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [ProjectCode] nvarchar(50) NOT NULL,
    [ProjectName] nvarchar(255) NOT NULL,
    [ShortName] nvarchar(100) NULL,
    [ProjectType] nvarchar(30) NOT NULL,
    [ProvinceCode] nvarchar(10) NOT NULL,
    [WardCode] nvarchar(10) NULL,
    [Address] nvarchar(500) NULL,
    [LandAreaM2] decimal(19,6) NULL,
    [GrossFloorAreaM2] decimal(19,6) NULL,
    [PlannedUnits] int NULL,
    [ProjectDirectorUserId] bigint NULL,
    [StartDate] date NULL,
    [ExpectedHandoverDate] date NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prj_Project_Status] DEFAULT ('PLANNING'),
    [Description] nvarchar(max) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prj_Project_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_prj_Project_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prj_Project_ProjectType] CHECK ([ProjectType] IN (N'RESIDENTIAL_APARTMENT', N'LANDED_HOUSING', N'LAND_PLOTS', N'MIXED_USE', N'RESORT', N'COMMERCIAL', N'INDUSTRIAL', N'OTHER')),
    CONSTRAINT [CK_prj_Project_Status] CHECK ([Status] IN (N'PLANNING', N'PRE_DEVELOPMENT', N'UNDER_CONSTRUCTION', N'SELLING', N'HANDING_OVER', N'COMPLETED', N'SUSPENDED', N'CANCELLED')),
    CONSTRAINT [CK_prj_Project_1] CHECK (LandAreaM2 IS NULL OR LandAreaM2 > 0),
    CONSTRAINT [CK_prj_Project_2] CHECK (GrossFloorAreaM2 IS NULL OR GrossFloorAreaM2 > 0),
    CONSTRAINT [CK_prj_Project_3] CHECK (PlannedUnits IS NULL OR PlannedUnits >= 0),
    CONSTRAINT [CK_prj_Project_4] CHECK (ExpectedHandoverDate IS NULL OR StartDate IS NULL OR ExpectedHandoverDate >= StartDate)
);
GO
IF OBJECT_ID(N'prj.ProjectPhase', N'U') IS NULL
CREATE TABLE [prj].[ProjectPhase] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prj_ProjectPhase] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [PhaseCode] nvarchar(50) NOT NULL,
    [PhaseName] nvarchar(255) NOT NULL,
    [SortOrder] int NOT NULL CONSTRAINT [DF_prj_ProjectPhase_SortOrder] DEFAULT (0),
    [PlannedStart] date NULL,
    [PlannedEnd] date NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prj_ProjectPhase_Status] DEFAULT ('PLANNED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prj_ProjectPhase_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_prj_ProjectPhase_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prj_ProjectPhase_Status] CHECK ([Status] IN (N'PLANNED', N'ACTIVE', N'COMPLETED', N'CANCELLED')),
    CONSTRAINT [CK_prj_ProjectPhase_1] CHECK (PlannedEnd IS NULL OR PlannedStart IS NULL OR PlannedEnd >= PlannedStart)
);
GO
IF OBJECT_ID(N'prj.Subdivision', N'U') IS NULL
CREATE TABLE [prj].[Subdivision] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prj_Subdivision] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [PhaseId] bigint NULL,
    [ParentSubdivisionId] bigint NULL,
    [SubdivisionCode] nvarchar(50) NOT NULL,
    [SubdivisionName] nvarchar(255) NOT NULL,
    [SubdivisionType] nvarchar(30) NOT NULL,
    [FloorsAbove] smallint NULL,
    [FloorsBelow] smallint NULL,
    [LandAreaM2] decimal(19,6) NULL,
    [SortOrder] int NOT NULL CONSTRAINT [DF_prj_Subdivision_SortOrder] DEFAULT (0),
    [SalesGateLevel] nvarchar(30) NOT NULL CONSTRAINT [DF_prj_Subdivision_SalesGateLevel] DEFAULT ('CLOSED'),
    [SalesGateChangedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prj_Subdivision_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prj_Subdivision_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_prj_Subdivision_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prj_Subdivision_SubdivisionType] CHECK ([SubdivisionType] IN (N'ZONE', N'BLOCK', N'TOWER', N'STREET', N'FLOOR_GROUP', N'OTHER')),
    CONSTRAINT [CK_prj_Subdivision_SalesGateLevel] CHECK ([SalesGateLevel] IN (N'CLOSED', N'HOLD', N'DEPOSIT', N'CONTRACT')),
    CONSTRAINT [CK_prj_Subdivision_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE')),
    CONSTRAINT [CK_prj_Subdivision_1] CHECK (FloorsAbove IS NULL OR FloorsAbove >= 0),
    CONSTRAINT [CK_prj_Subdivision_2] CHECK (FloorsBelow IS NULL OR FloorsBelow >= 0),
    CONSTRAINT [CK_prj_Subdivision_3] CHECK (ParentSubdivisionId IS NULL OR ParentSubdivisionId <> Id)
);
GO
IF OBJECT_ID(N'prj.ProjectMember', N'U') IS NULL
CREATE TABLE [prj].[ProjectMember] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prj_ProjectMember] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [ProjectRole] nvarchar(50) NOT NULL,
    [ValidFrom] date NOT NULL,
    [ValidTo] date NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prj_ProjectMember_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prj_ProjectMember_1] CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom)
);
GO
IF OBJECT_ID(N'lgl.LegalDocumentType', N'U') IS NULL
CREATE TABLE [lgl].[LegalDocumentType] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_lgl_LegalDocumentType] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [TypeCode] nvarchar(50) NOT NULL,
    [TypeName] nvarchar(255) NOT NULL,
    [Category] nvarchar(30) NOT NULL,
    [HasExpiry] bit NOT NULL CONSTRAINT [DF_lgl_LegalDocumentType_HasExpiry] DEFAULT (0),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_lgl_LegalDocumentType_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_lgl_LegalDocumentType_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_lgl_LegalDocumentType_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_lgl_LegalDocumentType_Category] CHECK ([Category] IN (N'INVESTMENT', N'LAND', N'PLANNING', N'CONSTRUCTION', N'ENVIRONMENT', N'FIRE', N'SALES_ELIGIBILITY', N'GUARANTEE', N'CERTIFICATE', N'OTHER')),
    CONSTRAINT [CK_lgl_LegalDocumentType_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE'))
);
GO
IF OBJECT_ID(N'lgl.LegalDocument', N'U') IS NULL
CREATE TABLE [lgl].[LegalDocument] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_lgl_LegalDocument] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [SubdivisionId] bigint NULL,
    [TypeId] bigint NOT NULL,
    [DocumentNo] nvarchar(100) NOT NULL,
    [IssuedBy] nvarchar(255) NOT NULL,
    [IssuedDate] date NOT NULL,
    [EffectiveFrom] date NULL,
    [ExpiryDate] date NULL,
    [Summary] nvarchar(2000) NULL,
    [DocumentId] bigint NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_lgl_LegalDocument_Status] DEFAULT ('DRAFT'),
    [VerifiedBy] bigint NULL,
    [VerifiedAt] datetime2(3) NULL,
    [SupersededById] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_lgl_LegalDocument_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_lgl_LegalDocument_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_lgl_LegalDocument_Status] CHECK ([Status] IN (N'DRAFT', N'VERIFIED', N'EXPIRED', N'SUPERSEDED', N'REVOKED')),
    CONSTRAINT [CK_lgl_LegalDocument_1] CHECK (VerifiedBy IS NULL OR VerifiedBy <> CreatedBy),
    CONSTRAINT [CK_lgl_LegalDocument_2] CHECK (Status <> 'VERIFIED' OR (VerifiedBy IS NOT NULL AND VerifiedAt IS NOT NULL)),
    CONSTRAINT [CK_lgl_LegalDocument_3] CHECK (ExpiryDate IS NULL OR ExpiryDate >= IssuedDate),
    CONSTRAINT [CK_lgl_LegalDocument_4] CHECK (EffectiveFrom IS NULL OR EffectiveFrom >= IssuedDate),
    CONSTRAINT [CK_lgl_LegalDocument_5] CHECK (SupersededById IS NULL OR SupersededById <> Id)
);
GO
IF OBJECT_ID(N'lgl.SalesGateCheck', N'U') IS NULL
CREATE TABLE [lgl].[SalesGateCheck] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_lgl_SalesGateCheck] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [SubdivisionId] bigint NOT NULL,
    [GateLevel] nvarchar(30) NOT NULL,
    [RequirementCode] nvarchar(50) NOT NULL,
    [RequirementName] nvarchar(300) NOT NULL,
    [LegalDocumentId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_lgl_SalesGateCheck_Status] DEFAULT ('PENDING'),
    [PreparedBy] bigint NULL,
    [PreparedAt] datetime2(3) NULL,
    [ConfirmedBy] bigint NULL,
    [ConfirmedAt] datetime2(3) NULL,
    [Note] nvarchar(2000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_lgl_SalesGateCheck_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_lgl_SalesGateCheck_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_lgl_SalesGateCheck_GateLevel] CHECK ([GateLevel] IN (N'HOLD', N'DEPOSIT', N'CONTRACT')),
    CONSTRAINT [CK_lgl_SalesGateCheck_Status] CHECK ([Status] IN (N'PENDING', N'SATISFIED', N'NOT_APPLICABLE', N'REJECTED')),
    CONSTRAINT [CK_lgl_SalesGateCheck_1] CHECK (ConfirmedBy IS NULL OR ConfirmedBy <> PreparedBy),
    CONSTRAINT [CK_lgl_SalesGateCheck_2] CHECK (ConfirmedBy IS NULL OR Status <> 'PENDING'),
    CONSTRAINT [CK_lgl_SalesGateCheck_3] CHECK (Status = 'PENDING' OR (PreparedBy IS NOT NULL AND PreparedAt IS NOT NULL)),
    CONSTRAINT [CK_lgl_SalesGateCheck_4] CHECK (Status <> 'SATISFIED' OR LegalDocumentId IS NOT NULL),
    CONSTRAINT [CK_lgl_SalesGateCheck_5] CHECK (Status <> 'NOT_APPLICABLE' OR Note IS NOT NULL)
);
GO
IF OBJECT_ID(N'lgl.SalesGateDecision', N'U') IS NULL
CREATE TABLE [lgl].[SalesGateDecision] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_lgl_SalesGateDecision] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [SubdivisionId] bigint NOT NULL,
    [FromLevel] nvarchar(30) NOT NULL,
    [ToLevel] nvarchar(30) NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_lgl_SalesGateDecision_Status] DEFAULT ('PENDING_APPROVAL'),
    [RuleVersionId] bigint NULL,
    [ChecksSnapshotJson] nvarchar(max) NULL,
    [Reason] nvarchar(2000) NOT NULL,
    [DecidedBy] bigint NULL,
    [DecidedAt] datetime2(3) NULL,
    [DecisionComment] nvarchar(2000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_lgl_SalesGateDecision_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_lgl_SalesGateDecision_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_lgl_SalesGateDecision_FromLevel] CHECK ([FromLevel] IN (N'CLOSED', N'HOLD', N'DEPOSIT', N'CONTRACT')),
    CONSTRAINT [CK_lgl_SalesGateDecision_ToLevel] CHECK ([ToLevel] IN (N'CLOSED', N'HOLD', N'DEPOSIT', N'CONTRACT')),
    CONSTRAINT [CK_lgl_SalesGateDecision_Status] CHECK ([Status] IN (N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'CANCELLED')),
    CONSTRAINT [CK_lgl_SalesGateDecision_ChecksSnapshotJson_json] CHECK ([ChecksSnapshotJson] IS NULL OR ISJSON([ChecksSnapshotJson]) = 1),
    CONSTRAINT [CK_lgl_SalesGateDecision_1] CHECK (FromLevel <> ToLevel),
    CONSTRAINT [CK_lgl_SalesGateDecision_2] CHECK (DecidedBy IS NULL OR DecidedBy <> CreatedBy),
    CONSTRAINT [CK_lgl_SalesGateDecision_3] CHECK (Status = 'PENDING_APPROVAL' OR Status = 'CANCELLED' OR (DecidedBy IS NOT NULL AND DecidedAt IS NOT NULL))
);
GO
IF OBJECT_ID(N'prop.PropertyType', N'U') IS NULL
CREATE TABLE [prop].[PropertyType] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prop_PropertyType] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [TypeCode] nvarchar(50) NOT NULL,
    [TypeName] nvarchar(255) NOT NULL,
    [Category] nvarchar(30) NOT NULL,
    [IsResidential] bit NOT NULL,
    [DefaultAreaBasis] nvarchar(30) NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prop_PropertyType_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prop_PropertyType_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_prop_PropertyType_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prop_PropertyType_Category] CHECK ([Category] IN (N'APARTMENT', N'SHOPHOUSE', N'TOWNHOUSE', N'VILLA', N'LAND_PLOT', N'OFFICETEL', N'CONDOTEL', N'COMMERCIAL_UNIT', N'PARKING', N'OTHER')),
    CONSTRAINT [CK_prop_PropertyType_DefaultAreaBasis] CHECK ([DefaultAreaBasis] IN (N'NET', N'GROSS', N'LAND', N'FLOOR', N'LUMPSUM')),
    CONSTRAINT [CK_prop_PropertyType_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE'))
);
GO
IF OBJECT_ID(N'prop.Property', N'U') IS NULL
CREATE TABLE [prop].[Property] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prop_Property] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [PhaseId] bigint NULL,
    [SubdivisionId] bigint NOT NULL,
    [PropertyCode] nvarchar(50) NOT NULL,
    [PropertyTypeId] bigint NOT NULL,
    [FloorNo] nvarchar(10) NULL,
    [UnitNo] nvarchar(20) NULL,
    [Direction] nvarchar(30) NULL,
    [ViewDescription] nvarchar(255) NULL,
    [Bedrooms] smallint NULL,
    [Bathrooms] smallint NULL,
    [NetAreaM2] decimal(19,6) NULL,
    [GrossAreaM2] decimal(19,6) NULL,
    [LandAreaM2] decimal(19,6) NULL,
    [ConstructionAreaM2] decimal(19,6) NULL,
    [FloorAreaM2] decimal(19,6) NULL,
    [PriceAreaBasis] nvarchar(30) NOT NULL,
    [LandUseTerm] nvarchar(30) NULL,
    [LandUseExpiry] date NULL,
    [SalesStatus] nvarchar(50) NOT NULL CONSTRAINT [DF_prop_Property_SalesStatus] DEFAULT ('NOT_RELEASED'),
    [PaymentStatus] nvarchar(50) NOT NULL CONSTRAINT [DF_prop_Property_PaymentStatus] DEFAULT ('NONE'),
    [ConstructionStatus] nvarchar(50) NOT NULL CONSTRAINT [DF_prop_Property_ConstructionStatus] DEFAULT ('NOT_STARTED'),
    [HandoverStatus] nvarchar(50) NOT NULL CONSTRAINT [DF_prop_Property_HandoverStatus] DEFAULT ('NOT_PLANNED'),
    [LegalStatus] nvarchar(50) NOT NULL CONSTRAINT [DF_prop_Property_LegalStatus] DEFAULT ('DOSSIER_INCOMPLETE'),
    [OccupancyStatus] nvarchar(50) NOT NULL CONSTRAINT [DF_prop_Property_OccupancyStatus] DEFAULT ('NOT_IN_USE'),
    [WarrantyStatus] nvarchar(50) NOT NULL CONSTRAINT [DF_prop_Property_WarrantyStatus] DEFAULT ('NOT_STARTED'),
    [StatusVersion] int NOT NULL CONSTRAINT [DF_prop_Property_StatusVersion] DEFAULT (0),
    [SalesStatusAt] datetime2(3) NULL,
    [PaymentStatusAt] datetime2(3) NULL,
    [ConstructionStatusAt] datetime2(3) NULL,
    [HandoverStatusAt] datetime2(3) NULL,
    [LegalStatusAt] datetime2(3) NULL,
    [OccupancyStatusAt] datetime2(3) NULL,
    [WarrantyStatusAt] datetime2(3) NULL,
    [EligibilityFailed] bit NOT NULL CONSTRAINT [DF_prop_Property_EligibilityFailed] DEFAULT (0),
    [OpenDefectCount] int NOT NULL CONSTRAINT [DF_prop_Property_OpenDefectCount] DEFAULT (0),
    [OpenWarrantyRequestCount] int NOT NULL CONSTRAINT [DF_prop_Property_OpenWarrantyRequestCount] DEFAULT (0),
    [OpenComplaintCount] int NOT NULL CONSTRAINT [DF_prop_Property_OpenComplaintCount] DEFAULT (0),
    [ActualHandoverDate] date NULL,
    [HandoverAreaM2] decimal(19,6) NULL,
    [ActiveTransactionId] bigint NULL,
    [LockReason] nvarchar(500) NULL,
    [LockedBy] bigint NULL,
    [ForeignBuyerEligible] bit NOT NULL CONSTRAINT [DF_prop_Property_ForeignBuyerEligible] DEFAULT (1),
    [AttributesJson] nvarchar(max) NULL,
    [GeoJson] nvarchar(max) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prop_Property_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_prop_Property_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prop_Property_Direction] CHECK ([Direction] IN (N'N', N'S', N'E', N'W', N'NE', N'NW', N'SE', N'SW')),
    CONSTRAINT [CK_prop_Property_PriceAreaBasis] CHECK ([PriceAreaBasis] IN (N'NET', N'GROSS', N'LAND', N'FLOOR', N'LUMPSUM')),
    CONSTRAINT [CK_prop_Property_LandUseTerm] CHECK ([LandUseTerm] IN (N'LONG_TERM', N'FIXED_TERM')),
    CONSTRAINT [CK_prop_Property_AttributesJson_json] CHECK ([AttributesJson] IS NULL OR ISJSON([AttributesJson]) = 1),
    CONSTRAINT [CK_prop_Property_1] CHECK (SalesStatus IN ('NOT_RELEASED','READY_FOR_SALE','AVAILABLE','LOCKED','HOLD','BOOKED','DEPOSITED','CONTRACT_SIGNED','LIQUIDATING','CANCELLED')),
    CONSTRAINT [CK_prop_Property_2] CHECK (PaymentStatus IN ('NONE','ON_TRACK','AWAITING_PAYMENT','PARTIALLY_PAID','OVERDUE','FULLY_PAID','REFUND_PROCESSING','REFUNDED')),
    CONSTRAINT [CK_prop_Property_3] CHECK (ConstructionStatus IN ('NOT_STARTED','FOUNDATION','STRUCTURE','FINISHING','INTERNAL_INSPECTION','AWAITING_ACCEPTANCE','TECHNICALLY_ACCEPTED','HANDOVER_READY','NOT_HANDOVER_READY')),
    CONSTRAINT [CK_prop_Property_4] CHECK (HandoverStatus IN ('NOT_PLANNED','PENDING_ELIGIBILITY','ELIGIBLE','AWAITING_REGISTRATION','SCHEDULED','NOTIFIED','INSPECTING','MINUTES_DRAFTING','HANDED_OVER_WITH_DEFECTS','HANDED_OVER','REFUSED','POSTPONED','APPOINTMENT_CANCELLED')),
    CONSTRAINT [CK_prop_Property_5] CHECK (LegalStatus IN ('DOSSIER_INCOMPLETE','DOSSIER_IN_PROGRESS','DOSSIER_COMPLETE','CERTIFICATE_PROCESSING','CERTIFICATE_ISSUED','CERTIFICATE_DELIVERED')),
    CONSTRAINT [CK_prop_Property_6] CHECK (OccupancyStatus IN ('NOT_IN_USE','HANDED_OVER','IN_USE','LEASED')),
    CONSTRAINT [CK_prop_Property_7] CHECK (WarrantyStatus IN ('NOT_STARTED','UNDER_WARRANTY','WARRANTY_ENDED')),
    CONSTRAINT [CK_prop_Property_8] CHECK (SalesStatus NOT IN ('NOT_RELEASED','READY_FOR_SALE','AVAILABLE','LOCKED') OR (PaymentStatus = 'NONE' AND HandoverStatus = 'NOT_PLANNED' AND OccupancyStatus = 'NOT_IN_USE' AND WarrantyStatus = 'NOT_STARTED')),
    CONSTRAINT [CK_prop_Property_9] CHECK (HandoverStatus = 'NOT_PLANNED' OR SalesStatus IN ('CONTRACT_SIGNED','LIQUIDATING')),
    CONSTRAINT [CK_prop_Property_10] CHECK (OccupancyStatus = 'NOT_IN_USE' OR HandoverStatus IN ('HANDED_OVER','HANDED_OVER_WITH_DEFECTS')),
    CONSTRAINT [CK_prop_Property_11] CHECK (WarrantyStatus = 'NOT_STARTED' OR HandoverStatus IN ('HANDED_OVER','HANDED_OVER_WITH_DEFECTS')),
    CONSTRAINT [CK_prop_Property_12] CHECK (PriceAreaBasis = 'LUMPSUM' OR COALESCE(NetAreaM2, 0) > 0 OR COALESCE(GrossAreaM2, 0) > 0 OR COALESCE(LandAreaM2, 0) > 0 OR COALESCE(FloorAreaM2, 0) > 0),
    CONSTRAINT [CK_prop_Property_13] CHECK (NetAreaM2 IS NULL OR NetAreaM2 > 0),
    CONSTRAINT [CK_prop_Property_14] CHECK (GrossAreaM2 IS NULL OR GrossAreaM2 > 0),
    CONSTRAINT [CK_prop_Property_15] CHECK (LandAreaM2 IS NULL OR LandAreaM2 > 0),
    CONSTRAINT [CK_prop_Property_16] CHECK (ConstructionAreaM2 IS NULL OR ConstructionAreaM2 > 0),
    CONSTRAINT [CK_prop_Property_17] CHECK (FloorAreaM2 IS NULL OR FloorAreaM2 > 0),
    CONSTRAINT [CK_prop_Property_18] CHECK (Bedrooms IS NULL OR Bedrooms >= 0),
    CONSTRAINT [CK_prop_Property_19] CHECK (Bathrooms IS NULL OR Bathrooms >= 0),
    CONSTRAINT [CK_prop_Property_20] CHECK (StatusVersion >= 0),
    CONSTRAINT [CK_prop_Property_21] CHECK (OpenDefectCount >= 0),
    CONSTRAINT [CK_prop_Property_22] CHECK (OpenWarrantyRequestCount >= 0),
    CONSTRAINT [CK_prop_Property_23] CHECK (OpenComplaintCount >= 0),
    CONSTRAINT [CK_prop_Property_24] CHECK (SalesStatus <> 'LOCKED' OR LockReason IS NOT NULL),
    CONSTRAINT [CK_prop_Property_25] CHECK (LandUseTerm IS NULL OR LandUseTerm <> 'FIXED_TERM' OR LandUseExpiry IS NOT NULL)
);
GO
IF OBJECT_ID(N'prop.PriceList', N'U') IS NULL
CREATE TABLE [prop].[PriceList] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prop_PriceList] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [PriceListCode] nvarchar(50) NOT NULL,
    [PriceListName] nvarchar(255) NOT NULL,
    [SubdivisionId] bigint NULL,
    [CurrencyCode] nvarchar(3) NOT NULL CONSTRAINT [DF_prop_PriceList_CurrencyCode] DEFAULT ('VND'),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prop_PriceList_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prop_PriceList_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_prop_PriceList_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prop_PriceList_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE')),
    CONSTRAINT [CK_prop_PriceList_1] CHECK (CurrencyCode = 'VND')
);
GO
IF OBJECT_ID(N'prop.PriceListVersion', N'U') IS NULL
CREATE TABLE [prop].[PriceListVersion] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prop_PriceListVersion] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [PriceListId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [VersionNo] int NOT NULL,
    [EffectiveFrom] datetime2(3) NOT NULL,
    [EffectiveTo] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prop_PriceListVersion_Status] DEFAULT ('DRAFT'),
    [SubmittedBy] bigint NULL,
    [SubmittedAt] datetime2(3) NULL,
    [ApprovedBy] bigint NULL,
    [ApprovedAt] datetime2(3) NULL,
    [ActivatedAt] datetime2(3) NULL,
    [PricingNote] nvarchar(2000) NULL,
    [LineCount] int NOT NULL CONSTRAINT [DF_prop_PriceListVersion_LineCount] DEFAULT (0),
    [TotalValueExVat] decimal(19,4) NOT NULL CONSTRAINT [DF_prop_PriceListVersion_TotalValueExVat] DEFAULT (0),
    [TotalPrice] decimal(19,4) NOT NULL CONSTRAINT [DF_prop_PriceListVersion_TotalPrice] DEFAULT (0),
    [RuleVersionsJson] nvarchar(max) NULL,
    [CalculatedAt] datetime2(3) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prop_PriceListVersion_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_prop_PriceListVersion_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prop_PriceListVersion_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'ACTIVE', N'SUPERSEDED', N'REJECTED')),
    CONSTRAINT [CK_prop_PriceListVersion_RuleVersionsJson_json] CHECK ([RuleVersionsJson] IS NULL OR ISJSON([RuleVersionsJson]) = 1),
    CONSTRAINT [CK_prop_PriceListVersion_1] CHECK (VersionNo > 0),
    CONSTRAINT [CK_prop_PriceListVersion_2] CHECK (EffectiveTo IS NULL OR EffectiveTo > EffectiveFrom),
    CONSTRAINT [CK_prop_PriceListVersion_3] CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy),
    CONSTRAINT [CK_prop_PriceListVersion_4] CHECK (ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy),
    CONSTRAINT [CK_prop_PriceListVersion_5] CHECK (Status NOT IN ('APPROVED','ACTIVE','SUPERSEDED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)),
    CONSTRAINT [CK_prop_PriceListVersion_6] CHECK (Status <> 'ACTIVE' OR ActivatedAt IS NOT NULL),
    CONSTRAINT [CK_prop_PriceListVersion_7] CHECK (LineCount >= 0),
    CONSTRAINT [CK_prop_PriceListVersion_8] CHECK (TotalValueExVat >= 0),
    CONSTRAINT [CK_prop_PriceListVersion_9] CHECK (TotalPrice >= 0)
);
GO
IF OBJECT_ID(N'prop.PriceListLine', N'U') IS NULL
CREATE TABLE [prop].[PriceListLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prop_PriceListLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PriceListVersionId] bigint NOT NULL,
    [PropertyId] bigint NOT NULL,
    [UnitPriceExVat] decimal(19,4) NULL,
    [PriceExVat] decimal(19,4) NOT NULL,
    [LandValueDeductible] decimal(19,4) NOT NULL CONSTRAINT [DF_prop_PriceListLine_LandValueDeductible] DEFAULT (0),
    [VatBase] decimal(19,4) NOT NULL,
    [VatAmount] decimal(19,4) NOT NULL,
    [PriceIncVat] decimal(19,4) NOT NULL,
    [MaintenanceFee] decimal(19,4) NOT NULL CONSTRAINT [DF_prop_PriceListLine_MaintenanceFee] DEFAULT (0),
    [TotalPrice] decimal(19,4) NOT NULL,
    [FactorsJson] nvarchar(max) NULL,
    [Note] nvarchar(500) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prop_PriceListLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prop_PriceListLine_FactorsJson_json] CHECK ([FactorsJson] IS NULL OR ISJSON([FactorsJson]) = 1),
    CONSTRAINT [CK_prop_PriceListLine_1] CHECK (PriceExVat > 0),
    CONSTRAINT [CK_prop_PriceListLine_2] CHECK (UnitPriceExVat IS NULL OR UnitPriceExVat > 0),
    CONSTRAINT [CK_prop_PriceListLine_3] CHECK (LandValueDeductible >= 0),
    CONSTRAINT [CK_prop_PriceListLine_4] CHECK (LandValueDeductible <= PriceExVat),
    CONSTRAINT [CK_prop_PriceListLine_5] CHECK (VatBase = PriceExVat - LandValueDeductible),
    CONSTRAINT [CK_prop_PriceListLine_6] CHECK (VatAmount >= 0),
    CONSTRAINT [CK_prop_PriceListLine_7] CHECK (PriceIncVat = PriceExVat + VatAmount),
    CONSTRAINT [CK_prop_PriceListLine_8] CHECK (MaintenanceFee >= 0),
    CONSTRAINT [CK_prop_PriceListLine_9] CHECK (TotalPrice = PriceIncVat + MaintenanceFee)
);
GO
IF OBJECT_ID(N'prop.SalesPolicy', N'U') IS NULL
CREATE TABLE [prop].[SalesPolicy] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prop_SalesPolicy] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [PolicyCode] nvarchar(50) NOT NULL,
    [PolicyName] nvarchar(255) NOT NULL,
    [PolicyType] nvarchar(30) NOT NULL,
    [VersionNo] int NOT NULL,
    [EffectiveFrom] date NOT NULL,
    [EffectiveTo] date NULL,
    [Priority] int NOT NULL CONSTRAINT [DF_prop_SalesPolicy_Priority] DEFAULT (100),
    [Stackable] bit NOT NULL CONSTRAINT [DF_prop_SalesPolicy_Stackable] DEFAULT (0),
    [StackGroup] nvarchar(50) NULL,
    [ConditionJson] nvarchar(max) NOT NULL,
    [CalculationJson] nvarchar(max) NOT NULL,
    [MaxValuePct] decimal(9,4) NULL,
    [Description] nvarchar(2000) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prop_SalesPolicy_Status] DEFAULT ('DRAFT'),
    [SubmittedBy] bigint NULL,
    [SubmittedAt] datetime2(3) NULL,
    [ApprovedBy] bigint NULL,
    [ApprovedAt] datetime2(3) NULL,
    [RetiredBy] bigint NULL,
    [RetiredAt] datetime2(3) NULL,
    [RetireReason] nvarchar(1000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prop_SalesPolicy_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_prop_SalesPolicy_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prop_SalesPolicy_PolicyType] CHECK ([PolicyType] IN (N'DISCOUNT', N'GIFT', N'INTEREST_SUPPORT', N'LEASEBACK', N'PAYMENT_METHOD', N'LOYALTY', N'INTERNAL', N'OTHER')),
    CONSTRAINT [CK_prop_SalesPolicy_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'RETIRED', N'REJECTED')),
    CONSTRAINT [CK_prop_SalesPolicy_ConditionJson_json] CHECK (ISJSON([ConditionJson]) = 1),
    CONSTRAINT [CK_prop_SalesPolicy_CalculationJson_json] CHECK (ISJSON([CalculationJson]) = 1),
    CONSTRAINT [CK_prop_SalesPolicy_1] CHECK (VersionNo > 0),
    CONSTRAINT [CK_prop_SalesPolicy_2] CHECK (EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom),
    CONSTRAINT [CK_prop_SalesPolicy_3] CHECK (Priority BETWEEN 0 AND 10000),
    CONSTRAINT [CK_prop_SalesPolicy_4] CHECK (MaxValuePct IS NULL OR (MaxValuePct > 0 AND MaxValuePct <= 100)),
    CONSTRAINT [CK_prop_SalesPolicy_5] CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy),
    CONSTRAINT [CK_prop_SalesPolicy_6] CHECK (ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy),
    CONSTRAINT [CK_prop_SalesPolicy_7] CHECK (Status NOT IN ('APPROVED','RETIRED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL))
);
GO
IF OBJECT_ID(N'prop.PaymentPlanTemplate', N'U') IS NULL
CREATE TABLE [prop].[PaymentPlanTemplate] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prop_PaymentPlanTemplate] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [PlanCode] nvarchar(50) NOT NULL,
    [PlanName] nvarchar(255) NOT NULL,
    [PlanType] nvarchar(30) NOT NULL,
    [VersionNo] int NOT NULL,
    [EffectiveFrom] date NOT NULL,
    [EffectiveTo] date NULL,
    [Description] nvarchar(2000) NULL,
    [CapCheckJson] nvarchar(max) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prop_PaymentPlanTemplate_Status] DEFAULT ('DRAFT'),
    [SubmittedBy] bigint NULL,
    [SubmittedAt] datetime2(3) NULL,
    [ApprovedBy] bigint NULL,
    [ApprovedAt] datetime2(3) NULL,
    [RetiredBy] bigint NULL,
    [RetiredAt] datetime2(3) NULL,
    [RetireReason] nvarchar(1000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prop_PaymentPlanTemplate_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_prop_PaymentPlanTemplate_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prop_PaymentPlanTemplate_PlanType] CHECK ([PlanType] IN (N'STANDARD', N'FAST', N'BANK_LOAN', N'CUSTOM')),
    CONSTRAINT [CK_prop_PaymentPlanTemplate_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'RETIRED', N'REJECTED')),
    CONSTRAINT [CK_prop_PaymentPlanTemplate_CapCheckJson_json] CHECK ([CapCheckJson] IS NULL OR ISJSON([CapCheckJson]) = 1),
    CONSTRAINT [CK_prop_PaymentPlanTemplate_1] CHECK (VersionNo > 0),
    CONSTRAINT [CK_prop_PaymentPlanTemplate_2] CHECK (EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom),
    CONSTRAINT [CK_prop_PaymentPlanTemplate_3] CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy),
    CONSTRAINT [CK_prop_PaymentPlanTemplate_4] CHECK (ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy),
    CONSTRAINT [CK_prop_PaymentPlanTemplate_5] CHECK (Status NOT IN ('APPROVED','RETIRED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL))
);
GO
IF OBJECT_ID(N'prop.PaymentPlanTemplateLine', N'U') IS NULL
CREATE TABLE [prop].[PaymentPlanTemplateLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prop_PaymentPlanTemplateLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [TemplateId] bigint NOT NULL,
    [SeqNo] smallint NOT NULL,
    [LineName] nvarchar(255) NOT NULL,
    [TriggerType] nvarchar(30) NOT NULL,
    [DaysOffset] int NULL,
    [FixedDate] date NULL,
    [MilestoneCode] nvarchar(50) NULL,
    [BasisType] nvarchar(30) NOT NULL,
    [Pct] decimal(9,4) NULL,
    [Amount] decimal(19,4) NULL,
    [Component] nvarchar(30) NOT NULL CONSTRAINT [DF_prop_PaymentPlanTemplateLine_Component] DEFAULT ('PRINCIPAL'),
    [GraceDays] smallint NOT NULL CONSTRAINT [DF_prop_PaymentPlanTemplateLine_GraceDays] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prop_PaymentPlanTemplateLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prop_PaymentPlanTemplateLine_TriggerType] CHECK ([TriggerType] IN (N'ON_SIGNING', N'DAYS_AFTER_SIGNING', N'FIXED_DATE', N'MILESTONE', N'ON_HANDOVER', N'ON_CERTIFICATE')),
    CONSTRAINT [CK_prop_PaymentPlanTemplateLine_BasisType] CHECK ([BasisType] IN (N'PCT_OF_PRICE_EX_VAT', N'PCT_OF_PRICE_INC_VAT', N'FIXED_AMOUNT', N'MAINTENANCE_FEE', N'REMAINDER')),
    CONSTRAINT [CK_prop_PaymentPlanTemplateLine_Component] CHECK ([Component] IN (N'PRINCIPAL', N'MAINTENANCE_FEE', N'CERTIFICATE_FEE', N'OTHER')),
    CONSTRAINT [CK_prop_PaymentPlanTemplateLine_1] CHECK (SeqNo > 0),
    CONSTRAINT [CK_prop_PaymentPlanTemplateLine_2] CHECK (GraceDays >= 0),
    CONSTRAINT [CK_prop_PaymentPlanTemplateLine_3] CHECK (TriggerType <> 'DAYS_AFTER_SIGNING' OR (DaysOffset IS NOT NULL AND DaysOffset >= 0)),
    CONSTRAINT [CK_prop_PaymentPlanTemplateLine_4] CHECK (TriggerType <> 'FIXED_DATE' OR FixedDate IS NOT NULL),
    CONSTRAINT [CK_prop_PaymentPlanTemplateLine_5] CHECK (TriggerType <> 'MILESTONE' OR MilestoneCode IS NOT NULL),
    CONSTRAINT [CK_prop_PaymentPlanTemplateLine_6] CHECK (BasisType NOT IN ('PCT_OF_PRICE_EX_VAT','PCT_OF_PRICE_INC_VAT') OR (Pct IS NOT NULL AND Pct > 0 AND Pct <= 100)),
    CONSTRAINT [CK_prop_PaymentPlanTemplateLine_7] CHECK (BasisType <> 'FIXED_AMOUNT' OR (Amount IS NOT NULL AND Amount > 0)),
    CONSTRAINT [CK_prop_PaymentPlanTemplateLine_8] CHECK (BasisType <> 'MAINTENANCE_FEE' OR Component = 'MAINTENANCE_FEE'),
    CONSTRAINT [CK_prop_PaymentPlanTemplateLine_9] CHECK (BasisType <> 'REMAINDER' OR Component = 'PRINCIPAL')
);
GO
IF OBJECT_ID(N'prop.PropertyStatusDimension', N'U') IS NULL
CREATE TABLE [prop].[PropertyStatusDimension] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prop_PropertyStatusDimension] PRIMARY KEY CLUSTERED,
    [DimensionCode] nvarchar(50) NOT NULL,
    [Name] nvarchar(255) NOT NULL,
    [OwnerModule] nvarchar(50) NOT NULL,
    [ChangeMode] nvarchar(30) NOT NULL,
    [SortOrder] int NOT NULL,
    CONSTRAINT [CK_prop_PropertyStatusDimension_ChangeMode] CHECK ([ChangeMode] IN (N'COMMAND', N'DERIVED', N'EVENT', N'MIXED'))
);
GO
IF OBJECT_ID(N'prop.PropertyStatusCode', N'U') IS NULL
CREATE TABLE [prop].[PropertyStatusCode] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prop_PropertyStatusCode] PRIMARY KEY CLUSTERED,
    [DimensionCode] nvarchar(50) NOT NULL,
    [StatusCode] nvarchar(50) NOT NULL,
    [DefaultLabelVi] nvarchar(255) NOT NULL,
    [DefaultLabelEn] nvarchar(255) NOT NULL,
    [IsInitial] bit NOT NULL,
    [IsTerminal] bit NOT NULL,
    [SemanticGroup] nvarchar(50) NULL,
    [SortOrder] int NOT NULL
);
GO
IF OBJECT_ID(N'prop.PropertyStatusHistory', N'U') IS NULL
CREATE TABLE [prop].[PropertyStatusHistory] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prop_PropertyStatusHistory] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PropertyId] bigint NOT NULL,
    [DimensionCode] nvarchar(50) NOT NULL,
    [FromStatus] nvarchar(50) NOT NULL,
    [ToStatus] nvarchar(50) NOT NULL,
    [ChangeKind] nvarchar(30) NOT NULL CONSTRAINT [DF_prop_PropertyStatusHistory_ChangeKind] DEFAULT ('NORMAL'),
    [TriggerKind] nvarchar(30) NOT NULL,
    [SourceModule] nvarchar(50) NOT NULL,
    [SourceType] nvarchar(50) NULL,
    [SourceId] bigint NULL,
    [TransactionId] bigint NULL,
    [ReasonCode] nvarchar(50) NULL,
    [Reason] nvarchar(1000) NULL,
    [EffectiveAt] datetime2(3) NOT NULL,
    [ChangedBy] bigint NULL,
    [ChangedByType] nvarchar(30) NOT NULL,
    [ConfigVersionId] bigint NULL,
    [ConstraintWarningsJson] nvarchar(max) NULL,
    [CorrelationId] uniqueidentifier NOT NULL,
    [StatusVersion] int NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prop_PropertyStatusHistory_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_prop_PropertyStatusHistory_ChangeKind] CHECK ([ChangeKind] IN (N'NORMAL', N'CORRECTION', N'BULK', N'RERELEASE')),
    CONSTRAINT [CK_prop_PropertyStatusHistory_TriggerKind] CHECK ([TriggerKind] IN (N'COMMAND', N'EVENT', N'DERIVED', N'JOB')),
    CONSTRAINT [CK_prop_PropertyStatusHistory_ChangedByType] CHECK ([ChangedByType] IN (N'USER', N'SYSTEM', N'JOB', N'INTEGRATION')),
    CONSTRAINT [CK_prop_PropertyStatusHistory_ConstraintWarningsJson_json] CHECK ([ConstraintWarningsJson] IS NULL OR ISJSON([ConstraintWarningsJson]) = 1),
    CONSTRAINT [CK_prop_PropertyStatusHistory_1] CHECK (FromStatus <> ToStatus),
    CONSTRAINT [CK_prop_PropertyStatusHistory_2] CHECK (StatusVersion > 0)
);
GO
IF OBJECT_ID(N'crm.Customer', N'U') IS NULL
CREATE TABLE [crm].[Customer] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_Customer] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CustomerCode] nvarchar(50) NOT NULL,
    [CustomerType] nvarchar(30) NOT NULL,
    [FullName] nvarchar(255) NOT NULL,
    [FullNameNormalized] nvarchar(255) NOT NULL,
    [DateOfBirthEnc] varbinary(64) NULL,
    [Gender] nvarchar(30) NULL,
    [NationalityCode] nvarchar(2) NULL,
    [IsForeigner] bit NOT NULL CONSTRAINT [DF_crm_Customer_IsForeigner] DEFAULT (0),
    [TaxCode] nvarchar(20) NULL,
    [PartnerId] bigint NULL,
    [OwnerUserId] bigint NULL,
    [OwnerAgencyPartnerId] bigint NULL,
    [ProtectedUntil] datetime2(3) NULL,
    [SegmentCode] nvarchar(50) NULL,
    [SourceChannel] nvarchar(50) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_crm_Customer_Status] DEFAULT ('ACTIVE'),
    [MergedIntoCustomerId] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_Customer_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_crm_Customer_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_crm_Customer_CustomerType] CHECK ([CustomerType] IN (N'INDIVIDUAL', N'ORGANIZATION')),
    CONSTRAINT [CK_crm_Customer_Gender] CHECK ([Gender] IN (N'M', N'F', N'O')),
    CONSTRAINT [CK_crm_Customer_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE', N'MERGED', N'ANONYMIZED')),
    CONSTRAINT [CK_crm_Customer_1] CHECK (Status <> 'MERGED' OR MergedIntoCustomerId IS NOT NULL),
    CONSTRAINT [CK_crm_Customer_2] CHECK (MergedIntoCustomerId IS NULL OR MergedIntoCustomerId <> Id)
);
GO
IF OBJECT_ID(N'crm.CustomerIdentity', N'U') IS NULL
CREATE TABLE [crm].[CustomerIdentity] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_CustomerIdentity] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CustomerId] bigint NOT NULL,
    [IdType] nvarchar(30) NOT NULL,
    [IdNumberEnc] varbinary(128) NOT NULL,
    [IdNumberHash] varbinary(32) NOT NULL,
    [IdNumberMasked] nvarchar(30) NOT NULL,
    [IssuedDate] date NULL,
    [IssuedPlace] nvarchar(255) NULL,
    [ExpiryDate] date NULL,
    [IsPrimary] bit NOT NULL CONSTRAINT [DF_crm_CustomerIdentity_IsPrimary] DEFAULT (0),
    [VerifiedBy] bigint NULL,
    [VerifiedAt] datetime2(3) NULL,
    [DocumentId] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_CustomerIdentity_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_crm_CustomerIdentity_IdType] CHECK ([IdType] IN (N'CCCD', N'CMND', N'PASSPORT', N'BUSINESS_REG', N'OTHER')),
    CONSTRAINT [CK_crm_CustomerIdentity_1] CHECK (ExpiryDate IS NULL OR IssuedDate IS NULL OR ExpiryDate >= IssuedDate)
);
GO
IF OBJECT_ID(N'crm.CustomerContactPoint', N'U') IS NULL
CREATE TABLE [crm].[CustomerContactPoint] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_CustomerContactPoint] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CustomerId] bigint NOT NULL,
    [Channel] nvarchar(30) NOT NULL,
    [AddressType] nvarchar(30) NULL,
    [ValueEnc] varbinary(1024) NOT NULL,
    [ValueHash] varbinary(32) NOT NULL,
    [ValueMasked] nvarchar(255) NOT NULL,
    [IsPrimary] bit NOT NULL CONSTRAINT [DF_crm_CustomerContactPoint_IsPrimary] DEFAULT (0),
    [IsVerified] bit NOT NULL CONSTRAINT [DF_crm_CustomerContactPoint_IsVerified] DEFAULT (0),
    [IsActive] bit NOT NULL CONSTRAINT [DF_crm_CustomerContactPoint_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_CustomerContactPoint_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_crm_CustomerContactPoint_Channel] CHECK ([Channel] IN (N'PHONE', N'EMAIL', N'ZALO', N'ADDRESS')),
    CONSTRAINT [CK_crm_CustomerContactPoint_AddressType] CHECK ([AddressType] IN (N'PERMANENT', N'CONTACT', N'BILLING')),
    CONSTRAINT [CK_crm_CustomerContactPoint_1] CHECK (Channel = 'ADDRESS' OR AddressType IS NULL)
);
GO
IF OBJECT_ID(N'crm.CustomerProjectLink', N'U') IS NULL
CREATE TABLE [crm].[CustomerProjectLink] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_CustomerProjectLink] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CustomerId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [LinkReason] nvarchar(30) NOT NULL,
    [FirstLinkedAt] datetime2(3) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_CustomerProjectLink_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_crm_CustomerProjectLink_LinkReason] CHECK ([LinkReason] IN (N'LEAD', N'OPPORTUNITY', N'TRANSACTION', N'SERVICE', N'IMPORT'))
);
GO
IF OBJECT_ID(N'crm.CustomerEntityLink', N'U') IS NULL
CREATE TABLE [crm].[CustomerEntityLink] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_CustomerEntityLink] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CustomerId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [LinkReason] nvarchar(30) NOT NULL,
    [FirstLinkedAt] datetime2(3) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_CustomerEntityLink_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_crm_CustomerEntityLink_LinkReason] CHECK ([LinkReason] IN (N'LEAD', N'OPPORTUNITY', N'TRANSACTION', N'SERVICE', N'IMPORT'))
);
GO
IF OBJECT_ID(N'crm.Consent', N'U') IS NULL
CREATE TABLE [crm].[Consent] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_Consent] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CustomerId] bigint NOT NULL,
    [PurposeCode] nvarchar(50) NOT NULL,
    [PolicyVersion] nvarchar(20) NOT NULL,
    [Granted] bit NOT NULL,
    [Channel] nvarchar(30) NOT NULL,
    [EvidenceDocumentId] bigint NULL,
    [GrantedAt] datetime2(3) NOT NULL,
    [WithdrawnAt] datetime2(3) NULL,
    [WithdrawnChannel] nvarchar(50) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_Consent_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_crm_Consent_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_crm_Consent_Channel] CHECK ([Channel] IN (N'WEB_FORM', N'PAPER', N'APP', N'CALL_RECORDED', N'OTHER')),
    CONSTRAINT [CK_crm_Consent_1] CHECK (WithdrawnAt IS NULL OR WithdrawnAt >= GrantedAt),
    CONSTRAINT [CK_crm_Consent_2] CHECK (WithdrawnAt IS NULL OR WithdrawnChannel IS NOT NULL)
);
GO
IF OBJECT_ID(N'crm.Lead', N'U') IS NULL
CREATE TABLE [crm].[Lead] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_Lead] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [LeadCode] nvarchar(50) NOT NULL,
    [ProjectId] bigint NULL,
    [CustomerId] bigint NULL,
    [FullName] nvarchar(255) NOT NULL,
    [PhoneEnc] varbinary(256) NULL,
    [PhoneHash] varbinary(32) NULL,
    [PhoneMasked] nvarchar(30) NULL,
    [EmailEnc] varbinary(512) NULL,
    [EmailHash] varbinary(32) NULL,
    [EmailMasked] nvarchar(255) NULL,
    [FirstContactDueAt] datetime2(3) NULL,
    [FirstContactedAt] datetime2(3) NULL,
    [SourceChannel] nvarchar(30) NOT NULL,
    [CampaignId] bigint NULL,
    [AgencyPartnerId] bigint NULL,
    [UtmJson] nvarchar(max) NULL,
    [InterestJson] nvarchar(max) NULL,
    [Score] int NULL,
    [ScoreModelVersion] nvarchar(20) NULL,
    [AssignedUserId] bigint NULL,
    [AssignedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_crm_Lead_Status] DEFAULT ('NEW'),
    [StatusReason] nvarchar(1000) NULL,
    [DuplicateOfLeadId] bigint NULL,
    [ExternalSource] nvarchar(50) NULL,
    [ExternalRef] nvarchar(200) NULL,
    [Note] nvarchar(2000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_Lead_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_crm_Lead_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_crm_Lead_SourceChannel] CHECK ([SourceChannel] IN (N'WEBSITE', N'FACEBOOK', N'ZALO', N'GOOGLE', N'TIKTOK', N'EVENT', N'REFERRAL', N'AGENCY', N'WALK_IN', N'HOTLINE', N'IMPORT', N'OTHER')),
    CONSTRAINT [CK_crm_Lead_Status] CHECK ([Status] IN (N'NEW', N'CONTACTING', N'QUALIFIED', N'UNQUALIFIED', N'CONVERTED', N'DUPLICATE', N'LOST')),
    CONSTRAINT [CK_crm_Lead_UtmJson_json] CHECK ([UtmJson] IS NULL OR ISJSON([UtmJson]) = 1),
    CONSTRAINT [CK_crm_Lead_InterestJson_json] CHECK ([InterestJson] IS NULL OR ISJSON([InterestJson]) = 1),
    CONSTRAINT [CK_crm_Lead_1] CHECK ((PhoneEnc IS NULL AND PhoneHash IS NULL AND PhoneMasked IS NULL) OR (PhoneEnc IS NOT NULL AND PhoneHash IS NOT NULL AND PhoneMasked IS NOT NULL)),
    CONSTRAINT [CK_crm_Lead_2] CHECK ((EmailEnc IS NULL AND EmailHash IS NULL AND EmailMasked IS NULL) OR (EmailEnc IS NOT NULL AND EmailHash IS NOT NULL AND EmailMasked IS NOT NULL)),
    CONSTRAINT [CK_crm_Lead_3] CHECK (Status <> 'DUPLICATE' OR DuplicateOfLeadId IS NOT NULL),
    CONSTRAINT [CK_crm_Lead_4] CHECK (Status <> 'CONVERTED' OR CustomerId IS NOT NULL),
    CONSTRAINT [CK_crm_Lead_5] CHECK (Status NOT IN ('UNQUALIFIED','LOST') OR StatusReason IS NOT NULL),
    CONSTRAINT [CK_crm_Lead_6] CHECK (DuplicateOfLeadId IS NULL OR DuplicateOfLeadId <> Id),
    CONSTRAINT [CK_crm_Lead_7] CHECK ((ExternalSource IS NULL AND ExternalRef IS NULL) OR (ExternalSource IS NOT NULL AND ExternalRef IS NOT NULL))
);
GO
IF OBJECT_ID(N'crm.Opportunity', N'U') IS NULL
CREATE TABLE [crm].[Opportunity] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_Opportunity] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [OpportunityCode] nvarchar(50) NOT NULL,
    [CustomerId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [LeadId] bigint NULL,
    [OwnerUserId] bigint NOT NULL,
    [AgencyPartnerId] bigint NULL,
    [Stage] nvarchar(30) NOT NULL CONSTRAINT [DF_crm_Opportunity_Stage] DEFAULT ('NEW'),
    [ExpectedValue] decimal(19,4) NULL,
    [ExpectedCloseDate] date NULL,
    [LostReasonCode] nvarchar(50) NULL,
    [TransactionId] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_Opportunity_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_crm_Opportunity_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_crm_Opportunity_Stage] CHECK ([Stage] IN (N'NEW', N'NEEDS_IDENTIFIED', N'SITE_VISIT', N'NEGOTIATION', N'HOLD', N'DEPOSIT', N'WON', N'LOST')),
    CONSTRAINT [CK_crm_Opportunity_1] CHECK (ExpectedValue IS NULL OR ExpectedValue >= 0),
    CONSTRAINT [CK_crm_Opportunity_2] CHECK (Stage <> 'LOST' OR LostReasonCode IS NOT NULL)
);
GO
IF OBJECT_ID(N'crm.Activity', N'U') IS NULL
CREATE TABLE [crm].[Activity] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_Activity] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [LegalEntityId] bigint NOT NULL,
    [CustomerId] bigint NULL,
    [LeadId] bigint NULL,
    [OpportunityId] bigint NULL,
    [ActivityType] nvarchar(30) NOT NULL,
    [Subject] nvarchar(255) NOT NULL,
    [Content] nvarchar(max) NULL,
    [DueAt] datetime2(3) NULL,
    [DoneAt] datetime2(3) NULL,
    [OwnerUserId] bigint NOT NULL,
    [OutcomeCode] nvarchar(50) NULL,
    [Source] nvarchar(30) NOT NULL CONSTRAINT [DF_crm_Activity_Source] DEFAULT ('USER'),
    [AiProposalId] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_Activity_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_crm_Activity_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_crm_Activity_ActivityType] CHECK ([ActivityType] IN (N'CALL', N'MEETING', N'SITE_VISIT', N'ZALO', N'EMAIL', N'SMS', N'NOTE', N'TASK')),
    CONSTRAINT [CK_crm_Activity_Source] CHECK ([Source] IN (N'USER', N'SYSTEM', N'AI_PROPOSAL')),
    CONSTRAINT [CK_crm_Activity_1] CHECK (CustomerId IS NOT NULL OR LeadId IS NOT NULL OR OpportunityId IS NOT NULL)
);
GO
IF OBJECT_ID(N'crm.PiiReveal', N'U') IS NULL
CREATE TABLE [crm].[PiiReveal] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_PiiReveal] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CustomerId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [Items] nvarchar(500) NOT NULL,
    [Reason] nvarchar(1000) NOT NULL,
    [TraceId] nvarchar(64) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_PiiReveal_CreatedAt] DEFAULT (sysutcdatetime())
);
GO
IF OBJECT_ID(N'crm.DuplicateCandidate', N'U') IS NULL
CREATE TABLE [crm].[DuplicateCandidate] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_DuplicateCandidate] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [EntityType] nvarchar(30) NOT NULL,
    [LeftId] bigint NOT NULL,
    [RightId] bigint NOT NULL,
    [MatchKeys] nvarchar(200) NOT NULL,
    [Score] decimal(9,4) NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_crm_DuplicateCandidate_Status] DEFAULT ('OPEN'),
    [ResolvedBy] bigint NULL,
    [ResolvedAt] datetime2(3) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_DuplicateCandidate_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_crm_DuplicateCandidate_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_crm_DuplicateCandidate_EntityType] CHECK ([EntityType] IN (N'LEAD', N'CUSTOMER')),
    CONSTRAINT [CK_crm_DuplicateCandidate_Status] CHECK ([Status] IN (N'OPEN', N'MERGED', N'DISMISSED')),
    CONSTRAINT [CK_crm_DuplicateCandidate_1] CHECK (LeftId < RightId),
    CONSTRAINT [CK_crm_DuplicateCandidate_2] CHECK (Score >= 0 AND Score <= 100)
);
GO
