-- =============================================================================
-- LANDBASE – V165 Enterprise business configuration (core; hand-written; ADR-112, audit agent A01)
-- Tables come from the model (V002–V004): core.BusinessProfile, core.BusinessModuleSetting, core.BusinessConfigChange (RLS by tenant).
-- Guards below the application:
--   * the change history is append-only (never updated, never deleted) – it is the "who / when / before / after / why" of every change;
--   * profiles and module settings are never hard-deleted and their identity columns never change (a module key or a scope is fixed once written).
-- Nothing is seeded: a tenant without rows runs with every module enabled and no business model chosen (the behaviour before V165), so
-- existing tenants see exactly the same menu after this migration. Data preserving: no existing table is altered.
-- Rollback: database/rollback/V165__core_business_model_config.rollback.sql
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY DELETE, UPDATE ON OBJECT::core.BusinessConfigChange TO landbase_runtime;
DENY DELETE ON OBJECT::core.BusinessProfile TO landbase_runtime;
DENY DELETE ON OBJECT::core.BusinessModuleSetting TO landbase_runtime;
DENY UPDATE ON OBJECT::core.BusinessProfile (TenantId, ScopeLegalEntityId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::core.BusinessModuleSetting (TenantId, ModuleKey, CreatedAt, CreatedBy) TO landbase_runtime;
GO

-- The configuration version of a tenant only moves forward (optimistic concurrency of the admin screen relies on it).
CREATE OR ALTER TRIGGER core.TR_BusinessProfile_Version ON core.BusinessProfile AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id WHERE i.ConfigVersionNo < d.ConfigVersionNo)
        THROW 51965, 'BIZCONFIG_VERSION_BACKWARDS: the business configuration version cannot decrease.', 1;
END;
GO
