-- =============================================================================
-- LANDBASE – V125 Land & investment slice 1 (land, ivm) (hand-written; design: 01 §3 M03; ADR-035)
-- Land parcels whose legal data is verified by a second person against the certificate; investment cases with figures typed from the
-- feasibility study, approved through workflow INVESTMENT_CASE by someone other than the author.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::land TO landbase_runtime;
GRANT SELECT, INSERT, UPDATE ON SCHEMA::ivm TO landbase_runtime;
GRANT DELETE ON OBJECT::ivm.CaseParcel TO landbase_runtime; -- draft links are replaced as a whole (trigger refuses it after DRAFT)
GO
DENY DELETE ON OBJECT::land.Parcel TO landbase_runtime;
DENY DELETE ON OBJECT::ivm.InvestmentCase TO landbase_runtime;
DENY UPDATE ON OBJECT::land.Parcel (TenantId, LegalEntityId, ParcelCode, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::ivm.InvestmentCase (TenantId, LegalEntityId, CaseNo, CreatedAt, CreatedBy) TO landbase_runtime;
GO

-- Verified legal data does not change silently: while VERIFIED, any change of the legal fields must also leave VERIFIED (back to UNVERIFIED).
CREATE OR ALTER TRIGGER land.TR_Parcel_Write ON land.Parcel AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.LegalStatus <> 'UNVERIFIED')
                  OR (d.Id IS NOT NULL AND d.LegalStatus = 'VERIFIED' AND i.LegalStatus = 'VERIFIED'
                      AND (i.AreaM2 <> d.AreaM2 OR i.LandUsePurpose <> d.LandUsePurpose OR ISNULL(i.CertificateNo, '') <> ISNULL(d.CertificateNo, '')
                           OR ISNULL(i.CertificateDocumentId, 0) <> ISNULL(d.CertificateDocumentId, 0) OR ISNULL(i.UseTerm, '') <> ISNULL(d.UseTerm, '')
                           OR ISNULL(i.MapSheetNo, '') <> ISNULL(d.MapSheetNo, '') OR ISNULL(i.ParcelNo, '') <> ISNULL(d.ParcelNo, ''))))
        THROW 51200, 'LAND_PARCEL_VERIFIED: verified legal data changes only together with a new verification.', 1;
END;
GO

-- DRAFT → PENDING_APPROVAL | CANCELLED; PENDING_APPROVAL → APPROVED | DRAFT | CANCELLED; APPROVED / CANCELLED final; figures fixed once submitted.
CREATE OR ALTER TRIGGER ivm.TR_InvestmentCase_Write ON ivm.InvestmentCase AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'DRAFT')
                  OR (d.Id IS NOT NULL AND d.Status IN ('APPROVED', 'CANCELLED'))
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'DRAFT', 'CANCELLED'))))
                  OR (d.Id IS NOT NULL AND d.Status <> 'DRAFT' AND (i.TotalInvestment <> d.TotalInvestment OR i.ExpectedRevenue <> d.ExpectedRevenue
                      OR i.ExpectedProfit <> d.ExpectedProfit OR ISNULL(i.IrrPct, -1) <> ISNULL(d.IrrPct, -1) OR i.Title <> d.Title OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Id IS NOT NULL AND i.Status = 'APPROVED' AND i.ApprovedBy = i.CreatedBy))
        THROW 51201, 'IVM_CASE_TRANSITION: invalid investment case change.', 1;
END;
GO

CREATE OR ALTER TRIGGER ivm.TR_CaseParcel_Write ON ivm.CaseParcel AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT CaseId FROM inserted UNION SELECT CaseId FROM deleted) x
               JOIN ivm.InvestmentCase c ON c.Id = x.CaseId WHERE c.Status <> 'DRAFT')
        THROW 51202, 'IVM_CASE_PARCEL: parcels change only while the case is a draft.', 1;
END;
GO

IF OBJECT_ID(N'ivm.DocNo', N'SO') IS NULL CREATE SEQUENCE ivm.DocNo AS bigint START WITH 1 INCREMENT BY 1;
GO
GRANT UPDATE ON OBJECT::ivm.DocNo TO landbase_runtime;
GO
