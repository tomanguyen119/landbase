-- =============================================================================
-- LANDBASE – V160 Expert review BQ-170..181 (hand-written; ADR-096)
-- Tables / columns come from the model (V002–V004): rpt.DashboardShare, core.TenantSetting, crm.LeadTag, pur.SupplierBankChange, custom field
-- classification / purpose / lock-after-sign, lead unqualified reason / reopen count / priority, template handwriting / number words,
-- generated-document file kind, supplier bank account in force.
-- Here: grants of the rpt table, immutability of the new template columns and of reviewed bank changes, and the Report Studio views:
--   * vw_ReceivableAging – adds IsInGrace (past due but within the grace days: collection priority); age still counts from the due date;
--   * vw_PurchaseOrderLine / vw_BudgetCommitment – the open commitment is the ordered amount minus what is already realised (received, or
--     invoiced and accepted – whichever is larger), so "committed" and "actual" are never counted twice (BQ-171 point 6, chief accountant to confirm);
--   * vw_AgencyTransaction – agency sales by EVENT in the period: +1 when a deal reaches deposit / signing, -1 in the period of a later
--     cancellation / termination of a deal that had reached it (BQ-171 point 3); one row per status event;
--   * vw_Lead – unqualified reason code and reopen counter.
-- Row-level security of the base tables applies through the views. SELECT comes with the rpt schema grant (V117).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- Targeted sharing is saved as a whole with the dashboard (owner only), like the widgets.
GRANT INSERT, DELETE ON OBJECT::rpt.DashboardShare TO landbase_runtime;
GO

-- The merge settings of a template are fixed at upload, like its fields (V149).
DENY UPDATE ON OBJECT::ctr.ContractTemplate (AllowHandwriting, NumberWordsJson) TO landbase_runtime;
-- A bank change request is never deleted; once reviewed only its soft-delete flag could change (not used).
DENY DELETE ON OBJECT::pur.SupplierBankChange TO landbase_runtime;
DENY UPDATE ON OBJECT::pur.SupplierBankChange (SupplierId, BankName, BankAccountNo, BankAccountName, Reason, CreatedBy) TO landbase_runtime;
GO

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
       CASE WHEN i.DueDate IS NOT NULL AND DATEADD(DAY, i.GraceDays, i.DueDate) < d.Today THEN 1 ELSE 0 END AS IsPastGrace,
       CASE WHEN i.DueDate IS NOT NULL AND i.DueDate < d.Today AND DATEADD(DAY, i.GraceDays, i.DueDate) >= d.Today THEN 1 ELSE 0 END AS IsInGrace
FROM rpt.vw_Installment i
CROSS APPLY (SELECT CAST(DATEADD(HOUR, 7, SYSUTCDATETIME()) AS date) AS Today) d
WHERE i.Status IN ('NOT_DUE', 'DUE', 'PARTIALLY_PAID', 'OVERDUE') AND i.OutstandingAmount > 0;
GO

-- Realised per line = MAX(received value, the line's share of the order's ACCEPTED supplier invoices before tax), capped at the ordered value.
-- The share is proportional to the line's ordered value (invoices are per order, not per line).
CREATE OR ALTER VIEW rpt.vw_PurchaseOrderLine AS
SELECT x.Id, x.TenantId, x.LegalEntityId, x.ProjectId, x.OrderId, x.SupplierId, x.SupplierName, x.OrderStatus, x.CostCode, x.OrderDate, x.ExpectedDate,
       x.IsCommitted, x.OrderedAmount, x.ReceivedAmount, x.InvoicedAmount, r.RealizedAmount,
       CAST(CASE WHEN x.OrderStatus IN ('ISSUED', 'PARTIALLY_RECEIVED') THEN x.OrderedAmount - r.RealizedAmount ELSE 0 END AS decimal(19,4)) AS OpenCommitmentAmount
FROM (
    SELECT l.Id, o.TenantId, o.LegalEntityId, o.ProjectId, o.Id AS OrderId, o.SupplierId, s.SupplierName, o.Status AS OrderStatus, l.CostCode,
           o.OrderDate, COALESCE(o.ExpectedDate, o.OrderDate) AS ExpectedDate,
           CASE WHEN o.Status IN ('ISSUED', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED') THEN 1 ELSE 0 END AS IsCommitted,
           CAST(ROUND(l.Quantity * l.UnitPrice, 0) AS decimal(19,4)) AS OrderedAmount,
           CAST(ROUND(l.ReceivedQuantity * l.UnitPrice, 0) AS decimal(19,4)) AS ReceivedAmount,
           CAST(CASE WHEN ot.Ordered > 0 THEN ROUND(inv.Accepted * (l.Quantity * l.UnitPrice) / ot.Ordered, 0) ELSE 0 END AS decimal(19,4)) AS InvoicedAmount
    FROM pur.PurchaseOrderLine l
    JOIN pur.PurchaseOrder o ON o.Id = l.OrderId AND o.IsDeleted = 0
    JOIN pur.Supplier s ON s.Id = o.SupplierId
    CROSS APPLY (SELECT SUM(ol.Quantity * ol.UnitPrice) AS Ordered FROM pur.PurchaseOrderLine ol WHERE ol.OrderId = o.Id) ot
    CROSS APPLY (SELECT COALESCE(SUM(si.AmountBeforeTax), 0) AS Accepted FROM pur.SupplierInvoice si
                 WHERE si.OrderId = o.Id AND si.Status = 'ACCEPTED' AND si.IsDeleted = 0) inv
) x
CROSS APPLY (SELECT CAST(CASE WHEN x.ReceivedAmount >= x.InvoicedAmount THEN x.ReceivedAmount
                              WHEN x.InvoicedAmount > x.OrderedAmount THEN x.OrderedAmount ELSE x.InvoicedAmount END AS decimal(19,4)) AS RealizedAmount) r;
GO

-- Budget lines of the approved version, and per committed order line: actual (realised) + open commitment; remaining = budget − actual − open.
CREATE OR ALTER VIEW rpt.vw_BudgetCommitment AS
SELECT l.Id, b.TenantId, b.LegalEntityId, b.ProjectId, 'BUDGET' AS SourceType, l.CostCode,
       l.Amount AS BudgetAmount, CAST(0 AS decimal(19,4)) AS CommittedAmount, CAST(0 AS decimal(19,4)) AS ReceivedAmount,
       CAST(0 AS decimal(19,4)) AS ActualAmount, l.Amount AS RemainingAmount
FROM bud.BudgetLine l
JOIN bud.Budget b ON b.Id = l.BudgetId AND b.Status = 'APPROVED' AND b.IsDeleted = 0
UNION ALL
SELECT -p.Id, p.TenantId, p.LegalEntityId, p.ProjectId, 'COMMITMENT', p.CostCode,
       CAST(0 AS decimal(19,4)), p.OpenCommitmentAmount, p.ReceivedAmount, p.RealizedAmount,
       CAST(-(p.OpenCommitmentAmount + p.RealizedAmount) AS decimal(19,4))
FROM rpt.vw_PurchaseOrderLine p
WHERE p.IsCommitted = 1;
GO

-- One row per status event of an AGENCY deal that counts for sales: reaching DEPOSITED / CONTRACT_SIGNED (+1), or a later cancellation /
-- termination / release / expiry of a deal that had reached it (-1, dated in the cancellation period). Net = gross − cancelled.
CREATE OR ALTER VIEW rpt.vw_AgencyTransaction AS
SELECT e.Id, e.TenantId, e.LegalEntityId, e.ProjectId, e.SubdivisionId, e.AgencyPartnerId, e.PartnerName, e.Status, e.IsActive, e.CreatedDate,
       e.EventType, e.EventDate,
       e.DepositGross - e.DepositCancelled AS DepositedCount, e.SignGross - e.SignCancelled AS SignedCount,
       e.DepositGross, e.DepositCancelled, e.SignGross, e.SignCancelled
FROM (
    SELECT h.Id, t.TenantId, t.LegalEntityId, t.ProjectId, t.SubdivisionId, t.AgencyPartnerId, p.PartnerName, t.Status,
           CAST(t.IsActive AS int) AS IsActive, CAST(DATEADD(HOUR, 7, t.CreatedAt) AS date) AS CreatedDate,
           CASE WHEN h.ToStatus IN ('DEPOSITED', 'CONTRACT_SIGNED') THEN h.ToStatus ELSE 'CANCELLED' END AS EventType,
           CAST(DATEADD(HOUR, 7, h.CreatedAt) AS date) AS EventDate,
           CASE WHEN h.ToStatus = 'DEPOSITED' THEN 1 ELSE 0 END AS DepositGross,
           CASE WHEN h.ToStatus = 'CONTRACT_SIGNED' THEN 1 ELSE 0 END AS SignGross,
           CASE WHEN h.ToStatus IN ('CANCELLED', 'TERMINATED', 'RELEASED', 'EXPIRED') AND EXISTS (SELECT 1 FROM sal.TransactionStatusHistory d
                     WHERE d.TransactionId = h.TransactionId AND d.ToStatus = 'DEPOSITED' AND d.Id < h.Id) THEN 1 ELSE 0 END AS DepositCancelled,
           CASE WHEN h.ToStatus IN ('CANCELLED', 'TERMINATED', 'RELEASED', 'EXPIRED') AND EXISTS (SELECT 1 FROM sal.TransactionStatusHistory d
                     WHERE d.TransactionId = h.TransactionId AND d.ToStatus = 'CONTRACT_SIGNED' AND d.Id < h.Id) THEN 1 ELSE 0 END AS SignCancelled
    FROM sal.TransactionStatusHistory h
    JOIN sal.[Transaction] t ON t.Id = h.TransactionId AND t.IsDeleted = 0 AND t.SalesChannel = 'AGENCY'
    LEFT JOIN agy.AgencyPartner p ON p.Id = t.AgencyPartnerId
    WHERE h.ToStatus IN ('DEPOSITED', 'CONTRACT_SIGNED', 'CANCELLED', 'TERMINATED', 'RELEASED', 'EXPIRED')
) e
WHERE e.DepositGross + e.SignGross + e.DepositCancelled + e.SignCancelled > 0;
GO

-- vw_Lead (V152) + unqualified reason and reopen counter. Still no name, phone or e-mail.
CREATE OR ALTER VIEW rpt.vw_Lead AS
SELECT l.Id, l.TenantId, l.LegalEntityId, l.ProjectId, l.SourceChannel, l.Status, l.AgencyPartnerId, CAST(DATEADD(HOUR, 7, l.CreatedAt) AS date) AS CreatedDate,
       l.FirstContactedAt, l.LostReasonCode, l.UnqualifiedReasonCode, l.ReopenCount
FROM crm.Lead l
WHERE l.IsDeleted = 0;
GO
