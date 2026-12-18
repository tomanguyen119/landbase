-- =============================================================================
-- LANDBASE – V117 Reporting slice 1 (rpt) (hand-written; design: 07 §3, 02 §11; ADR-025)
-- Read-only views behind the executive dashboard (M01). No PII column is exposed; row-level security of the base tables applies through the
-- views (tenant + legal entity), the reporting module adds the project scope of each source's permission. Views only: no table, no write.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF SCHEMA_ID(N'rpt') IS NULL EXEC(N'CREATE SCHEMA [rpt]');
GO

-- 1 row per property (AS_OF): the status dimensions (07 INV_*).
CREATE OR ALTER VIEW rpt.vw_Property AS
SELECT p.Id, p.TenantId, p.LegalEntityId, p.ProjectId, p.SubdivisionId, p.SalesStatus, p.PaymentStatus, p.ConstructionStatus, p.HandoverStatus
FROM prop.Property p
WHERE p.IsDeleted = 0;
GO

-- 1 row per sales status change (07 SAL_*): the business date of the change in Vietnam time.
CREATE OR ALTER VIEW rpt.vw_TransactionEvent AS
SELECT h.Id, t.TenantId, t.LegalEntityId, t.ProjectId, t.SubdivisionId, t.Id AS TransactionId, t.SalesChannel, t.AgencyPartnerId, h.FromStatus,
       CASE h.ToStatus WHEN 'HOLD' THEN 'HOLD_CREATED' WHEN 'TERMINATED' THEN 'CONTRACT_TERMINATED' ELSE h.ToStatus END AS EventType,
       CAST(DATEADD(HOUR, 7, h.CreatedAt) AS date) AS EventDate
FROM sal.TransactionStatusHistory h
JOIN sal.[Transaction] t ON t.Id = h.TransactionId AND t.IsDeleted = 0;
GO

-- 1 row per contract (07 CTR_*, SAL_CONTRACT_VALUE): main sale contracts are SALE_* kinds, not deposit agreements or appendices.
CREATE OR ALTER VIEW rpt.vw_Contract AS
SELECT c.Id, c.TenantId, c.LegalEntityId, c.ProjectId, c.SubdivisionId, c.ContractKind, c.Status, c.SignedDate, c.ContractValueExVat, c.ContractValueIncVat,
       CAST(CASE WHEN c.Direction = 'SALE' AND c.ContractKind IN ('SALE_APARTMENT', 'SALE_HOUSE', 'LAND_USE_TRANSFER') THEN 1 ELSE 0 END AS bit) AS IsMainSaleContract
FROM ctr.Contract c
WHERE c.IsDeleted = 0;
GO

-- 1 row per installment of a current schedule (07 COL_DUE, COL_OVERDUE, COL_SCHEDULED_DUE).
CREATE OR ALTER VIEW rpt.vw_Installment AS
SELECT i.Id, i.TenantId, i.LegalEntityId, i.ProjectId, i.TransactionId, i.Component, i.DueDate, i.GraceDays, i.AmountDue, i.AmountPaid, i.AmountWaived,
       i.AmountDue - i.AmountPaid - i.AmountWaived AS OutstandingAmount, i.Status
FROM col.Installment i
JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId AND s.IsCurrent = 1 AND s.Status = 'ACTIVE' AND s.IsDeleted = 0
WHERE i.IsDeleted = 0 AND i.Status NOT IN ('CANCELLED');
GO

-- 1 row per allocation line, reversals included as negative lines (07 COL_CASH_IN*): dated by the day the money arrived.
CREATE OR ALTER VIEW rpt.vw_CollectionReceipt AS
SELECT a.Id, a.TenantId, a.LegalEntityId, a.ProjectId, a.TransactionId, i.Component, a.Amount, r.ReceivedDate AS ReceiptDate, a.Method
FROM col.InstallmentAllocation a
JOIN col.Installment i ON i.Id = a.InstallmentId
JOIN pay.ReceiptVoucher r ON r.Id = a.ReceiptVoucherId
WHERE a.IsDeleted = 0;
GO

-- 1 row per lead (07 CRM_LEADS_*): no name, phone or e-mail.
CREATE OR ALTER VIEW rpt.vw_Lead AS
SELECT l.Id, l.TenantId, l.LegalEntityId, l.ProjectId, l.SourceChannel, l.Status, l.AgencyPartnerId, CAST(DATEADD(HOUR, 7, l.CreatedAt) AS date) AS CreatedDate,
       l.FirstContactedAt
FROM crm.Lead l
WHERE l.IsDeleted = 0;
GO

-- 1 row per handover attempt (07 HDO_*).
CREATE OR ALTER VIEW rpt.vw_HandoverItem AS
SELECT h.Id, h.TenantId, h.LegalEntityId, h.ProjectId, h.PropertyId, h.Status, h.IsActive, h.PlannedDate,
       CAST(DATEADD(HOUR, 7, h.ActualHandoverAt) AS date) AS HandedOverDate
FROM hdo.HandoverItem h
WHERE h.IsDeleted = 0;
GO

-- 1 row per defect (07 HDO_OPEN_DEFECTS, HDO_DEFECT_AGING).
CREATE OR ALTER VIEW rpt.vw_HandoverDefect AS
SELECT d.Id, d.TenantId, d.LegalEntityId, d.ProjectId, d.PropertyId, d.CategoryCode, d.Severity, d.BlocksHandover, d.Status,
       CAST(CASE WHEN d.Status IN ('CLOSED', 'CANCELLED') THEN 0 ELSE 1 END AS bit) AS IsOpen,
       CAST(DATEADD(HOUR, 7, d.CreatedAt) AS date) AS ReportedDate, CAST(DATEADD(HOUR, 7, d.ClosedAt) AS date) AS ClosedDate
FROM hdo.Defect d
WHERE d.IsDeleted = 0;
GO

GRANT SELECT ON SCHEMA::rpt TO landbase_runtime;
GO
