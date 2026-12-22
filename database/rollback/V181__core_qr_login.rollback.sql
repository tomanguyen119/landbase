-- =============================================================================
-- LANDBASE – rollback of V181 QR sign-in (ADR-128). Run by the DBA with the migrator account, only together with a rollback of the application
-- version that offers "Mã QR" on the sign-in screen (the older version never reads the table).
-- The rows are short-lived sign-in requests (2 minutes); the sign-ins they produced are ordinary core.UserSession rows and are kept, as is the
-- audit trail (core.AuditLog QR_LOGIN_*). Export core.QrLoginRequest first if the request history must be kept for an investigation.
-- =============================================================================
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'core.QrLoginRequest', N'U') IS NOT NULL
    DROP TABLE core.QrLoginRequest;          -- also drops its constraints, indexes and the DENY DELETE
DELETE FROM sec.RlsExemption WHERE TableName = N'core.QrLoginRequest';
COMMIT;
GO

DELETE FROM dbo.SchemaVersion WHERE Version = 181;   -- lets the migrator apply V181 again later
GO
