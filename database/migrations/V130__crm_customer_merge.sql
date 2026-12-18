-- =============================================================================
-- LANDBASE – V130 CRM: customer merge log is append-only (hand-written; ADR-061)
-- A merge only retires a duplicate customer record (Status MERGED, MergedIntoCustomerId); nothing is moved or deleted, so the log is never edited.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DENY DELETE ON OBJECT::crm.CustomerMerge TO landbase_runtime;
DENY UPDATE ON OBJECT::crm.CustomerMerge TO landbase_runtime;
GO

-- Business documents that name a customer (read by the merge check through the crm schema; row-level security of each table still applies,
-- so the application also requires the retired customer to be linked only to the caller's legal entities).
CREATE OR ALTER VIEW crm.vw_CustomerDocumentReference AS
SELECT t.TenantId, t.PrimaryCustomerId AS CustomerId, N'TRANSACTION' AS Kind FROM sal.[Transaction] t
UNION ALL SELECT p.TenantId, p.CustomerId, N'TRANSACTION' FROM sal.TransactionParty p
UNION ALL SELECT q.TenantId, q.CustomerId, N'QUOTATION' FROM sal.Quotation q WHERE q.CustomerId IS NOT NULL
UNION ALL SELECT o.TenantId, o.CustomerId, N'OPPORTUNITY' FROM crm.Opportunity o
UNION ALL SELECT k.TenantId, k.CustomerId, N'TICKET' FROM cs.Ticket k
UNION ALL SELECT h.TenantId, h.CustomerId, N'HANDOVER' FROM hdo.HandoverItem h
UNION ALL SELECT r.TenantId, r.PayerCustomerId, N'RECEIPT' FROM pay.ReceiptVoucher r WHERE r.PayerCustomerId IS NOT NULL;
GO
