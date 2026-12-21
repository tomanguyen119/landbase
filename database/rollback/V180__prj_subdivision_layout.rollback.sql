-- =============================================================================
-- LANDBASE – rollback of V180 (floor layout of a building). Run by the DBA with the migrator account, only after confirming with the business owner.
-- Data-preserving: refuses while any subdivision still carries a layout (export prj.Subdivision (Id, LayoutJson) first, then clear the layouts
-- from the screen "Bố trí dãy" or delete this check). The layout is display configuration only; no business record depends on it.
-- Afterwards regenerate the baseline from a model without prj.Subdivision.LayoutJson.
-- =============================================================================
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM prj.Subdivision WHERE LayoutJson IS NOT NULL)
    THROW 51180, 'V180 rollback refused: subdivisions carry a floor layout. Export prj.Subdivision (Id, LayoutJson) first, then clear them.', 1;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prj_Subdivision_LayoutJson_json' AND parent_object_id = OBJECT_ID(N'prj.Subdivision'))
    ALTER TABLE prj.Subdivision DROP CONSTRAINT CK_prj_Subdivision_LayoutJson_json;
IF COL_LENGTH(N'prj.Subdivision', N'LayoutJson') IS NOT NULL
    ALTER TABLE prj.Subdivision DROP COLUMN LayoutJson;
COMMIT;
GO

DELETE FROM dbo.SchemaVersion WHERE Version = 180;   -- lets the migrator apply V180 again later
GO
