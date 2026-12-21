-- =============================================================================
-- LANDBASE – rollback of V174 (LD-060 G-C direct deposit offer, LD-003 unpaid deposit expiry). Run by the DBA with the migrator account, only
-- after confirming with the business owner, and after turning SAL_SALES_FLOW.skipHold off and stopping the job sal-deposit-expiry.
-- Data-preserving: refuses while a zero-duration hold exists (those deals came from direct offers; they are business evidence and are never
-- rewritten). Transactions already expired BOOKED → EXPIRED and quotations already fixed on a direct offer keep their history (the restored
-- triggers only guard future updates). Afterwards regenerate the baseline from a model with the old CK_sal_Hold_1 (or keep the wider CHECK).
-- =============================================================================
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sal.Hold WHERE ExpiresAt = HeldAt)
    THROW 51174, 'V174 rollback refused: zero-duration holds of direct deposit offers exist; keep CK_sal_Hold_1 as defined by V174.', 1;
ALTER TABLE sal.Hold DROP CONSTRAINT CK_sal_Hold_1;
ALTER TABLE sal.Hold ADD CONSTRAINT CK_sal_Hold_1 CHECK (ExpiresAt > HeldAt);
COMMIT;
GO

-- Restore the trigger of V156 (TransactionId frozen once the quotation left DRAFT).
CREATE OR ALTER TRIGGER sal.TR_Quotation_Guard ON sal.Quotation AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status <> 'DRAFT'
                 AND (i.PriceExVat <> d.PriceExVat OR i.DiscountTotal <> d.DiscountTotal OR i.NetPriceExVat <> d.NetPriceExVat
                   OR i.LandValueDeductible <> d.LandValueDeductible OR i.VatAmount <> d.VatAmount OR i.MaintenanceFee <> d.MaintenanceFee
                   OR i.TotalPrice <> d.TotalPrice OR i.PriceListLineId <> d.PriceListLineId OR i.PaymentPlanTemplateId <> d.PaymentPlanTemplateId
                   OR CAST(i.ScheduleJson AS nvarchar(max)) <> CAST(d.ScheduleJson AS nvarchar(max))
                   OR CAST(i.RuleVersionsJson AS nvarchar(max)) <> CAST(d.RuleVersionsJson AS nvarchar(max))
                   OR ISNULL(i.TransactionId, 0) <> ISNULL(d.TransactionId, 0) OR ISNULL(i.CustomerId, 0) <> ISNULL(d.CustomerId, 0)
                   OR i.ValidUntil <> d.ValidUntil OR i.RequiresApproval <> d.RequiresApproval
                   OR ISNULL(i.PriceFormulaCode, N'') <> ISNULL(d.PriceFormulaCode, N'') OR ISNULL(i.PriceFormulaVersionId, 0) <> ISNULL(d.PriceFormulaVersionId, 0)
                   OR ISNULL(i.PriceFormulaVersionNo, 0) <> ISNULL(d.PriceFormulaVersionNo, 0)
                   OR ISNULL(i.PriceFormulaSnapshotId, 0) <> ISNULL(d.PriceFormulaSnapshotId, 0)))
        THROW 51083, 'SAL_QUOTATION_FROZEN: the amounts of a quotation that left DRAFT cannot change.', 1;
    -- ADR-092: a quotation priced by a formula leaves DRAFT only with the snapshot of that evaluation.
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> 'DRAFT' AND d.Status = 'DRAFT' AND i.PriceFormulaCode IS NOT NULL AND i.PriceFormulaSnapshotId IS NULL)
        THROW 51083, 'SAL_QUOTATION_FROZEN: a quotation priced by a formula needs its evaluation snapshot.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'ISSUED', 'CANCELLED'))
                       OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('ISSUED', 'REJECTED', 'DRAFT', 'CANCELLED'))
                       OR (d.Status = 'ISSUED' AND i.Status IN ('ACCEPTED', 'EXPIRED', 'SUPERSEDED', 'CANCELLED'))
                       OR (d.Status = 'ACCEPTED' AND i.Status = 'SUPERSEDED')))
        THROW 51084, 'SAL_QUOTATION_TRANSITION: invalid quotation transition.', 1;
END;
GO

-- Restore the trigger of V110 (no BOOKED → EXPIRED).
CREATE OR ALTER TRIGGER sal.TR_Transaction_Transition ON sal.[Transaction] AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'QUEUED' AND i.Status IN ('HOLD', 'EXPIRED', 'RELEASED'))
                       OR (d.Status = 'HOLD' AND i.Status IN ('BOOKED', 'EXPIRED', 'RELEASED', 'CANCELLED', 'SWAPPED_OUT'))
                       OR (d.Status = 'BOOKED' AND i.Status IN ('DEPOSITED', 'CONTRACT_DRAFTING', 'CANCELLED', 'SWAPPED_OUT'))
                       OR (d.Status = 'DEPOSITED' AND i.Status IN ('CONTRACT_DRAFTING', 'CANCELLED', 'SWAPPED_OUT'))
                       OR (d.Status = 'CONTRACT_DRAFTING' AND i.Status IN ('CONTRACT_SIGNED', 'DEPOSITED', 'BOOKED', 'CANCELLED', 'SWAPPED_OUT'))
                       OR (d.Status = 'CONTRACT_SIGNED' AND i.Status IN ('HANDED_OVER', 'TERMINATED', 'SWAPPED_OUT'))
                       OR (d.Status = 'HANDED_OVER' AND i.Status IN ('CERTIFIED', 'TERMINATED'))
                       OR (d.Status = 'CERTIFIED' AND i.Status = 'COMPLETED')))
        THROW 51080, 'SAL_TRANSACTION_TRANSITION: invalid transaction transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status IN ('EXPIRED', 'RELEASED', 'CANCELLED', 'TERMINATED', 'SWAPPED_OUT', 'COMPLETED')
                 AND (i.IsDeleted <> d.IsDeleted OR ISNULL(i.CloseReason, N'') <> ISNULL(d.CloseReason, N'')
                   OR ISNULL(i.AcceptedQuotationId, 0) <> ISNULL(d.AcceptedQuotationId, 0) OR i.PrimaryCustomerId <> d.PrimaryCustomerId))
        THROW 51081, 'SAL_TRANSACTION_CLOSED: a closed transaction cannot change.', 1;
END;
GO

DELETE FROM dbo.SchemaVersion WHERE Version = 174;   -- lets the migrator apply V174 again later
