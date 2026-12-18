-- =============================================================================
-- LANDBASE – V121 Procurement slice 1 (pur) (hand-written; design: 01 §3 M15; ADR-031)
-- Suppliers of a legal entity; purchase requests of a project approved through workflow PURCHASE_REQUEST; purchase orders made from an
-- approved request within its estimate and issued by a second person; goods receipts add received quantities line by line (append-only).
-- VAT is typed from the supplier's quotation (no rate is assumed, BQ-139); payment to suppliers is a later slice (BQ-140).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::pur TO landbase_runtime;
GRANT DELETE ON OBJECT::pur.PurchaseRequestLine TO landbase_runtime; -- draft lines are replaced as a whole (trigger refuses it after DRAFT)
GRANT DELETE ON OBJECT::pur.PurchaseOrderLine TO landbase_runtime;
GO
DENY DELETE ON OBJECT::pur.Supplier TO landbase_runtime;
DENY DELETE ON OBJECT::pur.PurchaseRequest TO landbase_runtime;
DENY DELETE ON OBJECT::pur.PurchaseOrder TO landbase_runtime;
DENY DELETE ON OBJECT::pur.GoodsReceipt TO landbase_runtime;
DENY DELETE ON OBJECT::pur.GoodsReceiptLine TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.Supplier (TenantId, LegalEntityId, SupplierCode, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.PurchaseRequest (TenantId, LegalEntityId, RequestNo, ProjectId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.PurchaseOrder (TenantId, LegalEntityId, OrderNo, SupplierId, ProjectId, RequestId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.GoodsReceipt TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.GoodsReceiptLine TO landbase_runtime;
GO

-- Request: DRAFT → PENDING_APPROVAL → APPROVED | DRAFT (rejected / returned / withdrawn); DRAFT / PENDING / APPROVED → CANCELLED; APPROVED → CLOSED.
-- Content is fixed once submitted.
CREATE OR ALTER TRIGGER pur.TR_PurchaseRequest_Write ON pur.PurchaseRequest AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status IN ('CLOSED', 'CANCELLED'))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))
                            OR (d.Status = 'APPROVED' AND i.Status IN ('CLOSED', 'CANCELLED'))))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT' AND (i.Title <> d.Title OR i.EstimatedAmount <> d.EstimatedAmount
                      OR ISNULL(i.NeededBy, '19000101') <> ISNULL(d.NeededBy, '19000101') OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Id IS NOT NULL AND i.Status = 'APPROVED' AND d.Status = 'PENDING_APPROVAL' AND i.ApprovedBy = i.CreatedBy))
        THROW 51160, 'PUR_REQUEST_TRANSITION: invalid purchase request change.', 1;
END;
GO

CREATE OR ALTER TRIGGER pur.TR_PurchaseRequestLine_Write ON pur.PurchaseRequestLine AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT RequestId FROM inserted UNION SELECT RequestId FROM deleted) x
               JOIN pur.PurchaseRequest r ON r.Id = x.RequestId WHERE r.Status <> 'DRAFT')
        THROW 51161, 'PUR_REQUEST_LINE: lines change only while the request is a draft.', 1;
END;
GO

-- Order: DRAFT → ISSUED | CANCELLED; ISSUED → PARTIALLY_RECEIVED → RECEIVED; ISSUED / PARTIALLY_RECEIVED → CLOSED (rest not delivered);
-- ISSUED → CANCELLED (nothing received). Issuing: a second person, an active supplier of the same legal entity, an approved request of the
-- same project whose live orders stay within its estimate.
CREATE OR ALTER TRIGGER pur.TR_PurchaseOrder_Write ON pur.PurchaseOrder AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status IN ('RECEIVED', 'CLOSED', 'CANCELLED'))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('ISSUED', 'CANCELLED'))
                            OR (d.Status = 'ISSUED' AND i.Status IN ('PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED', 'CANCELLED'))
                            OR (d.Status = 'PARTIALLY_RECEIVED' AND i.Status IN ('RECEIVED', 'CLOSED'))))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT' AND (i.SubTotal <> d.SubTotal OR i.VatAmount <> d.VatAmount OR i.OrderDate <> d.OrderDate
                      OR i.IsDeleted <> d.IsDeleted)))
        THROW 51162, 'PUR_ORDER_TRANSITION: invalid purchase order change.', 1;

    IF EXISTS (SELECT 1 FROM inserted i
               WHERE NOT EXISTS (SELECT 1 FROM pur.Supplier s WHERE s.Id = i.SupplierId AND s.TenantId = i.TenantId AND s.LegalEntityId = i.LegalEntityId)
                  OR NOT EXISTS (SELECT 1 FROM pur.PurchaseRequest r WHERE r.Id = i.RequestId AND r.TenantId = i.TenantId
                                 AND r.LegalEntityId = i.LegalEntityId AND r.ProjectId = i.ProjectId))
        THROW 51163, 'PUR_ORDER_SOURCE: supplier and request belong to the order''s legal entity and project.', 1;

    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status = 'ISSUED' AND d.Status = 'DRAFT'
                 AND (i.IssuedBy = i.CreatedBy
                      OR NOT EXISTS (SELECT 1 FROM pur.Supplier s WHERE s.Id = i.SupplierId AND s.Status = 'ACTIVE' AND s.IsDeleted = 0)
                      OR NOT EXISTS (SELECT 1 FROM pur.PurchaseRequest r WHERE r.Id = i.RequestId AND r.Status = 'APPROVED' AND r.IsDeleted = 0)
                      OR i.SubTotal <> (SELECT ISNULL(SUM(ROUND(l.Quantity * l.UnitPrice, 0)), 0) FROM pur.PurchaseOrderLine l WHERE l.OrderId = i.Id)
                      OR NOT EXISTS (SELECT 1 FROM pur.PurchaseOrderLine l WHERE l.OrderId = i.Id)
                      OR (SELECT SUM(o.SubTotal) FROM pur.PurchaseOrder o WHERE o.RequestId = i.RequestId AND o.IsDeleted = 0
                          AND o.Status NOT IN ('DRAFT', 'CANCELLED')) > (SELECT r.EstimatedAmount FROM pur.PurchaseRequest r WHERE r.Id = i.RequestId)))
        THROW 51164, 'PUR_ORDER_ISSUE: issuing needs a second person, an active supplier, an approved request and stays within its estimate.', 1;
END;
GO

-- Order lines: content changes only while the order is a DRAFT; afterwards only ReceivedQuantity grows (never past the ordered quantity).
CREATE OR ALTER TRIGGER pur.TR_PurchaseOrderLine_Write ON pur.PurchaseOrderLine AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id JOIN pur.PurchaseOrder o ON o.Id = i.OrderId
               WHERE o.Status <> 'DRAFT'
                 AND (d.Id IS NULL OR i.Quantity <> d.Quantity OR i.UnitPrice <> d.UnitPrice OR i.Description <> d.Description OR i.Unit <> d.Unit
                      OR i.ReceivedQuantity < d.ReceivedQuantity OR o.Status NOT IN ('ISSUED', 'PARTIALLY_RECEIVED')))
        OR EXISTS (SELECT 1 FROM deleted d LEFT JOIN inserted i ON i.Id = d.Id JOIN pur.PurchaseOrder o ON o.Id = d.OrderId
                   WHERE i.Id IS NULL AND o.Status <> 'DRAFT')
        OR EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id JOIN pur.PurchaseOrder o ON o.Id = i.OrderId
                   WHERE o.Status = 'DRAFT' AND i.ReceivedQuantity <> 0)
        THROW 51165, 'PUR_ORDER_LINE: lines change only while the order is a draft; received quantities only grow on an issued order.', 1;
END;
GO

IF OBJECT_ID(N'pur.DocNo', N'SO') IS NULL CREATE SEQUENCE pur.DocNo AS bigint START WITH 1 INCREMENT BY 1;
GO
GRANT UPDATE ON OBJECT::pur.DocNo TO landbase_runtime;
GO
