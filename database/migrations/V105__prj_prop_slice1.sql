-- =============================================================================
-- LANDBASE – V105 Project (prj) and Property (prop) slice 1: runtime grants, the only write path of property statuses, status catalogue
-- (hand-written, same principles as V100; design: 02 §3, §5 and 10 §2–§4, §7.1)
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
GRANT SELECT, INSERT, UPDATE ON SCHEMA::prj TO landbase_runtime;
GRANT SELECT, INSERT, UPDATE ON SCHEMA::prop TO landbase_runtime;
GO
-- Business records are soft-deleted (IsDeleted), never removed. (Object-level DENY: a schema-level DENY would also override the GRANT
-- below.) A project membership that has started ends by ValidTo; one that has not started yet may be removed (audited).
DENY DELETE ON OBJECT::prj.Project TO landbase_runtime;
DENY DELETE ON OBJECT::prj.ProjectPhase TO landbase_runtime;
DENY DELETE ON OBJECT::prj.Subdivision TO landbase_runtime;
DENY DELETE ON OBJECT::prop.PropertyType TO landbase_runtime;
DENY DELETE ON OBJECT::prop.Property TO landbase_runtime;
DENY DELETE ON OBJECT::prop.PropertyStatusDimension TO landbase_runtime;
DENY DELETE ON OBJECT::prop.PropertyStatusCode TO landbase_runtime;
DENY DELETE ON OBJECT::prop.PropertyStatusHistory TO landbase_runtime;
GRANT DELETE ON OBJECT::prj.ProjectMember TO landbase_runtime;
-- The sales gate of a subdivision is opened/closed only by an approved M05 sales-gate decision (02 §4) – not implemented yet, so nobody
-- at runtime can change it: every subdivision stays CLOSED and no property can be released for sale.
DENY UPDATE ON OBJECT::prj.Subdivision (SalesGateLevel, SalesGateChangedAt) TO landbase_runtime;
-- Status catalogue: changed by migration only (10 §3.1).
DENY INSERT, UPDATE ON OBJECT::prop.PropertyStatusDimension TO landbase_runtime;
DENY INSERT, UPDATE ON OBJECT::prop.PropertyStatusCode TO landbase_runtime;
-- Status history is evidence: append-only.
DENY UPDATE ON OBJECT::prop.PropertyStatusHistory TO landbase_runtime;
-- The seven status dimensions and their companions are written only by prop.usp_ApplyPropertyStatus (called by PropertyStatusService,
-- 10 §4.2): no other UPDATE can touch them. The procedure is owned by dbo like the table, so ownership chaining lets it write.
DENY UPDATE ON OBJECT::prop.Property (SalesStatus, PaymentStatus, ConstructionStatus, HandoverStatus, LegalStatus, OccupancyStatus,
    WarrantyStatus, StatusVersion, SalesStatusAt, PaymentStatusAt, ConstructionStatusAt, HandoverStatusAt, LegalStatusAt, OccupancyStatusAt,
    WarrantyStatusAt, EligibilityFailed, OpenDefectCount, OpenWarrantyRequestCount, OpenComplaintCount, ActualHandoverDate, HandoverAreaM2,
    ActiveTransactionId, LockReason, LockedBy) TO landbase_runtime;
GO
-- INSERT cannot be denied per column: a new property must start in the initial status of every dimension (10 §2.2).
CREATE OR ALTER TRIGGER prop.TR_Property_InitialStatus ON prop.Property AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted
               WHERE SalesStatus <> 'NOT_RELEASED' OR PaymentStatus <> 'NONE' OR ConstructionStatus <> 'NOT_STARTED'
                  OR HandoverStatus <> 'NOT_PLANNED' OR LegalStatus <> 'DOSSIER_INCOMPLETE' OR OccupancyStatus <> 'NOT_IN_USE'
                  OR WarrantyStatus <> 'NOT_STARTED' OR StatusVersion <> 0 OR EligibilityFailed <> 0 OR OpenDefectCount <> 0
                  OR OpenWarrantyRequestCount <> 0 OR OpenComplaintCount <> 0 OR ActualHandoverDate IS NOT NULL OR HandoverAreaM2 IS NOT NULL
                  OR ActiveTransactionId IS NOT NULL OR LockReason IS NOT NULL OR LockedBy IS NOT NULL)
        THROW 51030, 'PROP_STATUS_INITIAL: a property is created in the initial status of every dimension.', 1;
END;
GO
-- Applies one validated status change. All rules (transition, permission, guards, cross-dimension constraints) are checked by the service
-- under UPDLOCK before the call; this procedure re-checks the optimistic version and the from-status so a change can never be applied twice
-- or on a stale read. Static SQL per dimension (no dynamic SQL). Row-level security still applies inside.
CREATE OR ALTER PROCEDURE prop.usp_ApplyPropertyStatus
    @PropertyId bigint, @DimensionCode nvarchar(50), @FromStatus nvarchar(50), @ToStatus nvarchar(50), @ExpectedVersion int,
    @UserId bigint = NULL, @At datetime2(3), @LockReason nvarchar(500) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF NOT EXISTS (SELECT 1 FROM prop.PropertyStatusCode WHERE DimensionCode = @DimensionCode AND StatusCode = @ToStatus)
        THROW 51031, 'PROP_STATUS_UNKNOWN: unknown status for the dimension.', 1;
    DECLARE @n int = 0;
    IF @DimensionCode = 'SALES'
    BEGIN
        UPDATE prop.Property
        SET SalesStatus = @ToStatus, SalesStatusAt = @At, StatusVersion = StatusVersion + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId,
            LockReason = CASE WHEN @ToStatus = 'LOCKED' THEN @LockReason END,
            LockedBy = CASE WHEN @ToStatus = 'LOCKED' THEN @UserId END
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
-- Status catalogue (10 §2.1, §2.2). Idempotent.
INSERT prop.PropertyStatusDimension (DimensionCode, Name, OwnerModule, ChangeMode, SortOrder)
SELECT v.DimensionCode, v.Name, v.OwnerModule, v.ChangeMode, v.SortOrder FROM (VALUES
    (N'SALES', N'Kinh doanh', N'sal', N'MIXED', 1),
    (N'PAYMENT', N'Thanh toán', N'col', N'DERIVED', 2),
    (N'CONSTRUCTION', N'Thi công & kỹ thuật', N'prj', N'MIXED', 3),
    (N'HANDOVER', N'Bàn giao', N'hdo', N'COMMAND', 4),
    (N'LEGAL', N'Pháp lý (GCN)', N'lgl', N'EVENT', 5),
    (N'OCCUPANCY', N'Khai thác sử dụng', N'hdo', N'COMMAND', 6),
    (N'WARRANTY', N'Bảo hành', N'hdo', N'MIXED', 7)
) v (DimensionCode, Name, OwnerModule, ChangeMode, SortOrder)
WHERE NOT EXISTS (SELECT 1 FROM prop.PropertyStatusDimension x WHERE x.DimensionCode = v.DimensionCode);
INSERT prop.PropertyStatusCode (DimensionCode, StatusCode, DefaultLabelVi, DefaultLabelEn, IsInitial, IsTerminal, SemanticGroup, SortOrder)
SELECT v.* FROM (VALUES
    (N'SALES', N'NOT_RELEASED', N'Chưa mở bán', N'Not released', 1, 0, N'INVENTORY', 10),
    (N'SALES', N'READY_FOR_SALE', N'Sẵn sàng mở bán', N'Ready for sale', 0, 0, N'INVENTORY', 20),
    (N'SALES', N'AVAILABLE', N'Đang mở bán', N'Available', 0, 0, N'INVENTORY', 30),
    (N'SALES', N'LOCKED', N'Khóa quỹ căn', N'Locked', 0, 0, N'INVENTORY', 40),
    (N'SALES', N'HOLD', N'Đang giữ chỗ', N'On hold', 0, 0, N'RESERVED', 50),
    (N'SALES', N'BOOKED', N'Đang booking', N'Booked', 0, 0, N'RESERVED', 60),
    (N'SALES', N'DEPOSITED', N'Đã đặt cọc', N'Deposited', 0, 0, N'RESERVED', 70),
    (N'SALES', N'CONTRACT_SIGNED', N'Đã ký hợp đồng', N'Contract signed', 0, 0, N'SOLD', 80),
    (N'SALES', N'LIQUIDATING', N'Đang thanh lý', N'Liquidating', 0, 0, N'SOLD', 90),
    (N'SALES', N'CANCELLED', N'Đã hủy giao dịch', N'Transaction cancelled', 0, 0, N'CLOSED', 100),
    (N'PAYMENT', N'NONE', N'Chưa phát sinh thanh toán', N'No payment', 1, 0, NULL, 10),
    (N'PAYMENT', N'ON_TRACK', N'Đang thanh toán đúng tiến độ', N'On track', 0, 0, NULL, 20),
    (N'PAYMENT', N'AWAITING_PAYMENT', N'Chờ thanh toán', N'Awaiting payment', 0, 0, NULL, 30),
    (N'PAYMENT', N'PARTIALLY_PAID', N'Đã thanh toán một phần', N'Partially paid', 0, 0, NULL, 40),
    (N'PAYMENT', N'OVERDUE', N'Chậm thanh toán', N'Overdue', 0, 0, NULL, 50),
    (N'PAYMENT', N'FULLY_PAID', N'Đã hoàn thành nghĩa vụ thanh toán', N'Fully paid', 0, 1, NULL, 60),
    (N'PAYMENT', N'REFUND_PROCESSING', N'Đang xử lý hoàn tiền', N'Refund processing', 0, 0, NULL, 70),
    (N'PAYMENT', N'REFUNDED', N'Đã hoàn tiền', N'Refunded', 0, 1, NULL, 80),
    (N'CONSTRUCTION', N'NOT_STARTED', N'Chưa thi công', N'Not started', 1, 0, NULL, 10),
    (N'CONSTRUCTION', N'FOUNDATION', N'Đang thi công phần móng', N'Foundation', 0, 0, NULL, 20),
    (N'CONSTRUCTION', N'STRUCTURE', N'Đang thi công phần thô', N'Structure', 0, 0, NULL, 30),
    (N'CONSTRUCTION', N'FINISHING', N'Đang hoàn thiện', N'Finishing', 0, 0, NULL, 40),
    (N'CONSTRUCTION', N'INTERNAL_INSPECTION', N'Đang nghiệm thu nội bộ', N'Internal inspection', 0, 0, NULL, 50),
    (N'CONSTRUCTION', N'AWAITING_ACCEPTANCE', N'Chờ nghiệm thu', N'Awaiting acceptance', 0, 0, NULL, 60),
    (N'CONSTRUCTION', N'TECHNICALLY_ACCEPTED', N'Đã nghiệm thu kỹ thuật', N'Technically accepted', 0, 0, NULL, 70),
    (N'CONSTRUCTION', N'HANDOVER_READY', N'Đủ điều kiện bàn giao (kỹ thuật)', N'Handover ready (technical)', 0, 0, NULL, 80),
    (N'CONSTRUCTION', N'NOT_HANDOVER_READY', N'Chưa đủ điều kiện bàn giao (kỹ thuật)', N'Not handover ready (technical)', 0, 0, NULL, 90),
    (N'HANDOVER', N'NOT_PLANNED', N'Chưa lập kế hoạch', N'Not planned', 1, 0, NULL, 10),
    (N'HANDOVER', N'PENDING_ELIGIBILITY', N'Chờ kiểm tra điều kiện', N'Pending eligibility', 0, 0, NULL, 20),
    (N'HANDOVER', N'ELIGIBLE', N'Đủ điều kiện bàn giao', N'Eligible', 0, 0, NULL, 30),
    (N'HANDOVER', N'AWAITING_REGISTRATION', N'Chờ khách hàng đăng ký', N'Awaiting registration', 0, 0, NULL, 40),
    (N'HANDOVER', N'SCHEDULED', N'Đã đặt lịch', N'Scheduled', 0, 0, NULL, 50),
    (N'HANDOVER', N'NOTIFIED', N'Đã gửi thông báo', N'Notified', 0, 0, NULL, 60),
    (N'HANDOVER', N'INSPECTING', N'Đang kiểm tra hiện trạng', N'Inspecting', 0, 0, NULL, 70),
    (N'HANDOVER', N'MINUTES_DRAFTING', N'Đang lập biên bản', N'Minutes drafting', 0, 0, NULL, 80),
    (N'HANDOVER', N'HANDED_OVER_WITH_DEFECTS', N'Bàn giao có tồn tại cần khắc phục', N'Handed over with defects', 0, 0, N'HANDED', 90),
    (N'HANDOVER', N'HANDED_OVER', N'Đã bàn giao', N'Handed over', 0, 1, N'HANDED', 100),
    (N'HANDOVER', N'REFUSED', N'Khách hàng từ chối nhận', N'Refused', 0, 0, NULL, 110),
    (N'HANDOVER', N'POSTPONED', N'Hoãn bàn giao', N'Postponed', 0, 0, NULL, 120),
    (N'HANDOVER', N'APPOINTMENT_CANCELLED', N'Hủy lịch', N'Appointment cancelled', 0, 0, NULL, 130),
    (N'LEGAL', N'DOSSIER_INCOMPLETE', N'Chưa hoàn thiện hồ sơ', N'Dossier incomplete', 1, 0, NULL, 10),
    (N'LEGAL', N'DOSSIER_IN_PROGRESS', N'Đang hoàn thiện hồ sơ', N'Dossier in progress', 0, 0, NULL, 20),
    (N'LEGAL', N'DOSSIER_COMPLETE', N'Đủ hồ sơ theo yêu cầu', N'Dossier complete', 0, 0, NULL, 30),
    (N'LEGAL', N'CERTIFICATE_PROCESSING', N'Đang thực hiện thủ tục cấp GCN', N'Certificate processing', 0, 0, NULL, 40),
    (N'LEGAL', N'CERTIFICATE_ISSUED', N'Đã cấp GCN', N'Certificate issued', 0, 0, NULL, 50),
    (N'LEGAL', N'CERTIFICATE_DELIVERED', N'Đã bàn giao GCN', N'Certificate delivered', 0, 1, NULL, 60),
    (N'OCCUPANCY', N'NOT_IN_USE', N'Chưa đưa vào sử dụng', N'Not in use', 1, 0, NULL, 10),
    (N'OCCUPANCY', N'HANDED_OVER', N'Đã bàn giao', N'Handed over', 0, 0, NULL, 20),
    (N'OCCUPANCY', N'IN_USE', N'Đang sử dụng', N'In use', 0, 0, NULL, 30),
    (N'OCCUPANCY', N'LEASED', N'Đang cho thuê', N'Leased', 0, 0, NULL, 40),
    (N'WARRANTY', N'NOT_STARTED', N'Chưa bắt đầu bảo hành', N'Not started', 1, 0, NULL, 10),
    (N'WARRANTY', N'UNDER_WARRANTY', N'Đang bảo hành', N'Under warranty', 0, 0, NULL, 20),
    (N'WARRANTY', N'WARRANTY_ENDED', N'Đã kết thúc bảo hành', N'Warranty ended', 0, 1, NULL, 30)
) v (DimensionCode, StatusCode, DefaultLabelVi, DefaultLabelEn, IsInitial, IsTerminal, SemanticGroup, SortOrder)
WHERE NOT EXISTS (SELECT 1 FROM prop.PropertyStatusCode x WHERE x.DimensionCode = v.DimensionCode AND x.StatusCode = v.StatusCode);
GO
