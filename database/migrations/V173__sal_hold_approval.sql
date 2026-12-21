-- =============================================================================
-- LANDBASE – V173 Hold approval (LD-001, gap G-B; hand-written)
-- SAL_HOLD_POLICY.requireApproval (optional, default false): when true the hold is placed and the unit locked at once, exactly as before, but the
-- hold waits for workflow SAL_HOLD (ApprovalStatus PENDING → APPROVED; rejected → hold RELEASED, unit AVAILABLE). A pending hold cannot be
-- converted into a deposit (service: SAL_HOLD_APPROVAL_PENDING; database: CK_sal_Hold_7).
-- The column and constraints come from the model (V002, regenerated) on a fresh database; the guarded blocks below bring a database created
-- from the previous baseline to the same definition. Additive and data-preserving: every existing hold reads NOT_REQUIRED (today's behaviour).
-- Rollback: database/rollback/V173__sal_hold_approval.rollback.sql
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'sal.Hold', N'ApprovalStatus') IS NULL
    ALTER TABLE sal.Hold ADD ApprovalStatus nvarchar(30) NOT NULL CONSTRAINT DF_sal_Hold_ApprovalStatus DEFAULT ('NOT_REQUIRED');
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_Hold_ApprovalStatus' AND parent_object_id = OBJECT_ID(N'sal.Hold'))
    ALTER TABLE sal.Hold ADD CONSTRAINT CK_sal_Hold_ApprovalStatus
        CHECK ([ApprovalStatus] IN (N'NOT_REQUIRED', N'PENDING', N'APPROVED', N'REJECTED', N'WITHDRAWN'));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_sal_Hold_7' AND parent_object_id = OBJECT_ID(N'sal.Hold'))
    ALTER TABLE sal.Hold ADD CONSTRAINT CK_sal_Hold_7 CHECK (Status <> 'CONVERTED' OR ApprovalStatus IN ('NOT_REQUIRED','APPROVED'));
GO
