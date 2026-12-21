-- =============================================================================
-- LANDBASE – V169 Sales & CRM audit (A05, hand-written; ADR-116)
-- crm.OpportunityInterest: the products a customer considers inside one opportunity (shortlist); the table comes from the model (V002–V004),
-- this file only adds the runtime guard: rows are never deleted (removal = IsDeleted 1), the opportunity / property of a row never change.
-- Data-preserving: no existing table or row is altered.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- crm: SELECT / INSERT / UPDATE on the schema already granted (V108).
DENY DELETE ON OBJECT::crm.OpportunityInterest TO landbase_runtime;
DENY UPDATE ON OBJECT::crm.OpportunityInterest (TenantId, LegalEntityId, OpportunityId, PropertyId, CreatedAt, CreatedBy) TO landbase_runtime;
GO
