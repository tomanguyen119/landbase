-- =============================================================================
-- LANDBASE – V175 Legal hold (lệnh phong tỏa pháp lý) on a unit or one of its transactions (hand-written; ADR-122, decision LD-014)
-- * lgl.LegalHold: DRAFT → PENDING_APPROVAL (submitted by legal) → ACTIVE (approved by a second person, workflow LGL_HOLD / PLACE) | REJECTED;
--   PENDING_APPROVAL → DRAFT (withdrawn / returned); ACTIVE → LIFTED only after a lift request approved by someone other than the requester
--   (workflow LGL_HOLD / LIFT). LIFTED and REJECTED are final. The content (reason, legal basis, reference) changes only while DRAFT.
-- * lgl.LegalHoldEvent: the history of a hold – append-only for the runtime login.
-- The tables themselves (and their row-level security) come from the model (V002–V004). No existing data is touched (new tables).
-- Works on SQL Server 2014 legacy mode (CREATE OR ALTER TRIGGER is rewritten by the migrator; no JSON, no STRING_AGG).
-- Rollback: database/rollback/V175__lgl_legal_hold.rollback.sql
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- SELECT / INSERT / UPDATE on the schema are already granted (V106). A hold is evidence: never removed (a draft is soft-deleted), its target and
-- author never change; the history is never changed or removed.
DENY DELETE ON OBJECT::lgl.LegalHold TO landbase_runtime;
DENY UPDATE ON OBJECT::lgl.LegalHold (TenantId, LegalEntityId, ProjectId, PropertyId, TransactionId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::lgl.LegalHoldEvent TO landbase_runtime;
DENY DELETE ON OBJECT::lgl.LegalHoldEvent TO landbase_runtime;
GO

-- Allowed transitions, frozen content, target consistency (the unit belongs to the hold's legal entity and project; a transaction is one of the unit's).
CREATE OR ALTER TRIGGER lgl.TR_LegalHold_Write ON lgl.LegalHold AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND (i.Status <> 'DRAFT' OR i.IsDeleted <> 0))
                  OR (d.Id IS NOT NULL AND d.Status IN ('LIFTED', 'REJECTED'))
                  OR (d.Id IS NOT NULL AND i.IsDeleted <> d.IsDeleted AND d.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status = 'PENDING_APPROVAL')
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('DRAFT', 'ACTIVE', 'REJECTED'))
                            OR (d.Status = 'ACTIVE' AND i.Status = 'LIFTED')))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT'
                      AND (i.Reason <> d.Reason OR i.LegalBasis <> d.LegalBasis OR ISNULL(i.ReferenceNo, N'') <> ISNULL(d.ReferenceNo, N'')
                           OR ISNULL(i.ReferenceDocumentId, 0) <> ISNULL(d.ReferenceDocumentId, 0)))
                  OR (d.Id IS NOT NULL AND d.Status <> 'ACTIVE'
                      AND (ISNULL(i.LiftRequestedBy, 0) <> ISNULL(d.LiftRequestedBy, 0) OR ISNULL(i.LiftReason, N'') <> ISNULL(d.LiftReason, N'')))
                  OR (d.Id IS NOT NULL AND i.Status = 'LIFTED' AND d.LiftRequestedBy IS NULL))
        THROW 51850, 'LGL_HOLD_TRANSITION: invalid legal hold change.', 1;
    IF EXISTS (SELECT 1 FROM inserted i
               WHERE NOT EXISTS (SELECT 1 FROM prop.Property p
                                 WHERE p.Id = i.PropertyId AND p.TenantId = i.TenantId AND p.LegalEntityId = i.LegalEntityId AND p.ProjectId = i.ProjectId)
                  OR (i.TransactionId IS NOT NULL
                      AND NOT EXISTS (SELECT 1 FROM sal.[Transaction] t
                                      WHERE t.Id = i.TransactionId AND t.TenantId = i.TenantId AND t.PropertyId = i.PropertyId)))
        THROW 51851, 'LGL_HOLD_TARGET: the unit belongs to the hold''s legal entity and project; the transaction is one of the unit''s.', 1;
END;
GO
