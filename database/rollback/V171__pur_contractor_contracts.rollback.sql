-- =============================================================================
-- LANDBASE – rollback of V171 (ADR-118) – run by a DBA, after a backup, together with a rollback of the application version that uses it.
-- Data-preserving: removes only what V171 added – the triggers and the grants / denies of the runtime account. The tables of ADR-118 and
-- pur.SupplierInvoice.PaymentCertificateId belong to the generated baseline (V002–V004) and are KEPT with their rows (contractor contracts,
-- acceptances and certificates are payment evidence). V171 can then be applied again. To remove the tables for good, take them out of
-- database/model, export the rows first and get written approval (database/README.md rule 5).
-- Target: SQL Server 2016+ (native RLS). On SQL Server 2014 the database is rolled back by restoring the pre-deploy backup
-- (deploy/windows-iis/HUONG-DAN-CAI-DAT-WS2016-SQL2014.md, "CSDL").
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'pur.TR_SupplierInvoice_Certificate', N'TR') IS NOT NULL DROP TRIGGER pur.TR_SupplierInvoice_Certificate;
IF OBJECT_ID(N'pur.TR_PaymentCertificate_Write', N'TR') IS NOT NULL DROP TRIGGER pur.TR_PaymentCertificate_Write;
IF OBJECT_ID(N'pur.TR_WorkAcceptanceLine_Write', N'TR') IS NOT NULL DROP TRIGGER pur.TR_WorkAcceptanceLine_Write;
IF OBJECT_ID(N'pur.TR_WorkAcceptance_Write', N'TR') IS NOT NULL DROP TRIGGER pur.TR_WorkAcceptance_Write;
IF OBJECT_ID(N'pur.TR_VariationOrderLine_Write', N'TR') IS NOT NULL DROP TRIGGER pur.TR_VariationOrderLine_Write;
IF OBJECT_ID(N'pur.TR_VariationOrder_Write', N'TR') IS NOT NULL DROP TRIGGER pur.TR_VariationOrder_Write;
IF OBJECT_ID(N'pur.TR_ContractorContractLine_Write', N'TR') IS NOT NULL DROP TRIGGER pur.TR_ContractorContractLine_Write;
IF OBJECT_ID(N'pur.TR_ContractorContract_Write', N'TR') IS NOT NULL DROP TRIGGER pur.TR_ContractorContract_Write;
GO
REVOKE DELETE ON OBJECT::pur.ContractorContract FROM landbase_runtime;
REVOKE DELETE ON OBJECT::pur.VariationOrder FROM landbase_runtime;
REVOKE DELETE ON OBJECT::pur.WorkAcceptance FROM landbase_runtime;
REVOKE DELETE ON OBJECT::pur.PaymentCertificate FROM landbase_runtime;
REVOKE DELETE ON OBJECT::pur.ContractorContractLine FROM landbase_runtime;
REVOKE DELETE ON OBJECT::pur.VariationOrderLine FROM landbase_runtime;
REVOKE DELETE ON OBJECT::pur.WorkAcceptanceLine FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::pur.ContractorContract (TenantId, LegalEntityId, ContractNo, SupplierId, ProjectId, CreatedAt, CreatedBy) FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::pur.ContractorContractLine (TenantId, ContractId, Seq, ItemCode, Description, Unit, UnitPrice, CostCode, VariationId, CreatedAt, CreatedBy) FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::pur.VariationOrder (TenantId, LegalEntityId, VariationNo, ContractId, CreatedAt, CreatedBy) FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::pur.VariationOrderLine FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::pur.WorkAcceptance (TenantId, LegalEntityId, AcceptanceNo, ContractId, CreatedAt, CreatedBy) FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::pur.WorkAcceptanceLine FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::pur.PaymentCertificate (TenantId, LegalEntityId, CertificateNo, ContractId, Kind, AcceptanceId, GrossAmount, AdvanceAmount, AdvanceRecovery, RetentionHeld, RetentionReleased, NetAmount, CreatedAt, CreatedBy) FROM landbase_runtime;
REVOKE UPDATE ON OBJECT::pur.SupplierInvoice (PaymentCertificateId) FROM landbase_runtime;
GO
DELETE FROM dbo.SchemaVersion WHERE Version = 171;   -- lets the migrator apply V171 again later
GO
