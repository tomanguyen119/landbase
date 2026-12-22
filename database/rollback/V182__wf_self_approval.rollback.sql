-- =============================================================================
-- LANDBASE – rollback of V182 (self-approval per workflow definition, ADR-129). Run by the DBA with the migrator account, only together with a
-- rollback of the application version that offers "Cho phép người lập tự duyệt" and only after confirming with the business owner.
-- Refuses while any document was self-approved or any approval allowing it is still pending: those rows are business evidence that the old
-- checks would reject – export them (wf.WorkflowHistory WHERE IsSelfApproval = 1 and the rows with SelfApproved = 1) and settle them first.
-- Afterwards regenerate the baseline from a model without these columns. The triggers are put back exactly as in V121 / V122 / V164 / V166.
-- =============================================================================
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM wf.WorkflowInstance WHERE AllowSelfApproval = 1 AND Status = 'PENDING')
    THROW 51182, 'V182 rollback refused: approvals allowing self-approval are pending. Decide or withdraw them first.', 1;
IF EXISTS (SELECT 1 FROM wf.WorkflowHistory WHERE IsSelfApproval = 1)
    THROW 51182, 'V182 rollback refused: documents were self-approved. Export the evidence first, then delete this check.', 1;
IF EXISTS (SELECT 1 FROM prj.ProjectStage WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: prj.ProjectStage has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM lgl.SalesGateDecision WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: lgl.SalesGateDecision has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM lgl.LegalHold WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: lgl.LegalHold has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM lgl.LegalHold WHERE LiftSelfApproved = 1)
    THROW 51182, 'V182 rollback refused: lgl.LegalHold has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM prop.PriceListVersion WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: prop.PriceListVersion has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM prop.SalesPolicy WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: prop.SalesPolicy has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM prop.PaymentPlanTemplate WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: prop.PaymentPlanTemplate has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM sal.Quotation WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: sal.Quotation has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM sal.Cancellation WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: sal.Cancellation has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM sal.UnitSwap WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: sal.UnitSwap has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM ctr.ContractTemplate WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: ctr.ContractTemplate has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM ctr.Contract WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: ctr.Contract has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM ctr.PaymentMethodChange WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: ctr.PaymentMethodChange has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM agy.AgencyContract WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: agy.AgencyContract has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM agy.CommissionPolicy WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: agy.CommissionPolicy has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM agy.CommissionStatement WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: agy.CommissionStatement has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM fin.Refund WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: fin.Refund has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM fin.PaymentRequest WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: fin.PaymentRequest has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM pur.PurchaseRequest WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: pur.PurchaseRequest has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM bud.Budget WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: bud.Budget has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM ivm.InvestmentCase WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: ivm.InvestmentCase has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM hdo.HandoverPlan WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: hdo.HandoverPlan has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM col.PenaltyPolicy WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: col.PenaltyPolicy has self-approved rows.', 1;
IF EXISTS (SELECT 1 FROM rpt.TargetPlan WHERE SelfApproved = 1)
    THROW 51182, 'V182 rollback refused: rpt.TargetPlan has self-approved rows.', 1;
COMMIT;
GO

CREATE OR ALTER TRIGGER pur.TR_PurchaseRequest_Write ON pur.PurchaseRequest AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status IN ('CLOSED', 'CANCELLED'))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))
                            OR (d.Status = 'APPROVED' AND i.Status IN ('CLOSED', 'CANCELLED'))))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT' AND (i.Title <> d.Title OR i.EstimatedAmount <> d.EstimatedAmount
                      OR ISNULL(i.NeededBy, '19000101') <> ISNULL(d.NeededBy, '19000101') OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Id IS NOT NULL AND i.Status = 'APPROVED' AND d.Status = 'PENDING_APPROVAL' AND i.ApprovedBy = i.CreatedBy))
        THROW 51160, 'PUR_REQUEST_TRANSITION: invalid purchase request change.', 1;
END;
GO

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

CREATE OR ALTER TRIGGER ivm.TR_InvestmentCase_Write ON ivm.InvestmentCase AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status IN ('APPROVED', 'CANCELLED')
                      AND NOT (d.Status = 'APPROVED' AND i.Status = 'APPROVED' AND d.ProjectId IS NULL AND i.ProjectId IS NOT NULL
                               AND ISNULL(i.ApprovedBy, 0) = ISNULL(d.ApprovedBy, 0) AND ISNULL(i.ApprovedAt, '19000101') = ISNULL(d.ApprovedAt, '19000101')
                               AND ISNULL(i.FeasibilityDocumentId, 0) = ISNULL(d.FeasibilityDocumentId, 0)
                               AND ISNULL(i.ApprovedSnapshotId, 0) = ISNULL(d.ApprovedSnapshotId, 0) AND i.CashFlowRevision = d.CashFlowRevision
                               AND ISNULL(i.PaybackMonths, -1) = ISNULL(d.PaybackMonths, -1)))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT' AND (i.TotalInvestment <> d.TotalInvestment OR i.ExpectedRevenue <> d.ExpectedRevenue
                      OR i.ExpectedProfit <> d.ExpectedProfit OR ISNULL(i.IrrPct, -1) <> ISNULL(d.IrrPct, -1) OR i.Title <> d.Title OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Id IS NOT NULL AND i.Status = 'APPROVED' AND i.ApprovedBy = i.CreatedBy))
        THROW 51201, 'IVM_CASE_TRANSITION: invalid investment case change.', 1;
END;
GO

CREATE OR ALTER TRIGGER rpt.TR_TargetPlan_Write ON rpt.TargetPlan AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status IN ('SUPERSEDED', 'CANCELLED') AND (i.Status <> d.Status OR i.Title <> d.Title))
                  OR (d.Id IS NOT NULL AND d.Status = 'APPROVED' AND i.Status NOT IN ('APPROVED', 'SUPERSEDED'))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status AND NOT (
                         (d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                      OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))
                      OR (d.Status = 'APPROVED' AND i.Status = 'SUPERSEDED')))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT' AND i.Title <> d.Title)
                  OR (i.Status = 'APPROVED' AND i.ApprovedBy = i.CreatedBy))
        THROW 51643, 'RPT_TARGET_TRANSITION: invalid target plan change.', 1;
END;
GO

SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prj_ProjectStage_6' AND parent_object_id = OBJECT_ID(N'prj.ProjectStage'))
    ALTER TABLE prj.ProjectStage DROP CONSTRAINT CK_prj_ProjectStage_6;
ALTER TABLE prj.ProjectStage ADD CONSTRAINT CK_prj_ProjectStage_6 CHECK (Status <> 'COMPLETED' OR RequiresSecondApproval = 0 OR (CloseRequestedBy IS NOT NULL AND CloseRequestedBy <> CompletedBy));
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_lgl_SalesGateDecision_2' AND parent_object_id = OBJECT_ID(N'lgl.SalesGateDecision'))
    ALTER TABLE lgl.SalesGateDecision DROP CONSTRAINT CK_lgl_SalesGateDecision_2;
ALTER TABLE lgl.SalesGateDecision ADD CONSTRAINT CK_lgl_SalesGateDecision_2 CHECK (DecidedBy IS NULL OR DecidedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_lgl_LegalHold_1' AND parent_object_id = OBJECT_ID(N'lgl.LegalHold'))
    ALTER TABLE lgl.LegalHold DROP CONSTRAINT CK_lgl_LegalHold_1;
ALTER TABLE lgl.LegalHold ADD CONSTRAINT CK_lgl_LegalHold_1 CHECK (ApprovedBy IS NULL OR (ApprovedBy <> PlacedBy AND ApprovedBy <> CreatedBy));
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_lgl_LegalHold_2' AND parent_object_id = OBJECT_ID(N'lgl.LegalHold'))
    ALTER TABLE lgl.LegalHold DROP CONSTRAINT CK_lgl_LegalHold_2;
ALTER TABLE lgl.LegalHold ADD CONSTRAINT CK_lgl_LegalHold_2 CHECK (LiftedBy IS NULL OR LiftedBy <> LiftRequestedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PriceListVersion_3' AND parent_object_id = OBJECT_ID(N'prop.PriceListVersion'))
    ALTER TABLE prop.PriceListVersion DROP CONSTRAINT CK_prop_PriceListVersion_3;
ALTER TABLE prop.PriceListVersion ADD CONSTRAINT CK_prop_PriceListVersion_3 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PriceListVersion_4' AND parent_object_id = OBJECT_ID(N'prop.PriceListVersion'))
    ALTER TABLE prop.PriceListVersion DROP CONSTRAINT CK_prop_PriceListVersion_4;
ALTER TABLE prop.PriceListVersion ADD CONSTRAINT CK_prop_PriceListVersion_4 CHECK (ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_SalesPolicy_5' AND parent_object_id = OBJECT_ID(N'prop.SalesPolicy'))
    ALTER TABLE prop.SalesPolicy DROP CONSTRAINT CK_prop_SalesPolicy_5;
ALTER TABLE prop.SalesPolicy ADD CONSTRAINT CK_prop_SalesPolicy_5 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_SalesPolicy_6' AND parent_object_id = OBJECT_ID(N'prop.SalesPolicy'))
    ALTER TABLE prop.SalesPolicy DROP CONSTRAINT CK_prop_SalesPolicy_6;
ALTER TABLE prop.SalesPolicy ADD CONSTRAINT CK_prop_SalesPolicy_6 CHECK (ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PaymentPlanTemplate_3' AND parent_object_id = OBJECT_ID(N'prop.PaymentPlanTemplate'))
    ALTER TABLE prop.PaymentPlanTemplate DROP CONSTRAINT CK_prop_PaymentPlanTemplate_3;
ALTER TABLE prop.PaymentPlanTemplate ADD CONSTRAINT CK_prop_PaymentPlanTemplate_3 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PaymentPlanTemplate_4' AND parent_object_id = OBJECT_ID(N'prop.PaymentPlanTemplate'))
    ALTER TABLE prop.PaymentPlanTemplate DROP CONSTRAINT CK_prop_PaymentPlanTemplate_4;
ALTER TABLE prop.PaymentPlanTemplate ADD CONSTRAINT CK_prop_PaymentPlanTemplate_4 CHECK (ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_Quotation_11' AND parent_object_id = OBJECT_ID(N'sal.Quotation'))
    ALTER TABLE sal.Quotation DROP CONSTRAINT CK_sal_Quotation_11;
ALTER TABLE sal.Quotation ADD CONSTRAINT CK_sal_Quotation_11 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_Cancellation_5' AND parent_object_id = OBJECT_ID(N'sal.Cancellation'))
    ALTER TABLE sal.Cancellation DROP CONSTRAINT CK_sal_Cancellation_5;
ALTER TABLE sal.Cancellation ADD CONSTRAINT CK_sal_Cancellation_5 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_UnitSwap_4' AND parent_object_id = OBJECT_ID(N'sal.UnitSwap'))
    ALTER TABLE sal.UnitSwap DROP CONSTRAINT CK_sal_UnitSwap_4;
ALTER TABLE sal.UnitSwap ADD CONSTRAINT CK_sal_UnitSwap_4 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_ContractTemplate_4' AND parent_object_id = OBJECT_ID(N'ctr.ContractTemplate'))
    ALTER TABLE ctr.ContractTemplate DROP CONSTRAINT CK_ctr_ContractTemplate_4;
ALTER TABLE ctr.ContractTemplate ADD CONSTRAINT CK_ctr_ContractTemplate_4 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_Contract_8' AND parent_object_id = OBJECT_ID(N'ctr.Contract'))
    ALTER TABLE ctr.Contract DROP CONSTRAINT CK_ctr_Contract_8;
ALTER TABLE ctr.Contract ADD CONSTRAINT CK_ctr_Contract_8 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_Contract_9' AND parent_object_id = OBJECT_ID(N'ctr.Contract'))
    ALTER TABLE ctr.Contract DROP CONSTRAINT CK_ctr_Contract_9;
ALTER TABLE ctr.Contract ADD CONSTRAINT CK_ctr_Contract_9 CHECK (ApprovedBy IS NULL OR LegalReviewedBy IS NULL OR ApprovedBy <> LegalReviewedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_PaymentMethodChange_5' AND parent_object_id = OBJECT_ID(N'ctr.PaymentMethodChange'))
    ALTER TABLE ctr.PaymentMethodChange DROP CONSTRAINT CK_ctr_PaymentMethodChange_5;
ALTER TABLE ctr.PaymentMethodChange ADD CONSTRAINT CK_ctr_PaymentMethodChange_5 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_PaymentMethodChange_6' AND parent_object_id = OBJECT_ID(N'ctr.PaymentMethodChange'))
    ALTER TABLE ctr.PaymentMethodChange DROP CONSTRAINT CK_ctr_PaymentMethodChange_6;
ALTER TABLE ctr.PaymentMethodChange ADD CONSTRAINT CK_ctr_PaymentMethodChange_6 CHECK (ApprovedBy IS NULL OR ApprovedBy <> SubmittedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_agy_AgencyContract_3' AND parent_object_id = OBJECT_ID(N'agy.AgencyContract'))
    ALTER TABLE agy.AgencyContract DROP CONSTRAINT CK_agy_AgencyContract_3;
ALTER TABLE agy.AgencyContract ADD CONSTRAINT CK_agy_AgencyContract_3 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_agy_CommissionPolicy_4' AND parent_object_id = OBJECT_ID(N'agy.CommissionPolicy'))
    ALTER TABLE agy.CommissionPolicy DROP CONSTRAINT CK_agy_CommissionPolicy_4;
ALTER TABLE agy.CommissionPolicy ADD CONSTRAINT CK_agy_CommissionPolicy_4 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_agy_CommissionStatement_3' AND parent_object_id = OBJECT_ID(N'agy.CommissionStatement'))
    ALTER TABLE agy.CommissionStatement DROP CONSTRAINT CK_agy_CommissionStatement_3;
ALTER TABLE agy.CommissionStatement ADD CONSTRAINT CK_agy_CommissionStatement_3 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_agy_CommissionStatement_4' AND parent_object_id = OBJECT_ID(N'agy.CommissionStatement'))
    ALTER TABLE agy.CommissionStatement DROP CONSTRAINT CK_agy_CommissionStatement_4;
ALTER TABLE agy.CommissionStatement ADD CONSTRAINT CK_agy_CommissionStatement_4 CHECK (ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_Refund_3' AND parent_object_id = OBJECT_ID(N'fin.Refund'))
    ALTER TABLE fin.Refund DROP CONSTRAINT CK_fin_Refund_3;
ALTER TABLE fin.Refund ADD CONSTRAINT CK_fin_Refund_3 CHECK (Status NOT IN ('APPROVED','PAID') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL AND ApprovedBy <> CreatedBy));
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_PaymentRequest_5' AND parent_object_id = OBJECT_ID(N'fin.PaymentRequest'))
    ALTER TABLE fin.PaymentRequest DROP CONSTRAINT CK_fin_PaymentRequest_5;
ALTER TABLE fin.PaymentRequest ADD CONSTRAINT CK_fin_PaymentRequest_5 CHECK (Status NOT IN ('APPROVED','PAID') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL AND ApprovedBy <> CreatedBy));
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_hdo_HandoverPlan_2' AND parent_object_id = OBJECT_ID(N'hdo.HandoverPlan'))
    ALTER TABLE hdo.HandoverPlan DROP CONSTRAINT CK_hdo_HandoverPlan_2;
ALTER TABLE hdo.HandoverPlan ADD CONSTRAINT CK_hdo_HandoverPlan_2 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_col_PenaltyPolicy_8' AND parent_object_id = OBJECT_ID(N'col.PenaltyPolicy'))
    ALTER TABLE col.PenaltyPolicy DROP CONSTRAINT CK_col_PenaltyPolicy_8;
ALTER TABLE col.PenaltyPolicy ADD CONSTRAINT CK_col_PenaltyPolicy_8 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_rpt_TargetPlan_3' AND parent_object_id = OBJECT_ID(N'rpt.TargetPlan'))
    ALTER TABLE rpt.TargetPlan DROP CONSTRAINT CK_rpt_TargetPlan_3;
ALTER TABLE rpt.TargetPlan ADD CONSTRAINT CK_rpt_TargetPlan_3 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy);
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_wf_WorkflowDefinition_AllowSelfApproval' AND parent_object_id = OBJECT_ID(N'wf.WorkflowDefinition'))
    ALTER TABLE wf.WorkflowDefinition DROP CONSTRAINT DF_wf_WorkflowDefinition_AllowSelfApproval;
IF COL_LENGTH(N'wf.WorkflowDefinition', N'AllowSelfApproval') IS NOT NULL
    ALTER TABLE wf.WorkflowDefinition DROP COLUMN AllowSelfApproval;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_wf_WorkflowInstance_AllowSelfApproval' AND parent_object_id = OBJECT_ID(N'wf.WorkflowInstance'))
    ALTER TABLE wf.WorkflowInstance DROP CONSTRAINT DF_wf_WorkflowInstance_AllowSelfApproval;
IF COL_LENGTH(N'wf.WorkflowInstance', N'AllowSelfApproval') IS NOT NULL
    ALTER TABLE wf.WorkflowInstance DROP COLUMN AllowSelfApproval;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_wf_WorkflowHistory_IsSelfApproval' AND parent_object_id = OBJECT_ID(N'wf.WorkflowHistory'))
    ALTER TABLE wf.WorkflowHistory DROP CONSTRAINT DF_wf_WorkflowHistory_IsSelfApproval;
IF COL_LENGTH(N'wf.WorkflowHistory', N'IsSelfApproval') IS NOT NULL
    ALTER TABLE wf.WorkflowHistory DROP COLUMN IsSelfApproval;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_prj_ProjectStage_SelfApproved' AND parent_object_id = OBJECT_ID(N'prj.ProjectStage'))
    ALTER TABLE prj.ProjectStage DROP CONSTRAINT DF_prj_ProjectStage_SelfApproved;
IF COL_LENGTH(N'prj.ProjectStage', N'SelfApproved') IS NOT NULL
    ALTER TABLE prj.ProjectStage DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_lgl_SalesGateDecision_SelfApproved' AND parent_object_id = OBJECT_ID(N'lgl.SalesGateDecision'))
    ALTER TABLE lgl.SalesGateDecision DROP CONSTRAINT DF_lgl_SalesGateDecision_SelfApproved;
IF COL_LENGTH(N'lgl.SalesGateDecision', N'SelfApproved') IS NOT NULL
    ALTER TABLE lgl.SalesGateDecision DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_lgl_LegalHold_SelfApproved' AND parent_object_id = OBJECT_ID(N'lgl.LegalHold'))
    ALTER TABLE lgl.LegalHold DROP CONSTRAINT DF_lgl_LegalHold_SelfApproved;
IF COL_LENGTH(N'lgl.LegalHold', N'SelfApproved') IS NOT NULL
    ALTER TABLE lgl.LegalHold DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_lgl_LegalHold_LiftSelfApproved' AND parent_object_id = OBJECT_ID(N'lgl.LegalHold'))
    ALTER TABLE lgl.LegalHold DROP CONSTRAINT DF_lgl_LegalHold_LiftSelfApproved;
IF COL_LENGTH(N'lgl.LegalHold', N'LiftSelfApproved') IS NOT NULL
    ALTER TABLE lgl.LegalHold DROP COLUMN LiftSelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_prop_PriceListVersion_SelfApproved' AND parent_object_id = OBJECT_ID(N'prop.PriceListVersion'))
    ALTER TABLE prop.PriceListVersion DROP CONSTRAINT DF_prop_PriceListVersion_SelfApproved;
IF COL_LENGTH(N'prop.PriceListVersion', N'SelfApproved') IS NOT NULL
    ALTER TABLE prop.PriceListVersion DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_prop_SalesPolicy_SelfApproved' AND parent_object_id = OBJECT_ID(N'prop.SalesPolicy'))
    ALTER TABLE prop.SalesPolicy DROP CONSTRAINT DF_prop_SalesPolicy_SelfApproved;
IF COL_LENGTH(N'prop.SalesPolicy', N'SelfApproved') IS NOT NULL
    ALTER TABLE prop.SalesPolicy DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_prop_PaymentPlanTemplate_SelfApproved' AND parent_object_id = OBJECT_ID(N'prop.PaymentPlanTemplate'))
    ALTER TABLE prop.PaymentPlanTemplate DROP CONSTRAINT DF_prop_PaymentPlanTemplate_SelfApproved;
IF COL_LENGTH(N'prop.PaymentPlanTemplate', N'SelfApproved') IS NOT NULL
    ALTER TABLE prop.PaymentPlanTemplate DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_sal_Quotation_SelfApproved' AND parent_object_id = OBJECT_ID(N'sal.Quotation'))
    ALTER TABLE sal.Quotation DROP CONSTRAINT DF_sal_Quotation_SelfApproved;
IF COL_LENGTH(N'sal.Quotation', N'SelfApproved') IS NOT NULL
    ALTER TABLE sal.Quotation DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_sal_Cancellation_SelfApproved' AND parent_object_id = OBJECT_ID(N'sal.Cancellation'))
    ALTER TABLE sal.Cancellation DROP CONSTRAINT DF_sal_Cancellation_SelfApproved;
IF COL_LENGTH(N'sal.Cancellation', N'SelfApproved') IS NOT NULL
    ALTER TABLE sal.Cancellation DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_sal_UnitSwap_SelfApproved' AND parent_object_id = OBJECT_ID(N'sal.UnitSwap'))
    ALTER TABLE sal.UnitSwap DROP CONSTRAINT DF_sal_UnitSwap_SelfApproved;
IF COL_LENGTH(N'sal.UnitSwap', N'SelfApproved') IS NOT NULL
    ALTER TABLE sal.UnitSwap DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_ctr_ContractTemplate_SelfApproved' AND parent_object_id = OBJECT_ID(N'ctr.ContractTemplate'))
    ALTER TABLE ctr.ContractTemplate DROP CONSTRAINT DF_ctr_ContractTemplate_SelfApproved;
IF COL_LENGTH(N'ctr.ContractTemplate', N'SelfApproved') IS NOT NULL
    ALTER TABLE ctr.ContractTemplate DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_ctr_Contract_SelfApproved' AND parent_object_id = OBJECT_ID(N'ctr.Contract'))
    ALTER TABLE ctr.Contract DROP CONSTRAINT DF_ctr_Contract_SelfApproved;
IF COL_LENGTH(N'ctr.Contract', N'SelfApproved') IS NOT NULL
    ALTER TABLE ctr.Contract DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_ctr_PaymentMethodChange_SelfApproved' AND parent_object_id = OBJECT_ID(N'ctr.PaymentMethodChange'))
    ALTER TABLE ctr.PaymentMethodChange DROP CONSTRAINT DF_ctr_PaymentMethodChange_SelfApproved;
IF COL_LENGTH(N'ctr.PaymentMethodChange', N'SelfApproved') IS NOT NULL
    ALTER TABLE ctr.PaymentMethodChange DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_agy_AgencyContract_SelfApproved' AND parent_object_id = OBJECT_ID(N'agy.AgencyContract'))
    ALTER TABLE agy.AgencyContract DROP CONSTRAINT DF_agy_AgencyContract_SelfApproved;
IF COL_LENGTH(N'agy.AgencyContract', N'SelfApproved') IS NOT NULL
    ALTER TABLE agy.AgencyContract DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_agy_CommissionPolicy_SelfApproved' AND parent_object_id = OBJECT_ID(N'agy.CommissionPolicy'))
    ALTER TABLE agy.CommissionPolicy DROP CONSTRAINT DF_agy_CommissionPolicy_SelfApproved;
IF COL_LENGTH(N'agy.CommissionPolicy', N'SelfApproved') IS NOT NULL
    ALTER TABLE agy.CommissionPolicy DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_agy_CommissionStatement_SelfApproved' AND parent_object_id = OBJECT_ID(N'agy.CommissionStatement'))
    ALTER TABLE agy.CommissionStatement DROP CONSTRAINT DF_agy_CommissionStatement_SelfApproved;
IF COL_LENGTH(N'agy.CommissionStatement', N'SelfApproved') IS NOT NULL
    ALTER TABLE agy.CommissionStatement DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_fin_Refund_SelfApproved' AND parent_object_id = OBJECT_ID(N'fin.Refund'))
    ALTER TABLE fin.Refund DROP CONSTRAINT DF_fin_Refund_SelfApproved;
IF COL_LENGTH(N'fin.Refund', N'SelfApproved') IS NOT NULL
    ALTER TABLE fin.Refund DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_fin_PaymentRequest_SelfApproved' AND parent_object_id = OBJECT_ID(N'fin.PaymentRequest'))
    ALTER TABLE fin.PaymentRequest DROP CONSTRAINT DF_fin_PaymentRequest_SelfApproved;
IF COL_LENGTH(N'fin.PaymentRequest', N'SelfApproved') IS NOT NULL
    ALTER TABLE fin.PaymentRequest DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_pur_PurchaseRequest_SelfApproved' AND parent_object_id = OBJECT_ID(N'pur.PurchaseRequest'))
    ALTER TABLE pur.PurchaseRequest DROP CONSTRAINT DF_pur_PurchaseRequest_SelfApproved;
IF COL_LENGTH(N'pur.PurchaseRequest', N'SelfApproved') IS NOT NULL
    ALTER TABLE pur.PurchaseRequest DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_bud_Budget_SelfApproved' AND parent_object_id = OBJECT_ID(N'bud.Budget'))
    ALTER TABLE bud.Budget DROP CONSTRAINT DF_bud_Budget_SelfApproved;
IF COL_LENGTH(N'bud.Budget', N'SelfApproved') IS NOT NULL
    ALTER TABLE bud.Budget DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_ivm_InvestmentCase_SelfApproved' AND parent_object_id = OBJECT_ID(N'ivm.InvestmentCase'))
    ALTER TABLE ivm.InvestmentCase DROP CONSTRAINT DF_ivm_InvestmentCase_SelfApproved;
IF COL_LENGTH(N'ivm.InvestmentCase', N'SelfApproved') IS NOT NULL
    ALTER TABLE ivm.InvestmentCase DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_hdo_HandoverPlan_SelfApproved' AND parent_object_id = OBJECT_ID(N'hdo.HandoverPlan'))
    ALTER TABLE hdo.HandoverPlan DROP CONSTRAINT DF_hdo_HandoverPlan_SelfApproved;
IF COL_LENGTH(N'hdo.HandoverPlan', N'SelfApproved') IS NOT NULL
    ALTER TABLE hdo.HandoverPlan DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_col_PenaltyPolicy_SelfApproved' AND parent_object_id = OBJECT_ID(N'col.PenaltyPolicy'))
    ALTER TABLE col.PenaltyPolicy DROP CONSTRAINT DF_col_PenaltyPolicy_SelfApproved;
IF COL_LENGTH(N'col.PenaltyPolicy', N'SelfApproved') IS NOT NULL
    ALTER TABLE col.PenaltyPolicy DROP COLUMN SelfApproved;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_rpt_TargetPlan_SelfApproved' AND parent_object_id = OBJECT_ID(N'rpt.TargetPlan'))
    ALTER TABLE rpt.TargetPlan DROP CONSTRAINT DF_rpt_TargetPlan_SelfApproved;
IF COL_LENGTH(N'rpt.TargetPlan', N'SelfApproved') IS NOT NULL
    ALTER TABLE rpt.TargetPlan DROP COLUMN SelfApproved;
COMMIT;
GO

DELETE FROM dbo.SchemaVersion WHERE Version = 182;   -- lets the migrator apply V182 again later
GO
