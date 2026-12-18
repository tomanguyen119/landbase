-- =============================================================================
-- LANDBASE – V148 Reporting: Report Studio integration (hand-written; ADR-084)
-- Read-only views:
--   * custom fields (ADR-079) for the studio: ONLY active, not deleted, NON-SENSITIVE definitions, their options and their values. Sensitive
--     definitions never reach the rpt schema, whatever the caller's permissions. The studio joins values by entity id onto a dataset row that is
--     already scoped (tenant + legal entity by RLS, project by the dataset permission), so a value is only seen next to a row the viewer may see.
--   * agency commission lines (ADR-076) – dataset COMMISSION_LINES (agy.commission.view): partner, project, unit, stage, status, amount, period.
--     Amounts before VAT, as stored; nothing here computes tax or posts to the ledger.
--   * vw_Ticket gains the tenant sub-category (catalogue CS_TICKET_CATEGORY level 2, ADR-082).
-- Row-level security of the base tables applies through the views. SELECT comes with the rpt schema grant (V117).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- Definitions the studio may offer as columns. MULTI_SELECT and LONG_TEXT are left out (not groupable); see ADR-084.
CREATE OR ALTER VIEW rpt.vw_CustomFieldDefinition AS
SELECT d.Id, d.TenantId, d.EntityType, d.FieldCode, d.Label, d.DataType, d.Decimals, d.DisplayOrder
FROM core.CustomFieldDefinition d
WHERE d.IsDeleted = 0 AND d.IsActive = 1 AND d.IsSensitive = 0
  AND d.DataType IN ('TEXT', 'NUMBER', 'MONEY', 'DATE', 'BOOLEAN', 'SELECT', 'USER');
GO

-- Option labels of the reportable SELECT fields (inactive options too: old values keep their label).
CREATE OR ALTER VIEW rpt.vw_CustomFieldOption AS
SELECT o.Id, o.TenantId, o.FieldId, o.OptionCode, o.Label, o.DisplayOrder, o.IsActive
FROM core.CustomFieldOption o
JOIN rpt.vw_CustomFieldDefinition d ON d.Id = o.FieldId;
GO

-- One row per entity + reportable field (unique FieldId + EntityId ⇒ a LEFT JOIN never multiplies dataset rows).
CREATE OR ALTER VIEW rpt.vw_CustomFieldValue AS
SELECT v.TenantId, v.EntityType, v.EntityId, v.FieldId, v.ValueText, v.ValueNumber, v.ValueDate, v.ValueBool, v.ValueUserId
FROM core.CustomFieldValue v
JOIN rpt.vw_CustomFieldDefinition d ON d.Id = v.FieldId AND d.EntityType = v.EntityType;
GO

-- 1 row per commission line (ADR-076), not deleted. Bonus / manual lines may have no project or unit: the studio shows rows without a project
-- only to callers whose agy.commission.view scope covers every project (same rule as the other datasets).
CREATE OR ALTER VIEW rpt.vw_CommissionLine AS
SELECT l.Id, l.TenantId, l.LegalEntityId, l.ProjectId, l.PartnerId, p.PartnerName, l.PropertyId, pr.PropertyCode, l.TransactionId, l.TransactionNo,
       l.LineType, ISNULL(l.StageKey, N'') AS StageKey, l.Status, ISNULL(l.PeriodKey, N'') AS PeriodKey, l.EarnedOn AS EarnedDate,
       s.StatementNo, s.PeriodFrom AS StatementPeriodFrom, s.PeriodTo AS StatementPeriodTo,
       CAST(l.Amount AS decimal(19,4)) AS Amount, CAST(l.BaseAmount AS decimal(19,4)) AS BaseAmount
FROM agy.CommissionLine l
JOIN agy.AgencyPartner p ON p.Id = l.PartnerId
LEFT JOIN prop.Property pr ON pr.Id = l.PropertyId
LEFT JOIN agy.CommissionStatement s ON s.Id = l.StatementId
WHERE l.IsDeleted = 0;
GO

-- vw_Ticket (V142) + SubCategoryCode.
CREATE OR ALTER VIEW rpt.vw_Ticket AS
SELECT t.Id, t.TenantId, t.LegalEntityId, t.ProjectId, t.Category, t.Priority, t.Channel, t.Status,
       CAST(CASE WHEN t.Status IN ('RESOLVED', 'CLOSED', 'CANCELLED') THEN 0 ELSE 1 END AS int) AS IsOpen,
       x.ResponseBreached, x.ResolutionBreached,
       CASE WHEN x.ResponseBreached = 1 OR x.ResolutionBreached = 1 THEN 1 ELSE 0 END AS SlaBreached,
       CAST(DATEADD(HOUR, 7, t.CreatedAt) AS date) AS CreatedDate,
       CAST(DATEADD(HOUR, 7, t.ResolvedAt) AS date) AS ResolvedDate,
       CAST(DATEADD(HOUR, 7, t.ClosedAt) AS date) AS ClosedDate,
       CAST(CASE WHEN t.ResolvedAt IS NULL THEN NULL ELSE DATEDIFF(MINUTE, t.CreatedAt, t.ResolvedAt) / 60.0 END AS decimal(19,4)) AS ResolutionHours,
       CAST(t.CustomerRating AS decimal(19,4)) AS CustomerRating,
       t.SubCategoryCode
FROM cs.Ticket t
CROSS APPLY (SELECT
    CASE WHEN t.FirstResponseDueAt IS NOT NULL
              AND COALESCE(t.FirstRespondedAt, t.ResolvedAt,
                           CASE WHEN t.Status IN ('RESOLVED', 'CLOSED', 'CANCELLED') THEN NULL ELSE SYSUTCDATETIME() END) > t.FirstResponseDueAt
         THEN 1 ELSE 0 END AS ResponseBreached,
    CASE WHEN t.ResolutionDueAt IS NOT NULL
              AND COALESCE(t.ResolvedAt, CASE WHEN t.Status IN ('RESOLVED', 'CLOSED', 'CANCELLED') THEN NULL ELSE SYSUTCDATETIME() END) > t.ResolutionDueAt
         THEN 1 ELSE 0 END AS ResolutionBreached) x
WHERE t.IsDeleted = 0;
GO
