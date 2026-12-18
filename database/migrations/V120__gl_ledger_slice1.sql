-- =============================================================================
-- LANDBASE – V120 General ledger slice 1 (gl) (hand-written; design: 01 §3 M17; ADR-030)
-- Chart of accounts declared by the company (no default chart, BQ-135), monthly periods, manual journal entries prepared by one person and
-- posted by a second one. A posted entry is never changed or deleted: a mistake is corrected by a reversal entry. Nothing is posted
-- automatically from sales / receipts yet (posting rules are an accounting decision, BQ-136). AI never posts.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::gl TO landbase_runtime;
GRANT DELETE ON OBJECT::gl.JournalLine TO landbase_runtime; -- draft lines are replaced as a whole; the trigger refuses it after DRAFT
GO
DENY DELETE ON OBJECT::gl.Account TO landbase_runtime;
DENY DELETE ON OBJECT::gl.FiscalPeriod TO landbase_runtime;
DENY DELETE ON OBJECT::gl.JournalEntry TO landbase_runtime;
DENY UPDATE ON OBJECT::gl.Account (TenantId, LegalEntityId, AccountCode, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::gl.FiscalPeriod (TenantId, LegalEntityId, PeriodCode, StartDate, EndDate, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::gl.JournalEntry (TenantId, LegalEntityId, EntryNo, SourceType, ReversalOfEntryId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::gl.JournalLine (TenantId, EntryId, CreatedAt, CreatedBy) TO landbase_runtime;
GO

-- Account: the parent is a summary (non-posting) account of the same legal entity; type, normal balance and posting flag are fixed once a
-- journal line uses the account.
CREATE OR ALTER TRIGGER gl.TR_Account_Write ON gl.Account AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN gl.Account p ON p.Id = i.ParentAccountId
               WHERE p.LegalEntityId <> i.LegalEntityId OR p.TenantId <> i.TenantId OR p.IsPosting = 1 OR p.Id = i.Id)
        OR EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
                   WHERE (i.AccountType <> d.AccountType OR i.NormalBalance <> d.NormalBalance OR i.IsPosting <> d.IsPosting OR i.IsDeleted <> d.IsDeleted)
                     AND EXISTS (SELECT 1 FROM gl.JournalLine l WHERE l.AccountId = i.Id))
        OR EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
                   WHERE i.IsPosting = 1 AND d.IsPosting = 0 AND EXISTS (SELECT 1 FROM gl.Account c WHERE c.ParentAccountId = i.Id AND c.IsDeleted = 0))
        THROW 51150, 'GL_ACCOUNT_WRITE: invalid account change.', 1;
END;
GO

-- Period: no overlap inside a legal entity; LOCKED is final (reopening is not supported yet, BQ-137).
CREATE OR ALTER TRIGGER gl.TR_FiscalPeriod_Write ON gl.FiscalPeriod AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN gl.FiscalPeriod p ON p.TenantId = i.TenantId AND p.LegalEntityId = i.LegalEntityId AND p.Id <> i.Id
               AND p.IsDeleted = 0 AND p.StartDate <= i.EndDate AND i.StartDate <= p.EndDate)
        OR EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id WHERE d.Status = 'LOCKED')
        THROW 51151, 'GL_PERIOD_WRITE: periods do not overlap and a locked period does not change.', 1;
END;
GO

-- Entry: DRAFT → SUBMITTED → POSTED; SUBMITTED → DRAFT (returned); DRAFT / SUBMITTED → CANCELLED. POSTED and CANCELLED are final.
-- Posting checks again what the service checked: a second person, an OPEN period of the entry's legal entity containing the date, balanced
-- lines on active posting accounts of that legal entity, a project where the account requires one.
CREATE OR ALTER TRIGGER gl.TR_JournalEntry_Write ON gl.JournalEntry AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status IN ('POSTED', 'CANCELLED'))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('SUBMITTED', 'CANCELLED'))
                            OR (d.Status = 'SUBMITTED' AND i.Status IN ('DRAFT', 'POSTED', 'CANCELLED'))))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT' AND (i.EntryDate <> d.EntryDate OR i.PeriodId <> d.PeriodId OR i.Description <> d.Description
                      OR i.TotalDebit <> d.TotalDebit OR i.TotalCredit <> d.TotalCredit OR i.IsDeleted <> d.IsDeleted)))
        THROW 51152, 'GL_ENTRY_TRANSITION: invalid journal entry change.', 1;

    IF EXISTS (SELECT 1 FROM inserted i JOIN gl.FiscalPeriod p ON p.Id = i.PeriodId
               WHERE p.TenantId <> i.TenantId OR p.LegalEntityId <> i.LegalEntityId OR i.EntryDate NOT BETWEEN p.StartDate AND p.EndDate)
        THROW 51153, 'GL_ENTRY_PERIOD: the entry date is not in the period of the entry''s legal entity.', 1;

    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status = 'POSTED' AND d.Status = 'SUBMITTED'
                 AND (i.PostedBy = i.CreatedBy OR i.PostedBy = i.SubmittedBy
                      OR NOT EXISTS (SELECT 1 FROM gl.FiscalPeriod p WHERE p.Id = i.PeriodId AND p.Status = 'OPEN' AND p.IsDeleted = 0)
                      OR i.TotalDebit <> (SELECT ISNULL(SUM(l.Debit), 0) FROM gl.JournalLine l WHERE l.EntryId = i.Id)
                      OR i.TotalCredit <> (SELECT ISNULL(SUM(l.Credit), 0) FROM gl.JournalLine l WHERE l.EntryId = i.Id)
                      OR (SELECT COUNT(*) FROM gl.JournalLine l WHERE l.EntryId = i.Id) < 2
                      OR EXISTS (SELECT 1 FROM gl.JournalLine l JOIN gl.Account a ON a.Id = l.AccountId WHERE l.EntryId = i.Id
                                 AND (a.LegalEntityId <> i.LegalEntityId OR a.IsPosting = 0 OR a.Status <> 'ACTIVE' OR a.IsDeleted = 1
                                      OR (a.RequiresProject = 1 AND l.ProjectId IS NULL)))))
        THROW 51154, 'GL_ENTRY_POST: posting needs a second person, an open period and balanced lines on active posting accounts.', 1;
END;
GO

-- Lines change only while their entry is a DRAFT.
CREATE OR ALTER TRIGGER gl.TR_JournalLine_Write ON gl.JournalLine AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT EntryId FROM inserted UNION SELECT EntryId FROM deleted) x
               JOIN gl.JournalEntry e ON e.Id = x.EntryId WHERE e.Status <> 'DRAFT')
        THROW 51155, 'GL_LINE_WRITE: lines change only while the entry is a draft.', 1;
END;
GO

IF OBJECT_ID(N'gl.EntryNo', N'SO') IS NULL CREATE SEQUENCE gl.EntryNo AS bigint START WITH 1 INCREMENT BY 1;
GO
GRANT UPDATE ON OBJECT::gl.EntryNo TO landbase_runtime;
GO
