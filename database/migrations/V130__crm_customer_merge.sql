-- =============================================================================
-- LANDBASE – V130 CRM: customer merge log is append-only (hand-written; ADR-061)
-- A merge only retires a duplicate customer record (Status MERGED, MergedIntoCustomerId); nothing is moved or deleted, so the log is never edited.
-- =============================================================================
DENY DELETE ON OBJECT::crm.CustomerMerge TO landbase_runtime;
DENY UPDATE ON OBJECT::crm.CustomerMerge TO landbase_runtime;
GO
