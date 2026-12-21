-- =============================================================================
-- LANDBASE – V180 Floor layout of a building (wings / corridor) (hand-written)
-- prj.Subdivision.LayoutJson (optional): how the units of one floor are arranged in wings on each side of a corridor, e.g.
-- {"v":1,"corridorLabel":"Hành lang","wings":[{"code":"A","name":"Dãy A","fromUnit":"01","toUnit":"10","note":"View sông"}, ...]}.
-- Display configuration only – read by the inventory grid; it changes no status, price or sales rule. Validated and normalised by
-- ProjectService.SaveLayoutAsync (PUT /prj/projects/{id}/subdivisions/{sid}/layout).
-- The column and its check come from the model (V002, regenerated) on a fresh database; the guarded blocks below bring a database created
-- from the previous baseline to the same definition. Additive and data-preserving: every existing subdivision reads NULL (today's grid).
-- Rollback: database/rollback/V180__prj_subdivision_layout.rollback.sql
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'prj.Subdivision', N'LayoutJson') IS NULL
    ALTER TABLE prj.Subdivision ADD LayoutJson nvarchar(max) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prj_Subdivision_LayoutJson_json' AND parent_object_id = OBJECT_ID(N'prj.Subdivision'))
    ALTER TABLE prj.Subdivision ADD CONSTRAINT CK_prj_Subdivision_LayoutJson_json CHECK ([LayoutJson] IS NULL OR ISJSON([LayoutJson]) = 1);
GO
