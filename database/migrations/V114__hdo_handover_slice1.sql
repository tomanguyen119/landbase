-- =============================================================================
-- LANDBASE – V114 Handover slice 1 (hdo) (hand-written; design: 10 §7.2, §8.1, 05 §7 hdo.*; ADR-022)
-- A unit is handed over only by the completion command: the item state machine is enforced here, HANDED_OVER needs signed minutes and a
-- confirmed PASS eligibility check, signed minutes and check results never change (minutes are only voided), history is append-only.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::hdo TO landbase_runtime;
GO
DENY DELETE ON OBJECT::hdo.HandoverPlan TO landbase_runtime;
DENY DELETE ON OBJECT::hdo.HandoverItem TO landbase_runtime;
DENY DELETE ON OBJECT::hdo.HandoverItemStatusHistory TO landbase_runtime;
DENY DELETE ON OBJECT::hdo.EligibilityCheck TO landbase_runtime;
DENY DELETE ON OBJECT::hdo.EligibilityCheckResult TO landbase_runtime;
DENY DELETE ON OBJECT::hdo.HandoverMinutes TO landbase_runtime;
DENY UPDATE ON OBJECT::hdo.HandoverItemStatusHistory TO landbase_runtime;
DENY UPDATE ON OBJECT::hdo.EligibilityCheckResult TO landbase_runtime;
DENY UPDATE ON OBJECT::hdo.HandoverPlan (TenantId, LegalEntityId, PlanNo, ProjectId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::hdo.HandoverItem (TenantId, LegalEntityId, PlanId, ProjectId, PropertyId, TransactionId, ContractId, CustomerId, AttemptNo,
    CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::hdo.EligibilityCheck (TenantId, LegalEntityId, ItemId, CheckNo, AsOfDate, Outcome, ShortfallAmount, FinancialRuleVersionId,
    CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::hdo.HandoverMinutes (TenantId, LegalEntityId, MinutesNo, ItemId, HandoverDate, HandoverAreaM2, ElectricMeterReading,
    WaterMeterReading, KeysCount, AccessCardsCount, CustomerOpinion, DeveloperOpinion, DeveloperSignerUserId, SigningAuthorityId, SignatureMethod,
    SignedDocumentId, DataSnapshotJson, CreatedAt, CreatedBy) TO landbase_runtime;
GO

IF OBJECT_ID(N'hdo.PlanNo', N'SO') IS NULL CREATE SEQUENCE hdo.PlanNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 20;
IF OBJECT_ID(N'hdo.MinutesNo', N'SO') IS NULL CREATE SEQUENCE hdo.MinutesNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
GO
GRANT UPDATE ON OBJECT::hdo.PlanNo TO landbase_runtime;
GRANT UPDATE ON OBJECT::hdo.MinutesNo TO landbase_runtime;
GO

-- Plan (10 §7.2): DRAFT → PENDING_APPROVAL → APPROVED (or back to DRAFT) → IN_PROGRESS → COMPLETED; CANCELLED and COMPLETED are final.
CREATE OR ALTER TRIGGER hdo.TR_HandoverPlan_Transition ON hdo.HandoverPlan AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                       OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))
                       OR (d.Status = 'APPROVED' AND i.Status IN ('IN_PROGRESS', 'CANCELLED'))
                       OR (d.Status = 'IN_PROGRESS' AND i.Status = 'COMPLETED')))
        THROW 51110, 'HDO_PLAN_TRANSITION: invalid handover plan transition.', 1;
END;
GO

-- Item (10 §8.1): the handover state machine of one attempt. HANDED_OVER only from MINUTES_DRAFTING, with a SIGNED minutes record and the
-- item's latest eligibility check CONFIRMED with outcome PASS; ELIGIBLE only with that check as well.
CREATE OR ALTER TRIGGER hdo.TR_HandoverItem_Transition ON hdo.HandoverItem AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'PENDING_ELIGIBILITY' AND i.Status IN ('ELIGIBLE', 'NOT_ELIGIBLE'))
                       OR (d.Status = 'NOT_ELIGIBLE' AND i.Status IN ('ELIGIBLE', 'PENDING_ELIGIBILITY'))
                       OR (d.Status = 'ELIGIBLE' AND i.Status IN ('AWAITING_REGISTRATION', 'SCHEDULED', 'POSTPONED'))
                       OR (d.Status = 'AWAITING_REGISTRATION' AND i.Status = 'SCHEDULED')
                       OR (d.Status = 'SCHEDULED' AND i.Status IN ('NOTIFIED', 'APPOINTMENT_CANCELLED', 'POSTPONED'))
                       OR (d.Status = 'NOTIFIED' AND i.Status IN ('INSPECTING', 'APPOINTMENT_CANCELLED', 'POSTPONED'))
                       OR (d.Status = 'INSPECTING' AND i.Status IN ('MINUTES_DRAFTING', 'REFUSED'))
                       OR (d.Status = 'MINUTES_DRAFTING' AND i.Status IN ('HANDED_OVER', 'REFUSED'))
                       OR (d.Status IN ('REFUSED', 'POSTPONED') AND i.Status = 'PENDING_ELIGIBILITY')
                       OR (d.Status = 'APPOINTMENT_CANCELLED' AND i.Status = 'AWAITING_REGISTRATION')))
        THROW 51111, 'HDO_ITEM_TRANSITION: invalid handover item transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status AND i.Status IN ('ELIGIBLE', 'HANDED_OVER')
                 AND NOT EXISTS (SELECT 1 FROM hdo.EligibilityCheck c
                                 WHERE c.Id = i.LatestEligibilityCheckId AND c.ItemId = i.Id AND c.Status = 'CONFIRMED' AND c.Outcome = 'PASS'))
        THROW 51112, 'HDO_NOT_ELIGIBLE: a confirmed PASS eligibility check is required.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status AND i.Status = 'HANDED_OVER'
                 AND (NOT EXISTS (SELECT 1 FROM hdo.HandoverMinutes m WHERE m.ItemId = i.Id AND m.Status = 'SIGNED' AND m.IsDeleted = 0)
                      OR i.CompletedBy IN (SELECT m.CreatedBy FROM hdo.HandoverMinutes m WHERE m.ItemId = i.Id AND m.Status = 'SIGNED')))
        THROW 51113, 'HDO_MINUTES_REQUIRED: signed minutes recorded by someone else are required to complete a handover.', 1;
    -- A completed handover is final.
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id WHERE d.Status = 'HANDED_OVER'
               AND (i.Status <> d.Status OR i.ActualHandoverAt <> d.ActualHandoverAt OR i.CompletedBy <> d.CompletedBy))
        THROW 51111, 'HDO_ITEM_TRANSITION: a completed handover is final.', 1;
END;
GO

-- Eligibility check: DRAFT → CONFIRMED | SUPERSEDED; confirmed and superseded checks are final. New items start without a check.
CREATE OR ALTER TRIGGER hdo.TR_EligibilityCheck_Transition ON hdo.EligibilityCheck AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status AND NOT (d.Status = 'DRAFT' AND i.Status IN ('CONFIRMED', 'SUPERSEDED')))
                  OR (d.Status <> 'DRAFT' AND (ISNULL(i.ConfirmedBy, -1) <> ISNULL(d.ConfirmedBy, -1) OR ISNULL(i.ConfirmedAt, '19000101') <> ISNULL(d.ConfirmedAt, '19000101'))))
        THROW 51114, 'HDO_CHECK_TRANSITION: invalid eligibility check transition.', 1;
END;
GO

-- Results are written once, with their check, while it is a draft.
CREATE OR ALTER TRIGGER hdo.TR_EligibilityCheckResult_Insert ON hdo.EligibilityCheckResult AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted r JOIN hdo.EligibilityCheck c ON c.Id = r.CheckId WHERE c.Status <> 'DRAFT')
        THROW 51114, 'HDO_CHECK_TRANSITION: results are added only to a draft check.', 1;
END;
GO

-- Minutes: SIGNED → VOIDED only, and not after the handover was completed; voided minutes are final.
CREATE OR ALTER TRIGGER hdo.TR_HandoverMinutes_Transition ON hdo.HandoverMinutes AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status AND NOT (d.Status = 'SIGNED' AND i.Status = 'VOIDED'))
                  OR (d.Status = 'VOIDED' AND (ISNULL(i.VoidReason, N'') <> ISNULL(d.VoidReason, N'') OR ISNULL(i.VoidedBy, -1) <> ISNULL(d.VoidedBy, -1))))
        THROW 51115, 'HDO_MINUTES_TRANSITION: signed minutes are only voided.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id JOIN hdo.HandoverItem h ON h.Id = i.ItemId
               WHERE i.Status <> d.Status AND h.Status = 'HANDED_OVER')
        THROW 51115, 'HDO_MINUTES_TRANSITION: the minutes of a completed handover are not voided.', 1;
END;
GO
