-- =============================================================================
-- LANDBASE – V171 Contractor contracts: BOQ, variation orders, work acceptance, payment certificates, settlement (hand-written; ADR-118, audit A07)
-- * pur.ContractorContract: DRAFT → ACTIVE (second person, signed copy) → SETTLEMENT_PENDING → SETTLED (not the requester); DRAFT → CANCELLED.
-- * BOQ lines change only while the contract is a draft; afterwards only an APPROVED variation order changes quantities / adds lines, and only an
--   APPROVED work acceptance raises AcceptedQuantity (never past the contract quantity – CHECK on the table).
-- * pur.PaymentCertificate: ADVANCE (within the contract advance), INTERIM (one approved acceptance: gross − advance recovery − retention),
--   RETENTION_RELEASE (after settlement). Approved by a second person. Invoices referring to a certificate never exceed its net amount.
-- Amounts are before VAT (like orders and budgets). Rates (advance, recovery %, retention %) are typed from the contract – nothing is assumed.
-- Tables / columns themselves are generated from the model (V002–V004). Rollback: database/rollback/V171__pur_contractor_contracts.rollback.sql
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY DELETE ON OBJECT::pur.ContractorContract TO landbase_runtime;
DENY DELETE ON OBJECT::pur.VariationOrder TO landbase_runtime;
DENY DELETE ON OBJECT::pur.WorkAcceptance TO landbase_runtime;
DENY DELETE ON OBJECT::pur.PaymentCertificate TO landbase_runtime;
-- draft lines are replaced as a whole (the triggers refuse it once the parent left DRAFT)
GRANT DELETE ON OBJECT::pur.ContractorContractLine TO landbase_runtime;
GRANT DELETE ON OBJECT::pur.VariationOrderLine TO landbase_runtime;
GRANT DELETE ON OBJECT::pur.WorkAcceptanceLine TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.ContractorContract (TenantId, LegalEntityId, ContractNo, SupplierId, ProjectId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.ContractorContractLine (TenantId, ContractId, Seq, ItemCode, Description, Unit, UnitPrice, CostCode, VariationId, CreatedAt,
    CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.VariationOrder (TenantId, LegalEntityId, VariationNo, ContractId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.VariationOrderLine TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.WorkAcceptance (TenantId, LegalEntityId, AcceptanceNo, ContractId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.WorkAcceptanceLine TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.PaymentCertificate (TenantId, LegalEntityId, CertificateNo, ContractId, Kind, AcceptanceId, GrossAmount, AdvanceAmount,
    AdvanceRecovery, RetentionHeld, RetentionReleased, NetAmount, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.SupplierInvoice (PaymentCertificateId) TO landbase_runtime;
GO

-- Contract: allowed transitions; supplier and project of the same legal entity; values fixed once active except through variations / settlement.
CREATE OR ALTER TRIGGER pur.TR_ContractorContract_Write ON pur.ContractorContract AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status IN ('SETTLED', 'CANCELLED'))
                  OR (d.Id IS NOT NULL AND i.IsDeleted <> d.IsDeleted)
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('ACTIVE', 'CANCELLED'))
                            OR (d.Status = 'ACTIVE' AND i.Status = 'SETTLEMENT_PENDING')
                            OR (d.Status = 'SETTLEMENT_PENDING' AND i.Status IN ('ACTIVE', 'SETTLED'))))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT' AND (i.OriginalValue <> d.OriginalValue OR i.AdvanceAmount <> d.AdvanceAmount
                      OR i.AdvanceRecoveryPct <> d.AdvanceRecoveryPct OR i.RetentionPct <> d.RetentionPct)))
        THROW 51770, 'PUR_CONTRACT_TRANSITION: invalid contractor contract change.', 1;
    IF EXISTS (SELECT 1 FROM inserted i
               WHERE NOT EXISTS (SELECT 1 FROM pur.Supplier s WHERE s.Id = i.SupplierId AND s.TenantId = i.TenantId AND s.LegalEntityId = i.LegalEntityId)
                  OR NOT EXISTS (SELECT 1 FROM prj.Project p WHERE p.Id = i.ProjectId AND p.TenantId = i.TenantId AND p.LegalEntityId = i.LegalEntityId))
        THROW 51771, 'PUR_CONTRACT_SOURCE: supplier and project belong to the contract''s legal entity.', 1;
    -- activation: the value equals the BOQ and the supplier is active
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status = 'ACTIVE' AND d.Status = 'DRAFT'
                 AND (i.OriginalValue <> (SELECT ISNULL(SUM(ROUND(l.Quantity * l.UnitPrice, 0)), 0) FROM pur.ContractorContractLine l WHERE l.ContractId = i.Id)
                      OR i.CurrentValue <> i.OriginalValue
                      OR NOT EXISTS (SELECT 1 FROM pur.ContractorContractLine l WHERE l.ContractId = i.Id)
                      OR NOT EXISTS (SELECT 1 FROM pur.Supplier s WHERE s.Id = i.SupplierId AND s.Status = 'ACTIVE' AND s.IsDeleted = 0)))
        THROW 51772, 'PUR_CONTRACT_ACTIVATE: an active contract has BOQ lines, its value equals the BOQ and its supplier is active.', 1;
END;
GO

-- BOQ lines: content changes only while the contract is a draft; on an active contract only an approved variation changes quantities or adds lines
-- (VariationId set), and AcceptedQuantity only grows.
CREATE OR ALTER TRIGGER pur.TR_ContractorContractLine_Write ON pur.ContractorContractLine AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id JOIN pur.ContractorContract c ON c.Id = i.ContractId
               WHERE c.Status <> 'DRAFT'
                 AND (c.Status <> 'ACTIVE'
                      OR (d.Id IS NULL AND (i.VariationId IS NULL OR i.AcceptedQuantity <> 0
                          OR NOT EXISTS (SELECT 1 FROM pur.VariationOrder v WHERE v.Id = i.VariationId AND v.ContractId = i.ContractId AND v.Status = 'APPROVED')))
                      OR (d.Id IS NOT NULL AND i.AcceptedQuantity < d.AcceptedQuantity)))
        OR EXISTS (SELECT 1 FROM deleted d LEFT JOIN inserted i ON i.Id = d.Id JOIN pur.ContractorContract c ON c.Id = d.ContractId
                   WHERE i.Id IS NULL AND c.Status <> 'DRAFT')
        OR EXISTS (SELECT 1 FROM inserted i JOIN pur.ContractorContract c ON c.Id = i.ContractId WHERE c.Status = 'DRAFT' AND i.AcceptedQuantity <> 0)
        THROW 51773, 'PUR_CONTRACT_LINE: BOQ lines change only on a draft contract; afterwards through approved variations and acceptances only.', 1;
END;
GO

-- Variation order: DRAFT → APPROVED | REJECTED | CANCELLED once; only on an active contract; lines only while DRAFT.
CREATE OR ALTER TRIGGER pur.TR_VariationOrder_Write ON pur.VariationOrder AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND i.IsDeleted <> d.IsDeleted)
                  OR NOT EXISTS (SELECT 1 FROM pur.ContractorContract c WHERE c.Id = i.ContractId AND c.TenantId = i.TenantId
                                 AND c.LegalEntityId = i.LegalEntityId AND (c.Status = 'ACTIVE' OR (i.Status IN ('REJECTED', 'CANCELLED')))))
        THROW 51774, 'PUR_VARIATION_TRANSITION: a variation of an active contract is decided once (DRAFT to APPROVED, REJECTED or CANCELLED).', 1;
END;
GO
CREATE OR ALTER TRIGGER pur.TR_VariationOrderLine_Write ON pur.VariationOrderLine AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN pur.VariationOrder v ON v.Id = i.VariationId WHERE v.Status <> 'DRAFT')
        OR EXISTS (SELECT 1 FROM deleted d JOIN pur.VariationOrder v ON v.Id = d.VariationId WHERE v.Status <> 'DRAFT')
        OR EXISTS (SELECT 1 FROM inserted i JOIN pur.VariationOrder v ON v.Id = i.VariationId
                   WHERE i.ContractLineId IS NOT NULL
                     AND NOT EXISTS (SELECT 1 FROM pur.ContractorContractLine l WHERE l.Id = i.ContractLineId AND l.ContractId = v.ContractId))
        THROW 51775, 'PUR_VARIATION_LINE: variation lines change only while the variation is a draft and refer to lines of its contract.', 1;
END;
GO

-- Work acceptance: DRAFT → APPROVED | CANCELLED once; only on an active contract.
CREATE OR ALTER TRIGGER pur.TR_WorkAcceptance_Write ON pur.WorkAcceptance AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND i.IsDeleted <> d.IsDeleted)
                  OR (i.Status <> 'CANCELLED' AND NOT EXISTS (SELECT 1 FROM pur.ContractorContract c WHERE c.Id = i.ContractId AND c.TenantId = i.TenantId
                                 AND c.LegalEntityId = i.LegalEntityId AND c.Status = 'ACTIVE'))
                  OR (i.Status = 'APPROVED' AND i.Amount <> (SELECT ISNULL(SUM(l.Amount), 0) FROM pur.WorkAcceptanceLine l WHERE l.AcceptanceId = i.Id)))
        THROW 51776, 'PUR_ACCEPTANCE_TRANSITION: an acceptance of an active contract is decided once (DRAFT to APPROVED or CANCELLED).', 1;
END;
GO
CREATE OR ALTER TRIGGER pur.TR_WorkAcceptanceLine_Write ON pur.WorkAcceptanceLine AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN pur.WorkAcceptance a ON a.Id = i.AcceptanceId WHERE a.Status <> 'DRAFT')
        OR EXISTS (SELECT 1 FROM deleted d JOIN pur.WorkAcceptance a ON a.Id = d.AcceptanceId WHERE a.Status <> 'DRAFT')
        OR EXISTS (SELECT 1 FROM inserted i JOIN pur.WorkAcceptance a ON a.Id = i.AcceptanceId
                   WHERE NOT EXISTS (SELECT 1 FROM pur.ContractorContractLine l WHERE l.Id = i.ContractLineId AND l.ContractId = a.ContractId))
        THROW 51777, 'PUR_ACCEPTANCE_LINE: acceptance lines change only while the acceptance is a draft and refer to lines of its contract.', 1;
END;
GO

-- Payment certificate: DRAFT → APPROVED | CANCELLED; APPROVED → CANCELLED (no live invoice). An INTERIM certificate refers to an approved acceptance of
-- the same contract and its gross equals that acceptance; an ADVANCE stays within the contract advance; a RETENTION_RELEASE needs a settled contract
-- and stays within the retention held.
CREATE OR ALTER TRIGGER pur.TR_PaymentCertificate_Write ON pur.PaymentCertificate AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status = 'CANCELLED')
                  OR (d.Id IS NOT NULL AND i.IsDeleted <> d.IsDeleted)
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('APPROVED', 'CANCELLED'))
                                                                      OR (d.Status = 'APPROVED' AND i.Status = 'CANCELLED')))
                  OR (d.Id IS NOT NULL AND d.Status = 'APPROVED' AND i.Status = 'CANCELLED'
                      AND EXISTS (SELECT 1 FROM pur.SupplierInvoice v WHERE v.PaymentCertificateId = i.Id AND v.Status <> 'REJECTED' AND v.IsDeleted = 0)))
        THROW 51778, 'PUR_CERTIFICATE_TRANSITION: invalid payment certificate change (an approved certificate with live invoices is not cancelled).', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN pur.ContractorContract c ON c.Id = i.ContractId
               WHERE i.Status <> 'CANCELLED'
                 AND (c.TenantId <> i.TenantId OR c.LegalEntityId <> i.LegalEntityId
                      OR (i.Kind = 'INTERIM' AND NOT EXISTS (SELECT 1 FROM pur.WorkAcceptance a WHERE a.Id = i.AcceptanceId AND a.ContractId = i.ContractId
                                                             AND a.Status = 'APPROVED' AND a.Amount = i.GrossAmount))
                      OR (i.Kind IN ('ADVANCE', 'INTERIM') AND c.Status NOT IN ('ACTIVE', 'SETTLEMENT_PENDING'))
                      OR (i.Kind = 'ADVANCE' AND (SELECT SUM(x.AdvanceAmount) FROM pur.PaymentCertificate x
                                                  WHERE x.ContractId = i.ContractId AND x.Status <> 'CANCELLED' AND x.IsDeleted = 0) > c.AdvanceAmount)
                      OR (i.Kind = 'RETENTION_RELEASE' AND (c.Status <> 'SETTLED'
                          OR (SELECT SUM(x.RetentionReleased) FROM pur.PaymentCertificate x WHERE x.ContractId = i.ContractId AND x.Status <> 'CANCELLED'
                              AND x.IsDeleted = 0)
                             > (SELECT ISNULL(SUM(x.RetentionHeld), 0) FROM pur.PaymentCertificate x WHERE x.ContractId = i.ContractId AND x.Status = 'APPROVED'
                                AND x.IsDeleted = 0)))))
        THROW 51779, 'PUR_CERTIFICATE_SOURCE: a certificate stays within the accepted work, the contract advance and the retention held.', 1;
END;
GO

-- Invoices of a contractor contract: an invoice referring to a certificate belongs to the same supplier, the certificate is approved and the
-- invoices on it (not rejected, before VAT) never exceed its net amount.
CREATE OR ALTER TRIGGER pur.TR_SupplierInvoice_Certificate ON pur.SupplierInvoice AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN pur.PaymentCertificate p ON p.Id = i.PaymentCertificateId
               JOIN pur.ContractorContract c ON c.Id = p.ContractId
               WHERE i.Status <> 'REJECTED'
                 AND (p.Status <> 'APPROVED' OR c.SupplierId <> i.SupplierId OR c.LegalEntityId <> i.LegalEntityId OR i.OrderId IS NOT NULL
                      OR (SELECT SUM(v.AmountBeforeTax) FROM pur.SupplierInvoice v WHERE v.PaymentCertificateId = p.Id AND v.Status <> 'REJECTED'
                          AND v.IsDeleted = 0) > p.NetAmount))
        THROW 51780, 'PUR_OVER_CERTIFIED: invoices of a payment certificate never exceed its approved net amount.', 1;
END;
GO
