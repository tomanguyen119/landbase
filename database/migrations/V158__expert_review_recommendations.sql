-- =============================================================================
-- LANDBASE – V158 Recommendations of the real-estate expert review (hand-written; ADR-094: BQ-187, BQ-197–BQ-204)
-- Columns come from the model (V002): core.FormulaVersion.ExpireReason, ctr.PaymentMethodChange.SignedPreviewJson,
-- core.AdminUnitImport.CountCheckJson, core.AdminUnitRelease.CountCheckJson; sal.Quotation CHECKs allow a surcharge (negative discount)
-- only for a quotation priced by a formula (BQ-198, tenant setting PROP_PRICE_FORMULA_SETTINGS, default off).
-- Guards below the application:
--   * core.FormulaVersion: the retirement reason is written while the version is confirmed (APPROVED), never after it expired (BQ-202);
--   * ctr.PaymentMethodChange: the schedule re-split at signing (SignedPreviewJson, BQ-201) is written once, by APPROVED → SIGNED;
--   * core.AdminUnitImport.CountCheckJson: computed at the preview, never updated; the release copies it in core.usp_AdminUnit_ApplyImport (BQ-204).
-- Every other rule of V154–V157 is unchanged (the objects below are re-created with one condition added).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY UPDATE ON OBJECT::core.AdminUnitImport (CountCheckJson) TO landbase_runtime;
GO

-- ------------------------------------------------------------------------------------------------ formula versions: retirement reason
CREATE OR ALTER TRIGGER core.TR_FormulaVersion_Guard ON core.FormulaVersion AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'DRAFT' AND i.Status IN ('PENDING', 'APPROVED'))
                       OR (d.Status = 'PENDING' AND i.Status IN ('DRAFT', 'APPROVED'))
                       OR (d.Status = 'APPROVED' AND i.Status = 'EXPIRED')))
        THROW 51910, 'FORMULA_VERSION_TRANSITION: invalid formula version status change.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status <> 'DRAFT'
                 AND (i.Expression <> d.Expression OR ISNULL(i.ConditionExpression, N'') <> ISNULL(d.ConditionExpression, N'')
                   OR ISNULL(i.ScopeLegalEntityId, -1) <> ISNULL(d.ScopeLegalEntityId, -1) OR ISNULL(i.ScopeProjectId, -1) <> ISNULL(d.ScopeProjectId, -1)
                   OR i.EffectiveFrom <> d.EffectiveFrom OR ISNULL(i.ResultDecimals, -99) <> ISNULL(d.ResultDecimals, -99)
                   OR i.RoundingMode <> d.RoundingMode OR ISNULL(i.LegalBasis, N'') <> ISNULL(d.LegalBasis, N'')
                   OR ISNULL(i.VariablesJson, N'') <> ISNULL(d.VariablesJson, N'') OR ISNULL(i.ReferencesJson, N'') <> ISNULL(d.ReferencesJson, N'')
                   OR i.IsDeleted <> d.IsDeleted
                   OR (d.ApprovedBy IS NOT NULL AND ISNULL(i.ApprovedBy, -1) <> d.ApprovedBy)
                   OR (d.Status = 'PENDING' AND ISNULL(i.EffectiveTo, '99991231') <> ISNULL(d.EffectiveTo, '99991231'))
                   OR (d.Status IN ('APPROVED', 'EXPIRED') AND ISNULL(i.EffectiveTo, '99991231') > ISNULL(d.EffectiveTo, '99991231'))
                   -- ADR-094 (BQ-202): the retirement reason is written while the version is confirmed, never changed after it expired
                   OR (ISNULL(i.ExpireReason, N'') <> ISNULL(d.ExpireReason, N'') AND d.Status <> 'APPROVED')))
        THROW 51911, 'FORMULA_VERSION_IMMUTABLE: a confirmed formula version cannot be changed; create a new version.', 1;
END;
GO

-- ------------------------------------------------------------------------------------------------ change request: re-split at signing, once
CREATE OR ALTER TRIGGER ctr.TR_PaymentMethodChange_Transition ON ctr.PaymentMethodChange AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status AND NOT ((d.Status = 'PENDING_APPROVAL' AND i.Status IN ('APPROVED', 'REJECTED', 'WITHDRAWN'))
                                                 OR (d.Status = 'APPROVED' AND d.Phase = 'AFTER_SIGNING' AND d.SignedDate IS NULL
                                                     AND i.Status IN ('SIGNED', 'WITHDRAWN'))))
                  -- signing data: written once, by APPROVED → SIGNED
                  OR ((ISNULL(i.SignedDate, '19000101') <> ISNULL(d.SignedDate, '19000101') OR ISNULL(i.SignedBy, 0) <> ISNULL(d.SignedBy, 0)
                       OR ISNULL(i.SignedAt, '19000101') <> ISNULL(d.SignedAt, '19000101'))
                      AND NOT (d.Status = 'APPROVED' AND i.Status = 'SIGNED'))
                  OR (d.Status <> 'PENDING_APPROVAL'
                      AND (i.IsDeleted <> d.IsDeleted OR ISNULL(i.ApprovedBy, 0) <> ISNULL(d.ApprovedBy, 0)
                        OR ISNULL(i.NewQuotationId, 0) <> ISNULL(d.NewQuotationId, 0)
                        OR ((ISNULL(i.EffectiveDate, '19000101') <> ISNULL(d.EffectiveDate, '19000101')
                             OR ISNULL(i.NewScheduleId, 0) <> ISNULL(d.NewScheduleId, 0) OR ISNULL(i.ContractVersionNo, 0) <> ISNULL(d.ContractVersionNo, 0))
                            AND NOT (d.Status = 'APPROVED' AND i.Status = 'SIGNED' AND d.EffectiveDate IS NULL AND d.NewScheduleId IS NULL
                                     AND d.ContractVersionNo IS NULL))
                        OR (ISNULL(i.CloseReason, N'') <> ISNULL(d.CloseReason, N'') AND NOT (d.Status = 'APPROVED' AND i.Status = 'WITHDRAWN'))))
                  -- ADR-092: the formula snapshot is set once, while pending, and never changes afterwards
                  OR (ISNULL(i.FormulaSnapshotId, 0) <> ISNULL(d.FormulaSnapshotId, 0)
                      AND (d.FormulaSnapshotId IS NOT NULL OR d.Status <> 'PENDING_APPROVAL' OR i.FormulaCode IS NULL))
                  -- ADR-094 (BQ-201): the schedule re-split at signing is written once, by APPROVED → SIGNED
                  OR (ISNULL(CAST(i.SignedPreviewJson AS nvarchar(max)), N'') <> ISNULL(CAST(d.SignedPreviewJson AS nvarchar(max)), N'')
                      AND NOT (d.Status = 'APPROVED' AND i.Status = 'SIGNED' AND d.SignedPreviewJson IS NULL)))
        THROW 51154, 'CTR_PAYMENT_METHOD_CHANGE_TRANSITION: invalid payment method change transition.', 1;
END;
GO

-- ------------------------------------------------------------------------------------------------ admin units: count checks kept with the release
CREATE OR ALTER PROCEDURE core.usp_AdminUnit_ApplyImport @ImportId bigint, @UserId bigint, @ReleaseCode nvarchar(50)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @status nvarchar(20), @errors int, @base bigint, @eff date, @src nvarchar(200), @note nvarchar(2000), @prov int, @comm int, @changes int,
            @tenant bigint, @countCheck nvarchar(max);
    SELECT @status = Status, @errors = ErrorCount, @base = BaseReleaseId, @eff = EffectiveFrom, @src = SourceDocument, @note = Note,
           @prov = ProvinceCount, @comm = CommuneCount, @changes = AddedCount + ChangedCount + ClosedCount, @tenant = TenantId,
           @countCheck = CountCheckJson
    FROM core.AdminUnitImport WITH (UPDLOCK, ROWLOCK) WHERE Id = @ImportId AND IsDeleted = 0;
    IF @status IS NULL THROW 51570, 'ADMIN_UNIT_IMPORT_NOT_FOUND: import not found.', 1;
    IF @status <> 'PREVIEWED' THROW 51571, 'ADMIN_UNIT_IMPORT_NOT_PREVIEWED: the import was already committed or discarded.', 1;
    IF @errors > 0 THROW 51572, 'ADMIN_UNIT_IMPORT_HAS_ERRORS: an import with errors cannot be committed.', 1;
    DECLARE @latest bigint = (SELECT MAX(Id) FROM core.AdminUnitRelease WITH (UPDLOCK, HOLDLOCK));
    IF ISNULL(@latest, 0) <> ISNULL(@base, 0) THROW 51573, 'ADMIN_UNIT_IMPORT_STALE: another release was loaded after the preview.', 1;
    IF EXISTS (SELECT 1 FROM core.AdminUnit WHERE EffectiveFrom >= @eff)
        THROW 51574, 'ADMIN_UNIT_EFFECTIVE_DATE_NOT_AFTER: the effective date must be after every existing version.', 1;
    IF @changes = 0 THROW 51575, 'ADMIN_UNIT_IMPORT_NO_CHANGE: the file is identical to the units in force.', 1;

    INSERT core.AdminUnitRelease (ReleaseCode, SourceDocument, EffectiveFrom, Note, ProvinceCount, CommuneCount, ChangedUnitCount, LoadedVia,
        ImportTenantId, ImportId, ImportedBy, CountCheckJson)
    VALUES (@ReleaseCode, @src, @eff, @note, @prov, @comm, @changes, 'IMPORT', @tenant, @ImportId, @UserId, @countCheck);
    DECLARE @release bigint = CAST(SCOPE_IDENTITY() AS bigint);

    UPDATE u SET EffectiveTo = @eff, ClosedByReleaseId = @release
    FROM core.AdminUnit u
    JOIN core.AdminUnitImportRow r ON r.ImportId = @ImportId AND r.ChangeKind IN ('CHANGED', 'CLOSED') AND r.UnitLevel = u.UnitLevel AND r.UnitCode = u.UnitCode
    WHERE u.EffectiveTo IS NULL;

    INSERT core.AdminUnit (UnitLevel, UnitCode, UnitName, FullName, UnitType, ParentCode, EffectiveFrom, ReleaseId, SourceDocument)
    SELECT r.UnitLevel, r.UnitCode, r.UnitName, r.FullName, r.UnitType, r.ParentCode, @eff, @release, @src
    FROM core.AdminUnitImportRow r WHERE r.ImportId = @ImportId AND r.ChangeKind IN ('ADDED', 'CHANGED');

    UPDATE core.AdminUnitImport SET Status = 'COMMITTED', CommittedBy = @UserId, CommittedAt = SYSUTCDATETIME(), ReleaseId = @release,
        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE Id = @ImportId;
    SELECT @release AS ReleaseId;
END;
GO
