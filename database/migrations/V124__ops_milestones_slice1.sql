-- =============================================================================
-- LANDBASE – V124 Construction milestones slice 1 (ops) (hand-written; design: 01 §3 M14; ADR-034)
-- A construction milestone of a project / subdivision is reported by the site (reached date + acceptance record) and confirmed by another
-- person; confirmation dates the open MILESTONE installments (col.Installment.MilestoneCode) of current contract schedules (BQ-148).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::ops TO landbase_runtime;
GO
DENY DELETE ON OBJECT::ops.Milestone TO landbase_runtime;
DENY UPDATE ON OBJECT::ops.Milestone (TenantId, LegalEntityId, ProjectId, CreatedAt, CreatedBy) TO landbase_runtime;
GO

-- PLANNED → REPORTED | CANCELLED; REPORTED → CONFIRMED | PLANNED (sent back); nothing changes once CONFIRMED / CANCELLED; code and scope fixed after PLANNED.
CREATE OR ALTER TRIGGER ops.TR_Milestone_Write ON ops.Milestone AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'PLANNED')
                  OR (d.Id IS NOT NULL AND d.Status IN ('CONFIRMED', 'CANCELLED'))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'PLANNED' AND i.Status IN ('REPORTED', 'CANCELLED'))
                            OR (d.Status = 'REPORTED' AND i.Status IN ('CONFIRMED', 'PLANNED'))))
                  OR (d.Id IS NOT NULL AND d.Status <> 'PLANNED' AND (i.MilestoneCode <> d.MilestoneCode OR ISNULL(i.SubdivisionId, 0) <> ISNULL(d.SubdivisionId, 0)
                      OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Id IS NOT NULL AND d.Status = 'REPORTED' AND i.Status = 'CONFIRMED'
                      AND (i.ReachedDate <> d.ReachedDate OR i.EvidenceDocumentId <> d.EvidenceDocumentId OR i.ReportedBy <> d.ReportedBy)))
        THROW 51190, 'OPS_MILESTONE_TRANSITION: invalid milestone change.', 1;
END;
GO
