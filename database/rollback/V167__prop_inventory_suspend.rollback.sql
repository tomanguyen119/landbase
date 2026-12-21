-- Rollback of V167 (ADR-114). Run by the DBA with the migrator account, only after confirming with the business owner.
-- Data-preserving: refuses while any property is SUSPENDED or any type uses OFFICE/WAREHOUSE (resume / re-categorise them first) – nothing is
-- deleted or silently changed. Afterwards regenerate the baseline from a model without the new codes (or keep the wider CHECKs: harmless).
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM prop.Property WHERE SalesStatus = 'SUSPENDED')
    THROW 51167, 'V167 rollback refused: properties are SUSPENDED. Resume them first.', 1;
IF EXISTS (SELECT 1 FROM prop.PropertyType WHERE Category IN ('OFFICE', 'WAREHOUSE'))
    THROW 51167, 'V167 rollback refused: property types use OFFICE/WAREHOUSE. Change their category first.', 1;
IF EXISTS (SELECT 1 FROM prop.PropertyStatusHistory WHERE DimensionCode = 'SALES' AND (FromStatus = 'SUSPENDED' OR ToStatus = 'SUSPENDED'))
    PRINT 'Note: status history mentions SUSPENDED; the history is kept (append-only) and the catalogue row is kept for its labels.';
ELSE
    DELETE prop.PropertyStatusCode WHERE DimensionCode = N'SALES' AND StatusCode = N'SUSPENDED';
ALTER TABLE prop.Property DROP CONSTRAINT CK_prop_Property_1;
ALTER TABLE prop.Property ADD CONSTRAINT CK_prop_Property_1 CHECK (SalesStatus IN ('NOT_RELEASED','READY_FOR_SALE','AVAILABLE','LOCKED','HOLD','BOOKED','DEPOSITED','CONTRACT_SIGNED','LIQUIDATING','CANCELLED'));
ALTER TABLE prop.Property DROP CONSTRAINT CK_prop_Property_8;
ALTER TABLE prop.Property ADD CONSTRAINT CK_prop_Property_8 CHECK (SalesStatus NOT IN ('NOT_RELEASED','READY_FOR_SALE','AVAILABLE','LOCKED') OR (PaymentStatus = 'NONE' AND HandoverStatus = 'NOT_PLANNED' AND OccupancyStatus = 'NOT_IN_USE' AND WarrantyStatus = 'NOT_STARTED'));
ALTER TABLE prop.Property DROP CONSTRAINT CK_prop_Property_24;
ALTER TABLE prop.Property ADD CONSTRAINT CK_prop_Property_24 CHECK (SalesStatus <> 'LOCKED' OR LockReason IS NOT NULL);
ALTER TABLE prop.PropertyType DROP CONSTRAINT CK_prop_PropertyType_Category;
ALTER TABLE prop.PropertyType ADD CONSTRAINT CK_prop_PropertyType_Category CHECK ([Category] IN (N'APARTMENT', N'SHOPHOUSE', N'TOWNHOUSE', N'VILLA', N'LAND_PLOT', N'OFFICETEL', N'CONDOTEL', N'COMMERCIAL_UNIT', N'PARKING', N'OTHER'));
COMMIT;
GO
-- Restore the procedure of V109 (LockReason only for LOCKED).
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

DELETE FROM dbo.SchemaVersion WHERE Version = 167;   -- lets the migrator apply V167 again later
GO
