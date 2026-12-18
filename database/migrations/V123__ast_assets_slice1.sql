-- =============================================================================
-- LANDBASE – V123 Assets slice 1 (ast) (hand-written; design: 01 §3 M16; ADR-033)
-- Asset register of a legal entity; custodian / location / project changes are logged (append-only movements); disposal is requested and
-- approved through workflow ASSET_DISPOSAL by someone other than the requester. No depreciation yet (BQ-144); cost fixed at registration (BQ-145).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::ast TO landbase_runtime;
GO
DENY DELETE ON OBJECT::ast.Asset TO landbase_runtime;
DENY DELETE ON OBJECT::ast.AssetMovement TO landbase_runtime;
DENY UPDATE ON OBJECT::ast.AssetMovement TO landbase_runtime;
DENY UPDATE ON OBJECT::ast.Asset (TenantId, LegalEntityId, AssetCode, AcquisitionDate, AcquisitionCost, PurchaseOrderId, CreatedAt, CreatedBy) TO landbase_runtime;
GO

-- ACTIVE → PENDING_DISPOSAL → DISPOSED | ACTIVE. Nothing changes once DISPOSED; while pending only the status moves. The approver is not the requester.
CREATE OR ALTER TRIGGER ast.TR_Asset_Write ON ast.Asset AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id = i.Id
               WHERE (d.Id IS NULL AND i.Status <> 'ACTIVE')
                  OR (d.Id IS NOT NULL AND d.Status = 'DISPOSED')
                  OR (d.Id IS NOT NULL AND i.Status <> d.Status
                      AND NOT ((d.Status = 'ACTIVE' AND i.Status = 'PENDING_DISPOSAL')
                            OR (d.Status = 'PENDING_DISPOSAL' AND i.Status IN ('DISPOSED', 'ACTIVE'))))
                  OR (d.Id IS NOT NULL AND d.Status = 'PENDING_DISPOSAL'
                      AND (ISNULL(i.Location, '') <> ISNULL(d.Location, '') OR ISNULL(i.CustodianUserId, 0) <> ISNULL(d.CustodianUserId, 0)
                           OR ISNULL(i.ProjectId, 0) <> ISNULL(d.ProjectId, 0) OR i.AssetName <> d.AssetName OR i.IsDeleted <> d.IsDeleted))
                  OR (d.Id IS NOT NULL AND i.Status = 'DISPOSED' AND i.DisposedBy = i.DisposalRequestedBy))
        THROW 51180, 'AST_ASSET_TRANSITION: invalid asset change.', 1;
END;
GO
