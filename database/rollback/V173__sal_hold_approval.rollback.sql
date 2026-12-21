-- =============================================================================
-- LANDBASE – rollback of V173 (LD-001 hold approval). Run by the DBA with the migrator account, only after confirming with the business owner.
-- Data-preserving: refuses while any hold still waits for approval (approve / reject / release it first) or while any hold carries an approval
-- decision (the decision is business evidence – export it before dropping the column). Afterwards regenerate the baseline from a model without
-- sal.Hold.ApprovalStatus and set requireApproval back to false (or remove it) in every SAL_HOLD_POLICY version.
-- =============================================================================
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sal.Hold WHERE ApprovalStatus = 'PENDING')
    THROW 51173, 'V173 rollback refused: holds are waiting for approval (workflow SAL_HOLD). Decide or release them first.', 1;
IF EXISTS (SELECT 1 FROM sal.Hold WHERE ApprovalStatus <> 'NOT_REQUIRED')
    THROW 51173, 'V173 rollback refused: holds carry approval decisions. Export sal.Hold (Id, ApprovalStatus) first, then delete this check.', 1;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_Hold_7' AND parent_object_id = OBJECT_ID(N'sal.Hold'))
    ALTER TABLE sal.Hold DROP CONSTRAINT CK_sal_Hold_7;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_Hold_ApprovalStatus' AND parent_object_id = OBJECT_ID(N'sal.Hold'))
    ALTER TABLE sal.Hold DROP CONSTRAINT CK_sal_Hold_ApprovalStatus;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_sal_Hold_ApprovalStatus' AND parent_object_id = OBJECT_ID(N'sal.Hold'))
    ALTER TABLE sal.Hold DROP CONSTRAINT DF_sal_Hold_ApprovalStatus;
IF COL_LENGTH(N'sal.Hold', N'ApprovalStatus') IS NOT NULL
    ALTER TABLE sal.Hold DROP COLUMN ApprovalStatus;
COMMIT;
GO

DELETE FROM dbo.SchemaVersion WHERE Version = 173;   -- lets the migrator apply V173 again later
GO
