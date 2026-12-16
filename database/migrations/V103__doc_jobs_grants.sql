-- =============================================================================
-- LANDBASE – V103 documents + background jobs: runtime grants (hand-written, same principles as V100)
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
GRANT SELECT, INSERT, UPDATE ON SCHEMA::doc TO landbase_runtime;
GO
-- A file version is evidence (contract scans, legal papers, identity documents): append-only, never deleted. A document is archived by status.
DENY UPDATE, DELETE ON OBJECT::doc.DocumentVersion TO landbase_runtime;
DENY DELETE ON SCHEMA::doc TO landbase_runtime;
GO
-- Hangfire job storage (ADR-009). The schema is created here and its objects are installed by LandBase.Migrator with the schema-owner
-- account (Hangfire never creates tables at run time). Only the Worker login (landbase_system) can use it: the API does not run jobs.
IF SCHEMA_ID(N'hangfire') IS NULL EXEC(N'CREATE SCHEMA [hangfire] AUTHORIZATION dbo');
GO
GRANT SELECT, INSERT, UPDATE, DELETE, EXECUTE ON SCHEMA::hangfire TO landbase_system;
-- No DENY for landbase_runtime: the Worker user is in both roles and a DENY would win over this GRANT. The API user simply has no grant.
GO
