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
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_RoleAssignment_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_RoleAssignment_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_RoleAssignment_ScopeJson_json] CHECK (ISJSON([ScopeJson]) = 1),
    CONSTRAINT [CK_core_RoleAssignment_1] CHECK (ValidTo IS NULL OR ValidFrom IS NULL OR ValidTo >= ValidFrom)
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
