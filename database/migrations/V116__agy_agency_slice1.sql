-- =============================================================================
-- LANDBASE – V116 Agency slice 1 (agy) (hand-written; design: 05 §6.2, 03 §2.3; ADR-024)
-- Partners are activated by someone other than their author, distribution contracts are approved by someone other than their author and need
-- the signed contract file; commission terms are copied from the signed contract and frozen after submission (nothing is computed – BQ-33).
-- Allocations are revoked, never deleted; an exclusive allocation leaves no room for another contract on the same unit.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::agy TO landbase_runtime;
GO
DENY DELETE ON OBJECT::agy.AgencyPartner TO landbase_runtime;
DENY DELETE ON OBJECT::agy.AgencyContract TO landbase_runtime;
DENY DELETE ON OBJECT::agy.DistributionAllocation TO landbase_runtime;
DENY UPDATE ON OBJECT::agy.AgencyPartner (TenantId, PartnerCode, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::agy.AgencyContract (TenantId, LegalEntityId, ContractNo, PartnerId, ProjectId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::agy.DistributionAllocation (TenantId, ContractId, ProjectId, SubdivisionId, PropertyId, IsExclusive, ValidFrom, CreatedAt,
    CreatedBy) TO landbase_runtime;
GO

IF OBJECT_ID(N'agy.ContractNo', N'SO') IS NULL CREATE SEQUENCE agy.ContractNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 20;
GO
GRANT UPDATE ON OBJECT::agy.ContractNo TO landbase_runtime;
GO

-- Partner: DRAFT → ACTIVE ⇄ SUSPENDED → TERMINATED (final). The tax code does not change once the partner was activated.
CREATE OR ALTER TRIGGER agy.TR_AgencyPartner_Transition ON agy.AgencyPartner AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status = 'ACTIVE')
                            OR (d.Status = 'ACTIVE' AND i.Status IN ('SUSPENDED', 'TERMINATED'))
                            OR (d.Status = 'SUSPENDED' AND i.Status IN ('ACTIVE', 'TERMINATED'))))
                  OR (d.Status <> 'DRAFT' AND (i.TaxCode <> d.TaxCode OR ISNULL(i.ActivatedBy, 0) <> ISNULL(d.ActivatedBy, 0)))
                  OR (d.Status = 'TERMINATED' AND i.IsDeleted <> d.IsDeleted))
        THROW 51120, 'AGY_PARTNER_TRANSITION: invalid agency partner change.', 1;
END;
GO

-- Contract: DRAFT → PENDING_APPROVAL → ACTIVE (or back to DRAFT); ACTIVE ⇄ SUSPENDED; → EXPIRED / TERMINATED; DRAFT/PENDING → CANCELLED.
-- Terms, dates and the signed file are frozen once submitted; ACTIVE needs an ACTIVE partner.
CREATE OR ALTER TRIGGER agy.TR_AgencyContract_Transition ON agy.AgencyContract AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING_APPROVAL', 'CANCELLED'))
                            OR (d.Status = 'PENDING_APPROVAL' AND i.Status IN ('ACTIVE', 'DRAFT', 'CANCELLED'))
                            OR (d.Status = 'ACTIVE' AND i.Status IN ('SUSPENDED', 'EXPIRED', 'TERMINATED'))
                            OR (d.Status = 'SUSPENDED' AND i.Status IN ('ACTIVE', 'EXPIRED', 'TERMINATED'))))
                  OR (d.Status <> 'DRAFT' AND (i.CommissionTermsJson <> d.CommissionTermsJson OR i.ValidFrom <> d.ValidFrom OR i.ValidTo <> d.ValidTo
                      OR ISNULL(i.SignedDocumentId, 0) <> ISNULL(d.SignedDocumentId, 0) OR ISNULL(i.MaxActiveHolds, 0) <> ISNULL(d.MaxActiveHolds, 0)))
                  OR (d.Status IN ('ACTIVE', 'SUSPENDED', 'EXPIRED', 'TERMINATED') AND ISNULL(i.ApprovedBy, 0) <> ISNULL(d.ApprovedBy, 0)))
        THROW 51121, 'AGY_CONTRACT_TRANSITION: invalid distribution contract change.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status = 'ACTIVE' AND d.Status <> 'ACTIVE'
                 AND NOT EXISTS (SELECT 1 FROM agy.AgencyPartner p WHERE p.Id = i.PartnerId AND p.Status = 'ACTIVE'))
        THROW 51121, 'AGY_PARTNER_NOT_ACTIVE: the partner of an active distribution contract must be active.', 1;
END;
GO

-- Allocation: new rows only on a live contract of the same project; the only change is ACTIVE → REVOKED. A unit covered by an ACTIVE exclusive
-- allocation of one live contract is not covered by any other live contract (unit-level or subdivision-level, both directions).
CREATE OR ALTER TRIGGER agy.TR_DistributionAllocation_Write ON agy.DistributionAllocation AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND (i.Status <> 'ACTIVE' OR NOT EXISTS (
                         SELECT 1 FROM agy.AgencyContract c WHERE c.Id = i.ContractId AND c.ProjectId = i.ProjectId
                           AND c.Status IN ('DRAFT', 'PENDING_APPROVAL', 'ACTIVE', 'SUSPENDED') AND c.IsDeleted = 0)))
                  OR (d.Id IS NOT NULL AND d.Status = 'REVOKED'))
        THROW 51122, 'AGY_ALLOCATION_WRITE: allocations are added to a live contract of the project and only revoked.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN prop.Property p ON p.ProjectId = i.ProjectId AND p.IsDeleted = 0
                   AND (p.Id = i.PropertyId OR p.SubdivisionId = i.SubdivisionId)
               JOIN agy.AgencyContract ci ON ci.Id = i.ContractId
               JOIN agy.DistributionAllocation o ON o.Id <> i.Id AND o.ContractId <> i.ContractId AND o.Status = 'ACTIVE'
                   AND (o.PropertyId = p.Id OR o.SubdivisionId = p.SubdivisionId)
               JOIN agy.AgencyContract co ON co.Id = o.ContractId AND co.Status IN ('DRAFT', 'PENDING_APPROVAL', 'ACTIVE', 'SUSPENDED') AND co.IsDeleted = 0
               WHERE i.Status = 'ACTIVE' AND (i.IsExclusive = 1 OR o.IsExclusive = 1))
        THROW 51122, 'AGY_ALLOCATION_EXCLUSIVE: the unit is allocated exclusively to another distribution contract.', 1;
END;
GO
