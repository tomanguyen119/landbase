-- =============================================================================
-- LANDBASE – V109 Sales slice 2 (sal): runtime grants, numbering sequences, state machines and immutability guards
-- (hand-written; design: 02 §7, 03 §2.3–2.4, 06 §3.10, 10 §4; ADR-017)
-- One active transaction per property is enforced by the filtered unique index of V003 (ADR-004); the property row is locked by the
-- status service before any sales status change. Amounts of a quotation are frozen once it leaves DRAFT; the collected amount of a deposit is
-- not writable by the application until M12 (collections) provides the only path.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::sal TO landbase_runtime;
GO

-- Nothing in sales is deleted: holds are released/expired, quotations cancelled/superseded, transactions closed with a reason.
DENY DELETE ON OBJECT::sal.[Transaction] TO landbase_runtime;
DENY DELETE ON OBJECT::sal.TransactionStatusHistory TO landbase_runtime;
DENY DELETE ON OBJECT::sal.TransactionParty TO landbase_runtime;
DENY DELETE ON OBJECT::sal.Hold TO landbase_runtime;
DENY DELETE ON OBJECT::sal.Quotation TO landbase_runtime;
DENY DELETE ON OBJECT::sal.Deposit TO landbase_runtime;
-- Policy lines of a DRAFT quotation are replaced when it is recalculated (trigger below refuses it once the quotation left DRAFT).
GRANT DELETE ON OBJECT::sal.QuotationPolicyLine TO landbase_runtime;
GO

-- Identity of a transaction never changes; history is append-only; a party is closed (ValidTo), never rewritten.
DENY UPDATE ON OBJECT::sal.[Transaction] (TenantId, LegalEntityId, TransactionNo, ProjectId, SubdivisionId, PropertyId, SalesChannel, AgencyPartnerId,
    SwappedFromTransactionId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::sal.TransactionStatusHistory TO landbase_runtime;
DENY UPDATE ON OBJECT::sal.TransactionParty (TenantId, TransactionId, CustomerId, PartyRole, OwnershipPct, ValidFrom, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::sal.Hold (TenantId, LegalEntityId, TransactionId, HoldNo, HoldAmount, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::sal.QuotationPolicyLine TO landbase_runtime;
DENY UPDATE ON OBJECT::sal.Quotation (TenantId, LegalEntityId, QuotationNo, ProjectId, PropertyId, CreatedAt, CreatedBy) TO landbase_runtime;
-- Money received is recorded only by collections (M12, later slice) – never typed in by a user of M09.
DENY UPDATE ON OBJECT::sal.Deposit (TenantId, LegalEntityId, TransactionId, DepositNo, QuotationId, Amount, PaidAmount, CreatedAt, CreatedBy) TO landbase_runtime;
GO

-- Business numbers (gaps allowed; uniqueness is per tenant in the tables).
IF OBJECT_ID(N'sal.TransactionNo', N'SO') IS NULL CREATE SEQUENCE sal.TransactionNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
IF OBJECT_ID(N'sal.HoldNo', N'SO') IS NULL CREATE SEQUENCE sal.HoldNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
IF OBJECT_ID(N'sal.QuotationNo', N'SO') IS NULL CREATE SEQUENCE sal.QuotationNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
IF OBJECT_ID(N'sal.DepositNo', N'SO') IS NULL CREATE SEQUENCE sal.DepositNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
GO
GRANT UPDATE ON OBJECT::sal.TransactionNo TO landbase_runtime;
GRANT UPDATE ON OBJECT::sal.HoldNo TO landbase_runtime;
GRANT UPDATE ON OBJECT::sal.QuotationNo TO landbase_runtime;
GRANT UPDATE ON OBJECT::sal.DepositNo TO landbase_runtime;
GO

-- Transaction state machine (02 §7, 03 §2.3). EXPIRED, RELEASED, CANCELLED, TERMINATED, SWAPPED_OUT and COMPLETED are final.
CREATE OR ALTER TRIGGER sal.TR_Transaction_Transition ON sal.[Transaction] AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'QUEUED' AND i.Status IN ('HOLD', 'EXPIRED', 'RELEASED'))
                       OR (d.Status = 'HOLD' AND i.Status IN ('BOOKED', 'EXPIRED', 'RELEASED', 'CANCELLED'))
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

-- Hold: ACTIVE → CONVERTED / EXPIRED / RELEASED, final afterwards.
CREATE OR ALTER TRIGGER sal.TR_Hold_Transition ON sal.Hold AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status <> 'ACTIVE'
                 AND (i.Status <> d.Status OR i.ExpiresAt <> d.ExpiresAt OR i.IsDeleted <> d.IsDeleted OR ISNULL(i.ClosedAt, '19000101') <> ISNULL(d.ClosedAt, '19000101')))
        THROW 51082, 'SAL_HOLD_CLOSED: a closed hold cannot change.', 1;
END;
GO

-- Quotation: amounts frozen once it left DRAFT; state machine (03 §2.4).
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
                   OR i.ValidUntil <> d.ValidUntil OR i.RequiresApproval <> d.RequiresApproval))
        THROW 51083, 'SAL_QUOTATION_FROZEN: the amounts of a quotation that left DRAFT cannot change.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'ISSUED', 'CANCELLED'))
                       OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('ISSUED', 'REJECTED', 'DRAFT', 'CANCELLED'))
                       OR (d.Status = 'ISSUED' AND i.Status IN ('ACCEPTED', 'EXPIRED', 'SUPERSEDED', 'CANCELLED'))))
        THROW 51084, 'SAL_QUOTATION_TRANSITION: invalid quotation transition.', 1;
END;
GO

CREATE OR ALTER TRIGGER sal.TR_QuotationPolicyLine_Draft ON sal.QuotationPolicyLine AFTER INSERT, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT QuotationId FROM inserted UNION SELECT QuotationId FROM deleted) x
               JOIN sal.Quotation q ON q.Id = x.QuotationId WHERE q.Status <> 'DRAFT')
        THROW 51085, 'SAL_QUOTATION_FROZEN: policy lines change only while the quotation is DRAFT.', 1;
END;
GO

-- Deposit: PENDING_PAYMENT → PAID (M12) / CANCELLED / FORFEITED / REFUND_PENDING; PAID → APPLIED / FORFEITED / REFUND_PENDING; REFUND_PENDING → REFUNDED.
CREATE OR ALTER TRIGGER sal.TR_Deposit_Transition ON sal.Deposit AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'PENDING_PAYMENT' AND i.Status IN ('PAID', 'CANCELLED', 'FORFEITED', 'REFUND_PENDING'))
                       OR (d.Status = 'PAID' AND i.Status IN ('APPLIED', 'FORFEITED', 'REFUND_PENDING'))
                       OR (d.Status = 'REFUND_PENDING' AND i.Status = 'REFUNDED')))
        THROW 51086, 'SAL_DEPOSIT_TRANSITION: invalid deposit transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted WHERE Status = 'PAID' AND PaidAmount <> Amount)
        THROW 51086, 'SAL_DEPOSIT_TRANSITION: a deposit is PAID only when fully collected.', 1;
END;
GO

-- The property points to its active transaction (10 §4): set by the status service of M06 when M09 changes the sales status, cleared when the
-- property leaves the sold statuses. A HOLD/BOOKED change must name the transaction.
CREATE OR ALTER PROCEDURE prop.usp_ApplyPropertyStatus
    @PropertyId bigint, @DimensionCode nvarchar(50), @FromStatus nvarchar(50), @ToStatus nvarchar(50), @ExpectedVersion int,
    @UserId bigint = NULL, @At datetime2(3), @LockReason nvarchar(500) = NULL, @TransactionId bigint = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF NOT EXISTS (SELECT 1 FROM prop.PropertyStatusCode WHERE DimensionCode = @DimensionCode AND StatusCode = @ToStatus)
        THROW 51031, 'PROP_STATUS_UNKNOWN: unknown status for the dimension.', 1;
    IF @DimensionCode = 'SALES' AND @ToStatus IN ('HOLD', 'BOOKED') AND @TransactionId IS NULL
        THROW 51034, 'PROP_STATUS_TRANSACTION_REQUIRED: a hold or booking names its sales transaction.', 1;
    DECLARE @n int = 0;
    IF @DimensionCode = 'SALES'
    BEGIN
        UPDATE prop.Property
        SET SalesStatus = @ToStatus, SalesStatusAt = @At, StatusVersion = StatusVersion + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId,
            LockReason = CASE WHEN @ToStatus = 'LOCKED' THEN @LockReason END,
            LockedBy = CASE WHEN @ToStatus = 'LOCKED' THEN @UserId END,
            ActiveTransactionId = CASE WHEN @ToStatus IN ('HOLD', 'BOOKED', 'DEPOSITED', 'CONTRACT_SIGNED', 'LIQUIDATING')
                                       THEN COALESCE(@TransactionId, ActiveTransactionId) END
        WHERE Id = @PropertyId AND IsDeleted = 0 AND StatusVersion = @ExpectedVersion AND SalesStatus = @FromStatus;
        SET @n = @@ROWCOUNT;
    END
    ELSE IF @DimensionCode = 'PAYMENT'
    BEGIN
        UPDATE prop.Property SET PaymentStatus = @ToStatus, PaymentStatusAt = @At, StatusVersion = StatusVersion + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
        WHERE Id = @PropertyId AND IsDeleted = 0 AND StatusVersion = @ExpectedVersion AND PaymentStatus = @FromStatus;
        SET @n = @@ROWCOUNT;
    END
    ELSE IF @DimensionCode = 'CONSTRUCTION'
    BEGIN
        UPDATE prop.Property SET ConstructionStatus = @ToStatus, ConstructionStatusAt = @At, StatusVersion = StatusVersion + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
        WHERE Id = @PropertyId AND IsDeleted = 0 AND StatusVersion = @ExpectedVersion AND ConstructionStatus = @FromStatus;
        SET @n = @@ROWCOUNT;
    END
    ELSE IF @DimensionCode = 'HANDOVER'
    BEGIN
        UPDATE prop.Property SET HandoverStatus = @ToStatus, HandoverStatusAt = @At, StatusVersion = StatusVersion + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
        WHERE Id = @PropertyId AND IsDeleted = 0 AND StatusVersion = @ExpectedVersion AND HandoverStatus = @FromStatus;
        SET @n = @@ROWCOUNT;
    END
    ELSE IF @DimensionCode = 'LEGAL'
    BEGIN
        UPDATE prop.Property SET LegalStatus = @ToStatus, LegalStatusAt = @At, StatusVersion = StatusVersion + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
        WHERE Id = @PropertyId AND IsDeleted = 0 AND StatusVersion = @ExpectedVersion AND LegalStatus = @FromStatus;
        SET @n = @@ROWCOUNT;
    END
    ELSE IF @DimensionCode = 'OCCUPANCY'
    BEGIN
        UPDATE prop.Property SET OccupancyStatus = @ToStatus, OccupancyStatusAt = @At, StatusVersion = StatusVersion + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
        WHERE Id = @PropertyId AND IsDeleted = 0 AND StatusVersion = @ExpectedVersion AND OccupancyStatus = @FromStatus;
        SET @n = @@ROWCOUNT;
    END
    ELSE IF @DimensionCode = 'WARRANTY'
    BEGIN
        UPDATE prop.Property SET WarrantyStatus = @ToStatus, WarrantyStatusAt = @At, StatusVersion = StatusVersion + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
        WHERE Id = @PropertyId AND IsDeleted = 0 AND StatusVersion = @ExpectedVersion AND WarrantyStatus = @FromStatus;
        SET @n = @@ROWCOUNT;
    END
    ELSE
        THROW 51032, 'PROP_STATUS_DIMENSION: unknown status dimension.', 1;
    IF @n <> 1 THROW 51033, 'PROP_STATUS_STALE: the property changed since it was read.', 1;
    SELECT @ExpectedVersion + 1 AS StatusVersion;
END;
GO
