-- =============================================================================
-- LANDBASE – V181 QR sign-in: a computer is signed in by approving on a phone that is already signed in (hand-written, ADR-128)
-- core.QrLoginRequest holds one request of the sign-in screen "Mã QR". Nothing secret is stored in clear:
--   CodeHash  = SHA-256 of the one-time code inside the QR (the phone presents it);
--   PollHash  = SHA-256 of the separate poll secret that only the requesting browser holds (it alone collects the new session).
-- The request belongs to no tenant until a signed-in user approves it (ApprovedTenantId), so it is read before the tenant is known, exactly like
-- core.UserSession: no TenantId column, no row-level security, read and written only by Platform.Identity (AuthService), documented in
-- sec.RlsExemption below. Every state change is a conditional UPDATE in AuthService (PENDING → SCANNED → APPROVED → CONSUMED, or REJECTED /
-- EXPIRED / CANCELLED), so two polls, two phones or a replayed secret can never sign in twice.
-- SQL Server 2014 compatible (ADR-106): plain CREATE TABLE / INDEX, guarded so the script is idempotent; no table of the baseline is altered.
-- Rollback: database/rollback/V181__core_qr_login.rollback.sql
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'core.QrLoginRequest', N'U') IS NULL
CREATE TABLE core.QrLoginRequest (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_core_QrLoginRequest PRIMARY KEY CLUSTERED,
    CodeHash varbinary(32) NOT NULL,                 -- SHA-256 of the code in the QR
    PollHash varbinary(32) NOT NULL,                 -- SHA-256 of the poll secret (requesting browser only, never displayed)
    MatchNumber tinyint NOT NULL,                    -- number shown on the computer; the phone must pick it among three
    Status nvarchar(12) NOT NULL CONSTRAINT DF_core_QrLoginRequest_Status DEFAULT (N'PENDING'),
    TenantCode nvarchar(50) NULL,                    -- tenant of the sign-in link (Auth:DefaultTenantCode) or typed; the approver must belong to it
    RequestIp nvarchar(64) NULL,
    RequestUserAgent nvarchar(300) NULL,
    ScanCount int NOT NULL CONSTRAINT DF_core_QrLoginRequest_ScanCount DEFAULT (0),
    ScannedByUserId bigint NULL,                     -- first scanner wins: the request is bound to this account
    ScannedAt datetime2(3) NULL,
    ApprovedByUserId bigint NULL,
    ApprovedTenantId bigint NULL,                    -- the new session belongs to the approver's tenant
    ApproverSessionId bigint NULL,                   -- the phone's session; it must still be active when the computer collects
    ApprovedAt datetime2(3) NULL,
    RejectedAt datetime2(3) NULL,
    ConsumedAt datetime2(3) NULL,
    IssuedSessionId bigint NULL,                     -- the computer's new core.UserSession (set in the transaction that consumes the request)
    ExpiresAt datetime2(3) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_core_QrLoginRequest_CreatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_core_QrLoginRequest_UpdatedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_core_QrLoginRequest_Code UNIQUE (CodeHash),
    CONSTRAINT UQ_core_QrLoginRequest_Poll UNIQUE (PollHash),
    CONSTRAINT FK_core_QrLoginRequest_Scanner FOREIGN KEY (ScannedByUserId) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_core_QrLoginRequest_Approver FOREIGN KEY (ApprovedByUserId) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_core_QrLoginRequest_Tenant FOREIGN KEY (ApprovedTenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_core_QrLoginRequest_ApproverSession FOREIGN KEY (ApproverSessionId) REFERENCES core.UserSession (Id),
    CONSTRAINT FK_core_QrLoginRequest_IssuedSession FOREIGN KEY (IssuedSessionId) REFERENCES core.UserSession (Id),
    CONSTRAINT CK_core_QrLoginRequest_Status CHECK (Status IN (N'PENDING', N'SCANNED', N'APPROVED', N'REJECTED', N'EXPIRED', N'CONSUMED', N'CANCELLED')),
    CONSTRAINT CK_core_QrLoginRequest_Match CHECK (MatchNumber BETWEEN 10 AND 99),
    CONSTRAINT CK_core_QrLoginRequest_Approved CHECK (Status NOT IN (N'APPROVED', N'CONSUMED')
        OR (ApprovedByUserId IS NOT NULL AND ApprovedTenantId IS NOT NULL AND ApproverSessionId IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_QrLoginRequest_Scanner' AND object_id = OBJECT_ID(N'core.QrLoginRequest'))
    CREATE NONCLUSTERED INDEX IX_core_QrLoginRequest_Scanner ON core.QrLoginRequest (ScannedByUserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_QrLoginRequest_Approver' AND object_id = OBJECT_ID(N'core.QrLoginRequest'))
    CREATE NONCLUSTERED INDEX IX_core_QrLoginRequest_Approver ON core.QrLoginRequest (ApprovedByUserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_QrLoginRequest_Tenant' AND object_id = OBJECT_ID(N'core.QrLoginRequest'))
    CREATE NONCLUSTERED INDEX IX_core_QrLoginRequest_Tenant ON core.QrLoginRequest (ApprovedTenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_QrLoginRequest_Created' AND object_id = OBJECT_ID(N'core.QrLoginRequest'))
    CREATE NONCLUSTERED INDEX IX_core_QrLoginRequest_Created ON core.QrLoginRequest (CreatedAt);
GO

-- Same documented exemption as the other sign-in tables (read before the tenant is known; only Platform.Identity queries it).
IF NOT EXISTS (SELECT 1 FROM sec.RlsExemption WHERE TableName = N'core.QrLoginRequest')
    INSERT sec.RlsExemption (TableName, Reason)
    VALUES (N'core.QrLoginRequest', N'Yêu cầu đăng nhập QR được tra cứu bằng băm mã trước khi biết tenant; không có cột TenantId, tenant là của người duyệt (ApprovedTenantId); chỉ Platform.Identity truy vấn (ADR-128)');
GO

-- The runtime account reads, creates and updates requests (schema grant of V100); a request is never deleted by the application.
DENY DELETE ON OBJECT::core.QrLoginRequest TO landbase_runtime;
GO
