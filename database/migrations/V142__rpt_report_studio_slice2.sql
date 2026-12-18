-- =============================================================================
-- LANDBASE – V142 Reporting: BI Report Studio slice 2 (hand-written; ADR-078)
-- Read-only views behind the new code-defined datasets (customer-service tickets, receivable aging, purchase-order lines, budget vs commitment,
-- handover items, marketing funnel, agency transactions). No PII column is exposed (no customer name / phone / e-mail); row-level security of
-- the base tables applies through the views (tenant + legal entity), the studio adds the project scope of each dataset's source permission.
-- Every datetime becomes a business date in Vietnam time (UTC+7, no daylight saving). "Today" is the Vietnam date of SYSUTCDATETIME().
-- The runtime may write the report schedules (INSERT / UPDATE, soft delete) and append the delivery log (INSERT only).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- 1 row per customer-service ticket (ADR-027). SLA: a due time passed without the response / resolution (still open ⇒ compared with now).
-- A cancelled ticket without a response or resolution counts as no breach.
CREATE OR ALTER VIEW rpt.vw_Ticket AS
SELECT t.Id, t.TenantId, t.LegalEntityId, t.ProjectId, t.Category, t.Priority, t.Channel, t.Status,
       CAST(CASE WHEN t.Status IN ('RESOLVED', 'CLOSED', 'CANCELLED') THEN 0 ELSE 1 END AS int) AS IsOpen,
       x.ResponseBreached, x.ResolutionBreached,
       CASE WHEN x.ResponseBreached = 1 OR x.ResolutionBreached = 1 THEN 1 ELSE 0 END AS SlaBreached,
       CAST(DATEADD(HOUR, 7, t.CreatedAt) AS date) AS CreatedDate,
       CAST(DATEADD(HOUR, 7, t.ResolvedAt) AS date) AS ResolvedDate,
       CAST(DATEADD(HOUR, 7, t.ClosedAt) AS date) AS ClosedDate,
       CAST(CASE WHEN t.ResolvedAt IS NULL THEN NULL ELSE DATEDIFF(MINUTE, t.CreatedAt, t.ResolvedAt) / 60.0 END AS decimal(19,4)) AS ResolutionHours,
       CAST(t.CustomerRating AS decimal(19,4)) AS CustomerRating
FROM cs.Ticket t
CROSS APPLY (SELECT
    CASE WHEN t.FirstResponseDueAt IS NOT NULL
              AND COALESCE(t.FirstRespondedAt, t.ResolvedAt,
                           CASE WHEN t.Status IN ('RESOLVED', 'CLOSED', 'CANCELLED') THEN NULL ELSE SYSUTCDATETIME() END) > t.FirstResponseDueAt
         THEN 1 ELSE 0 END AS ResponseBreached,
    CASE WHEN t.ResolutionDueAt IS NOT NULL
              AND COALESCE(t.ResolvedAt, CASE WHEN t.Status IN ('RESOLVED', 'CLOSED', 'CANCELLED') THEN NULL ELSE SYSUTCDATETIME() END) > t.ResolutionDueAt
         THEN 1 ELSE 0 END AS ResolutionBreached) x
WHERE t.IsDeleted = 0;
GO

-- 1 row per open installment of a current schedule (outstanding > 0), aged from its due date to today (Vietnam date).
-- Buckets: NOT_DUE (due later), D0_30 (0–30 days past the due date – due today included), D31_60, D61_90, D90_PLUS, NO_DUE_DATE (milestone
-- installments without a date yet). IsPastGrace: the grace days of the installment are over as well (the dashboard's "overdue").
CREATE OR ALTER VIEW rpt.vw_ReceivableAging AS
SELECT i.Id, i.TenantId, i.LegalEntityId, i.ProjectId, i.TransactionId, i.Component, i.Status, i.DueDate,
       i.AmountDue, i.AmountPaid, i.OutstandingAmount,
       CASE WHEN i.DueDate IS NULL THEN NULL ELSE DATEDIFF(DAY, i.DueDate, d.Today) END AS DaysPastDue,
       CASE WHEN i.DueDate IS NULL THEN 'NO_DUE_DATE'
            WHEN i.DueDate > d.Today THEN 'NOT_DUE'
            WHEN DATEDIFF(DAY, i.DueDate, d.Today) <= 30 THEN 'D0_30'
            WHEN DATEDIFF(DAY, i.DueDate, d.Today) <= 60 THEN 'D31_60'
            WHEN DATEDIFF(DAY, i.DueDate, d.Today) <= 90 THEN 'D61_90'
            ELSE 'D90_PLUS' END AS AgingBucket,
       CASE WHEN i.DueDate IS NOT NULL AND DATEADD(DAY, i.GraceDays, i.DueDate) < d.Today THEN 1 ELSE 0 END AS IsPastGrace
FROM rpt.vw_Installment i
CROSS APPLY (SELECT CAST(DATEADD(HOUR, 7, SYSUTCDATETIME()) AS date) AS Today) d
WHERE i.Status IN ('NOT_DUE', 'DUE', 'PARTIALLY_PAID', 'OVERDUE') AND i.OutstandingAmount > 0;
GO

-- 1 row per purchase-order line (ADR-031). Amounts before VAT at the order's unit price (rounded like the budget comparison, ADR-032).
-- Committed = issued and not cancelled; the open commitment is what an issued / partially received order has not delivered yet.
CREATE OR ALTER VIEW rpt.vw_PurchaseOrderLine AS
SELECT l.Id, o.TenantId, o.LegalEntityId, o.ProjectId, o.Id AS OrderId, o.SupplierId, s.SupplierName, o.Status AS OrderStatus, l.CostCode,
       o.OrderDate, COALESCE(o.ExpectedDate, o.OrderDate) AS ExpectedDate,
       CASE WHEN o.Status IN ('ISSUED', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED') THEN 1 ELSE 0 END AS IsCommitted,
       CAST(ROUND(l.Quantity * l.UnitPrice, 0) AS decimal(19,4)) AS OrderedAmount,
       CAST(ROUND(l.ReceivedQuantity * l.UnitPrice, 0) AS decimal(19,4)) AS ReceivedAmount,
       CAST(CASE WHEN o.Status IN ('ISSUED', 'PARTIALLY_RECEIVED') THEN ROUND((l.Quantity - l.ReceivedQuantity) * l.UnitPrice, 0) ELSE 0 END
            AS decimal(19,4)) AS OpenCommitmentAmount
FROM pur.PurchaseOrderLine l
JOIN pur.PurchaseOrder o ON o.Id = l.OrderId AND o.IsDeleted = 0
JOIN pur.Supplier s ON s.Id = o.SupplierId;
GO

-- Budget vs commitment by cost code (ADR-032): the lines of the project's APPROVED budget version (budget rows) next to the lines of its
-- issued purchase orders (commitment rows, the same rule as the budget comparison: not DRAFT, not CANCELLED). Summing by cost code gives
-- budget, committed, received and the remaining budget (budget − committed). Commitment rows carry a negative Id (unique within the view).
CREATE OR ALTER VIEW rpt.vw_BudgetCommitment AS
SELECT l.Id, b.TenantId, b.LegalEntityId, b.ProjectId, 'BUDGET' AS SourceType, l.CostCode,
       l.Amount AS BudgetAmount, CAST(0 AS decimal(19,4)) AS CommittedAmount, CAST(0 AS decimal(19,4)) AS ReceivedAmount, l.Amount AS RemainingAmount
FROM bud.BudgetLine l
JOIN bud.Budget b ON b.Id = l.BudgetId AND b.Status = 'APPROVED' AND b.IsDeleted = 0
UNION ALL
SELECT -l.Id, o.TenantId, o.LegalEntityId, o.ProjectId, 'COMMITMENT', l.CostCode,
       CAST(0 AS decimal(19,4)), CAST(ROUND(l.Quantity * l.UnitPrice, 0) AS decimal(19,4)), CAST(ROUND(l.ReceivedQuantity * l.UnitPrice, 0) AS decimal(19,4)),
       CAST(-ROUND(l.Quantity * l.UnitPrice, 0) AS decimal(19,4))
FROM pur.PurchaseOrderLine l
JOIN pur.PurchaseOrder o ON o.Id = l.OrderId AND o.IsDeleted = 0 AND o.Status NOT IN ('DRAFT', 'CANCELLED');
GO

-- 1 row per handover attempt (07 HDO_*): the columns of V117 plus the appointment date (Vietnam time) and the attempt number.
CREATE OR ALTER VIEW rpt.vw_HandoverItem AS
SELECT h.Id, h.TenantId, h.LegalEntityId, h.ProjectId, h.PropertyId, h.Status, h.IsActive, h.PlannedDate,
       CAST(DATEADD(HOUR, 7, h.ActualHandoverAt) AS date) AS HandedOverDate,
       CAST(DATEADD(HOUR, 7, h.AppointmentAt) AS date) AS AppointmentDate, CAST(h.AttemptNo AS int) AS AttemptNo,
       CASE WHEN h.Status IN ('HANDED_OVER', 'HANDED_OVER_WITH_DEFECTS') THEN 1 ELSE 0 END AS HandedOverCount,
       CASE WHEN h.PlannedDate IS NOT NULL AND h.ActualHandoverAt IS NOT NULL AND CAST(DATEADD(HOUR, 7, h.ActualHandoverAt) AS date) > h.PlannedDate
            THEN 1 ELSE 0 END AS LateCount
FROM hdo.HandoverItem h
WHERE h.IsDeleted = 0;
GO

-- Marketing funnel (ADR-026): lead rows (leads attached to a campaign, duplicates left out) and cost rows (recorded campaign costs), both on
-- the campaign's project. Sums give leads, qualified (QUALIFIED or CONVERTED now), converted and cost – cost per lead is a calculated measure.
CREATE OR ALTER VIEW rpt.vw_CampaignFunnel AS
SELECT l.Id, c.TenantId, c.LegalEntityId, c.ProjectId, c.Id AS CampaignId, c.CampaignName, c.Channel, c.Status AS CampaignStatus,
       'LEAD' AS RowType, l.Status AS LeadStatus, CAST(DATEADD(HOUR, 7, l.CreatedAt) AS date) AS ActivityDate,
       1 AS LeadCount, CASE WHEN l.Status IN ('QUALIFIED', 'CONVERTED') THEN 1 ELSE 0 END AS QualifiedCount,
       CASE WHEN l.Status = 'CONVERTED' THEN 1 ELSE 0 END AS ConvertedCount, CAST(0 AS decimal(19,4)) AS CostAmount
FROM crm.Lead l
JOIN mkt.Campaign c ON c.Id = l.CampaignId AND c.IsDeleted = 0
WHERE l.IsDeleted = 0 AND l.Status <> 'DUPLICATE'
UNION ALL
SELECT -k.Id, c.TenantId, c.LegalEntityId, c.ProjectId, c.Id, c.CampaignName, c.Channel, c.Status,
       'COST', NULL, k.CostDate, 0, 0, 0, k.Amount
FROM mkt.CampaignCost k
JOIN mkt.Campaign c ON c.Id = k.CampaignId AND c.IsDeleted = 0
WHERE k.Status = 'RECORDED';
GO

-- 1 row per agency-channel sales transaction (ADR-024): partner, current status, reached deposit / signing (by the current status).
CREATE OR ALTER VIEW rpt.vw_AgencyTransaction AS
SELECT t.Id, t.TenantId, t.LegalEntityId, t.ProjectId, t.SubdivisionId, t.AgencyPartnerId, p.PartnerName, t.Status,
       CAST(t.IsActive AS int) AS IsActive, CAST(DATEADD(HOUR, 7, t.CreatedAt) AS date) AS CreatedDate,
       CASE WHEN t.Status IN ('DEPOSITED', 'CONTRACT_DRAFTING', 'CONTRACT_SIGNED', 'HANDED_OVER', 'CERTIFIED', 'COMPLETED') THEN 1 ELSE 0 END AS DepositedCount,
       CASE WHEN t.Status IN ('CONTRACT_SIGNED', 'HANDED_OVER', 'CERTIFIED', 'COMPLETED') THEN 1 ELSE 0 END AS SignedCount
FROM sal.[Transaction] t
LEFT JOIN agy.AgencyPartner p ON p.Id = t.AgencyPartnerId
WHERE t.IsDeleted = 0 AND t.SalesChannel = 'AGENCY';
GO

-- Report schedules and their delivery log (tables generated in V002 with tenant RLS). SELECT comes with the rpt schema grant (V117).
GRANT INSERT, UPDATE ON OBJECT::rpt.ReportSchedule TO landbase_runtime;
GRANT INSERT ON OBJECT::rpt.ReportDelivery TO landbase_runtime;
GO
