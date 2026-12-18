-- =============================================================================
-- LANDBASE – V118 Marketing slice 1 (mkt) (hand-written; design: 01 §3 M07, 03 §3.12; ADR-026)
-- Campaigns of a legal entity (optionally one project); recorded costs are management figures – voided, never edited or deleted, never posted
-- to the ledger (BQ-130). A lead is attributed to a campaign of its own legal entity (and project) when it is created; the attribution is fixed.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::mkt TO landbase_runtime;
GO
DENY DELETE ON OBJECT::mkt.Campaign TO landbase_runtime;
DENY DELETE ON OBJECT::mkt.CampaignCost TO landbase_runtime;
DENY UPDATE ON OBJECT::mkt.Campaign (TenantId, LegalEntityId, CampaignCode, ProjectId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::mkt.CampaignCost (TenantId, CampaignId, CostDate, Amount, Description, VendorName, DocumentId, CreatedAt, CreatedBy)
    TO landbase_runtime;
DENY UPDATE ON OBJECT::crm.Lead (CampaignId) TO landbase_runtime;
GO

-- Campaign: DRAFT → ACTIVE | CANCELLED; ACTIVE ⇄ PAUSED; ACTIVE / PAUSED → ENDED. ENDED and CANCELLED are final; the channel is fixed once run.
CREATE OR ALTER TRIGGER mkt.TR_Campaign_Transition ON mkt.Campaign AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('ACTIVE', 'CANCELLED'))
                            OR (d.Status = 'ACTIVE' AND i.Status IN ('PAUSED', 'ENDED'))
                            OR (d.Status = 'PAUSED' AND i.Status IN ('ACTIVE', 'ENDED'))))
                  OR (d.Status <> 'DRAFT' AND (i.Channel <> d.Channel OR i.StartDate <> d.StartDate))
                  OR (d.Status IN ('ENDED', 'CANCELLED') AND (i.IsDeleted <> d.IsDeleted OR ISNULL(i.EndDate, '19000101') <> ISNULL(d.EndDate, '19000101'))))
        THROW 51130, 'MKT_CAMPAIGN_TRANSITION: invalid campaign change.', 1;
END;
GO

-- Cost: recorded on a campaign that has run (not DRAFT / CANCELLED); the only change is RECORDED → VOIDED.
CREATE OR ALTER TRIGGER mkt.TR_CampaignCost_Write ON mkt.CampaignCost AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND (i.Status <> 'RECORDED' OR NOT EXISTS (
                         SELECT 1 FROM mkt.Campaign c WHERE c.Id = i.CampaignId AND c.Status IN ('ACTIVE', 'PAUSED', 'ENDED') AND c.IsDeleted = 0)))
                  OR (d.Id IS NOT NULL AND d.Status = 'VOIDED'))
        THROW 51131, 'MKT_COST_WRITE: costs are recorded on a running or ended campaign and only voided.', 1;
END;
GO

-- Lead attribution: the campaign belongs to the lead's legal entity, has run (ACTIVE / PAUSED / ENDED) and, when both name a project, the same one.
CREATE OR ALTER TRIGGER crm.TR_Lead_Campaign ON crm.Lead AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i
               WHERE i.CampaignId IS NOT NULL AND NOT EXISTS (
                   SELECT 1 FROM mkt.Campaign c WHERE c.Id = i.CampaignId AND c.TenantId = i.TenantId AND c.LegalEntityId = i.LegalEntityId
                     AND c.Status IN ('ACTIVE', 'PAUSED', 'ENDED') AND c.IsDeleted = 0
                     AND (c.ProjectId IS NULL OR i.ProjectId IS NULL OR c.ProjectId = i.ProjectId)))
        THROW 51132, 'MKT_LEAD_CAMPAIGN: the campaign is not a running campaign of the lead''s legal entity and project.', 1;
END;
GO
