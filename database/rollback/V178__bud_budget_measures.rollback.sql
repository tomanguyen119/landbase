-- =============================================================================
-- LANDBASE – rollback of V178 (LD-020) – run by a DBA together with a rollback of the application version that reads the bud views.
-- Views only: rpt.vw_BudgetCommitment goes back to its V160 definition (budget rows + committed order lines, open commitment) and the three
-- bud views are dropped. No table or row is touched. V178 can then be applied again.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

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

IF OBJECT_ID(N'bud.vw_BudgetProjectMeasure', N'V') IS NOT NULL DROP VIEW bud.vw_BudgetProjectMeasure;
IF OBJECT_ID(N'bud.vw_BudgetMeasure', N'V') IS NOT NULL DROP VIEW bud.vw_BudgetMeasure;
IF OBJECT_ID(N'bud.vw_BudgetFact', N'V') IS NOT NULL DROP VIEW bud.vw_BudgetFact;
GO

DELETE FROM dbo.SchemaVersion WHERE Version = 178;   -- lets the migrator apply V178 again later
GO
