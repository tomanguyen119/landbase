-- =============================================================================
-- LANDBASE – V101 approved business rule versions are immutable (ADR-005, 02 §1.2)
-- Allowed on an APPROVED row, all business columns unchanged:
--   (a) Status APPROVED -> RETIRED;
--   (b) closing an open-ended version: EffectiveTo NULL -> a date (done by the service when the next version of the same scope is approved).
-- Any other change = a new version.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE OR ALTER TRIGGER core.TR_BusinessRuleVersion_Immutable ON core.BusinessRuleVersion
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (
        SELECT 1
        FROM inserted i
        JOIN deleted d ON d.Id = i.Id
        WHERE d.Status IN (N'APPROVED', N'RETIRED', N'REJECTED')
          AND NOT (
                d.Status = N'APPROVED'
            AND (   (i.Status = N'RETIRED' AND ISNULL(i.EffectiveTo, '9999-12-31') = ISNULL(d.EffectiveTo, '9999-12-31'))
                 OR (i.Status = N'APPROVED' AND d.EffectiveTo IS NULL AND i.EffectiveTo IS NOT NULL AND i.EffectiveTo >= i.EffectiveFrom))
            AND i.DefinitionId = d.DefinitionId
            AND ISNULL(i.ScopeLegalEntityId, -1) = ISNULL(d.ScopeLegalEntityId, -1)
            AND ISNULL(i.ScopeProjectId, -1) = ISNULL(d.ScopeProjectId, -1)
            AND ISNULL(i.ScopePropertyTypeId, -1) = ISNULL(d.ScopePropertyTypeId, -1)
            AND ISNULL(i.ScopeTransactionKind, N'') = ISNULL(d.ScopeTransactionKind, N'')
            AND i.ValueJson = d.ValueJson
            AND i.VersionNo = d.VersionNo
            AND i.EffectiveFrom = d.EffectiveFrom
            AND ISNULL(i.ApprovedBy, -1) = ISNULL(d.ApprovedBy, -1)
            AND i.IsDeleted = d.IsDeleted)
    )
        THROW 51001, N'RULE_VERSION_IMMUTABLE: phiên bản quy tắc đã duyệt/đóng không được sửa; hãy tạo phiên bản mới.', 1;
END
GO
