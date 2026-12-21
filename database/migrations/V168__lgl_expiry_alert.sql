-- =============================================================================
-- LANDBASE – V168 Legal compliance (hand-written; ADR-115)
-- lgl.LegalExpiryAlert: one row per legal document and expiry milestone (D90/D30/D7…/EXPIRED) written by the Worker job lgl-expiry-alert in
-- the same transaction as the in-app notification, so a milestone is announced once. The table comes from the model (V002–V004); this file
-- only makes it append-only for the runtime login. No existing data is touched (new table, nothing to back-fill).
-- Rollback: database/rollback/V168__lgl_expiry_alert.rollback.sql
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- SELECT / INSERT / UPDATE on the schema are already granted (V106). The alert log is evidence: never changed, never removed.
DENY UPDATE ON OBJECT::lgl.LegalExpiryAlert TO landbase_runtime;
DENY DELETE ON OBJECT::lgl.LegalExpiryAlert TO landbase_runtime;
GO
