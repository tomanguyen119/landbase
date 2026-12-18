-- =============================================================================
-- LANDBASE – V153 Payment method: due terms in words and the late-penalty policy (prop / col; hand-written; ADR-089)
-- A payment method (prop.PaymentPlanTemplate) references an approved col.PenaltyPolicy; like everything a quotation relies on, the reference is
-- frozen once the version leaves DRAFT (the lines – with their DueTermText – are already frozen by TR_PaymentPlanTemplateLine_DraftOnly, V107).
-- The method name and the penalty policy copied to the contract payment schedule at signing, and the due term copied to each installment,
-- never change afterwards: a later version of the method or of the policy never alters a signed contract.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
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
                   OR ISNULL(i.CapCheckJson, N'') <> ISNULL(d.CapCheckJson, N'') OR i.IsDeleted <> d.IsDeleted
                   OR ISNULL(i.PenaltyPolicyId, -1) <> ISNULL(d.PenaltyPolicyId, -1)))
        THROW 51063, 'PROP_PAYMENT_PLAN_IMMUTABLE: a submitted payment plan template cannot be changed.', 1;
END;
GO

DENY UPDATE ON OBJECT::col.PaymentSchedule (PaymentPlanTemplateId, PaymentMethodName, PenaltyPolicyId, PenaltyPolicyVersionNo) TO landbase_runtime;
DENY UPDATE ON OBJECT::col.Installment (DueTermText) TO landbase_runtime;
GO
