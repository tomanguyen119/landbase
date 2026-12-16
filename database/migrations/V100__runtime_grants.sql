-- =============================================================================
-- LANDBASE – V100 runtime least privilege (hand-written; ported from ConBase V027)
-- landbase_runtime : API + Worker logins – data access only, no DDL
-- landbase_system  : Worker login only – allows the cross-tenant RLS bypass together with SESSION_CONTEXT IsSystem = 1
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::core TO landbase_runtime;
GRANT SELECT ON SCHEMA::sec TO landbase_runtime;
GRANT EXECUTE ON SCHEMA::core TO landbase_runtime;
GO
DENY INSERT, UPDATE, DELETE ON OBJECT::dbo.SchemaVersion TO landbase_runtime;
DENY INSERT, UPDATE, DELETE ON SCHEMA::sec TO landbase_runtime;
-- append-only logs
DENY UPDATE, DELETE ON OBJECT::core.AuditLog TO landbase_runtime;
DENY UPDATE, DELETE ON OBJECT::core.BusinessRuleEvaluation TO landbase_runtime;
-- rule definitions are registered by code at start-up (insert/update), never deleted
DENY DELETE ON OBJECT::core.BusinessRuleDefinition TO landbase_runtime;
DENY DELETE ON OBJECT::core.BusinessRuleVersion TO landbase_runtime;
GO
