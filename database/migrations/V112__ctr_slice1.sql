-- =============================================================================
-- LANDBASE – V112 Contracts slice 1 (ctr), signing authorities (core), contract schedules (col)
-- (hand-written; design: 02 §8, 03 §2.5 P-E, §3.6, 05 §7 ctr./core.signingauthority; ADR-020)
-- Contract values are copied from the accepted quotation once and never change; a contract version (file + data snapshot, SHA-256) is
-- immutable; check results are append-only. The state machine and the separation of duties are enforced here, below the application.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::ctr TO landbase_runtime;
GO
DENY DELETE ON OBJECT::ctr.ContractTemplate TO landbase_runtime;
DENY DELETE ON OBJECT::ctr.Contract TO landbase_runtime;
DENY DELETE ON OBJECT::ctr.ContractVersion TO landbase_runtime;
DENY DELETE ON OBJECT::ctr.ContractCheck TO landbase_runtime;
DENY DELETE ON OBJECT::core.SigningAuthority TO landbase_runtime;
DENY UPDATE ON OBJECT::ctr.ContractVersion TO landbase_runtime;
DENY UPDATE ON OBJECT::ctr.ContractCheck TO landbase_runtime;
DENY UPDATE ON OBJECT::ctr.ContractTemplate (TenantId, LegalEntityId, TemplateCode, VersionNo, ContractKind, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::ctr.Contract (TenantId, LegalEntityId, ContractNo, Direction, ContractKind, TransactionId, ProjectId, SubdivisionId, PropertyId,
    SalesUserId, QuotationId, PaymentPlanTemplateId, ContractValueExVat, LandValueDeductible, VatAmount, MaintenanceFee, ContractValueIncVat,
    CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::core.SigningAuthority (TenantId, LegalEntityId, UserId, DocumentScope, MaxAmount, ProjectId, AuthorizationDocNo, DocumentId,
    ValidFrom, ValidTo, CreatedAt, CreatedBy) TO landbase_runtime;
GO

IF OBJECT_ID(N'ctr.ContractNo', N'SO') IS NULL CREATE SEQUENCE ctr.ContractNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
GO
GRANT UPDATE ON OBJECT::ctr.ContractNo TO landbase_runtime;
GO

-- Contract (03 §3.6): DRAFT → LEGAL_REVIEW (checks without FAIL) → PENDING_APPROVAL → APPROVED → SIGNED; back to DRAFT on changes requested,
-- rejection or return; CANCELLED before signing. Content, signer and dates change only in DRAFT; the approved version is the signed one.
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
END;
GO

-- Template: DRAFT → PENDING_APPROVAL / CANCELLED; PENDING_APPROVAL → APPROVED / REJECTED / DRAFT; APPROVED → RETIRED. Content frozen once submitted.
CREATE OR ALTER TRIGGER ctr.TR_ContractTemplate_Transition ON ctr.ContractTemplate AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'REJECTED', 'DRAFT'))
                            OR (d.Status = 'APPROVED' AND i.Status = 'RETIRED')))
                  OR (d.Status <> 'DRAFT' AND (i.DocumentId <> d.DocumentId OR i.DocumentVersionNo <> d.DocumentVersionNo OR i.EffectiveFrom <> d.EffectiveFrom
                      OR ISNULL(i.EffectiveTo, '99991231') <> ISNULL(d.EffectiveTo, '99991231') OR ISNULL(i.ProjectId, 0) <> ISNULL(d.ProjectId, 0)
                      OR i.TemplateName <> d.TemplateName OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Status IN ('APPROVED', 'RETIRED', 'REJECTED', 'CANCELLED') AND ISNULL(i.ApprovedBy, 0) <> ISNULL(d.ApprovedBy, 0)))
        THROW 51098, 'CTR_TEMPLATE_TRANSITION: invalid template change.', 1;
END;
GO

-- Signing authority: PENDING_APPROVAL → ACTIVE / REVOKED; ACTIVE → REVOKED (final). The approval is fixed once given.
CREATE OR ALTER TRIGGER core.TR_SigningAuthority_Transition ON core.SigningAuthority AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'PENDING_APPROVAL' AND i.Status IN ('ACTIVE', 'REVOKED')) OR (d.Status = 'ACTIVE' AND i.Status = 'REVOKED')))
                  OR (d.Status <> 'PENDING_APPROVAL' AND (ISNULL(i.ApprovedBy, 0) <> ISNULL(d.ApprovedBy, 0) OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Status = 'REVOKED' AND ISNULL(i.RevokeReason, N'') <> ISNULL(d.RevokeReason, N'')))
        THROW 51099, 'CORE_SIGNING_AUTHORITY_TRANSITION: invalid signing authority change.', 1;
END;
GO

-- An installment is born unpaid: money arrives only through col.usp_AllocateReceipt (and moves with col.usp_MoveDepositInstallments).
CREATE OR ALTER TRIGGER col.TR_Installment_Insert ON col.Installment AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted WHERE AmountPaid <> 0 OR AmountWaived <> 0 OR PaidAt IS NOT NULL OR Status NOT IN ('NOT_DUE', 'DUE', 'OVERDUE'))
        THROW 51100, 'COL_INSTALLMENT_INSERT: a new installment carries no money.', 1;
END;
GO

-- Contract signed (03 §2.5 #8): the deposit installments, fully paid, move with their allocations from the deposit schedule to the contract
-- schedule (SeqNo 0, -1, …); the deposit schedule is SUPERSEDED. Both schedules belong to the same transaction.
CREATE OR ALTER PROCEDURE col.usp_MoveDepositInstallments
    @FromScheduleId bigint, @ToScheduleId bigint, @UserId bigint, @Reason nvarchar(1000)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @ftx bigint, @fstatus nvarchar(30), @fkind nvarchar(30), @ttx bigint, @tstatus nvarchar(30), @tkind nvarchar(30);
    SELECT @ftx = TransactionId, @fstatus = Status, @fkind = ScheduleKind FROM col.PaymentSchedule WITH (UPDLOCK, ROWLOCK) WHERE Id = @FromScheduleId;
    SELECT @ttx = TransactionId, @tstatus = Status, @tkind = ScheduleKind FROM col.PaymentSchedule WITH (UPDLOCK, ROWLOCK) WHERE Id = @ToScheduleId;
    IF @ftx IS NULL OR @ttx IS NULL OR @ftx <> @ttx OR @fkind <> 'DEPOSIT' OR @tkind <> 'CONTRACT' OR @fstatus <> 'SUPERSEDED' OR @tstatus <> 'ACTIVE'
        THROW 51101, 'COL_SCHEDULE_MOVE_INVALID: move deposit installments from a superseded deposit schedule to the active contract schedule.', 1;
    IF EXISTS (SELECT 1 FROM col.Installment WHERE ScheduleId = @FromScheduleId AND IsDeleted = 0 AND Status NOT IN ('PAID', 'CANCELLED'))
        THROW 51101, 'COL_SCHEDULE_MOVE_INVALID: the deposit is not fully paid.', 1;
    ;WITH moving AS (
        SELECT Id, ROW_NUMBER() OVER (ORDER BY SeqNo, Id) AS rn FROM col.Installment
        WHERE ScheduleId = @FromScheduleId AND IsDeleted = 0 AND Status = 'PAID' AND Component = 'DEPOSIT')
    UPDATE i SET ScheduleId = @ToScheduleId, SeqNo = CAST(1 - m.rn AS smallint), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    FROM col.Installment i JOIN moving m ON m.Id = i.Id;
    UPDATE col.PaymentSchedule SET CloseReason = @Reason, ClosedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE Id = @FromScheduleId;
END;
GO
GRANT EXECUTE ON OBJECT::col.usp_MoveDepositInstallments TO landbase_runtime;
GO
