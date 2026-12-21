-- =============================================================================
-- LANDBASE – V177 Business Rule Engine evaluation log (core; hand-written; LD-060, ADR-123)
-- Table comes from the model (V002–V004): core.RuleEngineEvaluation (RLS by tenant). One row per evaluation of an extension point (Mode LIVE)
-- and per simulation of a rule set version (Mode SIMULATION – the gate "no submit / approval without a simulation" reads it).
-- Guard below the application: the log is append-only (never updated, never deleted) – it is the evidence of which rule set version decided what.
-- Nothing is seeded and no existing table is altered (rule sets are ordinary core.BusinessRuleVersion rows of definitions BRE.*).
-- Rollback: database/rollback/V177__core_rule_engine_evaluation.rollback.sql
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY UPDATE, DELETE ON OBJECT::core.RuleEngineEvaluation TO landbase_runtime;
GO
