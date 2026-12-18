-- =============================================================================
-- LANDBASE – V141 Reporting: dynamic dashboards (hand-written; ADR-077)
-- rpt.Dashboard / rpt.DashboardWidget / rpt.DashboardHome are generated in V002 with tenant RLS. Dashboards are soft-deleted by their owner;
-- widgets are replaced as a whole when the owner saves the layout (DELETE + INSERT of the dashboard's lines); the home choice is one row per
-- user, replaced or removed by that user. Widget data is read through the existing rpt.vw_* views (V117, V128) – nothing new to read.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT INSERT, UPDATE ON OBJECT::rpt.Dashboard TO landbase_runtime;
GRANT INSERT, DELETE ON OBJECT::rpt.DashboardWidget TO landbase_runtime; -- the layout is saved as a whole (owner only)
GRANT INSERT, UPDATE, DELETE ON OBJECT::rpt.DashboardHome TO landbase_runtime; -- a personal preference, not business data
GO
