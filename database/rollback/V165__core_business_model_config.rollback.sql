-- =============================================================================
-- LANDBASE – rollback of V165 Enterprise business configuration (ADR-112). Run by the DBA with the migrator account, only together with a
-- rollback of the application version that uses it.
-- Data preserving: the three tables (generated in the baseline V002–V004) and their rows are KEPT – the old application version never reads
-- them, so keeping them is harmless and the history of who changed what stays available for audit. Only the guards added by V165 are removed.
-- To remove the tables as well, export core.BusinessConfigChange first and get written approval (database/README.md rule 5).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'core.TR_BusinessProfile_Version', N'TR') IS NOT NULL DROP TRIGGER core.TR_BusinessProfile_Version;   -- SQL Server 2014 safe
GO

REVOKE DELETE, UPDATE ON OBJECT::core.BusinessConfigChange TO landbase_runtime;
REVOKE DELETE ON OBJECT::core.BusinessProfile TO landbase_runtime;
REVOKE DELETE ON OBJECT::core.BusinessModuleSetting TO landbase_runtime;
REVOKE UPDATE ON OBJECT::core.BusinessProfile (TenantId, ScopeLegalEntityId, CreatedAt, CreatedBy) TO landbase_runtime;
REVOKE UPDATE ON OBJECT::core.BusinessModuleSetting (TenantId, ModuleKey, CreatedAt, CreatedBy) TO landbase_runtime;
GO

DELETE FROM dbo.SchemaVersion WHERE Version = 165;   -- lets the migrator apply V165 again later
GO
