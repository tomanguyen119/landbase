-- =============================================================================
-- LANDBASE – rollback of V175 (ADR-122, LD-014) – run by a DBA, after a backup, together with a rollback of the application version that uses it.
-- Data-preserving: removes only what V175 added – the trigger and the denies of the runtime account. lgl.LegalHold and lgl.LegalHoldEvent belong
-- to the generated baseline (V002–V004) and are KEPT with their rows (a legal hold and its history are legal evidence). V175 can then be applied
-- again. To remove the tables for good, take them out of database/model, export the rows first and get written approval (database/README.md rule 5).
-- Target: SQL Server 2016+ (native RLS). On SQL Server 2014 the database is rolled back by restoring the pre-deploy backup
-- (deploy/windows-iis/HUONG-DAN-CAI-DAT-WS2016-SQL2014.md, "CSDL").
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'lgl.TR_LegalHold_Write', N'TR') IS NOT NULL DROP TRIGGER lgl.TR_LegalHold_Write;
GO
REVOKE DELETE ON OBJECT::lgl.LegalHold FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::lgl.LegalHold (TenantId, LegalEntityId, ProjectId, PropertyId, TransactionId, CreatedAt, CreatedBy) FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::lgl.LegalHoldEvent FROM landbase_runtime;
REVOKE DELETE ON OBJECT::lgl.LegalHoldEvent FROM landbase_runtime;
GO
DELETE FROM dbo.SchemaVersion WHERE Version = 175;   -- lets the migrator apply V175 again later
GO
