-- =============================================================================
-- LANDBASE – V176 Customer protection (LD-006, LC-0504; hand-written)
-- crm.CustomerProtection: who a customer is protected for (sales person or agency), from / to, source and status, created under
-- CRM_PROTECTION_POLICY. The table, its RLS predicates and its filtered unique index (one ACTIVE row per customer) come from the model
-- (V002–V004); this file only adds the runtime guard: rows are never deleted, and the customer, the protected owner, the start, the source
-- and the policy snapshot of a row never change (a transfer ends the row and opens a new one; only ToAt – extension –, Status, EndedAt and
-- EndReason are updated).
-- Data-preserving: no existing table or row is altered.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- crm: SELECT / INSERT / UPDATE on the schema already granted (V108).
DENY DELETE ON OBJECT::crm.CustomerProtection TO landbase_runtime;
DENY UPDATE ON OBJECT::crm.CustomerProtection (TenantId, CustomerId, LegalEntityId, ProtectionScope, OwnerUserId, AgencyPartnerId, FromAt, Source,
    ProtectionDays, ExtendOnActivity, RuleVersionId, CreatedAt, CreatedBy) TO landbase_runtime;
GO
