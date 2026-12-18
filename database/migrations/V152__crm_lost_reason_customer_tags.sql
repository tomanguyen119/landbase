-- =============================================================================
-- LANDBASE – V152 CRM: lost reasons and customer tags (hand-written; ADR-088)
-- Tables / columns come from the model (crm.Lead.LostReasonCode, crm.Opportunity close columns, crm.CustomerTag).
-- Here: the LEADS dataset view of the Report Studio gains the lost-reason code (catalogue CRM_LOST_REASON; the studio adds the tenant labels).
-- Row-level security of the base table applies through the view. SELECT comes with the rpt schema grant (V117).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- vw_Lead (V117) + LostReasonCode. Still no name, phone or e-mail.
CREATE OR ALTER VIEW rpt.vw_Lead AS
SELECT l.Id, l.TenantId, l.LegalEntityId, l.ProjectId, l.SourceChannel, l.Status, l.AgencyPartnerId, CAST(DATEADD(HOUR, 7, l.CreatedAt) AS date) AS CreatedDate,
       l.FirstContactedAt, l.LostReasonCode
FROM crm.Lead l
WHERE l.IsDeleted = 0;
GO
