-- =============================================================================
-- LANDBASE – V126 Automatic journal drafts (gl.PostingRule, JournalEntry source) (hand-written; ADR-041)
-- Posting rules are declared by accountants; the system only prepares DRAFT entries from source documents. A source document has at most one
-- live (not cancelled) entry (filtered unique index from the model). The source of an entry never changes.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY DELETE ON OBJECT::gl.PostingRule TO landbase_runtime;
DENY UPDATE ON OBJECT::gl.PostingRule (TenantId, LegalEntityId, SourceType, Variant, DebitAccountId, CreditAccountId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::gl.JournalEntry (SourceId, SourceNo) TO landbase_runtime;
GO

-- A rule's accounts belong to its legal entity and are posting accounts.
CREATE OR ALTER TRIGGER gl.TR_PostingRule_Write ON gl.PostingRule AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN gl.Account a ON a.Id IN (i.DebitAccountId, i.CreditAccountId)
               WHERE a.TenantId <> i.TenantId OR a.LegalEntityId <> i.LegalEntityId OR a.IsPosting = 0)
        THROW 51210, 'GL_POSTING_RULE: accounts must be posting accounts of the rule''s legal entity.', 1;
END;
GO
