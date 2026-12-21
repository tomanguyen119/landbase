-- =============================================================================
-- LANDBASE – rollback of V176 (LD-006). Removes only the runtime guard of crm.CustomerProtection.
-- The table itself belongs to the generated baseline (V002–V004, from database/model): to roll the feature back, remove the table from the
-- model and regenerate; existing rows must first be exported (they are the evidence of who a customer was protected for, used in commission
-- disputes) – never dropped blind. Without a CRM_PROTECTION_POLICY row (scope NONE) no protection row is written, so switching the policy off is
-- the business rollback and needs no script.
-- =============================================================================
REVOKE DELETE ON OBJECT::crm.CustomerProtection TO landbase_runtime;
REVOKE UPDATE ON OBJECT::crm.CustomerProtection (TenantId, CustomerId, LegalEntityId, ProtectionScope, OwnerUserId, AgencyPartnerId, FromAt, Source,
    ProtectionDays, ExtendOnActivity, RuleVersionId, CreatedAt, CreatedBy) TO landbase_runtime;
GO

DELETE FROM dbo.SchemaVersion WHERE Version = 176;   -- lets the migrator apply V176 again later
GO
