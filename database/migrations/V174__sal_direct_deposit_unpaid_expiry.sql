-- V174 (LD-002 / LD-060 gap G-C, LD-003): direct deposit offer without a hold, and automatic expiry of an unpaid deposit offer.
-- Additive only – no column, row or status is renamed or removed; existing data already satisfies every new definition:
--  * CK_sal_Hold_1: a zero-duration hold (HeldAt = ExpiresAt) is allowed only when it is already CONVERTED – the internal hold the system writes,
--    in the same database transaction as the deposit, when SAL_SALES_FLOW.skipHold = true. An ACTIVE hold still needs a positive duration.
--  * sal.TR_Quotation_Guard (last V156): the transaction of an issued reference quotation may be set once, NULL → id, in the same update that
--    accepts it (ISSUED → ACCEPTED) – the direct offer fixes the customer's quotation on the new transaction. Every other column stays frozen.
--  * sal.TR_Transaction_Transition (last V110): BOOKED → EXPIRED – the job sal-deposit-expiry closes a deal whose deposit offer was never paid
--    (no money, no receipt waiting) after its due date + SAL_DEPOSIT_POLICY.paymentGraceHours.
-- The baseline (V002, regenerated from the model) already contains the new CHECK on a fresh database; the guarded block brings a database
-- created from the previous baseline to the same definition.
-- Rollback: database/rollback/V174__sal_direct_deposit_unpaid_expiry.rollback.sql.

IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_Hold_1' AND parent_object_id = OBJECT_ID(N'sal.Hold')
           AND definition NOT LIKE N'%CONVERTED%')
BEGIN
    ALTER TABLE sal.Hold DROP CONSTRAINT CK_sal_Hold_1;
    ALTER TABLE sal.Hold ADD CONSTRAINT CK_sal_Hold_1 CHECK (ExpiresAt > HeldAt OR (ExpiresAt = HeldAt AND Status = 'CONVERTED'));
END;
GO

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
                   OR (ISNULL(i.TransactionId, 0) <> ISNULL(d.TransactionId, 0)
                       -- LD-060 G-C: a reference quotation is fixed on the transaction of a direct deposit offer, once, as it is accepted
                       AND NOT (d.TransactionId IS NULL AND i.TransactionId IS NOT NULL AND d.Status = 'ISSUED' AND i.Status = 'ACCEPTED'))
                   OR ISNULL(i.CustomerId, 0) <> ISNULL(d.CustomerId, 0)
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

CREATE OR ALTER TRIGGER sal.TR_Transaction_Transition ON sal.[Transaction] AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'QUEUED' AND i.Status IN ('HOLD', 'EXPIRED', 'RELEASED'))
                       OR (d.Status = 'HOLD' AND i.Status IN ('BOOKED', 'EXPIRED', 'RELEASED', 'CANCELLED', 'SWAPPED_OUT'))
                       -- LD-003: an unpaid deposit offer past its due date + grace is expired by the system (sal-deposit-expiry)
                       OR (d.Status = 'BOOKED' AND i.Status IN ('DEPOSITED', 'CONTRACT_DRAFTING', 'CANCELLED', 'SWAPPED_OUT', 'EXPIRED'))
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
