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
