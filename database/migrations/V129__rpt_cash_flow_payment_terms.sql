-- =============================================================================
-- LANDBASE – V129 Reporting: supplier payment terms in the cash-flow outlook (hand-written; ADR-059, BQ-159 proposal)
-- Outflow of a purchase commitment is dated at the expected delivery (order date when none) plus the order's agreed payment term in days.
-- Orders without a term keep the delivery date (as before). Amounts stay ex-VAT, still to be delivered. Advance payments and retention are
-- not modelled (BQ-159 remains open for them).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

CREATE OR ALTER VIEW rpt.vw_PurchaseCommitment AS
SELECT l.Id, o.TenantId, o.LegalEntityId, o.ProjectId, o.Id AS OrderId,
       DATEADD(day, COALESCE(o.PaymentTermDays, 0), COALESCE(o.ExpectedDate, o.OrderDate)) AS ExpectedDate,
       CAST((l.Quantity - l.ReceivedQuantity) * l.UnitPrice AS decimal(19,4)) AS RemainingAmount
FROM pur.PurchaseOrderLine l
JOIN pur.PurchaseOrder o ON o.Id = l.OrderId AND o.IsDeleted = 0
WHERE o.Status IN ('ISSUED', 'PARTIALLY_RECEIVED') AND l.Quantity > l.ReceivedQuantity;
GO
