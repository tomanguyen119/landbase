-- =============================================================================
-- LANDBASE – V143 custom fields (core) (hand-written; ADR-079)
-- Tenant-defined extra fields on entities registered by modules. Tables are generated from the model (V002–V004); this migration adds the
-- database defences: a definition is never deleted and its identity (entity type, code) never changes; an option keeps its code; a value
-- keeps its owner; the data type of a field with stored values cannot change (the service refuses it first with CF_TYPE_LOCKED).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY DELETE ON OBJECT::core.CustomFieldDefinition TO landbase_runtime;
DENY UPDATE ON OBJECT::core.CustomFieldDefinition (TenantId, EntityType, FieldCode, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::core.CustomFieldOption (TenantId, FieldId, OptionCode, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::core.CustomFieldValue (TenantId, EntityType, EntityId, FieldId, CreatedAt, CreatedBy) TO landbase_runtime;
GO

CREATE OR ALTER TRIGGER core.TR_CustomFieldDefinition_TypeLock ON core.CustomFieldDefinition AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF UPDATE(DataType) AND EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
                                    WHERE i.DataType <> d.DataType AND EXISTS (SELECT 1 FROM core.CustomFieldValue v WHERE v.FieldId = i.Id))
        THROW 51790, 'CF_TYPE_LOCKED: the data type of a custom field with stored values cannot change.', 1;
END;
GO

-- An option and a value belong to a field of the same tenant (checked by visibility too: RLS hides other tenants' fields); a value's entity type is the field's entity type.
CREATE OR ALTER TRIGGER core.TR_CustomFieldOption_Tenant ON core.CustomFieldOption AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i
               WHERE NOT EXISTS (SELECT 1 FROM core.CustomFieldDefinition f WHERE f.Id = i.FieldId AND f.TenantId = i.TenantId))
        THROW 51791, 'CF_FIELD_TENANT: option of a field of another tenant.', 1;
END;
GO

CREATE OR ALTER TRIGGER core.TR_CustomFieldValue_Field ON core.CustomFieldValue AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i
               WHERE NOT EXISTS (SELECT 1 FROM core.CustomFieldDefinition f
                                 WHERE f.Id = i.FieldId AND f.TenantId = i.TenantId AND f.EntityType = i.EntityType))
        THROW 51792, 'CF_FIELD_MISMATCH: value of a field of another tenant or entity type.', 1;
END;
GO
