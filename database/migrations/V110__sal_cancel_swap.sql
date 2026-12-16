-- =============================================================================
-- LANDBASE – V110 Sales slice 3 (sal): cancellation and unit swap before the sale contract – grants, numbering, state machines
-- (hand-written; design: 02 §7, 03 §2.7 P-G, 03 §4 TRANSACTION_CANCEL / UNIT_SWAP, 06 §3.10; ADR-018)
-- A swap of a held (not yet deposited) transaction closes it as SWAPPED_OUT, so the transaction state machine of V109 gains HOLD → SWAPPED_OUT.
-- Amounts collected, penalties and refunds are never typed in: they come from collections (M12, later slice) – the columns are not writable.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY DELETE ON OBJECT::sal.Cancellation TO landbase_runtime;
DENY DELETE ON OBJECT::sal.UnitSwap TO landbase_runtime;
GO

DENY UPDATE ON OBJECT::sal.Cancellation (TenantId, LegalEntityId, CancellationNo, TransactionId, FromStatus, CollectedAmount, PenaltyAmount, RefundAmount,
    CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::sal.UnitSwap (TenantId, LegalEntityId, SwapNo, FromTransactionId, ToTransactionId, FromPropertyId, ToPropertyId, FromStatus,
    FromTotalPrice, TransferredAmount, CreatedAt, CreatedBy) TO landbase_runtime;
GO

IF OBJECT_ID(N'sal.CancellationNo', N'SO') IS NULL CREATE SEQUENCE sal.CancellationNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
IF OBJECT_ID(N'sal.SwapNo', N'SO') IS NULL CREATE SEQUENCE sal.SwapNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
GO
GRANT UPDATE ON OBJECT::sal.CancellationNo TO landbase_runtime;
GRANT UPDATE ON OBJECT::sal.SwapNo TO landbase_runtime;
GO

-- Transaction state machine (V109) + HOLD → SWAPPED_OUT (unit swap of a held transaction, ADR-018).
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

-- Cancellation: DRAFT → PENDING_APPROVAL / CANCELLED; PENDING_APPROVAL → APPROVED / REJECTED / DRAFT (returned, withdrawn);
-- APPROVED → COMPLETED. REJECTED, CANCELLED and COMPLETED are final; the reason and type are fixed once submitted.
CREATE OR ALTER TRIGGER sal.TR_Cancellation_Transition ON sal.Cancellation AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                       OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'REJECTED', 'DRAFT', 'COMPLETED'))
                       OR (d.Status = 'APPROVED' AND i.Status = 'COMPLETED')))
        THROW 51087, 'SAL_CANCELLATION_TRANSITION: invalid cancellation transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status <> 'DRAFT'
                 AND (i.Reason <> d.Reason OR i.CancelType <> d.CancelType OR i.IsDeleted <> d.IsDeleted
                   OR (d.Status IN ('REJECTED', 'CANCELLED', 'COMPLETED') AND (ISNULL(i.ApprovedBy, 0) <> ISNULL(d.ApprovedBy, 0)
                       OR ISNULL(i.ApprovedAt, '19000101') <> ISNULL(d.ApprovedAt, '19000101')))))
        THROW 51088, 'SAL_CANCELLATION_FROZEN: a submitted cancellation cannot be rewritten.', 1;
END;
GO

-- Unit swap: DRAFT → PENDING_APPROVAL / CANCELLED; PENDING_APPROVAL → APPROVED / REJECTED / DRAFT. APPROVED, REJECTED, CANCELLED are final.
CREATE OR ALTER TRIGGER sal.TR_UnitSwap_Transition ON sal.UnitSwap AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                       OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'REJECTED', 'DRAFT'))))
        THROW 51089, 'SAL_SWAP_TRANSITION: invalid unit swap transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status <> 'DRAFT'
                 AND (i.Reason <> d.Reason OR i.IsDeleted <> d.IsDeleted OR ISNULL(i.ToQuotationId, 0) <> ISNULL(d.ToQuotationId, 0)
                   OR ISNULL(i.ToTotalPrice, -1) <> ISNULL(d.ToTotalPrice, -1) OR ISNULL(i.ApprovalVariant, N'') <> ISNULL(d.ApprovalVariant, N'')))
        THROW 51090, 'SAL_SWAP_FROZEN: a submitted unit swap cannot be rewritten.', 1;
END;
GO
