-- =============================================================================
-- LANDBASE – V131 Reporting: BI Report Studio slice 1 (hand-written; ADR-073)
-- The datasets are declared in code over the existing rpt.vw_* views (V117, V128): nothing new to read. The runtime may write only the saved
-- report definitions (rpt.SavedReport, generated in V002 with tenant RLS); no DELETE – reports are soft-deleted by their owner.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT INSERT, UPDATE ON OBJECT::rpt.SavedReport TO landbase_runtime;
GO
