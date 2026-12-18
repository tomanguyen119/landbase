-- =============================================================================
-- LANDBASE – V159 Legal limits, late interest vs contract penalty, partial waiver, commission swap / PIT at payment (hand-written; ADR-095)
-- Applies the real-estate expert recommendations for BQ-173, BQ-175, BQ-176, BQ-177 (docs/design/12-REAL-ESTATE-EXPERT-REVIEW.md).
-- Tables / columns come from the model (V002–V004): core.LegalLimit (new, national, no tenant); col.PenaltyPolicy.ContractPenaltyPct and
-- RateType NONE; col.PenaltyNotice.WaiveRequestAmount / WaivedAmount; sal.QuotationPolicyLine.DisplaySeqNo / IsConditional / ConditionNote;
-- agy.CommissionAccountingEvent.CounterTransactionId / CounterTransactionNo / CounterPropertyId; agy.CommissionStatement.PitEstimated /
-- PitSplitWarning and the CHECK "the person recording the payment is not the author / submitter / approver".
-- Guards below the application:
--   * core.LegalLimit is read-only for the runtime login; a change of law is a new row (new EffectiveFrom) closing the old one, by migration;
--   * a submitted penalty policy keeps its contract-penalty rate as well (TR_PenaltyPolicy_Write recreated);
--   * a notice's waived amount only grows, only when a waiver request is decided (TR_PenaltyNotice_Transition recreated);
--   * the PIT of a commission statement changes only once more, when the payment is recorded (APPROVED → PAID, at the actual payment date).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY INSERT, UPDATE, DELETE ON OBJECT::core.LegalLimit TO landbase_runtime;
GO

-- Seed. Values were checked through secondary sources only (doc 12 §0): legal counsel confirms against the official gazette before go-live.
MERGE core.LegalLimit AS t
USING (VALUES
    (N'LATE_INTEREST_AGREED_MAX_PCT_YEAR', N'Lãi chậm trả tối đa khi có thỏa thuận (%/năm)', CAST(20 AS decimal(9,4)), CAST('2017-01-01' AS date),
     N'Bộ luật Dân sự 2015 Điều 357 khoản 2 dẫn chiếu Điều 468 khoản 1',
     N'Trần cứng của lãi chậm thanh toán: chính sách vượt trần bị từ chối; bộ tính không cộng quá trần theo từng ngày.'),
    (N'LATE_INTEREST_UNAGREED_PCT_YEAR', N'Lãi chậm trả khi không có thỏa thuận (%/năm)', CAST(10 AS decimal(9,4)), CAST('2017-01-01' AS date),
     N'Bộ luật Dân sự 2015 Điều 357 khoản 2 dẫn chiếu Điều 468 khoản 2', N'Tham khảo – hệ thống không tự áp mức này.'),
    (N'COMMERCIAL_PENALTY_MAX_PCT', N'Phạt vi phạm hợp đồng tối đa trong hoạt động thương mại (% phần nghĩa vụ bị vi phạm)', CAST(8 AS decimal(9,4)),
     CAST('2006-01-01' AS date), N'Luật Thương mại 2005 Điều 301',
     N'Cảnh báo (không chặn): bên mua là cá nhân mua để ở thường là quan hệ dân sự (BLDS Điều 418 không đặt trần).')
) AS s (LimitCode, LimitName, ValuePct, EffectiveFrom, LegalReference, Note)
ON t.LimitCode = s.LimitCode AND t.EffectiveFrom = s.EffectiveFrom
WHEN NOT MATCHED THEN
    INSERT (LimitCode, LimitName, ValuePct, EffectiveFrom, LegalReference, Note)
    VALUES (s.LimitCode, s.LimitName, s.ValuePct, s.EffectiveFrom, s.LegalReference, s.Note);
GO

-- Policy: the content is frozen once submitted (now also ContractPenaltyPct); an approved version only changes to RETIRED or gets an
-- earlier-or-equal EffectiveTo. DRAFT → PENDING_APPROVAL → APPROVED | REJECTED | DRAFT (returned / withdrawn); APPROVED → RETIRED.
CREATE OR ALTER TRIGGER col.TR_PenaltyPolicy_Write ON col.PenaltyPolicy AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status = 'PENDING_APPROVAL')
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'REJECTED', 'DRAFT'))
                            OR (d.Status = 'APPROVED' AND i.Status = 'RETIRED')))
                  OR (d.Status <> 'DRAFT' AND (i.RateType <> d.RateType OR ISNULL(i.RatePct, -1) <> ISNULL(d.RatePct, -1)
                        OR ISNULL(i.FixedAmountPerDay, -1) <> ISNULL(d.FixedAmountPerDay, -1) OR i.GraceDays <> d.GraceDays
                        OR i.GraceSource <> d.GraceSource OR i.StartRule <> d.StartRule OR i.CapBasis <> d.CapBasis
                        OR ISNULL(i.CapPct, -1) <> ISNULL(d.CapPct, -1) OR i.Components <> d.Components OR i.EffectiveFrom <> d.EffectiveFrom
                        OR ISNULL(i.ContractPenaltyPct, -1) <> ISNULL(d.ContractPenaltyPct, -1)
                        OR ISNULL(i.ContractTemplateCode, N'') <> ISNULL(d.ContractTemplateCode, N'') OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Status IN ('APPROVED', 'RETIRED', 'REJECTED')
                      AND ISNULL(i.EffectiveTo, '99991231') > ISNULL(d.EffectiveTo, '99991231')))
        THROW 51452, 'COL_PENALTY_POLICY_FROZEN: a submitted or approved penalty policy cannot be changed.', 1;
END;
GO

-- Notice: DRAFT → APPROVED | CANCELLED; APPROVED → ISSUED | WAIVE_PENDING; ISSUED → WAIVE_PENDING; WAIVE_PENDING → WAIVED | back to its
-- previous status (rejected, or a partial waiver approved). WAIVED, CANCELLED are final. The waived amount never decreases and only changes when
-- a waiver request is decided (leaving WAIVE_PENDING).
CREATE OR ALTER TRIGGER col.TR_PenaltyNotice_Transition ON col.PenaltyNotice AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('APPROVED', 'CANCELLED'))
                            OR (d.Status = 'APPROVED' AND i.Status IN ('ISSUED', 'WAIVE_PENDING'))
                            OR (d.Status = 'ISSUED' AND i.Status = 'WAIVE_PENDING')
                            OR (d.Status = 'WAIVE_PENDING' AND (i.Status = 'WAIVED' OR i.Status = d.WaiveFromStatus))))
                  OR (d.Status IN ('WAIVED', 'CANCELLED') AND i.IsDeleted <> d.IsDeleted)
                  OR (i.WaivedAmount <> d.WaivedAmount
                      AND NOT (d.Status = 'WAIVE_PENDING' AND i.Status <> 'WAIVE_PENDING' AND i.WaivedAmount > d.WaivedAmount)))
        THROW 51453, 'COL_PENALTY_NOTICE_TRANSITION: invalid penalty notice change.', 1;
END;
GO

-- Submitted / approved statements keep the payee type and the PIT estimated at submission; the PIT is set once more – at the actual payment
-- date – when the payment is recorded (APPROVED → PAID, BQ-177). Returned to DRAFT ⇒ recomputed at the next submission.
CREATE OR ALTER TRIGGER agy.TR_CommissionStatement_Tax ON agy.CommissionStatement AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status IN ('SUBMITTED', 'APPROVED', 'PAID') AND i.Status <> 'DRAFT'
                 AND NOT (d.Status = 'APPROVED' AND i.Status = 'PAID')
                 AND (ISNULL(i.PayeeType, '') <> ISNULL(d.PayeeType, '') OR ISNULL(i.PitBase, -1) <> ISNULL(d.PitBase, -1)
                      OR ISNULL(i.PitWithheld, -1) <> ISNULL(d.PitWithheld, -1) OR ISNULL(i.PitRatePct, -1) <> ISNULL(d.PitRatePct, -1)
                      OR ISNULL(i.PitThreshold, -1) <> ISNULL(d.PitThreshold, -1) OR ISNULL(i.PitExemptReason, '') <> ISNULL(d.PitExemptReason, '')
                      OR ISNULL(i.PitEstimated, -1) <> ISNULL(d.PitEstimated, -1) OR i.PitSplitWarning <> d.PitSplitWarning))
        THROW 51128, 'AGY_COMMISSION_TAX_LOCKED: the payee type and the PIT of a submitted commission statement do not change.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status = 'APPROVED' AND i.Status = 'PAID' AND ISNULL(i.PayeeType, '') <> ISNULL(d.PayeeType, ''))
        THROW 51128, 'AGY_COMMISSION_TAX_LOCKED: the payee type and the PIT of a submitted commission statement do not change.', 1;
END;
GO
