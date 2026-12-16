-- =============================================================================
-- LANDBASE – V111 Collections slice 1 (pay, col): receipts confirmed by a second person, deposit schedules, allocation
-- (hand-written; design: 02 §8–§9, 03 §2.6.4, 05 §7 col./pay.; ADR-019)
-- Money columns are written only by procedures owned by dbo (ownership chaining): the application can neither type an amount paid nor make
-- a deposit PAID. col.usp_AllocateReceipt keeps Σ allocations = ReceiptVoucher.AllocatedAmount and = Installment.AmountPaid in one statement
-- group; sal.usp_SyncDepositPaid sets Deposit.PaidAmount from the deposit installments – the only writer of that column (V109 DENY).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::pay TO landbase_runtime;
GRANT SELECT, INSERT, UPDATE ON SCHEMA::col TO landbase_runtime;
GO

DENY DELETE ON OBJECT::pay.ReceiptVoucher TO landbase_runtime;
DENY DELETE ON OBJECT::col.PaymentSchedule TO landbase_runtime;
DENY DELETE ON OBJECT::col.Installment TO landbase_runtime;
DENY DELETE ON OBJECT::col.InstallmentAllocation TO landbase_runtime;
-- Allocations are written by the procedure only, never changed.
DENY INSERT, UPDATE ON OBJECT::col.InstallmentAllocation TO landbase_runtime;
-- What was received and how much of it is allocated never change by an UPDATE of the application.
DENY UPDATE ON OBJECT::pay.ReceiptVoucher (TenantId, LegalEntityId, ReceiptNo, TransactionId, ProjectId, PayerCustomerId, ReceiptChannel, ReceivedDate,
    Amount, AllocatedAmount, CurrencyCode, BankReference, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::col.PaymentSchedule (TenantId, LegalEntityId, ScheduleNo, TransactionId, ProjectId, SubdivisionId, ScheduleKind, VersionNo,
    TotalAmount, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::col.Installment (TenantId, LegalEntityId, ScheduleId, TransactionId, ProjectId, SeqNo, Component, SourceDepositId, AmountDue,
    PrincipalExVat, VatAmount, AmountPaid, AmountWaived, PaidAt, CreatedAt, CreatedBy) TO landbase_runtime;
GO

IF OBJECT_ID(N'pay.ReceiptNo', N'SO') IS NULL CREATE SEQUENCE pay.ReceiptNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
IF OBJECT_ID(N'col.ScheduleNo', N'SO') IS NULL CREATE SEQUENCE col.ScheduleNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
GO
GRANT UPDATE ON OBJECT::pay.ReceiptNo TO landbase_runtime;
GRANT UPDATE ON OBJECT::col.ScheduleNo TO landbase_runtime;
GO

-- Receipt: PENDING_CONFIRMATION → CONFIRMED / CANCELLED; both final in this slice (reversal of a confirmed receipt: later slice, BQ-102).
CREATE OR ALTER TRIGGER pay.TR_ReceiptVoucher_Transition ON pay.ReceiptVoucher AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status AND NOT (d.Status = 'PENDING_CONFIRMATION' AND i.Status IN ('CONFIRMED', 'CANCELLED')))
                  OR (d.Status <> 'PENDING_CONFIRMATION' AND (ISNULL(i.ConfirmedBy, 0) <> ISNULL(d.ConfirmedBy, 0) OR i.IsDeleted <> d.IsDeleted
                      OR ISNULL(i.EvidenceDocumentId, 0) <> ISNULL(d.EvidenceDocumentId, 0) OR ISNULL(i.Description, N'') <> ISNULL(d.Description, N''))))
        THROW 51091, 'PAY_RECEIPT_TRANSITION: invalid receipt change.', 1;
END;
GO

-- Installment (03 §3.8): PAID, WAIVED and CANCELLED are final in this slice (reversal reopens PAID – later slice); an installment with money
-- received is never cancelled.
CREATE OR ALTER TRIGGER col.TR_Installment_Transition ON col.Installment AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND (d.Status IN ('PAID', 'WAIVED', 'CANCELLED')
                   OR (i.Status = 'CANCELLED' AND i.AmountPaid > 0)
                   OR (i.Status = 'DUE' AND i.AmountPaid > 0) OR (i.Status = 'PARTIALLY_PAID' AND i.AmountPaid = 0)))
        THROW 51092, 'COL_INSTALLMENT_TRANSITION: invalid installment transition.', 1;
END;
GO

-- Allocates part of a confirmed receipt to an installment of the same transaction (03 §2.6.4 #4); the installment status is recomputed by the
-- deterministic function of 03 §3.8 for the business date @Today.
CREATE OR ALTER PROCEDURE col.usp_AllocateReceipt
    @ReceiptId bigint, @InstallmentId bigint, @Amount decimal(19,4), @UserId bigint, @At datetime2(3), @Today date
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Amount IS NULL OR @Amount <= 0 THROW 51093, 'COL_ALLOCATION_INVALID: the amount must be positive.', 1;
    DECLARE @tenant bigint, @le bigint, @rtx bigint, @rstatus nvarchar(30);
    SELECT @tenant = TenantId, @le = LegalEntityId, @rtx = TransactionId, @rstatus = Status
    FROM pay.ReceiptVoucher WITH (UPDLOCK, ROWLOCK) WHERE Id = @ReceiptId AND IsDeleted = 0;
    IF @rstatus IS NULL OR @rstatus <> 'CONFIRMED' THROW 51093, 'COL_ALLOCATION_INVALID: only a confirmed receipt is allocated.', 1;
    DECLARE @itx bigint, @project bigint, @istatus nvarchar(30), @ile bigint;
    SELECT @itx = TransactionId, @project = ProjectId, @istatus = Status, @ile = LegalEntityId
    FROM col.Installment WITH (UPDLOCK, ROWLOCK) WHERE Id = @InstallmentId AND IsDeleted = 0;
    IF @istatus IS NULL OR @istatus IN ('PAID', 'WAIVED', 'CANCELLED') OR @itx <> ISNULL(@rtx, -1) OR @ile <> @le
        THROW 51093, 'COL_ALLOCATION_INVALID: the installment is not open for this receipt.', 1;
    UPDATE pay.ReceiptVoucher SET AllocatedAmount = AllocatedAmount + @Amount, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE Id = @ReceiptId AND AllocatedAmount + @Amount <= Amount;
    IF @@ROWCOUNT <> 1 THROW 51094, 'COL_ALLOCATION_EXCEEDS: more than the receipt amount.', 1;
    UPDATE col.Installment
    SET AmountPaid = AmountPaid + @Amount,
        Status = CASE WHEN AmountPaid + @Amount + AmountWaived = AmountDue THEN 'PAID'
                      WHEN DueDate IS NULL OR DueDate > @Today THEN 'NOT_DUE'
                      WHEN @Today > DATEADD(DAY, GraceDays, DueDate) THEN 'OVERDUE'
                      ELSE 'PARTIALLY_PAID' END,
        PaidAt = CASE WHEN AmountPaid + @Amount + AmountWaived = AmountDue THEN @At ELSE PaidAt END,
        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE Id = @InstallmentId AND AmountPaid + @Amount + AmountWaived <= AmountDue;
    IF @@ROWCOUNT <> 1 THROW 51094, 'COL_ALLOCATION_EXCEEDS: more than the installment outstanding.', 1;
    INSERT INTO col.InstallmentAllocation (TenantId, LegalEntityId, ReceiptVoucherId, InstallmentId, TransactionId, ProjectId, Amount, AllocatedAt, CreatedBy)
    VALUES (@tenant, @le, @ReceiptId, @InstallmentId, @itx, @project, @Amount, @At, @UserId);
END;
GO
GRANT EXECUTE ON OBJECT::col.usp_AllocateReceipt TO landbase_runtime;
GO

-- Deposit collected = Σ AmountPaid of its deposit installments; PENDING_PAYMENT → PAID when fully collected (trigger 51086 checks it).
CREATE OR ALTER PROCEDURE sal.usp_SyncDepositPaid
    @DepositId bigint, @UserId bigint
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @paid decimal(19,4) = (SELECT ISNULL(SUM(AmountPaid), 0) FROM col.Installment
                                   WHERE SourceDepositId = @DepositId AND Component = 'DEPOSIT' AND IsDeleted = 0);
    UPDATE sal.Deposit
    SET PaidAmount = @paid, Status = CASE WHEN Status = 'PENDING_PAYMENT' AND @paid = Amount THEN 'PAID' ELSE Status END,
        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE Id = @DepositId AND IsDeleted = 0;
    IF @@ROWCOUNT <> 1 THROW 51095, 'SAL_DEPOSIT_SYNC: deposit not found.', 1;
    SELECT Status, PaidAmount, Amount FROM sal.Deposit WHERE Id = @DepositId;
END;
GO
GRANT EXECUTE ON OBJECT::sal.usp_SyncDepositPaid TO landbase_runtime;
GO
