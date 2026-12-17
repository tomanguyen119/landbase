-- =============================================================================
-- V113 – E3 slice 3 (ADR-021): allocation of receipts to contract installments – by the approved COL_ALLOCATION_ORDER rule or by hand – and
-- reversal of an allocation by a negative line. Money on installments and receipts still changes only through these procedures (V111 DENY).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- Installment (03 §3.8): PAID, WAIVED and CANCELLED are final, except that a PAID installment reopens when money leaves it (reversal);
-- an installment with money received is never cancelled.
CREATE OR ALTER TRIGGER col.TR_Installment_Transition ON col.Installment AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND ((d.Status IN ('WAIVED', 'CANCELLED'))
                   OR (d.Status = 'PAID' AND NOT (i.AmountPaid < d.AmountPaid AND i.PaidAt IS NULL))
                   OR (i.Status = 'CANCELLED' AND i.AmountPaid > 0)
                   OR (i.Status = 'DUE' AND i.AmountPaid > 0) OR (i.Status = 'PARTIALLY_PAID' AND i.AmountPaid = 0)))
        THROW 51092, 'COL_INSTALLMENT_TRANSITION: invalid installment transition.', 1;
END;
GO

-- Allocates part of a confirmed receipt to an open installment of the transaction's current, active schedule (03 §2.6.4 #4); the
-- installment status is recomputed by the deterministic function of 03 §3.8 for the business date @Today. @Method records how the line was
-- decided (one open deposit installment, the approved rule version @RuleVersionId, or a person).
CREATE OR ALTER PROCEDURE col.usp_AllocateReceipt
    @ReceiptId bigint, @InstallmentId bigint, @Amount decimal(19,4), @UserId bigint, @At datetime2(3), @Today date,
    @Method nvarchar(30) = N'MANUAL', @RuleVersionId bigint = NULL, @Note nvarchar(1000) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Amount IS NULL OR @Amount <= 0 THROW 51093, 'COL_ALLOCATION_INVALID: the amount must be positive.', 1;
    IF @Method NOT IN (N'DEPOSIT_SINGLE', N'RULE', N'MANUAL') THROW 51093, 'COL_ALLOCATION_INVALID: unknown allocation method.', 1;
    DECLARE @tenant bigint, @le bigint, @rtx bigint, @rstatus nvarchar(30);
    SELECT @tenant = TenantId, @le = LegalEntityId, @rtx = TransactionId, @rstatus = Status
    FROM pay.ReceiptVoucher WITH (UPDLOCK, ROWLOCK) WHERE Id = @ReceiptId AND IsDeleted = 0;
    IF @rstatus IS NULL OR @rstatus <> 'CONFIRMED' THROW 51093, 'COL_ALLOCATION_INVALID: only a confirmed receipt is allocated.', 1;
    DECLARE @itx bigint, @project bigint, @istatus nvarchar(30), @ile bigint, @current bit, @sstatus nvarchar(30);
    SELECT @itx = i.TransactionId, @project = i.ProjectId, @istatus = i.Status, @ile = i.LegalEntityId, @current = s.IsCurrent, @sstatus = s.Status
    FROM col.Installment i WITH (UPDLOCK, ROWLOCK) JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
    WHERE i.Id = @InstallmentId AND i.IsDeleted = 0;
    IF @istatus IS NULL OR @istatus IN ('PAID', 'WAIVED', 'CANCELLED') OR @itx <> ISNULL(@rtx, -1) OR @ile <> @le OR @current <> 1 OR @sstatus <> 'ACTIVE'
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
    INSERT INTO col.InstallmentAllocation (TenantId, LegalEntityId, ReceiptVoucherId, InstallmentId, TransactionId, ProjectId, Amount, AllocatedAt, Method,
        RuleVersionId, Note, CreatedBy)
    VALUES (@tenant, @le, @ReceiptId, @InstallmentId, @itx, @project, @Amount, @At, @Method, @RuleVersionId, @Note, @UserId);
    SELECT CAST(SCOPE_IDENTITY() AS bigint) AS Id;
END;
GO
GRANT EXECUTE ON OBJECT::col.usp_AllocateReceipt TO landbase_runtime;
GO

-- Reverses one allocation (03 §2.6.4 #7) by a negative line: the money goes back to the receipt as unallocated and leaves the installment, whose
-- status is recomputed (a PAID installment reopens). Never by the person who allocated; never a deposit installment – the deposit drove the deal's
-- state (BQ-102); only on the current, active schedule; each line once (unique ReversalOfId).
CREATE OR ALTER PROCEDURE col.usp_ReverseAllocation
    @AllocationId bigint, @UserId bigint, @At datetime2(3), @Today date, @Reason nvarchar(1000)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Reason IS NULL OR LEN(@Reason) < 5 THROW 51102, 'COL_REVERSAL_INVALID: a reason is required.', 1;
    DECLARE @tenant bigint, @le bigint, @receipt bigint, @inst bigint, @tx bigint, @project bigint, @amount decimal(19,4), @by bigint, @rev bigint;
    SELECT @tenant = TenantId, @le = LegalEntityId, @receipt = ReceiptVoucherId, @inst = InstallmentId, @tx = TransactionId, @project = ProjectId,
           @amount = Amount, @by = CreatedBy, @rev = ReversalOfId
    FROM col.InstallmentAllocation WITH (UPDLOCK, ROWLOCK) WHERE Id = @AllocationId AND IsDeleted = 0;
    IF @amount IS NULL OR @rev IS NOT NULL OR @amount <= 0 THROW 51102, 'COL_REVERSAL_INVALID: only an allocation line is reversed.', 1;
    IF EXISTS (SELECT 1 FROM col.InstallmentAllocation WHERE ReversalOfId = @AllocationId)
        THROW 51102, 'COL_REVERSAL_INVALID: the allocation is already reversed.', 1;
    IF @by = @UserId THROW 51102, 'COL_REVERSAL_INVALID: the person who allocated does not reverse.', 1;
    IF NOT EXISTS (SELECT 1 FROM col.Installment i JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
                   WHERE i.Id = @inst AND i.IsDeleted = 0 AND i.Component <> 'DEPOSIT' AND s.IsCurrent = 1 AND s.Status = 'ACTIVE')
        THROW 51102, 'COL_REVERSAL_INVALID: the installment is a deposit or not on the current schedule.', 1;
    UPDATE pay.ReceiptVoucher SET AllocatedAmount = AllocatedAmount - @amount, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE Id = @receipt AND Status = 'CONFIRMED' AND AllocatedAmount >= @amount;
    IF @@ROWCOUNT <> 1 THROW 51102, 'COL_REVERSAL_INVALID: the receipt does not hold this allocation.', 1;
    UPDATE col.Installment
    SET AmountPaid = AmountPaid - @amount,
        Status = CASE WHEN DueDate IS NULL OR DueDate > @Today THEN 'NOT_DUE'
                      WHEN @Today > DATEADD(DAY, GraceDays, DueDate) THEN 'OVERDUE'
                      WHEN AmountPaid - @amount > 0 THEN 'PARTIALLY_PAID'
                      ELSE 'DUE' END,
        PaidAt = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE Id = @inst AND AmountPaid >= @amount AND Status NOT IN ('WAIVED', 'CANCELLED');
    IF @@ROWCOUNT <> 1 THROW 51102, 'COL_REVERSAL_INVALID: the installment does not hold this amount.', 1;
    INSERT INTO col.InstallmentAllocation (TenantId, LegalEntityId, ReceiptVoucherId, InstallmentId, TransactionId, ProjectId, Amount, AllocatedAt, Method,
        ReversalOfId, Note, CreatedBy)
    VALUES (@tenant, @le, @receipt, @inst, @tx, @project, -@amount, @At, N'REVERSAL', @AllocationId, @Reason, @UserId);
    SELECT CAST(SCOPE_IDENTITY() AS bigint) AS Id;
END;
GO
GRANT EXECUTE ON OBJECT::col.usp_ReverseAllocation TO landbase_runtime;
GO
