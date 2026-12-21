-- =============================================================================
-- LANDBASE – V178 One definition of the budget measures (hand-written; LD-020, BR-FIN-01)
-- Budget / Committed / Actual / Paid / Remaining are defined ONCE, here, in the Budget module's schema. Every reader uses these views:
--   * M18 BudgetService (comparison, AI tool) and IBudgetMeasures (Finance project position, the FIN_BUDGET_CONTROL check of M15) read
--     bud.vw_BudgetMeasure / bud.vw_BudgetProjectMeasure;
--   * Report Studio dataset BUDGET_COMMITMENT (rpt.vw_BudgetCommitment) is now a projection of bud.vw_BudgetMeasure.
-- Definitions (before VAT unless said otherwise):
--   Budget    = lines of the project's APPROVED budget version;
--   Committed = purchase orders in force (ISSUED / PARTIALLY_RECEIVED / RECEIVED: ordered value; CLOSED: only the received value)
--               + contractor contracts in force (ACTIVE / SETTLEMENT_PENDING: BOQ value incl. approved variations; SETTLED: the accepted value);
--   Actual    = accepted work: order lines realised (received, or the line's share of ACCEPTED supplier invoices – the larger, capped at the
--               ordered value), approved work acceptances of contractor contracts, ACCEPTED supplier invoices of the project outside an order /
--               registered contract;
--   Paid      = supplier / contractor payments PAID (fin.Payment, reversed excluded) – money out, incl. VAT;
--   Remaining = Budget − max(Committed, Actual), computed at the grain read (project × cost code, or project).
-- Views only (no table, no data change). Row-level security of the base tables applies through the views; SELECT comes with the bud / rpt
-- schema grants (V122, V117). Rollback: database/rollback/V178__bud_budget_measures.rollback.sql
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- One row per source item: an approved budget line, an order line, a contract BOQ line, an invoice outside orders / contracts, a payment.
CREATE OR ALTER VIEW bud.vw_BudgetFact AS
SELECT b.TenantId, b.LegalEntityId, b.ProjectId, 'BUDGET' AS SourceType, b.Id AS SourceId, l.CostCode,
       CAST(l.Amount AS decimal(19,4)) AS BudgetAmount, CAST(0 AS decimal(19,4)) AS CommittedAmount, CAST(0 AS decimal(19,4)) AS ActualAmount,
       CAST(0 AS decimal(19,4)) AS ReceivedAmount, CAST(0 AS decimal(19,4)) AS PaidAmount
FROM bud.BudgetLine l
JOIN bud.Budget b ON b.Id = l.BudgetId AND b.Status = 'APPROVED' AND b.IsDeleted = 0
UNION ALL
SELECT x.TenantId, x.LegalEntityId, x.ProjectId, 'PURCHASE_ORDER', x.OrderId, x.CostCode, CAST(0 AS decimal(19,4)),
       CAST(CASE WHEN x.OrderStatus = 'CLOSED' THEN x.ReceivedAmount ELSE x.OrderedAmount END AS decimal(19,4)),
       CAST(CASE WHEN x.ReceivedAmount >= x.InvoicedAmount THEN x.ReceivedAmount
                 WHEN x.InvoicedAmount > x.OrderedAmount THEN x.OrderedAmount ELSE x.InvoicedAmount END AS decimal(19,4)),
       x.ReceivedAmount, CAST(0 AS decimal(19,4))
FROM (
    SELECT o.TenantId, o.LegalEntityId, o.ProjectId, o.Id AS OrderId, o.Status AS OrderStatus, l.CostCode,
           CAST(ROUND(l.Quantity * l.UnitPrice, 0) AS decimal(19,4)) AS OrderedAmount,
           CAST(ROUND(l.ReceivedQuantity * l.UnitPrice, 0) AS decimal(19,4)) AS ReceivedAmount,
           CAST(CASE WHEN ot.Ordered > 0 THEN ROUND(inv.Accepted * (l.Quantity * l.UnitPrice) / ot.Ordered, 0) ELSE 0 END AS decimal(19,4)) AS InvoicedAmount
    FROM pur.PurchaseOrderLine l
    JOIN pur.PurchaseOrder o ON o.Id = l.OrderId AND o.IsDeleted = 0 AND o.Status IN ('ISSUED', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED')
    CROSS APPLY (SELECT SUM(ol.Quantity * ol.UnitPrice) AS Ordered FROM pur.PurchaseOrderLine ol WHERE ol.OrderId = o.Id) ot
    CROSS APPLY (SELECT COALESCE(SUM(si.AmountBeforeTax), 0) AS Accepted FROM pur.SupplierInvoice si
                 WHERE si.OrderId = o.Id AND si.Status = 'ACCEPTED' AND si.IsDeleted = 0) inv
) x
UNION ALL
SELECT c.TenantId, c.LegalEntityId, c.ProjectId, 'CONTRACTOR_CONTRACT', c.Id, l.CostCode, CAST(0 AS decimal(19,4)),
       CAST(CASE WHEN c.Status = 'SETTLED' THEN a.Accepted ELSE ROUND(l.Quantity * l.UnitPrice, 0) END AS decimal(19,4)),
       CAST(a.Accepted AS decimal(19,4)), CAST(a.Accepted AS decimal(19,4)), CAST(0 AS decimal(19,4))
FROM pur.ContractorContractLine l
JOIN pur.ContractorContract c ON c.Id = l.ContractId AND c.IsDeleted = 0 AND c.Status IN ('ACTIVE', 'SETTLEMENT_PENDING', 'SETTLED')
CROSS APPLY (SELECT COALESCE(SUM(al.Amount), 0) AS Accepted FROM pur.WorkAcceptanceLine al
             JOIN pur.WorkAcceptance w ON w.Id = al.AcceptanceId AND w.Status = 'APPROVED' AND w.IsDeleted = 0
             WHERE al.ContractLineId = l.Id) a
UNION ALL
SELECT si.TenantId, si.LegalEntityId, si.ProjectId, 'SUPPLIER_INVOICE', si.Id, si.CostCode, CAST(0 AS decimal(19,4)), CAST(0 AS decimal(19,4)),
       CAST(si.AmountBeforeTax AS decimal(19,4)), CAST(0 AS decimal(19,4)), CAST(0 AS decimal(19,4))
FROM pur.SupplierInvoice si
WHERE si.Status = 'ACCEPTED' AND si.IsDeleted = 0 AND si.ProjectId IS NOT NULL AND si.OrderId IS NULL AND si.PaymentCertificateId IS NULL
UNION ALL
SELECT p.TenantId, p.LegalEntityId, p.ProjectId, 'PAYMENT', p.Id, p.CostCode, CAST(0 AS decimal(19,4)), CAST(0 AS decimal(19,4)),
       CAST(0 AS decimal(19,4)), CAST(0 AS decimal(19,4)), CAST(p.Amount AS decimal(19,4))
FROM fin.Payment p
WHERE p.Status = 'PAID' AND p.IsDeleted = 0 AND p.PayeeType = 'SUPPLIER' AND p.ProjectId IS NOT NULL;
GO

-- Project × cost code (CostCode NULL = items without a code). InBudget = the code is a line of the approved budget.
CREATE OR ALTER VIEW bud.vw_BudgetMeasure AS
SELECT m.TenantId, m.LegalEntityId, m.ProjectId, m.CostCode, m.InBudget, m.BudgetAmount, m.CommittedAmount, m.ActualAmount, m.ReceivedAmount,
       m.PaidAmount,
       CAST(m.BudgetAmount - CASE WHEN m.CommittedAmount >= m.ActualAmount THEN m.CommittedAmount ELSE m.ActualAmount END AS decimal(19,4))
           AS RemainingAmount
FROM (
    SELECT f.TenantId, MIN(f.LegalEntityId) AS LegalEntityId, f.ProjectId, f.CostCode,
           CAST(MAX(CASE WHEN f.SourceType = 'BUDGET' THEN 1 ELSE 0 END) AS bit) AS InBudget,
           CAST(SUM(f.BudgetAmount) AS decimal(19,4)) AS BudgetAmount, CAST(SUM(f.CommittedAmount) AS decimal(19,4)) AS CommittedAmount,
           CAST(SUM(f.ActualAmount) AS decimal(19,4)) AS ActualAmount, CAST(SUM(f.ReceivedAmount) AS decimal(19,4)) AS ReceivedAmount,
           CAST(SUM(f.PaidAmount) AS decimal(19,4)) AS PaidAmount
    FROM bud.vw_BudgetFact f
    GROUP BY f.TenantId, f.ProjectId, f.CostCode
) m;
GO

-- Project level (one row per project): the same measures summed over the project, Remaining by the same formula at that grain. CommitmentCount = orders and
-- contractor contracts counted in Committed.
CREATE OR ALTER VIEW bud.vw_BudgetProjectMeasure AS
SELECT m.TenantId, m.LegalEntityId, m.ProjectId, m.BudgetAmount, m.CommittedAmount, m.ActualAmount, m.ReceivedAmount, m.PaidAmount,
       CAST(m.BudgetAmount - CASE WHEN m.CommittedAmount >= m.ActualAmount THEN m.CommittedAmount ELSE m.ActualAmount END AS decimal(19,4))
           AS RemainingAmount,
       m.CommitmentCount
FROM (
    SELECT f.TenantId, MIN(f.LegalEntityId) AS LegalEntityId, f.ProjectId,
           CAST(SUM(f.BudgetAmount) AS decimal(19,4)) AS BudgetAmount, CAST(SUM(f.CommittedAmount) AS decimal(19,4)) AS CommittedAmount,
           CAST(SUM(f.ActualAmount) AS decimal(19,4)) AS ActualAmount, CAST(SUM(f.ReceivedAmount) AS decimal(19,4)) AS ReceivedAmount,
           CAST(SUM(f.PaidAmount) AS decimal(19,4)) AS PaidAmount,
           COUNT(DISTINCT CASE WHEN f.SourceType IN ('PURCHASE_ORDER', 'CONTRACTOR_CONTRACT') THEN f.SourceType + ':' + CAST(f.SourceId AS varchar(20)) END)
               AS CommitmentCount
    FROM bud.vw_BudgetFact f
    GROUP BY f.TenantId, f.ProjectId
) m;
GO

-- Report Studio BUDGET_COMMITMENT: one row per project × cost code from the M18 definition. SourceType BUDGET = the code is in the approved
-- budget, COMMITMENT = committed / actual under a code the approved budget does not have. Id only counts rows.
CREATE OR ALTER VIEW rpt.vw_BudgetCommitment AS
SELECT CAST(CHECKSUM(m.ProjectId, m.CostCode) AS bigint) AS Id, m.TenantId, m.LegalEntityId, m.ProjectId,
       CASE WHEN m.InBudget = 1 THEN 'BUDGET' ELSE 'COMMITMENT' END AS SourceType, m.CostCode,
       m.BudgetAmount, m.CommittedAmount, m.ReceivedAmount, m.ActualAmount, m.PaidAmount, m.RemainingAmount
FROM bud.vw_BudgetMeasure m;
GO
