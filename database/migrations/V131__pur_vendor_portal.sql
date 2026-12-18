-- =============================================================================
-- LANDBASE – V131 Vendor portal slice 2 (pur) (hand-written; ADR-075)
-- A supplier answers an issued purchase order once (CONFIRMED with an optional promised date / DECLINED with a reason) and submits invoices
-- (amounts as DECLARED by the supplier, file in doc.Document). Procurement reviews the invoice: ACCEPTED (documents in order) or REJECTED.
-- Nothing here posts to the ledger, creates a payable or pays (BQ-140).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- Response: append-only (one per order, final).
DENY DELETE ON OBJECT::pur.VendorOrderResponse TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.VendorOrderResponse TO landbase_runtime;
-- Invoice: never deleted; what the supplier declared and who submitted it never change.
DENY DELETE ON OBJECT::pur.SupplierInvoice TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.SupplierInvoice (TenantId, LegalEntityId, OrderId, SupplierId, InvoiceNo, InvoiceDate, AmountBeforeTax, VatAmount, TotalAmount,
    DocumentId, VendorNote, SubmittedBy, SubmittedAt, CreatedAt, CreatedBy) TO landbase_runtime;
GO

-- A response belongs to an issued order of the same supplier and legal entity, still ISSUED when answered.
CREATE OR ALTER TRIGGER pur.TR_VendorOrderResponse_Write ON pur.VendorOrderResponse AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i
               WHERE NOT EXISTS (SELECT 1 FROM pur.PurchaseOrder o WHERE o.Id = i.OrderId AND o.TenantId = i.TenantId AND o.LegalEntityId = i.LegalEntityId
                                 AND o.SupplierId = i.SupplierId AND o.Status = 'ISSUED' AND o.IsDeleted = 0))
        THROW 51750, 'PUR_VENDOR_RESPONSE: only an issued order of the same supplier can be answered.', 1;
END;
GO

-- Invoice: submitted against an issued (not cancelled) order of the same supplier and legal entity; SUBMITTED → ACCEPTED | REJECTED only.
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
               WHERE d.Id IS NULL
                 AND NOT EXISTS (SELECT 1 FROM pur.PurchaseOrder o WHERE o.Id = i.OrderId AND o.TenantId = i.TenantId AND o.LegalEntityId = i.LegalEntityId
                                 AND o.SupplierId = i.SupplierId AND o.Status NOT IN ('DRAFT', 'CANCELLED') AND o.IsDeleted = 0))
        THROW 51752, 'PUR_INVOICE_ORDER: an invoice refers to an issued, not cancelled order of the same supplier.', 1;
END;
GO
