-- =============================================================================
-- LANDBASE – V146 Promotions (ADR-083): guards of sal.PromotionReservation
-- (hand-written; the table and its CHECKs come from the model). A reservation is never deleted nor re-pointed: its status moves
-- RESERVED → CONFIRMED / RELEASED, CONFIRMED → RELEASED (transaction cancelled), and RELEASED is final. The amount is fixed when reserved.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY DELETE ON OBJECT::sal.PromotionReservation TO landbase_runtime;
DENY UPDATE ON OBJECT::sal.PromotionReservation (TenantId, LegalEntityId, ProjectId, SalesPolicyId, PolicyCode, QuotationId, TransactionId, PropertyId,
    CustomerId, Effect, BenefitKind, Amount, CreatedAt, CreatedBy) TO landbase_runtime;
GO

CREATE OR ALTER TRIGGER sal.TR_PromotionReservation_Status ON sal.PromotionReservation AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'RESERVED' AND i.Status IN ('CONFIRMED','RELEASED')) OR (d.Status = 'CONFIRMED' AND i.Status = 'RELEASED')))
        THROW 51146, N'SAL_PROMOTION_RESERVATION_TRANSITION: trạng thái suất khuyến mãi không đổi ngược được.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id WHERE d.Status = 'RELEASED')
        THROW 51146, N'SAL_PROMOTION_RESERVATION_TRANSITION: suất đã trả không sửa được.', 1;
END;
GO

-- Report Studio dataset PROMOTIONS (ADR-083): one row per reserved promotion (quotation × applied policy). CountsInQuota = still counting now
-- (confirmed, or reserved and not expired); amounts split into price reduction and declared value of non-price benefits (gifts are a cost).
CREATE OR ALTER VIEW rpt.vw_PromotionUsage AS
SELECT r.Id, r.TenantId, r.LegalEntityId, r.ProjectId, r.PolicyCode, r.TransactionId, r.PropertyId, r.Effect, ISNULL(r.BenefitKind, N'') AS BenefitKind,
       r.Status, CAST(DATEADD(HOUR, 7, r.CreatedAt) AS date) AS ReservedDate,
       CASE WHEN r.Effect = 'PRICE_REDUCTION' THEN r.Amount ELSE CAST(0 AS decimal(19,4)) END AS DiscountAmount,
       CASE WHEN r.Effect = 'NON_PRICE_BENEFIT' THEN r.Amount ELSE CAST(0 AS decimal(19,4)) END AS BenefitAmount,
       CASE WHEN r.Status = 'CONFIRMED' THEN 1 ELSE 0 END AS ConfirmedCount,
       CASE WHEN r.Status = 'CONFIRMED' OR (r.Status = 'RESERVED' AND (r.ExpiresAt IS NULL OR r.ExpiresAt > SYSUTCDATETIME())) THEN 1 ELSE 0 END AS CountsInQuota
FROM sal.PromotionReservation r
WHERE r.IsDeleted = 0;
GO
