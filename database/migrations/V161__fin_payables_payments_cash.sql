-- =============================================================================
-- LANDBASE – V161 Payables, payments, cash & bank, customer refunds (fin; pur invoices as payables) (hand-written; ADR-097)
-- * pur.SupplierInvoice is the payable: also recorded by staff (INTERNAL) against an order or a contractor contract; reviewed by another person.
-- * fin.PaymentRequest (four eyes, workflow PAYMENT_REQUEST) → fin.Payment (phiếu chi / ủy nhiệm chi) from a cash book / bank account; reversal only.
-- * fin.Refund (four eyes, workflow CUSTOMER_REFUND) paid through a payment request. Amounts are typed by people, never computed.
-- * fin.BankStatement / Line: imported files; matches are suggested by the system and confirmed by a person. No bank API.
-- Nothing here posts to the ledger: journal DRAFTS come only from posting rules declared by accountants (ADR-041).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::fin TO landbase_runtime;
GRANT DELETE ON OBJECT::fin.PaymentAllocation TO landbase_runtime; -- draft allocations are replaced as a whole (trigger refuses it after DRAFT)
GO
DENY DELETE ON OBJECT::fin.CashAccount TO landbase_runtime;
DENY DELETE ON OBJECT::fin.Refund TO landbase_runtime;
DENY DELETE ON OBJECT::fin.PaymentRequest TO landbase_runtime;
DENY DELETE ON OBJECT::fin.Payment TO landbase_runtime;
DENY DELETE ON OBJECT::fin.BankStatement TO landbase_runtime;
DENY DELETE ON OBJECT::fin.BankStatementLine TO landbase_runtime;
DENY UPDATE ON OBJECT::fin.BankStatement TO landbase_runtime;
DENY UPDATE ON OBJECT::fin.CashAccount (TenantId, LegalEntityId, AccountCode, Kind, BankAccountNo, CurrencyCode, OpeningBalance, OpeningDate, CreatedAt,
    CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::fin.Payment (TenantId, LegalEntityId, PaymentNo, RequestId, CashAccountId, PayeeType, PaymentDate, Amount, Method, PayeeBankAccountNo,
    BankReference, ProjectId, CostCode, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::fin.BankStatementLine (TenantId, StatementId, CashAccountId, [LineNo], TxnDate, Direction, Amount, Description, Reference, Fingerprint,
    CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::fin.PaymentRequest (TenantId, LegalEntityId, RequestNo, PayeeType, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::fin.Refund (TenantId, LegalEntityId, RefundNo, CustomerId, CreatedAt, CreatedBy) TO landbase_runtime;
-- What staff recorded on an internal invoice never changes either (V131 already protects the declared amounts).
DENY UPDATE ON OBJECT::pur.SupplierInvoice (Source, ProjectId, ContractRef, CostCode) TO landbase_runtime;
GO

IF OBJECT_ID(N'fin.DocNo', N'SO') IS NULL CREATE SEQUENCE fin.DocNo AS bigint START WITH 1 INCREMENT BY 1;
GO
GRANT UPDATE ON OBJECT::fin.DocNo TO landbase_runtime;
GO

-- Supplier invoice (V131 rule widened): a PORTAL invoice refers to an issued, not cancelled order of the same supplier; an INTERNAL one refers to
-- such an order or, without an order, to a contractor contract of a project of the same legal entity. SUBMITTED → ACCEPTED | REJECTED, once.
CREATE OR ALTER TRIGGER pur.TR_SupplierInvoice_Write ON pur.SupplierInvoice AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'SUBMITTED')
                  OR (d.Id IS NOT NULL AND d.Status <> 'SUBMITTED')
                  OR (d.Id IS NOT NULL AND i.IsDeleted <> d.IsDeleted))
        THROW 51751, 'PUR_INVOICE_TRANSITION: an invoice is reviewed once (SUBMITTED to ACCEPTED or REJECTED).', 1;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE d.Id IS NULL AND i.OrderId IS NOT NULL
                 AND NOT EXISTS (SELECT 1 FROM pur.PurchaseOrder o WHERE o.Id = i.OrderId AND o.TenantId = i.TenantId AND o.LegalEntityId = i.LegalEntityId
                                 AND o.SupplierId = i.SupplierId AND o.Status NOT IN ('DRAFT', 'CANCELLED') AND o.IsDeleted = 0))
        THROW 51752, 'PUR_INVOICE_ORDER: an invoice refers to an issued, not cancelled order of the same supplier.', 1;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE d.Id IS NULL AND i.OrderId IS NULL
                 AND (i.Source <> 'INTERNAL'
                      OR NOT EXISTS (SELECT 1 FROM prj.Project p WHERE p.Id = i.ProjectId AND p.TenantId = i.TenantId AND p.LegalEntityId = i.LegalEntityId)
                      OR NOT EXISTS (SELECT 1 FROM pur.Supplier s WHERE s.Id = i.SupplierId AND s.TenantId = i.TenantId AND s.LegalEntityId = i.LegalEntityId)))
        THROW 51752, 'PUR_INVOICE_ORDER: an invoice without an order is recorded by staff against a contract of a project of the same legal entity.', 1;
END;
GO

-- Payment request: DRAFT → PENDING_APPROVAL | CANCELLED; PENDING_APPROVAL → APPROVED | DRAFT | CANCELLED; APPROVED → PAID | CANCELLED;
-- PAID → APPROVED (the payment was reversed). What is paid, to whom and to which account is fixed once submitted.
CREATE OR ALTER TRIGGER fin.TR_PaymentRequest_Write ON fin.PaymentRequest AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status = 'CANCELLED')
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))
                            OR (d.Status = 'APPROVED' AND i.Status IN ('PAID', 'CANCELLED'))
                            OR (d.Status = 'PAID' AND i.Status = 'APPROVED')))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT'
                      AND (i.Amount <> d.Amount OR i.Method <> d.Method OR ISNULL(i.SupplierId, 0) <> ISNULL(d.SupplierId, 0)
                           OR ISNULL(i.RefundId, 0) <> ISNULL(d.RefundId, 0) OR ISNULL(i.PayeeBankAccountNo, N'') <> ISNULL(d.PayeeBankAccountNo, N'')
                           OR ISNULL(i.PayeeBankName, N'') <> ISNULL(d.PayeeBankName, N'') OR i.IsDeleted <> d.IsDeleted)))
        THROW 51800, 'FIN_REQUEST_TRANSITION: invalid payment request change.', 1;
END;
GO

CREATE OR ALTER TRIGGER fin.TR_PaymentAllocation_Write ON fin.PaymentAllocation AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT RequestId FROM inserted UNION SELECT RequestId FROM deleted) x
               JOIN fin.PaymentRequest r ON r.Id = x.RequestId WHERE r.Status <> 'DRAFT')
        THROW 51801, 'FIN_ALLOCATION_LOCKED: allocations change only while the payment request is a draft.', 1;
END;
GO

-- Payment: from an APPROVED request of the same legal entity, same amount and payee account, from an active account of that legal entity;
-- then only PAID → REVERSED.
CREATE OR ALTER TRIGGER fin.TR_Payment_Write ON fin.Payment AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'PAID')
                  OR (d.Id IS NOT NULL AND (d.Status <> 'PAID' OR i.Status <> 'REVERSED' OR i.IsDeleted <> d.IsDeleted)))
        THROW 51802, 'FIN_PAYMENT_TRANSITION: a payment is only reversed.', 1;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE d.Id IS NULL
                 AND (NOT EXISTS (SELECT 1 FROM fin.PaymentRequest r WHERE r.Id = i.RequestId AND r.TenantId = i.TenantId AND r.LegalEntityId = i.LegalEntityId
                                  AND r.Status = 'APPROVED' AND r.Amount = i.Amount AND r.Method = i.Method AND r.PayeeType = i.PayeeType
                                  AND ISNULL(r.PayeeBankAccountNo, N'') = ISNULL(i.PayeeBankAccountNo, N''))
                      OR NOT EXISTS (SELECT 1 FROM fin.CashAccount a WHERE a.Id = i.CashAccountId AND a.TenantId = i.TenantId
                                     AND a.LegalEntityId = i.LegalEntityId AND a.Status = 'ACTIVE' AND a.IsDeleted = 0
                                     AND (i.Method = 'CASH' OR a.Kind = 'BANK'))))
        THROW 51803, 'FIN_PAYMENT_SOURCE: a payment pays an approved request of the same legal entity from one of its active accounts.', 1;
END;
GO

-- Refund: same life cycle as the request, ending PAID when paid out (and back to APPROVED if that payment is reversed).
CREATE OR ALTER TRIGGER fin.TR_Refund_Write ON fin.Refund AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status = 'CANCELLED')
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))
                            OR (d.Status = 'APPROVED' AND i.Status IN ('PAID', 'CANCELLED'))
                            OR (d.Status = 'PAID' AND i.Status = 'APPROVED')))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT'
                      AND (i.Amount <> d.Amount OR i.Method <> d.Method OR ISNULL(i.BankAccountNo, N'') <> ISNULL(d.BankAccountNo, N'')
                           OR ISNULL(i.BankName, N'') <> ISNULL(d.BankName, N'') OR i.IsDeleted <> d.IsDeleted)))
        THROW 51804, 'FIN_REFUND_TRANSITION: invalid refund change.', 1;
END;
GO

-- Plan of the month (ADR-097, next to the ADR-052 outlook): installments scheduled by due date (amount due, not what is still open) and committed
-- purchase order lines by payment date (expected date + payment days, ADR-059), VAT included pro rata of the order.
CREATE OR ALTER VIEW rpt.vw_CashPlan AS
SELECT i.Id, i.TenantId, i.LegalEntityId, i.ProjectId, 'IN' AS Direction, i.DueDate AS PlanDate, i.AmountDue AS Amount
FROM rpt.vw_Installment i
WHERE i.DueDate IS NOT NULL AND i.Status NOT IN ('SUPERSEDED', 'WAIVED')
UNION ALL
SELECT -l.Id, o.TenantId, o.LegalEntityId, o.ProjectId, 'OUT',
       DATEADD(day, COALESCE(o.PaymentTermDays, 0), COALESCE(o.ExpectedDate, o.OrderDate)),
       CAST(CASE WHEN o.SubTotal > 0 THEN ROUND(l.Quantity * l.UnitPrice * o.TotalAmount / o.SubTotal, 0) ELSE 0 END AS decimal(19,4))
FROM pur.PurchaseOrderLine l
JOIN pur.PurchaseOrder o ON o.Id = l.OrderId AND o.IsDeleted = 0
WHERE o.Status IN ('ISSUED', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED');
GO

-- Actual cash flow (ADR-097), next to the plan above: money that really moved. IN = confirmed receipts by received date (OFFSET receipts move
-- no cash and are left out); OUT = payments by payment date; a reversed payment also appears as a negative OUT on its reversal date (Vietnam
-- day), so a month already shown never changes when a later reversal happens.
CREATE OR ALTER VIEW rpt.vw_CashActual AS
SELECT r.Id AS DocumentId, 'RECEIPT' AS Kind, r.TenantId, r.LegalEntityId, r.ProjectId, CAST(NULL AS nvarchar(50)) AS CostCode, 'IN' AS Direction,
       r.ReceivedDate AS ActualDate, r.Amount
FROM pay.ReceiptVoucher r
WHERE r.Status = 'CONFIRMED' AND r.IsDeleted = 0 AND r.ReceiptChannel <> 'OFFSET'
UNION ALL
SELECT p.Id, 'PAYMENT', p.TenantId, p.LegalEntityId, p.ProjectId, p.CostCode, 'OUT', p.PaymentDate, p.Amount
FROM fin.Payment p
WHERE p.IsDeleted = 0
UNION ALL
SELECT p.Id, 'PAYMENT_REVERSAL', p.TenantId, p.LegalEntityId, p.ProjectId, p.CostCode, 'OUT',
       CAST(DATEADD(hour, 7, p.ReversedAt) AS date), -p.Amount
FROM fin.Payment p
WHERE p.IsDeleted = 0 AND p.Status = 'REVERSED' AND p.ReversedAt IS NOT NULL;
GO
