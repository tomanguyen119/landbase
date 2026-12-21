-- =============================================================================
-- LANDBASE – rollback of V169 (ADR-116). Removes only the runtime guard of crm.OpportunityInterest.
-- The table itself belongs to the generated baseline (V002–V004, from database/model): to roll the feature back, remove the table from the
-- model and regenerate; existing rows must first be exported (they are business evidence of what the customer considered) – never dropped blind.
-- =============================================================================
REVOKE DELETE ON OBJECT::crm.OpportunityInterest TO landbase_runtime;
REVOKE UPDATE ON OBJECT::crm.OpportunityInterest (TenantId, LegalEntityId, OpportunityId, PropertyId, CreatedAt, CreatedBy) TO landbase_runtime;
GO

DELETE FROM dbo.SchemaVersion WHERE Version = 169;   -- lets the migrator apply V169 again later
GO
