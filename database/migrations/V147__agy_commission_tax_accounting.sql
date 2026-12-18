-- =============================================================================
-- LANDBASE – V147 Commission tax & accounting mechanism (agy) (hand-written; ADR-080, BQ-24, BQ-33)
-- Tax rates, thresholds and the cost-recognition method are business rules approved by the chief accountant (no value is seeded here).
-- The payee type and the PIT withheld are frozen once a statement is submitted; accounting events (sources of automatic journal drafts,
-- ADR-041) are never changed or deleted. The system never moves money and never posts: drafts are prepared, edited and posted by people.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY DELETE ON OBJECT::agy.CommissionAccountingEvent TO landbase_runtime;
DENY UPDATE ON OBJECT::agy.CommissionAccountingEvent TO landbase_runtime;
GO

-- Submitted / approved / paid statements keep the payee type and the PIT computed at submission (returned to DRAFT ⇒ recomputed at the next submission).
CREATE OR ALTER TRIGGER agy.TR_CommissionStatement_Tax ON agy.CommissionStatement AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status IN ('SUBMITTED', 'APPROVED', 'PAID') AND i.Status <> 'DRAFT'
                 AND (ISNULL(i.PayeeType, '') <> ISNULL(d.PayeeType, '') OR ISNULL(i.PitBase, -1) <> ISNULL(d.PitBase, -1)
                      OR ISNULL(i.PitWithheld, -1) <> ISNULL(d.PitWithheld, -1) OR ISNULL(i.PitRatePct, -1) <> ISNULL(d.PitRatePct, -1)
                      OR ISNULL(i.PitThreshold, -1) <> ISNULL(d.PitThreshold, -1) OR ISNULL(i.PitExemptReason, '') <> ISNULL(d.PitExemptReason, '')))
        THROW 51128, 'AGY_COMMISSION_TAX_LOCKED: the payee type and the PIT of a submitted commission statement do not change.', 1;
END;
GO
