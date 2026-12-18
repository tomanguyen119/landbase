-- =============================================================================
-- LANDBASE – V140 Agency commission (agy) (hand-written; ADR-076, BQ-33)
-- Commission policies are versioned and approved by someone other than their author; an ACTIVE version never changes (a change is a new version).
-- Commission lines keep their amount once earned (a recalculation appends an adjustment line); statements are approved four-eyes and marked paid by
-- a person (the system never moves money and never posts to the ledger). Nothing is deleted.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY DELETE ON OBJECT::agy.CommissionPolicy TO landbase_runtime;
DENY DELETE ON OBJECT::agy.CommissionStatement TO landbase_runtime;
DENY DELETE ON OBJECT::agy.CommissionLine TO landbase_runtime;
DENY UPDATE ON OBJECT::agy.CommissionPolicy (TenantId, LegalEntityId, PolicyCode, VersionNo, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::agy.CommissionStatement (TenantId, LegalEntityId, StatementNo, PartnerId, PeriodFrom, PeriodTo, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::agy.CommissionLine (TenantId, LegalEntityId, PartnerId, TransactionId, LineType, StageKey, PeriodKey, LineKey, ClawbackOfId, CreatedAt,
    CreatedBy) TO landbase_runtime;
GO

IF OBJECT_ID(N'agy.CommissionStatementNo', N'SO') IS NULL CREATE SEQUENCE agy.CommissionStatementNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 20;
GO
GRANT UPDATE ON OBJECT::agy.CommissionStatementNo TO landbase_runtime;
GO

-- Policy: DRAFT → PENDING_APPROVAL → ACTIVE (or back to DRAFT) → RETIRED (final). Content is frozen from submission on.
CREATE OR ALTER TRIGGER agy.TR_CommissionPolicy_Transition ON agy.CommissionPolicy AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status = 'PENDING_APPROVAL')
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('ACTIVE', 'DRAFT'))
                            OR (d.Status = 'ACTIVE' AND i.Status = 'RETIRED')))
                  OR (d.Status <> 'DRAFT' AND (i.ScopeJson <> d.ScopeJson OR i.RulesJson <> d.RulesJson OR i.StagesJson <> d.StagesJson
                      OR i.ClawbackMode <> d.ClawbackMode OR i.EffectiveFrom <> d.EffectiveFrom OR ISNULL(i.EffectiveTo, '9999-12-31') <> ISNULL(d.EffectiveTo, '9999-12-31')
                      OR i.Priority <> d.Priority OR i.PolicyName <> d.PolicyName OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Status IN ('ACTIVE', 'RETIRED') AND ISNULL(i.ApprovedBy, 0) <> ISNULL(d.ApprovedBy, 0))
                  OR (d.Status = 'RETIRED'))
        THROW 51125, 'AGY_COMMISSION_POLICY_IMMUTABLE: a submitted or active commission policy version does not change.', 1;
END;
GO

-- Line: PENDING → EARNED / REVERSED; EARNED → IN_STATEMENT / REVERSED; IN_STATEMENT → EARNED (statement cancelled or line removed) / PAID.
-- The amount changes only while PENDING; MANUAL lines (adjustments on a draft statement) may be REVERSED from IN_STATEMENT.
CREATE OR ALTER TRIGGER agy.TR_CommissionLine_Transition ON agy.CommissionLine AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'PENDING' AND i.Status IN ('EARNED', 'REVERSED'))
                            OR (d.Status = 'EARNED' AND i.Status IN ('IN_STATEMENT', 'REVERSED'))
                            OR (d.Status = 'IN_STATEMENT' AND i.Status IN ('EARNED', 'PAID'))
                            OR (d.Status = 'IN_STATEMENT' AND i.Status = 'REVERSED' AND d.LineType = 'MANUAL')))
                  OR (d.Status <> 'PENDING' AND (i.Amount <> d.Amount OR ISNULL(i.EarnedOn, '1900-01-01') <> ISNULL(d.EarnedOn, '1900-01-01')
                      OR ISNULL(i.PolicyId, 0) <> ISNULL(d.PolicyId, 0)))
                  OR (d.Status IN ('PAID', 'REVERSED')))
        THROW 51126, 'AGY_COMMISSION_LINE_TRANSITION: an earned commission line keeps its amount; paid and reversed lines are final.', 1;
END;
GO

-- Statement: DRAFT → SUBMITTED → APPROVED → PAID; SUBMITTED → DRAFT (returned / rejected); DRAFT → CANCELLED. Paid is final.
CREATE OR ALTER TRIGGER agy.TR_CommissionStatement_Transition ON agy.CommissionStatement AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('SUBMITTED', 'CANCELLED'))
                            OR (d.Status = 'SUBMITTED' AND i.Status IN ('APPROVED', 'DRAFT'))
                            OR (d.Status = 'APPROVED' AND i.Status = 'PAID')))
                  OR (d.Status IN ('SUBMITTED', 'APPROVED', 'PAID') AND (i.TotalAmount <> d.TotalAmount OR i.LineCount <> d.LineCount))
                  OR (d.Status IN ('PAID', 'CANCELLED')))
        THROW 51127, 'AGY_COMMISSION_STATEMENT_TRANSITION: invalid commission statement change.', 1;
END;
GO
