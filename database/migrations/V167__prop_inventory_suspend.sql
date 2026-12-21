-- V167 (ADR-114, audit A03 – inventory): sales status SUSPENDED ("Tạm ngưng giao dịch") and product categories OFFICE / WAREHOUSE.
-- Additive only: no existing status, column or row is renamed or removed; no property changes status.
--  * SUSPENDED: an unsold unit (NOT_RELEASED, READY_FOR_SALE, AVAILABLE, LOCKED) withdrawn from sale for a legal/technical reason (dispute,
--    mortgage, design change…). Reason stored in LockReason/LockedBy like LOCKED. Leaving it goes back to READY_FOR_SALE (active price) or
--    NOT_RELEASED – never straight to AVAILABLE: opening for sale again re-checks the sales gate and the active price (10 §5.1).
--  * The CHECK constraints of the baseline (V002, regenerated from the model) already contain the new codes on a fresh database; the guarded
--    blocks below bring a database created from the previous baseline to the same definition (data-preserving: only widen the allowed set).
-- Rollback: database/rollback/V167__prop_inventory_suspend.rollback.sql.

IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_Property_1' AND parent_object_id = OBJECT_ID(N'prop.Property')
           AND definition NOT LIKE N'%SUSPENDED%')
BEGIN
    ALTER TABLE prop.Property DROP CONSTRAINT CK_prop_Property_1;
    ALTER TABLE prop.Property ADD CONSTRAINT CK_prop_Property_1 CHECK (SalesStatus IN ('NOT_RELEASED','READY_FOR_SALE','AVAILABLE','LOCKED','SUSPENDED','HOLD','BOOKED','DEPOSITED','CONTRACT_SIGNED','LIQUIDATING','CANCELLED'));
END;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_Property_8' AND parent_object_id = OBJECT_ID(N'prop.Property')
           AND definition NOT LIKE N'%SUSPENDED%')
BEGIN
    ALTER TABLE prop.Property DROP CONSTRAINT CK_prop_Property_8;
    ALTER TABLE prop.Property ADD CONSTRAINT CK_prop_Property_8 CHECK (SalesStatus NOT IN ('NOT_RELEASED','READY_FOR_SALE','AVAILABLE','LOCKED','SUSPENDED') OR (PaymentStatus = 'NONE' AND HandoverStatus = 'NOT_PLANNED' AND OccupancyStatus = 'NOT_IN_USE' AND WarrantyStatus = 'NOT_STARTED'));
END;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_Property_24' AND parent_object_id = OBJECT_ID(N'prop.Property')
           AND definition NOT LIKE N'%SUSPENDED%')
BEGIN
    ALTER TABLE prop.Property DROP CONSTRAINT CK_prop_Property_24;
    ALTER TABLE prop.Property ADD CONSTRAINT CK_prop_Property_24 CHECK (SalesStatus NOT IN ('LOCKED','SUSPENDED') OR LockReason IS NOT NULL);
END;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PropertyType_Category' AND parent_object_id = OBJECT_ID(N'prop.PropertyType')
           AND definition NOT LIKE N'%WAREHOUSE%')
BEGIN
    ALTER TABLE prop.PropertyType DROP CONSTRAINT CK_prop_PropertyType_Category;
    ALTER TABLE prop.PropertyType ADD CONSTRAINT CK_prop_PropertyType_Category CHECK ([Category] IN (N'APARTMENT', N'SHOPHOUSE', N'TOWNHOUSE', N'VILLA', N'LAND_PLOT', N'OFFICETEL', N'CONDOTEL', N'COMMERCIAL_UNIT', N'PARKING', N'OTHER', N'OFFICE', N'WAREHOUSE'));
END;
GO

-- The status catalogue (DENY INSERT for the runtime login – only migrations add codes). Sort order 45: after LOCKED, before HOLD.
INSERT prop.PropertyStatusCode (DimensionCode, StatusCode, DefaultLabelVi, DefaultLabelEn, IsInitial, IsTerminal, SemanticGroup, SortOrder)
SELECT N'SALES', N'SUSPENDED', N'Tạm ngưng giao dịch', N'Suspended', 0, 0, N'INVENTORY', 45
WHERE NOT EXISTS (SELECT 1 FROM prop.PropertyStatusCode WHERE DimensionCode = N'SALES' AND StatusCode = N'SUSPENDED');
GO

-- Same procedure as V109; only change: LockReason/LockedBy are kept for SUSPENDED as for LOCKED (CK_prop_Property_24).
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
            LockReason = CASE WHEN @ToStatus IN ('LOCKED', 'SUSPENDED') THEN @LockReason END,
            LockedBy = CASE WHEN @ToStatus IN ('LOCKED', 'SUSPENDED') THEN @UserId END,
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
GRANT EXECUTE ON OBJECT::prop.usp_ApplyPropertyStatus TO landbase_runtime;
GO
