-- =============================================================================
-- LANDBASE – V163 AI evaluation runs and numeric grounding (hand-written; ADR-100)
-- Tables / columns come from the model (V002–V004): ai.EvalRun, ai.EvalResult, ai.Message.UngroundedNumbersJson and the grounding statuses
-- NOT_APPLICABLE / GROUNDED / PARTIAL / UNGROUNDED. Row-level security by tenant is generated with them (V004).
-- Here: evaluation runs and their case results are evidence of AI quality at a point in time – append-only for the runtime login, like
-- ai.Message / ai.UsageLog (V104). The schema grant SELECT, INSERT, UPDATE ON SCHEMA::ai (V104) gives INSERT.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DENY UPDATE, DELETE ON OBJECT::ai.EvalRun TO landbase_runtime;
DENY UPDATE, DELETE ON OBJECT::ai.EvalResult TO landbase_runtime;
GO
