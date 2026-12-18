-- =============================================================================
-- LANDBASE – V156 Price by payment method from a configured formula (prop / sal / ctr; hand-written; ADR-092)
-- A payment method version may name a formula of group PRICE_BY_PAYMENT_METHOD (ADR-091); the reference is frozen with the version like its
-- penalty policy. A quotation priced by that formula keeps the formula code, the version used and the evaluation snapshot (core.FormulaEvaluation,
-- append-only): frozen once the quotation leaves DRAFT, so approving a newer formula version never changes a quotation already issued.
-- After signing, an approved payment method change may change the contract price (owner's decision, 18/12/2026): the value columns of a SIGNED
-- contract stay denied to the runtime login (V112) and change only through ctr.usp_ApplyPaymentMethodAmendmentValues, when the approved
-- AFTER_SIGNING request of that contract (whose new total is the one given) is signed – the amendment applies from its signing date (BQ-192).
-- Formula versions are confirmed by their author without approval (owner's decision 18/12/2026). No accounting object is touched.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ------------------------------------------------------------------------------------------------ payment method: formula frozen with the version
CREATE OR ALTER TRIGGER prop.TR_PaymentPlanTemplate_Guard ON prop.PaymentPlanTemplate AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status = 'PENDING_APPROVAL')
                       OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('DRAFT', 'APPROVED', 'REJECTED'))
                       OR (d.Status = 'APPROVED' AND i.Status = 'RETIRED')))
        THROW 51062, 'PROP_PAYMENT_PLAN_TRANSITION: invalid payment plan template transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status <> 'DRAFT'
                 AND (i.ProjectId <> d.ProjectId OR i.PlanCode <> d.PlanCode OR i.VersionNo <> d.VersionNo OR i.PlanType <> d.PlanType
                   OR i.EffectiveFrom <> d.EffectiveFrom OR ISNULL(i.EffectiveTo, '19000101') <> ISNULL(d.EffectiveTo, '19000101')
                   OR ISNULL(i.CapCheckJson, N'') <> ISNULL(d.CapCheckJson, N'') OR i.IsDeleted <> d.IsDeleted
                   OR ISNULL(i.PenaltyPolicyId, -1) <> ISNULL(d.PenaltyPolicyId, -1)
                   OR ISNULL(i.PriceFormulaCode, N'') <> ISNULL(d.PriceFormulaCode, N'')))
        THROW 51063, 'PROP_PAYMENT_PLAN_IMMUTABLE: a submitted payment plan template cannot be changed.', 1;
END;
GO

-- ------------------------------------------------------------------------------------------------ quotation: formula and snapshot frozen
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
                   OR i.ValidUntil <> d.ValidUntil OR i.RequiresApproval <> d.RequiresApproval
                   OR ISNULL(i.PriceFormulaCode, N'') <> ISNULL(d.PriceFormulaCode, N'') OR ISNULL(i.PriceFormulaVersionId, 0) <> ISNULL(d.PriceFormulaVersionId, 0)
                   OR ISNULL(i.PriceFormulaVersionNo, 0) <> ISNULL(d.PriceFormulaVersionNo, 0)
                   OR ISNULL(i.PriceFormulaSnapshotId, 0) <> ISNULL(d.PriceFormulaSnapshotId, 0)))
        THROW 51083, 'SAL_QUOTATION_FROZEN: the amounts of a quotation that left DRAFT cannot change.', 1;
    -- ADR-092: a quotation priced by a formula leaves DRAFT only with the snapshot of that evaluation.
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> 'DRAFT' AND d.Status = 'DRAFT' AND i.PriceFormulaCode IS NOT NULL AND i.PriceFormulaSnapshotId IS NULL)
        THROW 51083, 'SAL_QUOTATION_FROZEN: a quotation priced by a formula needs its evaluation snapshot.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'ISSUED', 'CANCELLED'))
                       OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('ISSUED', 'REJECTED', 'DRAFT', 'CANCELLED'))
                       OR (d.Status = 'ISSUED' AND i.Status IN ('ACCEPTED', 'EXPIRED', 'SUPERSEDED', 'CANCELLED'))
                       OR (d.Status = 'ACCEPTED' AND i.Status = 'SUPERSEDED')))
        THROW 51084, 'SAL_QUOTATION_TRANSITION: invalid quotation transition.', 1;
END;
GO

-- ------------------------------------------------------------------------------------------------ change request: snapshot once; signing
-- ADR-092 (owner's decision BQ-192): an approved change AFTER signing is an amendment that takes effect on the signing date written on it.
-- APPROVED (awaiting signature: the old schedule stays in force) → SIGNED (SignedDate / SignedBy / SignedAt, EffectiveDate = SignedDate, new
-- schedule and contract version recorded once) or → WITHDRAWN (the amendment was not signed; CloseReason). A change before signing stays
-- final at APPROVED. Every other column is frozen once the request left PENDING_APPROVAL.
CREATE OR ALTER TRIGGER ctr.TR_PaymentMethodChange_Transition ON ctr.PaymentMethodChange AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status AND NOT ((d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'REJECTED', 'WITHDRAWN'))
                                                 OR (d.Status = 'APPROVED' AND d.Phase = 'AFTER_SIGNING' AND d.SignedDate IS NULL
                                                     AND i.Status IN ('SIGNED', 'WITHDRAWN'))))
                  -- signing data: written once, by APPROVED → SIGNED
                  OR ((ISNULL(i.SignedDate, '19000101') <> ISNULL(d.SignedDate, '19000101') OR ISNULL(i.SignedBy, 0) <> ISNULL(d.SignedBy, 0)
                       OR ISNULL(i.SignedAt, '19000101') <> ISNULL(d.SignedAt, '19000101'))
                      AND NOT (d.Status = 'APPROVED' AND i.Status = 'SIGNED'))
                  OR (d.Status <> 'PENDING_APPROVAL'
                      AND (i.IsDeleted <> d.IsDeleted OR ISNULL(i.ApprovedBy, 0) <> ISNULL(d.ApprovedBy, 0)
                        OR ISNULL(i.NewQuotationId, 0) <> ISNULL(d.NewQuotationId, 0)
                        OR ((ISNULL(i.EffectiveDate, '19000101') <> ISNULL(d.EffectiveDate, '19000101')
                             OR ISNULL(i.NewScheduleId, 0) <> ISNULL(d.NewScheduleId, 0) OR ISNULL(i.ContractVersionNo, 0) <> ISNULL(d.ContractVersionNo, 0))
                            AND NOT (d.Status = 'APPROVED' AND i.Status = 'SIGNED' AND d.EffectiveDate IS NULL AND d.NewScheduleId IS NULL
                                     AND d.ContractVersionNo IS NULL))
                        OR (ISNULL(i.CloseReason, N'') <> ISNULL(d.CloseReason, N'') AND NOT (d.Status = 'APPROVED' AND i.Status = 'WITHDRAWN'))))
                  -- ADR-092: the formula snapshot is set once, while pending, and never changes afterwards
                  OR (ISNULL(i.FormulaSnapshotId, 0) <> ISNULL(d.FormulaSnapshotId, 0)
                      AND (d.FormulaSnapshotId IS NOT NULL OR d.Status <> 'PENDING_APPROVAL' OR i.FormulaCode IS NULL)))
        THROW 51154, 'CTR_PAYMENT_METHOD_CHANGE_TRANSITION: invalid payment method change transition.', 1;
END;
GO

-- ------------------------------------------------------------------------------------------------ contract values after signing: the amendment only
-- The procedure checks the request (approved and not yet signed, AFTER_SIGNING, this contract, new total = the values given) and marks the session so the contract
-- trigger lets exactly this contract's values change while it stays SIGNED. The runtime login cannot write the columns itself (V112 DENY).
CREATE OR ALTER PROCEDURE ctr.usp_ApplyPaymentMethodAmendmentValues
    @ContractId bigint, @ChangeId bigint, @ExVat decimal(19,4), @Land decimal(19,4), @Vat decimal(19,4), @Fee decimal(19,4), @IncVat decimal(19,4),
    @UserId bigint
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @IncVat <> @ExVat + @Vat OR @ExVat <= 0 OR @Vat < 0 OR @Fee < 0 OR @Land < 0
        THROW 51157, 'CTR_PAYMENT_METHOD_AMENDMENT_VALUES: inconsistent contract values.', 1;
    IF NOT EXISTS (SELECT 1 FROM ctr.PaymentMethodChange WITH (UPDLOCK, ROWLOCK)
                   WHERE Id = @ChangeId AND ContractId = @ContractId AND Phase = 'AFTER_SIGNING' AND Status = 'APPROVED' AND SignedDate IS NULL
                     AND IsDeleted = 0
                     AND ToTotalPrice = @IncVat + @Fee)
        THROW 51157, 'CTR_PAYMENT_METHOD_AMENDMENT_VALUES: no approved, unsigned amendment of this contract with these values.', 1;
    EXEC sys.sp_set_session_context N'LB_PMC_AMENDMENT_CONTRACT', @ContractId;
    UPDATE ctr.Contract SET ContractValueExVat = @ExVat, LandValueDeductible = @Land, VatAmount = @Vat, MaintenanceFee = @Fee,
        ContractValueIncVat = @IncVat, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE Id = @ContractId AND Status = 'SIGNED' AND IsDeleted = 0;
    DECLARE @n int = @@ROWCOUNT;
    EXEC sys.sp_set_session_context N'LB_PMC_AMENDMENT_CONTRACT', NULL;
    SELECT @n;
END;
GO
GRANT EXECUTE ON OBJECT::ctr.usp_ApplyPaymentMethodAmendmentValues TO landbase_runtime;
GO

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
    -- ADR-090: the values copied from the accepted quotation change only on a DRAFT that stays DRAFT (approved payment method change);
    -- ADR-092: or, for a SIGNED contract that stays SIGNED, the price columns through ctr.usp_ApplyPaymentMethodAmendmentValues (never the
    -- quotation or the payment method of the contract).
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.QuotationId <> d.QuotationId OR i.PaymentPlanTemplateId <> d.PaymentPlanTemplateId OR i.ContractValueExVat <> d.ContractValueExVat
                   OR i.LandValueDeductible <> d.LandValueDeductible OR i.VatAmount <> d.VatAmount OR i.MaintenanceFee <> d.MaintenanceFee
                   OR i.ContractValueIncVat <> d.ContractValueIncVat)
                 AND NOT (d.Status = 'DRAFT' AND i.Status = 'DRAFT')
                 AND NOT (d.Status = 'SIGNED' AND i.Status = 'SIGNED' AND i.QuotationId = d.QuotationId AND i.PaymentPlanTemplateId = d.PaymentPlanTemplateId
                          AND TRY_CAST(SESSION_CONTEXT(N'LB_PMC_AMENDMENT_CONTRACT') AS bigint) = i.Id))
        THROW 51097, 'CTR_CONTRACT_FROZEN: the contract values change only on a draft or through an approved amendment (ADR-090/092).', 1;
END;
GO

-- ------------------------------------------------------------------------------------------------ formula versions: confirmed, not approved
-- Owner's decision 18/12/2026: a formula version needs no four-eyes approval. A holder of core.formula.manage confirms the draft and it applies
-- at once (DRAFT → APPROVED; ApprovedBy / ApprovedAt = who / when confirmed). The CHECKs "approver ≠ author / submitter" are gone from the model.
-- PENDING stays only for rows written under ADR-091: such a version can still be confirmed (PENDING → APPROVED) or sent back (PENDING → DRAFT).
-- Leaving DRAFT keeps the version immutable as before (51911).
CREATE OR ALTER TRIGGER core.TR_FormulaVersion_Guard ON core.FormulaVersion AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING', 'APPROVED'))
                       OR (d.Status = 'PENDING' AND i.Status IN ('DRAFT', 'APPROVED'))
                       OR (d.Status = 'APPROVED' AND i.Status = 'EXPIRED')))
        THROW 51910, 'FORMULA_VERSION_TRANSITION: invalid formula version status change.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status <> 'DRAFT'
                 AND (i.Expression <> d.Expression OR ISNULL(i.ConditionExpression, N'') <> ISNULL(d.ConditionExpression, N'')
                   OR ISNULL(i.ScopeLegalEntityId, -1) <> ISNULL(d.ScopeLegalEntityId, -1) OR ISNULL(i.ScopeProjectId, -1) <> ISNULL(d.ScopeProjectId, -1)
                   OR i.EffectiveFrom <> d.EffectiveFrom OR ISNULL(i.ResultDecimals, -99) <> ISNULL(d.ResultDecimals, -99)
                   OR i.RoundingMode <> d.RoundingMode OR ISNULL(i.LegalBasis, N'') <> ISNULL(d.LegalBasis, N'')
                   OR ISNULL(i.VariablesJson, N'') <> ISNULL(d.VariablesJson, N'') OR ISNULL(i.ReferencesJson, N'') <> ISNULL(d.ReferencesJson, N'')
                   OR i.IsDeleted <> d.IsDeleted
                   OR (d.ApprovedBy IS NOT NULL AND ISNULL(i.ApprovedBy, -1) <> d.ApprovedBy)
                   OR (d.Status = 'PENDING' AND ISNULL(i.EffectiveTo, '99991231') <> ISNULL(d.EffectiveTo, '99991231'))
                   OR (d.Status IN ('APPROVED', 'EXPIRED') AND ISNULL(i.EffectiveTo, '99991231') > ISNULL(d.EffectiveTo, '99991231'))))
        THROW 51911, 'FORMULA_VERSION_IMMUTABLE: a confirmed formula version cannot be changed; create a new version.', 1;
END;
GO
