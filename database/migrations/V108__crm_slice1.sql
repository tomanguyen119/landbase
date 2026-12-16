-- =============================================================================
-- LANDBASE – V108 CRM slice 1 (crm): runtime grants, numbering sequences and guards
-- (hand-written; design: 02 §6, 03 §3.12, 05 §5, 06 §3.9; ADR-016)
-- Personal data is stored encrypted by the application (AES-256-GCM, keys only in the secret store) with a keyed hash for exact lookups;
-- the database never sees a key. The guards below keep ciphertexts, hashes and consent evidence from being rewritten.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::crm TO landbase_runtime;
GO

-- Nothing in CRM is physically deleted by the application: contact points are deactivated, consents withdrawn, leads closed.
DENY DELETE ON OBJECT::crm.Customer TO landbase_runtime;
DENY DELETE ON OBJECT::crm.CustomerIdentity TO landbase_runtime;
DENY DELETE ON OBJECT::crm.CustomerContactPoint TO landbase_runtime;
DENY DELETE ON OBJECT::crm.CustomerProjectLink TO landbase_runtime;
DENY DELETE ON OBJECT::crm.CustomerEntityLink TO landbase_runtime;
DENY DELETE ON OBJECT::crm.Consent TO landbase_runtime;
DENY DELETE ON OBJECT::crm.Lead TO landbase_runtime;
DENY DELETE ON OBJECT::crm.Opportunity TO landbase_runtime;
DENY DELETE ON OBJECT::crm.Activity TO landbase_runtime;
DENY DELETE ON OBJECT::crm.DuplicateCandidate TO landbase_runtime;
DENY DELETE ON OBJECT::crm.PiiReveal TO landbase_runtime;
GO

-- Values are written once: a correction is a new identity / contact point (the old one is deactivated), never an overwrite.
DENY UPDATE ON OBJECT::crm.CustomerIdentity (CustomerId, IdType, IdNumberEnc, IdNumberHash, IdNumberMasked, TenantId) TO landbase_runtime;
DENY UPDATE ON OBJECT::crm.CustomerContactPoint (CustomerId, Channel, ValueEnc, ValueHash, ValueMasked, TenantId) TO landbase_runtime;
DENY UPDATE ON OBJECT::crm.CustomerEntityLink TO landbase_runtime;
DENY UPDATE ON OBJECT::crm.CustomerProjectLink TO landbase_runtime;
-- Consent evidence is immutable; withdrawal sets WithdrawnAt/WithdrawnChannel once (trigger).
DENY UPDATE ON OBJECT::crm.Consent (CustomerId, PurposeCode, PolicyVersion, Granted, Channel, EvidenceDocumentId, GrantedAt, TenantId) TO landbase_runtime;
DENY UPDATE ON OBJECT::crm.PiiReveal TO landbase_runtime;
GO

-- Business numbers (gaps allowed; uniqueness is per tenant in the tables).
IF OBJECT_ID(N'crm.CustomerNo', N'SO') IS NULL CREATE SEQUENCE crm.CustomerNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
IF OBJECT_ID(N'crm.LeadNo', N'SO') IS NULL CREATE SEQUENCE crm.LeadNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
IF OBJECT_ID(N'crm.OpportunityNo', N'SO') IS NULL CREATE SEQUENCE crm.OpportunityNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
GO
GRANT UPDATE ON OBJECT::crm.CustomerNo TO landbase_runtime;
GRANT UPDATE ON OBJECT::crm.LeadNo TO landbase_runtime;
GRANT UPDATE ON OBJECT::crm.OpportunityNo TO landbase_runtime;
GO

CREATE OR ALTER TRIGGER crm.TR_Consent_WithdrawOnce ON crm.Consent AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.WithdrawnAt IS NOT NULL
                 AND (ISNULL(i.WithdrawnAt, '19000101') <> d.WithdrawnAt OR ISNULL(i.WithdrawnChannel, N'') <> ISNULL(d.WithdrawnChannel, N'')
                   OR i.IsDeleted <> d.IsDeleted))
        THROW 51070, 'CRM_CONSENT_WITHDRAWN: a withdrawn consent cannot change.', 1;
END;
GO

-- Lead state machine (03 §3.12). CONVERTED and DUPLICATE are final.
CREATE OR ALTER TRIGGER crm.TR_Lead_Transition ON crm.Lead AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'NEW' AND i.Status IN ('DUPLICATE', 'CONTACTING', 'LOST'))
                       OR (d.Status = 'CONTACTING' AND i.Status IN ('QUALIFIED', 'UNQUALIFIED', 'LOST'))
                       OR (d.Status = 'QUALIFIED' AND i.Status IN ('CONVERTED', 'LOST'))
                       OR (d.Status IN ('UNQUALIFIED', 'LOST') AND i.Status = 'CONTACTING')))
        THROW 51071, 'CRM_LEAD_TRANSITION: invalid lead transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status IN ('CONVERTED', 'DUPLICATE')
                 AND (ISNULL(i.CustomerId, 0) <> ISNULL(d.CustomerId, 0) OR ISNULL(i.DuplicateOfLeadId, 0) <> ISNULL(d.DuplicateOfLeadId, 0)
                   OR i.IsDeleted <> d.IsDeleted))
        THROW 51072, 'CRM_LEAD_CLOSED: a converted or duplicate lead cannot change.', 1;
END;
GO
