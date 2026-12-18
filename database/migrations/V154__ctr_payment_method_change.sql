-- =============================================================================
-- LANDBASE – V154 Payment method change after the quotation was accepted (ctr / sal / col; hand-written; ADR-090, BQ-182)
-- A request (ctr.PaymentMethodChange) is approved through workflow PAYMENT_METHOD_CHANGE. Before signing it replaces the accepted quotation
-- (ACCEPTED → SUPERSEDED, a recomputed one is accepted) and moves a DRAFT contract to a new version with the new values; after signing it is an
-- amendment: a new CONTRACT schedule version holds the unpaid remainder re-scheduled by the new method, the installments that carry money move
-- to it with their allocations (never changed), the open ones are SUPERSEDED (kept, not deleted). Money still changes only through procedures.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ------------------------------------------------------------------------------------------------ the request
DENY DELETE ON OBJECT::ctr.PaymentMethodChange TO landbase_runtime;
DENY UPDATE ON OBJECT::ctr.PaymentMethodChange (TenantId, LegalEntityId, ChangeNo, TransactionId, ProjectId, ContractId, Phase, FromQuotationId, FromPlanId,
    ToPlanId, FromTotalPrice, ToTotalPrice, PaidAmount, Reason, PreviewJson, Fingerprint, ApprovalVariant, ConsentChannel, EvidenceDocumentId, SubmittedBy, SubmittedAt, DocumentId,
    RepricerCode, FormulaCode, FormulaVersionNo, RepriceJson,
    CreatedAt, CreatedBy) TO landbase_runtime;
GO
IF OBJECT_ID(N'ctr.PaymentMethodChangeNo', N'SO') IS NULL CREATE SEQUENCE ctr.PaymentMethodChangeNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 20;
GO
GRANT UPDATE ON OBJECT::ctr.PaymentMethodChangeNo TO landbase_runtime;
GO

-- PENDING_APPROVAL → APPROVED / REJECTED / WITHDRAWN; all three are final and the outcome is fixed.
CREATE OR ALTER TRIGGER ctr.TR_PaymentMethodChange_Transition ON ctr.PaymentMethodChange AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status AND NOT (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'REJECTED', 'WITHDRAWN')))
                  OR (d.Status <> 'PENDING_APPROVAL'
                      AND (i.IsDeleted <> d.IsDeleted OR ISNULL(i.ApprovedBy, 0) <> ISNULL(d.ApprovedBy, 0)
                        OR ISNULL(i.EffectiveDate, '19000101') <> ISNULL(d.EffectiveDate, '19000101')
                        OR ISNULL(i.NewQuotationId, 0) <> ISNULL(d.NewQuotationId, 0) OR ISNULL(i.NewScheduleId, 0) <> ISNULL(d.NewScheduleId, 0)
                        OR ISNULL(i.ContractVersionNo, 0) <> ISNULL(d.ContractVersionNo, 0) OR ISNULL(i.CloseReason, N'') <> ISNULL(d.CloseReason, N''))))
        THROW 51154, 'CTR_PAYMENT_METHOD_CHANGE_TRANSITION: invalid payment method change transition.', 1;
END;
GO

-- ------------------------------------------------------------------------------------------------ contract values: DRAFT only
-- V112 denies every update of the values copied from the quotation, and that stays: the runtime login still cannot write them. An approved
-- change before signing moves a DRAFT contract to the new accepted quotation only through this procedure (ownership chain), which touches a
-- DRAFT contract at the expected version and nothing else; the trigger below also keeps the values frozen outside DRAFT → DRAFT.
CREATE OR ALTER PROCEDURE ctr.usp_ApplyPaymentMethodChangeValues
    @ContractId bigint, @CurrentVersionNo int, @NewVersionNo int, @QuotationId bigint, @PlanId bigint, @ExVat decimal(19,4), @Land decimal(19,4),
    @Vat decimal(19,4), @Fee decimal(19,4), @IncVat decimal(19,4), @ExpectedSignDate date, @UserId bigint
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @NewVersionNo <> @CurrentVersionNo + 1 THROW 51156, 'CTR_PAYMENT_METHOD_CHANGE_VALUES: the new version must follow the current one.', 1;
    UPDATE ctr.Contract SET QuotationId = @QuotationId, PaymentPlanTemplateId = @PlanId, ContractValueExVat = @ExVat, LandValueDeductible = @Land,
        VatAmount = @Vat, MaintenanceFee = @Fee, ContractValueIncVat = @IncVat, CurrentVersionNo = @NewVersionNo, ExpectedSignDate = @ExpectedSignDate,
        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE Id = @ContractId AND Status = 'DRAFT' AND CurrentVersionNo = @CurrentVersionNo AND IsDeleted = 0;
    SELECT @@ROWCOUNT;
END;
GO
GRANT EXECUTE ON OBJECT::ctr.usp_ApplyPaymentMethodChangeValues TO landbase_runtime;
GO
-- An amendment version never changes: V112 already denies UPDATE on ctr.ContractVersion.

CREATE OR ALTER TRIGGER ctr.TR_Contract_Transition ON ctr.Contract AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('LEGAL_REVIEW', 'CANCELLED'))
                       OR (d.Status = 'LEGAL_REVIEW' AND i.Status IN ('DRAFT', 'PENDING_APPROVAL', 'CANCELLED'))
                       OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))
                       OR (d.Status = 'APPROVED' AND i.Status IN ('SIGNED', 'CANCELLED'))
                       OR (d.Status = 'SIGNED' AND i.Status IN ('TERMINATED', 'LIQUIDATED'))
                       OR (d.Status = 'TERMINATED' AND i.Status = 'LIQUIDATED')))
        THROW 51096, 'CTR_CONTRACT_TRANSITION: invalid contract transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (d.Status <> 'DRAFT' AND (i.CurrentVersionNo <> d.CurrentVersionNo OR i.TemplateId <> d.TemplateId
                                              OR i.SignerUserId <> d.SignerUserId OR i.ExpectedSignDate <> d.ExpectedSignDate))
                  OR (d.ApprovedVersionNo IS NOT NULL AND d.Status NOT IN ('DRAFT', 'LEGAL_REVIEW', 'PENDING_APPROVAL')
                      AND (ISNULL(i.ApprovedVersionNo, 0) <> d.ApprovedVersionNo OR ISNULL(i.ApprovedBy, 0) <> ISNULL(d.ApprovedBy, 0)))
                  OR (d.Status IN ('SIGNED', 'TERMINATED', 'LIQUIDATED', 'CANCELLED')
                      AND (i.IsDeleted <> d.IsDeleted OR ISNULL(i.SignedDate, '19000101') <> ISNULL(d.SignedDate, '19000101')
                        OR ISNULL(i.SignedDocumentId, 0) <> ISNULL(d.SignedDocumentId, 0) OR ISNULL(i.SignedVerifiedBy, 0) <> ISNULL(d.SignedVerifiedBy, 0)
                        OR ISNULL(i.CancelReason, N'') <> ISNULL(d.CancelReason, N'')))
                  OR (i.Status = 'SIGNED' AND d.Status <> 'SIGNED' AND i.CurrentVersionNo <> ISNULL(i.ApprovedVersionNo, -1)))
        THROW 51097, 'CTR_CONTRACT_FROZEN: this contract field cannot change in this status.', 1;
    -- ADR-090: the values copied from the accepted quotation change only on a DRAFT that stays DRAFT (approved payment method change).
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (d.Status <> 'DRAFT' OR i.Status <> 'DRAFT')
                 AND (i.QuotationId <> d.QuotationId OR i.PaymentPlanTemplateId <> d.PaymentPlanTemplateId OR i.ContractValueExVat <> d.ContractValueExVat
                   OR i.LandValueDeductible <> d.LandValueDeductible OR i.VatAmount <> d.VatAmount OR i.MaintenanceFee <> d.MaintenanceFee
                   OR i.ContractValueIncVat <> d.ContractValueIncVat))
        THROW 51097, 'CTR_CONTRACT_FROZEN: the contract values change only on a draft (payment method change, ADR-090).', 1;
END;
GO

-- ------------------------------------------------------------------------------------------------ quotation: ACCEPTED → SUPERSEDED
-- V109 state machine + the accepted quotation replaced by an approved payment method change (amounts stay frozen).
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
                       OR (d.Status = 'ISSUED' AND i.Status IN ('ACCEPTED', 'EXPIRED', 'SUPERSEDED', 'CANCELLED'))
                       OR (d.Status = 'ACCEPTED' AND i.Status = 'SUPERSEDED')))
        THROW 51084, 'SAL_QUOTATION_TRANSITION: invalid quotation transition.', 1;
END;
GO

-- ------------------------------------------------------------------------------------------------ schedules: amendment
DENY UPDATE ON OBJECT::col.PaymentSchedule (AmendedFromScheduleId, AmendmentEffectiveDate) TO landbase_runtime;
DENY UPDATE ON OBJECT::col.Installment (SupersededOn, PenaltyScheduleId) TO landbase_runtime;
GO

-- Installment (V113) + SUPERSEDED: reached only from an open status (by col.usp_SupersedeForAmendment), final.
CREATE OR ALTER TRIGGER col.TR_Installment_Transition ON col.Installment AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND ((d.Status IN ('WAIVED', 'CANCELLED', 'SUPERSEDED'))
                   OR (d.Status = 'PAID' AND NOT (i.AmountPaid < d.AmountPaid AND i.PaidAt IS NULL))
                   OR (i.Status = 'CANCELLED' AND i.AmountPaid > 0)
                   OR (i.Status = 'SUPERSEDED' AND d.Status NOT IN ('NOT_DUE', 'DUE', 'PARTIALLY_PAID', 'OVERDUE'))
                   OR (i.Status = 'DUE' AND i.AmountPaid > 0) OR (i.Status = 'PARTIALLY_PAID' AND i.AmountPaid = 0)))
        THROW 51092, 'COL_INSTALLMENT_TRANSITION: invalid installment transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status = 'SUPERSEDED' AND (i.AmountPaid <> d.AmountPaid OR i.AmountWaived <> d.AmountWaived))
        THROW 51092, 'COL_INSTALLMENT_TRANSITION: a superseded installment keeps its money as it was.', 1;
END;
GO

-- Amendment of a contract schedule (ADR-090). The caller has made @FromScheduleId SUPERSEDED and created @ToScheduleId (current, active,
-- AmendedFromScheduleId = @FromScheduleId) with the re-scheduled remainder. Here, in one statement group: the open installments of the old
-- schedule become SUPERSEDED on the effective date (their unpaid part is in the new schedule); the installments that carry money – paid,
-- partly paid or waived – move to the new schedule with their allocations untouched, remembering the schedule whose penalty policy applied
-- to them. Nothing is deleted; no amount changes.
CREATE OR ALTER PROCEDURE col.usp_SupersedeForAmendment
    @FromScheduleId bigint, @ToScheduleId bigint, @EffectiveDate date, @UserId bigint
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @ftx bigint, @fstatus nvarchar(30), @fkind nvarchar(30), @fcur bit, @ttx bigint, @tstatus nvarchar(30), @tkind nvarchar(30), @tcur bit,
            @tfrom bigint, @teff date;
    SELECT @ftx = TransactionId, @fstatus = Status, @fkind = ScheduleKind, @fcur = IsCurrent
    FROM col.PaymentSchedule WITH (UPDLOCK, ROWLOCK) WHERE Id = @FromScheduleId AND IsDeleted = 0;
    SELECT @ttx = TransactionId, @tstatus = Status, @tkind = ScheduleKind, @tcur = IsCurrent, @tfrom = AmendedFromScheduleId, @teff = AmendmentEffectiveDate
    FROM col.PaymentSchedule WITH (UPDLOCK, ROWLOCK) WHERE Id = @ToScheduleId AND IsDeleted = 0;
    IF @ftx IS NULL OR @ttx IS NULL OR @ftx <> @ttx OR @fkind <> 'CONTRACT' OR @tkind <> 'CONTRACT' OR @fstatus <> 'SUPERSEDED' OR @fcur <> 0
       OR @tstatus <> 'ACTIVE' OR @tcur <> 1 OR ISNULL(@tfrom, 0) <> @FromScheduleId OR @teff IS NULL OR @teff <> @EffectiveDate
        THROW 51155, 'COL_SCHEDULE_AMEND_INVALID: supersede from the old contract schedule to its amendment.', 1;
    IF EXISTS (SELECT 1 FROM col.Installment m JOIN col.Installment n ON n.ScheduleId = @ToScheduleId AND n.SeqNo = m.SeqNo
               WHERE m.ScheduleId = @FromScheduleId AND m.IsDeleted = 0 AND (m.AmountPaid > 0 OR m.AmountWaived > 0))
        THROW 51155, 'COL_SCHEDULE_AMEND_INVALID: the new installments must be numbered after the ones that move.', 1;
    UPDATE col.Installment SET Status = 'SUPERSEDED', SupersededOn = @EffectiveDate, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE ScheduleId = @FromScheduleId AND IsDeleted = 0 AND Status IN ('NOT_DUE', 'DUE', 'PARTIALLY_PAID', 'OVERDUE');
    UPDATE col.Installment SET ScheduleId = @ToScheduleId, PenaltyScheduleId = ISNULL(PenaltyScheduleId, @FromScheduleId), UpdatedAt = SYSUTCDATETIME(),
        UpdatedBy = @UserId
    WHERE ScheduleId = @FromScheduleId AND IsDeleted = 0 AND (AmountPaid > 0 OR AmountWaived > 0);
END;
GO
GRANT EXECUTE ON OBJECT::col.usp_SupersedeForAmendment TO landbase_runtime;
GO

-- Report Studio / dashboards (V117): the unpaid part of a superseded installment is owed through the amendment's installments, not twice.
CREATE OR ALTER VIEW rpt.vw_Installment AS
SELECT i.Id, i.TenantId, i.LegalEntityId, i.ProjectId, i.TransactionId, i.Component, i.DueDate, i.GraceDays, i.AmountDue, i.AmountPaid, i.AmountWaived,
       CASE WHEN i.Status = 'SUPERSEDED' THEN CAST(0 AS decimal(19,4)) ELSE i.AmountDue - i.AmountPaid - i.AmountWaived END AS OutstandingAmount, i.Status
FROM col.Installment i
JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId AND s.IsCurrent = 1 AND s.Status = 'ACTIVE' AND s.IsDeleted = 0
WHERE i.IsDeleted = 0 AND i.Status NOT IN ('CANCELLED');
GO
