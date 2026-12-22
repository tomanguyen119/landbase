-- =============================================================================
-- LANDBASE – V182 Self-approval allowed per workflow definition (owner's decision 22/12/2026, ADR-129; hand-written)
-- wf.WorkflowDefinition.AllowSelfApproval (default 0 = today's rule): the tenant may let the maker of a document – and the other people its module
-- excludes (submitter, the person the document is about) – approve it. Copied to wf.WorkflowInstance.AllowSelfApproval when the request is
-- submitted, so changing a definition never changes an approval already running. wf.WorkflowHistory.IsSelfApproval marks every APPROVE made by
-- such a person (the history and the audit log show "Tự duyệt"). Never possible for ROLE_ASSIGNMENT, AI_DATA_POLICY, BUSINESS_RULE (code).
-- The database guards of the approved documents (CHECK ApprovedBy <> CreatedBy … and the transition triggers) accept the maker as approver only
-- on a row marked SelfApproved = 1, which the module writes only when the workflow allowed it (LegalHold has a second flag for the lift).
-- The columns and checks come from the model (V002, regenerated) on a fresh database; the guarded blocks below bring a database created from the
-- previous baseline to the same definition. Additive and data-preserving: every existing row reads 0 (today's behaviour).
-- SQL Server 2014 compatible (ADR-106): ALTER TABLE ADD / DROP CONSTRAINT, CREATE OR ALTER TRIGGER (rewritten in legacy mode).
-- Rollback: database/rollback/V182__wf_self_approval.rollback.sql
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'wf.WorkflowDefinition', N'AllowSelfApproval') IS NULL
    ALTER TABLE wf.WorkflowDefinition ADD AllowSelfApproval bit NOT NULL CONSTRAINT DF_wf_WorkflowDefinition_AllowSelfApproval DEFAULT (0);
IF COL_LENGTH(N'wf.WorkflowInstance', N'AllowSelfApproval') IS NULL
    ALTER TABLE wf.WorkflowInstance ADD AllowSelfApproval bit NOT NULL CONSTRAINT DF_wf_WorkflowInstance_AllowSelfApproval DEFAULT (0);
IF COL_LENGTH(N'wf.WorkflowHistory', N'IsSelfApproval') IS NULL
    ALTER TABLE wf.WorkflowHistory ADD IsSelfApproval bit NOT NULL CONSTRAINT DF_wf_WorkflowHistory_IsSelfApproval DEFAULT (0);
IF COL_LENGTH(N'prj.ProjectStage', N'SelfApproved') IS NULL
    ALTER TABLE prj.ProjectStage ADD SelfApproved bit NOT NULL CONSTRAINT DF_prj_ProjectStage_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'lgl.SalesGateDecision', N'SelfApproved') IS NULL
    ALTER TABLE lgl.SalesGateDecision ADD SelfApproved bit NOT NULL CONSTRAINT DF_lgl_SalesGateDecision_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'lgl.LegalHold', N'SelfApproved') IS NULL
    ALTER TABLE lgl.LegalHold ADD SelfApproved bit NOT NULL CONSTRAINT DF_lgl_LegalHold_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'lgl.LegalHold', N'LiftSelfApproved') IS NULL
    ALTER TABLE lgl.LegalHold ADD LiftSelfApproved bit NOT NULL CONSTRAINT DF_lgl_LegalHold_LiftSelfApproved DEFAULT (0);
IF COL_LENGTH(N'prop.PriceListVersion', N'SelfApproved') IS NULL
    ALTER TABLE prop.PriceListVersion ADD SelfApproved bit NOT NULL CONSTRAINT DF_prop_PriceListVersion_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'prop.SalesPolicy', N'SelfApproved') IS NULL
    ALTER TABLE prop.SalesPolicy ADD SelfApproved bit NOT NULL CONSTRAINT DF_prop_SalesPolicy_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'prop.PaymentPlanTemplate', N'SelfApproved') IS NULL
    ALTER TABLE prop.PaymentPlanTemplate ADD SelfApproved bit NOT NULL CONSTRAINT DF_prop_PaymentPlanTemplate_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'sal.Quotation', N'SelfApproved') IS NULL
    ALTER TABLE sal.Quotation ADD SelfApproved bit NOT NULL CONSTRAINT DF_sal_Quotation_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'sal.Cancellation', N'SelfApproved') IS NULL
    ALTER TABLE sal.Cancellation ADD SelfApproved bit NOT NULL CONSTRAINT DF_sal_Cancellation_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'sal.UnitSwap', N'SelfApproved') IS NULL
    ALTER TABLE sal.UnitSwap ADD SelfApproved bit NOT NULL CONSTRAINT DF_sal_UnitSwap_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'ctr.ContractTemplate', N'SelfApproved') IS NULL
    ALTER TABLE ctr.ContractTemplate ADD SelfApproved bit NOT NULL CONSTRAINT DF_ctr_ContractTemplate_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'ctr.Contract', N'SelfApproved') IS NULL
    ALTER TABLE ctr.Contract ADD SelfApproved bit NOT NULL CONSTRAINT DF_ctr_Contract_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'ctr.PaymentMethodChange', N'SelfApproved') IS NULL
    ALTER TABLE ctr.PaymentMethodChange ADD SelfApproved bit NOT NULL CONSTRAINT DF_ctr_PaymentMethodChange_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'agy.AgencyContract', N'SelfApproved') IS NULL
    ALTER TABLE agy.AgencyContract ADD SelfApproved bit NOT NULL CONSTRAINT DF_agy_AgencyContract_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'agy.CommissionPolicy', N'SelfApproved') IS NULL
    ALTER TABLE agy.CommissionPolicy ADD SelfApproved bit NOT NULL CONSTRAINT DF_agy_CommissionPolicy_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'agy.CommissionStatement', N'SelfApproved') IS NULL
    ALTER TABLE agy.CommissionStatement ADD SelfApproved bit NOT NULL CONSTRAINT DF_agy_CommissionStatement_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'fin.Refund', N'SelfApproved') IS NULL
    ALTER TABLE fin.Refund ADD SelfApproved bit NOT NULL CONSTRAINT DF_fin_Refund_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'fin.PaymentRequest', N'SelfApproved') IS NULL
    ALTER TABLE fin.PaymentRequest ADD SelfApproved bit NOT NULL CONSTRAINT DF_fin_PaymentRequest_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'pur.PurchaseRequest', N'SelfApproved') IS NULL
    ALTER TABLE pur.PurchaseRequest ADD SelfApproved bit NOT NULL CONSTRAINT DF_pur_PurchaseRequest_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'bud.Budget', N'SelfApproved') IS NULL
    ALTER TABLE bud.Budget ADD SelfApproved bit NOT NULL CONSTRAINT DF_bud_Budget_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'ivm.InvestmentCase', N'SelfApproved') IS NULL
    ALTER TABLE ivm.InvestmentCase ADD SelfApproved bit NOT NULL CONSTRAINT DF_ivm_InvestmentCase_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'hdo.HandoverPlan', N'SelfApproved') IS NULL
    ALTER TABLE hdo.HandoverPlan ADD SelfApproved bit NOT NULL CONSTRAINT DF_hdo_HandoverPlan_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'col.PenaltyPolicy', N'SelfApproved') IS NULL
    ALTER TABLE col.PenaltyPolicy ADD SelfApproved bit NOT NULL CONSTRAINT DF_col_PenaltyPolicy_SelfApproved DEFAULT (0);
IF COL_LENGTH(N'rpt.TargetPlan', N'SelfApproved') IS NULL
    ALTER TABLE rpt.TargetPlan ADD SelfApproved bit NOT NULL CONSTRAINT DF_rpt_TargetPlan_SelfApproved DEFAULT (0);
GO

-- Checks that forbid the maker as approver: same name, the self-approval exception added.
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prj_ProjectStage_6' AND parent_object_id = OBJECT_ID(N'prj.ProjectStage') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE prj.ProjectStage DROP CONSTRAINT CK_prj_ProjectStage_6;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prj_ProjectStage_6' AND parent_object_id = OBJECT_ID(N'prj.ProjectStage'))
    ALTER TABLE prj.ProjectStage ADD CONSTRAINT CK_prj_ProjectStage_6 CHECK (Status <> 'COMPLETED' OR RequiresSecondApproval = 0 OR (CloseRequestedBy IS NOT NULL AND (CloseRequestedBy <> CompletedBy OR SelfApproved = 1)));
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_lgl_SalesGateDecision_2' AND parent_object_id = OBJECT_ID(N'lgl.SalesGateDecision') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE lgl.SalesGateDecision DROP CONSTRAINT CK_lgl_SalesGateDecision_2;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_lgl_SalesGateDecision_2' AND parent_object_id = OBJECT_ID(N'lgl.SalesGateDecision'))
    ALTER TABLE lgl.SalesGateDecision ADD CONSTRAINT CK_lgl_SalesGateDecision_2 CHECK (DecidedBy IS NULL OR DecidedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_lgl_LegalHold_1' AND parent_object_id = OBJECT_ID(N'lgl.LegalHold') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE lgl.LegalHold DROP CONSTRAINT CK_lgl_LegalHold_1;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_lgl_LegalHold_1' AND parent_object_id = OBJECT_ID(N'lgl.LegalHold'))
    ALTER TABLE lgl.LegalHold ADD CONSTRAINT CK_lgl_LegalHold_1 CHECK (ApprovedBy IS NULL OR (ApprovedBy <> PlacedBy AND ApprovedBy <> CreatedBy) OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_lgl_LegalHold_2' AND parent_object_id = OBJECT_ID(N'lgl.LegalHold') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE lgl.LegalHold DROP CONSTRAINT CK_lgl_LegalHold_2;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_lgl_LegalHold_2' AND parent_object_id = OBJECT_ID(N'lgl.LegalHold'))
    ALTER TABLE lgl.LegalHold ADD CONSTRAINT CK_lgl_LegalHold_2 CHECK (LiftedBy IS NULL OR LiftedBy <> LiftRequestedBy OR LiftSelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PriceListVersion_3' AND parent_object_id = OBJECT_ID(N'prop.PriceListVersion') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE prop.PriceListVersion DROP CONSTRAINT CK_prop_PriceListVersion_3;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PriceListVersion_3' AND parent_object_id = OBJECT_ID(N'prop.PriceListVersion'))
    ALTER TABLE prop.PriceListVersion ADD CONSTRAINT CK_prop_PriceListVersion_3 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PriceListVersion_4' AND parent_object_id = OBJECT_ID(N'prop.PriceListVersion') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE prop.PriceListVersion DROP CONSTRAINT CK_prop_PriceListVersion_4;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PriceListVersion_4' AND parent_object_id = OBJECT_ID(N'prop.PriceListVersion'))
    ALTER TABLE prop.PriceListVersion ADD CONSTRAINT CK_prop_PriceListVersion_4 CHECK (ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_SalesPolicy_5' AND parent_object_id = OBJECT_ID(N'prop.SalesPolicy') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE prop.SalesPolicy DROP CONSTRAINT CK_prop_SalesPolicy_5;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_SalesPolicy_5' AND parent_object_id = OBJECT_ID(N'prop.SalesPolicy'))
    ALTER TABLE prop.SalesPolicy ADD CONSTRAINT CK_prop_SalesPolicy_5 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_SalesPolicy_6' AND parent_object_id = OBJECT_ID(N'prop.SalesPolicy') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE prop.SalesPolicy DROP CONSTRAINT CK_prop_SalesPolicy_6;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_SalesPolicy_6' AND parent_object_id = OBJECT_ID(N'prop.SalesPolicy'))
    ALTER TABLE prop.SalesPolicy ADD CONSTRAINT CK_prop_SalesPolicy_6 CHECK (ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PaymentPlanTemplate_3' AND parent_object_id = OBJECT_ID(N'prop.PaymentPlanTemplate') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE prop.PaymentPlanTemplate DROP CONSTRAINT CK_prop_PaymentPlanTemplate_3;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PaymentPlanTemplate_3' AND parent_object_id = OBJECT_ID(N'prop.PaymentPlanTemplate'))
    ALTER TABLE prop.PaymentPlanTemplate ADD CONSTRAINT CK_prop_PaymentPlanTemplate_3 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PaymentPlanTemplate_4' AND parent_object_id = OBJECT_ID(N'prop.PaymentPlanTemplate') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE prop.PaymentPlanTemplate DROP CONSTRAINT CK_prop_PaymentPlanTemplate_4;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prop_PaymentPlanTemplate_4' AND parent_object_id = OBJECT_ID(N'prop.PaymentPlanTemplate'))
    ALTER TABLE prop.PaymentPlanTemplate ADD CONSTRAINT CK_prop_PaymentPlanTemplate_4 CHECK (ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_Quotation_11' AND parent_object_id = OBJECT_ID(N'sal.Quotation') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE sal.Quotation DROP CONSTRAINT CK_sal_Quotation_11;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_Quotation_11' AND parent_object_id = OBJECT_ID(N'sal.Quotation'))
    ALTER TABLE sal.Quotation ADD CONSTRAINT CK_sal_Quotation_11 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_Cancellation_5' AND parent_object_id = OBJECT_ID(N'sal.Cancellation') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE sal.Cancellation DROP CONSTRAINT CK_sal_Cancellation_5;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_Cancellation_5' AND parent_object_id = OBJECT_ID(N'sal.Cancellation'))
    ALTER TABLE sal.Cancellation ADD CONSTRAINT CK_sal_Cancellation_5 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_UnitSwap_4' AND parent_object_id = OBJECT_ID(N'sal.UnitSwap') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE sal.UnitSwap DROP CONSTRAINT CK_sal_UnitSwap_4;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_UnitSwap_4' AND parent_object_id = OBJECT_ID(N'sal.UnitSwap'))
    ALTER TABLE sal.UnitSwap ADD CONSTRAINT CK_sal_UnitSwap_4 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_ContractTemplate_4' AND parent_object_id = OBJECT_ID(N'ctr.ContractTemplate') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE ctr.ContractTemplate DROP CONSTRAINT CK_ctr_ContractTemplate_4;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_ContractTemplate_4' AND parent_object_id = OBJECT_ID(N'ctr.ContractTemplate'))
    ALTER TABLE ctr.ContractTemplate ADD CONSTRAINT CK_ctr_ContractTemplate_4 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_Contract_8' AND parent_object_id = OBJECT_ID(N'ctr.Contract') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE ctr.Contract DROP CONSTRAINT CK_ctr_Contract_8;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_Contract_8' AND parent_object_id = OBJECT_ID(N'ctr.Contract'))
    ALTER TABLE ctr.Contract ADD CONSTRAINT CK_ctr_Contract_8 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_Contract_9' AND parent_object_id = OBJECT_ID(N'ctr.Contract') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE ctr.Contract DROP CONSTRAINT CK_ctr_Contract_9;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_Contract_9' AND parent_object_id = OBJECT_ID(N'ctr.Contract'))
    ALTER TABLE ctr.Contract ADD CONSTRAINT CK_ctr_Contract_9 CHECK (ApprovedBy IS NULL OR LegalReviewedBy IS NULL OR ApprovedBy <> LegalReviewedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_PaymentMethodChange_5' AND parent_object_id = OBJECT_ID(N'ctr.PaymentMethodChange') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE ctr.PaymentMethodChange DROP CONSTRAINT CK_ctr_PaymentMethodChange_5;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_PaymentMethodChange_5' AND parent_object_id = OBJECT_ID(N'ctr.PaymentMethodChange'))
    ALTER TABLE ctr.PaymentMethodChange ADD CONSTRAINT CK_ctr_PaymentMethodChange_5 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_PaymentMethodChange_6' AND parent_object_id = OBJECT_ID(N'ctr.PaymentMethodChange') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE ctr.PaymentMethodChange DROP CONSTRAINT CK_ctr_PaymentMethodChange_6;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_PaymentMethodChange_6' AND parent_object_id = OBJECT_ID(N'ctr.PaymentMethodChange'))
    ALTER TABLE ctr.PaymentMethodChange ADD CONSTRAINT CK_ctr_PaymentMethodChange_6 CHECK (ApprovedBy IS NULL OR ApprovedBy <> SubmittedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_agy_AgencyContract_3' AND parent_object_id = OBJECT_ID(N'agy.AgencyContract') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE agy.AgencyContract DROP CONSTRAINT CK_agy_AgencyContract_3;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_agy_AgencyContract_3' AND parent_object_id = OBJECT_ID(N'agy.AgencyContract'))
    ALTER TABLE agy.AgencyContract ADD CONSTRAINT CK_agy_AgencyContract_3 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_agy_CommissionPolicy_4' AND parent_object_id = OBJECT_ID(N'agy.CommissionPolicy') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE agy.CommissionPolicy DROP CONSTRAINT CK_agy_CommissionPolicy_4;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_agy_CommissionPolicy_4' AND parent_object_id = OBJECT_ID(N'agy.CommissionPolicy'))
    ALTER TABLE agy.CommissionPolicy ADD CONSTRAINT CK_agy_CommissionPolicy_4 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_agy_CommissionStatement_3' AND parent_object_id = OBJECT_ID(N'agy.CommissionStatement') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE agy.CommissionStatement DROP CONSTRAINT CK_agy_CommissionStatement_3;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_agy_CommissionStatement_3' AND parent_object_id = OBJECT_ID(N'agy.CommissionStatement'))
    ALTER TABLE agy.CommissionStatement ADD CONSTRAINT CK_agy_CommissionStatement_3 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_agy_CommissionStatement_4' AND parent_object_id = OBJECT_ID(N'agy.CommissionStatement') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE agy.CommissionStatement DROP CONSTRAINT CK_agy_CommissionStatement_4;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_agy_CommissionStatement_4' AND parent_object_id = OBJECT_ID(N'agy.CommissionStatement'))
    ALTER TABLE agy.CommissionStatement ADD CONSTRAINT CK_agy_CommissionStatement_4 CHECK (ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_Refund_3' AND parent_object_id = OBJECT_ID(N'fin.Refund') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE fin.Refund DROP CONSTRAINT CK_fin_Refund_3;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_Refund_3' AND parent_object_id = OBJECT_ID(N'fin.Refund'))
    ALTER TABLE fin.Refund ADD CONSTRAINT CK_fin_Refund_3 CHECK (Status NOT IN ('APPROVED','PAID') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL AND (ApprovedBy <> CreatedBy OR SelfApproved = 1)));
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_PaymentRequest_5' AND parent_object_id = OBJECT_ID(N'fin.PaymentRequest') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE fin.PaymentRequest DROP CONSTRAINT CK_fin_PaymentRequest_5;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_PaymentRequest_5' AND parent_object_id = OBJECT_ID(N'fin.PaymentRequest'))
    ALTER TABLE fin.PaymentRequest ADD CONSTRAINT CK_fin_PaymentRequest_5 CHECK (Status NOT IN ('APPROVED','PAID') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL AND (ApprovedBy <> CreatedBy OR SelfApproved = 1)));
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_hdo_HandoverPlan_2' AND parent_object_id = OBJECT_ID(N'hdo.HandoverPlan') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE hdo.HandoverPlan DROP CONSTRAINT CK_hdo_HandoverPlan_2;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_hdo_HandoverPlan_2' AND parent_object_id = OBJECT_ID(N'hdo.HandoverPlan'))
    ALTER TABLE hdo.HandoverPlan ADD CONSTRAINT CK_hdo_HandoverPlan_2 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_col_PenaltyPolicy_8' AND parent_object_id = OBJECT_ID(N'col.PenaltyPolicy') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE col.PenaltyPolicy DROP CONSTRAINT CK_col_PenaltyPolicy_8;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_col_PenaltyPolicy_8' AND parent_object_id = OBJECT_ID(N'col.PenaltyPolicy'))
    ALTER TABLE col.PenaltyPolicy ADD CONSTRAINT CK_col_PenaltyPolicy_8 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_rpt_TargetPlan_3' AND parent_object_id = OBJECT_ID(N'rpt.TargetPlan') AND definition NOT LIKE N'%SelfApproved%')
    ALTER TABLE rpt.TargetPlan DROP CONSTRAINT CK_rpt_TargetPlan_3;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_rpt_TargetPlan_3' AND parent_object_id = OBJECT_ID(N'rpt.TargetPlan'))
    ALTER TABLE rpt.TargetPlan ADD CONSTRAINT CK_rpt_TargetPlan_3 CHECK (ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1);
GO

-- pur.TR_PurchaseRequest_Write: as in V121; the author may approve only on a row marked SelfApproved (ADR-129).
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
                  OR (d.Id IS NOT NULL AND i.Status = 'APPROVED' AND d.Status = 'PENDING_APPROVAL' AND i.ApprovedBy = i.CreatedBy AND i.SelfApproved = 0))
        THROW 51160, 'PUR_REQUEST_TRANSITION: invalid purchase request change.', 1;
END;
GO

-- bud.TR_Budget_Write: as in V122; the author may approve only on a row marked SelfApproved (ADR-129).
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
                      AND ((i.ApprovedBy = i.CreatedBy AND i.SelfApproved = 0)
                           OR i.TotalAmount <> (SELECT ISNULL(SUM(l.Amount), 0) FROM bud.BudgetLine l WHERE l.BudgetId = i.Id))))
        THROW 51170, 'BUD_BUDGET_TRANSITION: invalid budget change.', 1;
END;
GO

-- ivm.TR_InvestmentCase_Write: as in V166; the author may approve only on a row marked SelfApproved (ADR-129).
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
                  OR (d.Id IS NOT NULL AND i.Status = 'APPROVED' AND i.ApprovedBy = i.CreatedBy AND i.SelfApproved = 0))
        THROW 51201, 'IVM_CASE_TRANSITION: invalid investment case change.', 1;
END;
GO

-- rpt.TR_TargetPlan_Write: as in V164; the author may approve only on a row marked SelfApproved (ADR-129).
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
                  OR (i.Status = 'APPROVED' AND i.ApprovedBy = i.CreatedBy AND i.SelfApproved = 0))
        THROW 51643, 'RPT_TARGET_TRANSITION: invalid target plan change.', 1;
END;
GO
