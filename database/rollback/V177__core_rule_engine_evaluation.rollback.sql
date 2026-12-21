-- =============================================================================
-- LANDBASE – rollback of V177 Business Rule Engine evaluation log (LD-060, ADR-123). Run by the DBA with the migrator account, only together with
-- a rollback of the application version that uses it.
-- Data preserving: core.RuleEngineEvaluation (generated in the baseline V002–V004) and its rows are KEPT – the old application version never reads
-- it, and the evidence of past rule decisions stays available for audit. Only the guard added by V177 is removed.
-- To remove the table as well, export it first and get written approval (database/README.md rule 5).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

REVOKE UPDATE, DELETE ON OBJECT::core.RuleEngineEvaluation TO landbase_runtime;
GO

DELETE FROM dbo.SchemaVersion WHERE Version = 177;   -- lets the migrator apply V177 again later
GO
