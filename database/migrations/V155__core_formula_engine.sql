-- =============================================================================
-- LANDBASE – V155 Dynamic formula engine (core; hand-written; ADR-091)
-- Tables come from the model (V002–V004): core.FormulaVariable, core.Formula, core.FormulaVersion, core.FormulaEvaluation (RLS by tenant).
-- Guards below the application:
--   * codes and types never change (a formula / variable is referenced by code from other formulas and from stored snapshots);
--   * a formula version is frozen once it leaves DRAFT: DRAFT → PENDING → APPROVED | DRAFT (returned / rejected / withdrawn); APPROVED → EXPIRED.
--     After approval only EffectiveTo may be set or shortened (closed by the next approved version or by "hết hiệu lực");
--   * an evaluation snapshot is append-only (never updated, never deleted): a new formula version never changes a result already used.
-- Nothing is seeded: no tax rate, land price or legal formula exists until a tenant drafts one and a second person approves it.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY DELETE ON OBJECT::core.FormulaVariable TO landbase_runtime;
DENY DELETE ON OBJECT::core.Formula TO landbase_runtime;
DENY DELETE ON OBJECT::core.FormulaVersion TO landbase_runtime;
DENY DELETE, UPDATE ON OBJECT::core.FormulaEvaluation TO landbase_runtime;
DENY UPDATE ON OBJECT::core.FormulaVariable (TenantId, VariableCode, DataType, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::core.Formula (TenantId, FormulaCode, ResultType, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::core.FormulaVersion (TenantId, FormulaId, VersionNo, SourceVersionId, CreatedAt, CreatedBy) TO landbase_runtime;
GO

CREATE OR ALTER TRIGGER core.TR_FormulaVersion_Guard ON core.FormulaVersion AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status = 'PENDING')
                       OR (d.Status = 'PENDING' AND i.Status IN ('DRAFT', 'APPROVED'))
                       OR (d.Status = 'APPROVED' AND i.Status = 'EXPIRED')))
        THROW 51910, 'FORMULA_VERSION_TRANSITION: invalid formula version status change.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status <> 'DRAFT'
                 AND (i.Expression <> d.Expression OR ISNULL(i.ConditionExpression, N'') <> ISNULL(d.ConditionExpression, N'')
                   OR ISNULL(i.ScopeLegalEntityId, -1) <> ISNULL(d.ScopeLegalEntityId, -1) OR ISNULL(i.ScopeProjectId, -1) <> ISNULL(d.ScopeProjectId, -1)
                   OR i.EffectiveFrom <> d.EffectiveFrom OR ISNULL(i.ResultDecimals, -99) <> ISNULL(d.ResultDecimals, -99)
                   OR i.RoundingMode <> d.RoundingMode OR ISNULL(i.LegalBasis, N'') <> ISNULL(d.LegalBasis, N'')
                   OR ISNULL(i.VariablesJson, N'') <> ISNULL(d.VariablesJson, N'') OR ISNULL(i.ReferencesJson, N'') <> ISNULL(d.ReferencesJson, N'')
                   OR i.IsDeleted <> d.IsDeleted
                   OR (d.ApprovedBy IS NOT NULL AND ISNULL(i.ApprovedBy, -1) <> d.ApprovedBy)
                   OR (d.Status = 'PENDING' AND ISNULL(i.EffectiveTo, '99991231') <> ISNULL(d.EffectiveTo, '99991231'))
                   OR (d.Status IN ('APPROVED', 'EXPIRED') AND ISNULL(i.EffectiveTo, '99991231') > ISNULL(d.EffectiveTo, '99991231'))))
        THROW 51911, 'FORMULA_VERSION_IMMUTABLE: a submitted or approved formula version cannot be changed; create a new version.', 1;
END;
GO
