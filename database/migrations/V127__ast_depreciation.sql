-- =============================================================================
-- LANDBASE – V127 Asset depreciation (ast.DepreciationRun / DepreciationLine) (hand-written; ADR-042)
-- Monthly straight-line depreciation prepared as a draft run (recalculated freely), confirmed by a second person. Confirmed runs never change;
-- their lines feed automatic journal drafts (source DEPRECIATION). The depreciation setup of an asset is fixed once it has a confirmed line.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF NOT EXISTS (SELECT 1 FROM sys.sequences WHERE name = 'DepreciationNo' AND schema_id = SCHEMA_ID('ast'))
    CREATE SEQUENCE ast.DepreciationNo AS bigint START WITH 1 INCREMENT BY 1;
GO
GRANT DELETE ON OBJECT::ast.DepreciationLine TO landbase_runtime; -- a draft run is recalculated by replacing its lines (trigger refuses it after DRAFT)
DENY DELETE ON OBJECT::ast.DepreciationRun TO landbase_runtime;
DENY UPDATE ON OBJECT::ast.DepreciationLine TO landbase_runtime;
DENY UPDATE ON OBJECT::ast.DepreciationRun (TenantId, LegalEntityId, RunNo, PeriodCode, PeriodEndDate, CreatedAt, CreatedBy) TO landbase_runtime;
GO

-- DRAFT → CONFIRMED | CANCELLED (final). Confirmed by someone other than the preparer.
CREATE OR ALTER TRIGGER ast.TR_DepreciationRun_Write ON ast.DepreciationRun AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT')
                  OR (i.Status = 'CONFIRMED' AND i.ConfirmedBy = i.CreatedBy))
        THROW 51220, 'AST_DEPRECIATION_RUN: a run changes only while DRAFT and is confirmed by someone other than its preparer.', 1;
END;
GO

CREATE OR ALTER TRIGGER ast.TR_DepreciationLine_Write ON ast.DepreciationLine AFTER INSERT, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT RunId FROM inserted UNION SELECT RunId FROM deleted) x JOIN ast.DepreciationRun r ON r.Id = x.RunId WHERE r.Status <> 'DRAFT')
        THROW 51221, 'AST_DEPRECIATION_LINE: lines change only while the run is a draft.', 1;
END;
GO

-- The depreciation setup of an asset does not change once a confirmed run has depreciated it.
CREATE OR ALTER TRIGGER ast.TR_Asset_DepreciationSetup ON ast.Asset AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (ISNULL(i.UsefulLifeMonths, -1) <> ISNULL(d.UsefulLifeMonths, -1) OR ISNULL(i.DepreciationStartDate, '19000101') <> ISNULL(d.DepreciationStartDate, '19000101')
                      OR i.ResidualValue <> d.ResidualValue)
                 AND EXISTS (SELECT 1 FROM ast.DepreciationLine l JOIN ast.DepreciationRun r ON r.Id = l.RunId WHERE l.AssetId = i.Id AND r.Status = 'CONFIRMED'))
        THROW 51222, 'AST_DEPRECIATION_SETUP: the depreciation setup is fixed once the asset has been depreciated.', 1;
END;
GO
