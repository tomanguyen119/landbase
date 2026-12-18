-- =============================================================================
-- LANDBASE – V128 Reporting: expected cash flow (hand-written; ADR-052)
-- Read-only view of purchase commitments not yet received, for the cash-flow outlook next to customer installments (rpt.vw_Installment).
-- The value is ex-VAT goods/services still to be delivered, dated by the expected delivery date (order date when none): it is NOT a supplier
-- payment schedule – payment terms are not recorded yet (BQ-159). Row-level security of the base tables applies through the view.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

CREATE OR ALTER VIEW rpt.vw_PurchaseCommitment AS
SELECT l.Id, o.TenantId, o.LegalEntityId, o.ProjectId, o.Id AS OrderId, COALESCE(o.ExpectedDate, o.OrderDate) AS ExpectedDate,
       CAST((l.Quantity - l.ReceivedQuantity) * l.UnitPrice AS decimal(19,4)) AS RemainingAmount
FROM pur.PurchaseOrderLine l
JOIN pur.PurchaseOrder o ON o.Id = l.OrderId AND o.IsDeleted = 0
WHERE o.Status IN ('ISSUED', 'PARTIALLY_RECEIVED') AND l.Quantity > l.ReceivedQuantity;
GO
