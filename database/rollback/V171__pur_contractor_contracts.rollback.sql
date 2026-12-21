-- =============================================================================
-- LANDBASE – rollback of V171 (ADR-118) – run by a DBA only, after a backup, and only if no contractor contract was ever recorded.
-- Data-preserving: it refuses to run when any of the new tables holds rows or an invoice refers to a payment certificate.
-- Afterwards remove the ADR-118 tables / column from database/model/landbase.model.mjs and regenerate V002–V004 (pre-release baseline),
-- and delete the row Version = 171 from dbo.SchemaVersion.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM pur.ContractorContract) OR EXISTS (SELECT 1 FROM pur.SupplierInvoice WHERE PaymentCertificateId IS NOT NULL)
    THROW 51799, 'V171 rollback refused: contractor contracts or certificate invoices exist (export them first).', 1;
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
IF OBJECT_ID(N'pur.FK_pur_SupplierInvoice_PaymentCertificateId', N'F') IS NOT NULL
    ALTER TABLE pur.SupplierInvoice DROP CONSTRAINT FK_pur_SupplierInvoice_PaymentCertificateId;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_SupplierInvoice_PaymentCertificateId' AND object_id = OBJECT_ID(N'pur.SupplierInvoice'))
    DROP INDEX IX_pur_SupplierInvoice_PaymentCertificateId ON pur.SupplierInvoice;
IF COL_LENGTH(N'pur.SupplierInvoice', N'PaymentCertificateId') IS NOT NULL ALTER TABLE pur.SupplierInvoice DROP COLUMN PaymentCertificateId;
GO
-- RLS predicates of the new tables belong to the schema security policy (V004; SQL 2016+ native RLS – on a SQL 2014 database the
-- emulated policy has no predicate objects and this statement is skipped): remove them before dropping the tables.
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_pur')
    EXEC(N'ALTER SECURITY POLICY sec.[rls_pur]
    DROP FILTER PREDICATE ON [pur].[ContractorContract],
    DROP BLOCK PREDICATE ON [pur].[ContractorContract] AFTER INSERT,
    DROP BLOCK PREDICATE ON [pur].[ContractorContract] AFTER UPDATE,
    DROP FILTER PREDICATE ON [pur].[VariationOrder],
    DROP BLOCK PREDICATE ON [pur].[VariationOrder] AFTER INSERT,
    DROP BLOCK PREDICATE ON [pur].[VariationOrder] AFTER UPDATE,
    DROP FILTER PREDICATE ON [pur].[ContractorContractLine],
    DROP BLOCK PREDICATE ON [pur].[ContractorContractLine] AFTER INSERT,
    DROP BLOCK PREDICATE ON [pur].[ContractorContractLine] AFTER UPDATE,
    DROP FILTER PREDICATE ON [pur].[VariationOrderLine],
    DROP BLOCK PREDICATE ON [pur].[VariationOrderLine] AFTER INSERT,
    DROP BLOCK PREDICATE ON [pur].[VariationOrderLine] AFTER UPDATE,
    DROP FILTER PREDICATE ON [pur].[WorkAcceptance],
    DROP BLOCK PREDICATE ON [pur].[WorkAcceptance] AFTER INSERT,
    DROP BLOCK PREDICATE ON [pur].[WorkAcceptance] AFTER UPDATE,
    DROP FILTER PREDICATE ON [pur].[WorkAcceptanceLine],
    DROP BLOCK PREDICATE ON [pur].[WorkAcceptanceLine] AFTER INSERT,
    DROP BLOCK PREDICATE ON [pur].[WorkAcceptanceLine] AFTER UPDATE,
    DROP FILTER PREDICATE ON [pur].[PaymentCertificate],
    DROP BLOCK PREDICATE ON [pur].[PaymentCertificate] AFTER INSERT,
    DROP BLOCK PREDICATE ON [pur].[PaymentCertificate] AFTER UPDATE');
GO
-- The tables, in dependency order:
IF OBJECT_ID(N'pur.PaymentCertificate', N'U') IS NOT NULL DROP TABLE pur.PaymentCertificate;
IF OBJECT_ID(N'pur.WorkAcceptanceLine', N'U') IS NOT NULL DROP TABLE pur.WorkAcceptanceLine;
IF OBJECT_ID(N'pur.WorkAcceptance', N'U') IS NOT NULL DROP TABLE pur.WorkAcceptance;
IF OBJECT_ID(N'pur.VariationOrderLine', N'U') IS NOT NULL DROP TABLE pur.VariationOrderLine;
IF OBJECT_ID(N'pur.ContractorContractLine', N'U') IS NOT NULL DROP TABLE pur.ContractorContractLine;
IF OBJECT_ID(N'pur.VariationOrder', N'U') IS NOT NULL DROP TABLE pur.VariationOrder;
IF OBJECT_ID(N'pur.ContractorContract', N'U') IS NOT NULL DROP TABLE pur.ContractorContract;
GO
