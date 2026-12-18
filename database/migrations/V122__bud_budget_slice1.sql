-- =============================================================================
-- LANDBASE – V122 Project budget slice 1 (bud) (hand-written; design: 01 §3 M18; ADR-032)
-- Budget versions of a project with lines by company-declared cost codes (BQ-142), approved through workflow BUDGET (never by the author).
-- Approving a new version supersedes the approved one in the same transaction; at most one APPROVED version per project (filtered unique).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::bud TO landbase_runtime;
GRANT DELETE ON OBJECT::bud.BudgetLine TO landbase_runtime; -- draft lines are replaced as a whole (trigger refuses it after DRAFT)
GO
DENY DELETE ON OBJECT::bud.Budget TO landbase_runtime;
DENY UPDATE ON OBJECT::bud.Budget (TenantId, LegalEntityId, BudgetNo, ProjectId, VersionNo, CreatedAt, CreatedBy) TO landbase_runtime;
GO

-- DRAFT → PENDING_APPROVAL | CANCELLED; PENDING_APPROVAL → APPROVED | DRAFT | CANCELLED; APPROVED → SUPERSEDED. Content fixed once submitted.
CREATE OR ALTER TRIGGER bud.TR_Budget_Write ON bud.Budget AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status IN ('SUPERSEDED', 'CANCELLED'))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))
                            OR (d.Status = 'APPROVED' AND i.Status = 'SUPERSEDED')))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT' AND (i.Title <> d.Title OR i.TotalAmount <> d.TotalAmount OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Id IS NOT NULL AND i.Status = 'APPROVED' AND d.Status = 'PENDING_APPROVAL'
                      AND (i.ApprovedBy = i.CreatedBy
                           OR i.TotalAmount <> (SELECT ISNULL(SUM(l.Amount), 0) FROM bud.BudgetLine l WHERE l.BudgetId = i.Id))))
        THROW 51170, 'BUD_BUDGET_TRANSITION: invalid budget change.', 1;
END;
GO

CREATE OR ALTER TRIGGER bud.TR_BudgetLine_Write ON bud.BudgetLine AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT BudgetId FROM inserted UNION SELECT BudgetId FROM deleted) x
               JOIN bud.Budget b ON b.Id = x.BudgetId WHERE b.Status <> 'DRAFT')
        THROW 51171, 'BUD_BUDGET_LINE: lines change only while the budget is a draft.', 1;
END;
GO

IF OBJECT_ID(N'bud.DocNo', N'SO') IS NULL CREATE SEQUENCE bud.DocNo AS bigint START WITH 1 INCREMENT BY 1;
GO
GRANT UPDATE ON OBJECT::bud.DocNo TO landbase_runtime;
GO
