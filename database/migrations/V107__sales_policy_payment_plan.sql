-- =============================================================================
-- LANDBASE – V107 Sales policies and payment plan templates (prop): runtime grants and immutability triggers
-- (hand-written, same principles as V105/V106; design: 02 §5, 03 §2.6, §4, §5)
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- Approved versions are history: never deleted; a template line is deleted only while its template is a draft (trigger below).
DENY DELETE ON OBJECT::prop.SalesPolicy TO landbase_runtime;
DENY DELETE ON OBJECT::prop.PaymentPlanTemplate TO landbase_runtime;
GRANT DELETE ON OBJECT::prop.PaymentPlanTemplateLine TO landbase_runtime;
GO

-- DRAFT → PENDING_APPROVAL → APPROVED → RETIRED; PENDING_APPROVAL → DRAFT (returned/withdrawn) or REJECTED.
-- Everything a quotation relies on is frozen once the version leaves DRAFT.
CREATE OR ALTER TRIGGER prop.TR_SalesPolicy_Guard ON prop.SalesPolicy AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status = 'PENDING_APPROVAL')
                       OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('DRAFT', 'APPROVED', 'REJECTED'))
                       OR (d.Status = 'APPROVED' AND i.Status = 'RETIRED')))
        THROW 51060, 'PROP_POLICY_TRANSITION: invalid sales policy transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status <> 'DRAFT'
                 AND (i.ProjectId <> d.ProjectId OR i.PolicyCode <> d.PolicyCode OR i.VersionNo <> d.VersionNo OR i.PolicyType <> d.PolicyType
                   OR i.EffectiveFrom <> d.EffectiveFrom OR ISNULL(i.EffectiveTo, '19000101') <> ISNULL(d.EffectiveTo, '19000101')
                   OR i.Priority <> d.Priority OR i.Stackable <> d.Stackable OR ISNULL(i.StackGroup, N'') <> ISNULL(d.StackGroup, N'')
                   OR i.ConditionJson <> d.ConditionJson OR i.CalculationJson <> d.CalculationJson
                   OR ISNULL(i.MaxValuePct, -1) <> ISNULL(d.MaxValuePct, -1) OR i.IsDeleted <> d.IsDeleted))
        THROW 51061, 'PROP_POLICY_IMMUTABLE: a submitted sales policy cannot be changed.', 1;
END;
GO

CREATE OR ALTER TRIGGER prop.TR_PaymentPlanTemplate_Guard ON prop.PaymentPlanTemplate AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status = 'PENDING_APPROVAL')
                       OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('DRAFT', 'APPROVED', 'REJECTED'))
                       OR (d.Status = 'APPROVED' AND i.Status = 'RETIRED')))
        THROW 51062, 'PROP_PAYMENT_PLAN_TRANSITION: invalid payment plan template transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status <> 'DRAFT'
                 AND (i.ProjectId <> d.ProjectId OR i.PlanCode <> d.PlanCode OR i.VersionNo <> d.VersionNo OR i.PlanType <> d.PlanType
                   OR i.EffectiveFrom <> d.EffectiveFrom OR ISNULL(i.EffectiveTo, '19000101') <> ISNULL(d.EffectiveTo, '19000101')
                   OR ISNULL(i.CapCheckJson, N'') <> ISNULL(d.CapCheckJson, N'') OR i.IsDeleted <> d.IsDeleted))
        THROW 51063, 'PROP_PAYMENT_PLAN_IMMUTABLE: a submitted payment plan template cannot be changed.', 1;
END;
GO

CREATE OR ALTER TRIGGER prop.TR_PaymentPlanTemplateLine_DraftOnly ON prop.PaymentPlanTemplateLine AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT TemplateId FROM inserted UNION SELECT TemplateId FROM deleted) x
               JOIN prop.PaymentPlanTemplate t ON t.Id = x.TemplateId
               WHERE t.Status <> 'DRAFT')
        THROW 51064, 'PROP_PAYMENT_PLAN_NOT_DRAFT: lines can change only while the template is a draft.', 1;
END;
GO
