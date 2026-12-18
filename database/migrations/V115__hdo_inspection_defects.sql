-- =============================================================================
-- LANDBASE – V115 Handover slice 2 (hdo) (hand-written; design: 10 §7.2, §8.1, §8.4, §8.5; ADR-023)
-- Checklists and inspections, defects (punch list) with four-eyes verification, photos, and "handed over with defects":
--   * an inspection's results change only while it is in progress; a completed inspection is final;
--   * a defect moves along its own state machine; the verifier is never the last fixer; closed / cancelled defects are final;
--   * a unit is not put to minutes, nor handed over, while a blocking defect of the attempt is open; HANDED_OVER needs every defect of the
--     attempt closed, HANDED_OVER_WITH_DEFECTS needs at least one open and none blocking;
--   * the property's open-defect counter is changed only by prop.usp_AdjustOpenDefectCount (never below zero).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY DELETE ON OBJECT::hdo.DefectCategory TO landbase_runtime;
DENY DELETE ON OBJECT::hdo.ChecklistTemplate TO landbase_runtime;
GRANT DELETE ON OBJECT::hdo.ChecklistTemplateItem TO landbase_runtime;   -- items of a draft only (trigger below)
DENY DELETE ON OBJECT::hdo.Inspection TO landbase_runtime;
DENY DELETE ON OBJECT::hdo.InspectionResult TO landbase_runtime;
DENY DELETE ON OBJECT::hdo.Defect TO landbase_runtime;
DENY DELETE, UPDATE ON OBJECT::hdo.DefectAction TO landbase_runtime;
DENY DELETE, UPDATE ON OBJECT::hdo.Photo TO landbase_runtime;
DENY UPDATE ON OBJECT::hdo.DefectCategory (TenantId, CategoryCode, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::hdo.ChecklistTemplate (TenantId, TemplateCode, VersionNo, Purpose, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::hdo.ChecklistTemplateItem (TenantId, TemplateId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::hdo.Inspection (TenantId, LegalEntityId, InspectionNo, ItemId, PropertyId, TemplateId, InspectionKind, InspectorUserId,
    CustomerPresent, StartedAt, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::hdo.InspectionResult (TenantId, InspectionId, TemplateItemId, CreatedAt, CreatedBy) TO landbase_runtime;
-- What a defect is, where it is and whether it blocks the handover are fixed when it is recorded (a wrong record is cancelled by a second person).
DENY UPDATE ON OBJECT::hdo.Defect (TenantId, LegalEntityId, DefectNo, PropertyId, ProjectId, ItemId, Source, InspectionId, InspectionResultId,
    LocationArea, LocationDetail, CategoryCode, Description, Severity, BlocksHandover, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::hdo.HandoverMinutes (OutstandingDefectIdsJson, RemediationCommitment) TO landbase_runtime;
GO

IF OBJECT_ID(N'hdo.InspectionNo', N'SO') IS NULL CREATE SEQUENCE hdo.InspectionNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
IF OBJECT_ID(N'hdo.DefectNo', N'SO') IS NULL CREATE SEQUENCE hdo.DefectNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 50;
GO
GRANT UPDATE ON OBJECT::hdo.InspectionNo TO landbase_runtime;
GRANT UPDATE ON OBJECT::hdo.DefectNo TO landbase_runtime;
GO

-- Checklist template: DRAFT → ACTIVE → RETIRED (RETIRED final); its items are written only while it is a draft.
CREATE OR ALTER TRIGGER hdo.TR_ChecklistTemplate_Transition ON hdo.ChecklistTemplate AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status AND NOT ((d.Status = 'DRAFT' AND i.Status = 'ACTIVE') OR (d.Status = 'ACTIVE' AND i.Status = 'RETIRED')))
                  OR (d.Status <> 'DRAFT' AND (i.TemplateName <> d.TemplateName OR ISNULL(i.ProjectId, -1) <> ISNULL(d.ProjectId, -1)
                                               OR ISNULL(i.ActivatedBy, -1) <> ISNULL(d.ActivatedBy, -1))))
        THROW 51118, 'HDO_TEMPLATE_TRANSITION: an active checklist template is immutable.', 1;
END;
GO
CREATE OR ALTER TRIGGER hdo.TR_ChecklistTemplateItem_Write ON hdo.ChecklistTemplateItem AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT TemplateId FROM inserted UNION ALL SELECT TemplateId FROM deleted) x JOIN hdo.ChecklistTemplate t ON t.Id = x.TemplateId
               WHERE t.Status <> 'DRAFT')
        THROW 51118, 'HDO_TEMPLATE_TRANSITION: items are written only while the template is a draft.', 1;
END;
GO

-- Inspection: IN_PROGRESS → COMPLETED | CANCELLED, both final; results are written only while it is in progress.
CREATE OR ALTER TRIGGER hdo.TR_Inspection_Transition ON hdo.Inspection AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status AND NOT (d.Status = 'IN_PROGRESS' AND i.Status IN ('COMPLETED', 'CANCELLED')))
                  OR (d.Status <> 'IN_PROGRESS' AND (ISNULL(i.Outcome, N'') <> ISNULL(d.Outcome, N'') OR ISNULL(i.CompletedAt, '19000101') <> ISNULL(d.CompletedAt, '19000101')
                                                     OR ISNULL(i.Note, N'') <> ISNULL(d.Note, N''))))
        THROW 51117, 'HDO_INSPECTION_TRANSITION: a completed or cancelled inspection is final.', 1;
END;
GO
CREATE OR ALTER TRIGGER hdo.TR_InspectionResult_Write ON hdo.InspectionResult AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted r JOIN hdo.Inspection i ON i.Id = r.InspectionId WHERE i.Status <> 'IN_PROGRESS')
        THROW 51117, 'HDO_INSPECTION_TRANSITION: results are written only while the inspection is in progress.', 1;
    -- A result that raised a defect keeps it.
    IF EXISTS (SELECT 1 FROM inserted r JOIN deleted d ON d.Id = r.Id WHERE d.DefectId IS NOT NULL AND (ISNULL(r.DefectId, -1) <> d.DefectId OR r.Result <> d.Result))
        THROW 51117, 'HDO_INSPECTION_TRANSITION: a result that raised a defect is not changed.', 1;
END;
GO

-- Defect (10 §8.4): NEW → ASSIGNED → IN_PROGRESS → AWAITING_VERIFICATION → DONE → CLOSED, with FAILED_VERIFICATION → IN_PROGRESS, ON_HOLD and
-- CANCELLED (a record made by mistake, before work starts). CLOSED and CANCELLED are final; the verification is never by the last fixer (CHECK).
CREATE OR ALTER TRIGGER hdo.TR_Defect_Transition ON hdo.Defect AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status IN ('NEW', 'ASSIGNED') AND i.Status IN ('ASSIGNED', 'CANCELLED'))
                            OR (d.Status = 'ASSIGNED' AND i.Status IN ('IN_PROGRESS', 'ON_HOLD'))
                            OR (d.Status = 'IN_PROGRESS' AND i.Status IN ('AWAITING_VERIFICATION', 'ON_HOLD'))
                            OR (d.Status = 'AWAITING_VERIFICATION' AND i.Status IN ('DONE', 'FAILED_VERIFICATION'))
                            OR (d.Status = 'FAILED_VERIFICATION' AND i.Status = 'IN_PROGRESS')
                            OR (d.Status = 'ON_HOLD' AND i.Status IN ('ASSIGNED', 'CANCELLED'))
                            OR (d.Status = 'DONE' AND i.Status = 'CLOSED')))
                  OR (d.Status IN ('CLOSED', 'CANCELLED') AND (i.Status <> d.Status OR ISNULL(i.CloseNote, N'') <> ISNULL(d.CloseNote, N'')
                                                               OR ISNULL(i.ClosedAt, '19000101') <> ISNULL(d.ClosedAt, '19000101'))))
        THROW 51116, 'HDO_DEFECT_TRANSITION: invalid defect transition.', 1;
END;
GO

-- Item (10 §8.1), replacing the V114 trigger: adds INSPECTING → POSTPONED (blocking defect found with the customer, 10 §8.7),
-- MINUTES_DRAFTING → HANDED_OVER_WITH_DEFECTS and HANDED_OVER_WITH_DEFECTS → HANDED_OVER (every defect of the attempt closed).
CREATE OR ALTER TRIGGER hdo.TR_HandoverItem_Transition ON hdo.HandoverItem AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND NOT ((d.Status = 'PENDING_ELIGIBILITY' AND i.Status IN ('ELIGIBLE', 'NOT_ELIGIBLE'))
                       OR (d.Status = 'NOT_ELIGIBLE' AND i.Status IN ('ELIGIBLE', 'PENDING_ELIGIBILITY'))
                       OR (d.Status = 'ELIGIBLE' AND i.Status IN ('AWAITING_REGISTRATION', 'SCHEDULED', 'POSTPONED'))
                       OR (d.Status = 'AWAITING_REGISTRATION' AND i.Status = 'SCHEDULED')
                       OR (d.Status = 'SCHEDULED' AND i.Status IN ('NOTIFIED', 'APPOINTMENT_CANCELLED', 'POSTPONED'))
                       OR (d.Status = 'NOTIFIED' AND i.Status IN ('INSPECTING', 'APPOINTMENT_CANCELLED', 'POSTPONED'))
                       OR (d.Status = 'INSPECTING' AND i.Status IN ('MINUTES_DRAFTING', 'REFUSED', 'POSTPONED'))
                       OR (d.Status = 'MINUTES_DRAFTING' AND i.Status IN ('HANDED_OVER', 'HANDED_OVER_WITH_DEFECTS', 'REFUSED'))
                       OR (d.Status = 'HANDED_OVER_WITH_DEFECTS' AND i.Status = 'HANDED_OVER')
                       OR (d.Status IN ('REFUSED', 'POSTPONED') AND i.Status = 'PENDING_ELIGIBILITY')
                       OR (d.Status = 'APPOINTMENT_CANCELLED' AND i.Status = 'AWAITING_REGISTRATION')))
        THROW 51111, 'HDO_ITEM_TRANSITION: invalid handover item transition.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status AND i.Status IN ('ELIGIBLE', 'HANDED_OVER', 'HANDED_OVER_WITH_DEFECTS')
                 AND NOT EXISTS (SELECT 1 FROM hdo.EligibilityCheck c
                                 WHERE c.Id = i.LatestEligibilityCheckId AND c.ItemId = i.Id AND c.Status = 'CONFIRMED' AND c.Outcome = 'PASS'))
        THROW 51112, 'HDO_NOT_ELIGIBLE: a confirmed PASS eligibility check is required.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status AND i.Status IN ('HANDED_OVER', 'HANDED_OVER_WITH_DEFECTS')
                 AND (NOT EXISTS (SELECT 1 FROM hdo.HandoverMinutes m WHERE m.ItemId = i.Id AND m.Status = 'SIGNED' AND m.IsDeleted = 0)
                      OR i.CompletedBy IN (SELECT m.CreatedBy FROM hdo.HandoverMinutes m WHERE m.ItemId = i.Id AND m.Status = 'SIGNED')))
        THROW 51113, 'HDO_MINUTES_REQUIRED: signed minutes recorded by someone else are required to complete a handover.', 1;
    -- Defects of the attempt: no blocking one open when going to minutes or handing over; HANDED_OVER only with none open;
    -- HANDED_OVER_WITH_DEFECTS only with at least one open.
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status AND i.Status IN ('MINUTES_DRAFTING', 'HANDED_OVER', 'HANDED_OVER_WITH_DEFECTS')
                 AND EXISTS (SELECT 1 FROM hdo.Defect x WHERE x.ItemId = i.Id AND x.IsDeleted = 0 AND x.BlocksHandover = 1
                                                         AND x.Status NOT IN ('CLOSED', 'CANCELLED')))
        THROW 51119, 'HDO_BLOCKING_DEFECTS: a blocking defect of the handover is still open.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE i.Status <> d.Status
                 AND ((i.Status = 'HANDED_OVER' AND EXISTS (SELECT 1 FROM hdo.Defect x WHERE x.ItemId = i.Id AND x.IsDeleted = 0
                                                                                     AND x.Status NOT IN ('CLOSED', 'CANCELLED')))
                   OR (i.Status = 'HANDED_OVER_WITH_DEFECTS' AND NOT EXISTS (SELECT 1 FROM hdo.Defect x WHERE x.ItemId = i.Id AND x.IsDeleted = 0
                                                                                     AND x.Status NOT IN ('CLOSED', 'CANCELLED')))))
        THROW 51119, 'HDO_OPEN_DEFECTS: handed over requires every defect closed; handed over with defects requires an open one.', 1;
    -- A completed handover is final; its date and completer never change, also after the remaining defects are closed.
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE d.Status IN ('HANDED_OVER', 'HANDED_OVER_WITH_DEFECTS')
                 AND ((d.Status = 'HANDED_OVER' AND i.Status <> d.Status) OR i.ActualHandoverAt <> d.ActualHandoverAt OR i.CompletedBy <> d.CompletedBy))
        THROW 51111, 'HDO_ITEM_TRANSITION: a completed handover is final.', 1;
END;
GO

-- Minutes of a handover with defects (V114 trigger extended): not voided after completion, with or without defects.
CREATE OR ALTER TRIGGER hdo.TR_HandoverMinutes_Transition ON hdo.HandoverMinutes AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status AND NOT (d.Status = 'SIGNED' AND i.Status = 'VOIDED'))
                  OR (d.Status = 'VOIDED' AND (ISNULL(i.VoidReason, N'') <> ISNULL(d.VoidReason, N'') OR ISNULL(i.VoidedBy, -1) <> ISNULL(d.VoidedBy, -1))))
        THROW 51115, 'HDO_MINUTES_TRANSITION: signed minutes are only voided.', 1;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id JOIN hdo.HandoverItem h ON h.Id = i.ItemId
               WHERE i.Status <> d.Status AND h.Status IN ('HANDED_OVER', 'HANDED_OVER_WITH_DEFECTS'))
        THROW 51115, 'HDO_MINUTES_TRANSITION: the minutes of a completed handover are not voided.', 1;
END;
GO

-- prop: the open-defect counter (10 §2.3 – a derived counter, not a status) is moved only here, by the handover module's defect commands.
CREATE OR ALTER PROCEDURE prop.usp_AdjustOpenDefectCount @PropertyId bigint, @Delta int, @UserId bigint = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Delta NOT IN (-1, 1) THROW 51039, 'PROP_COUNTER: the open-defect counter moves by one.', 1;
    UPDATE prop.Property SET OpenDefectCount = OpenDefectCount + @Delta, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE Id = @PropertyId AND IsDeleted = 0 AND OpenDefectCount + @Delta >= 0;
    IF @@ROWCOUNT <> 1 THROW 51039, 'PROP_COUNTER: unknown property or counter below zero.', 1;
    SELECT OpenDefectCount FROM prop.Property WHERE Id = @PropertyId;
END;
GO
GRANT EXECUTE ON OBJECT::prop.usp_AdjustOpenDefectCount TO landbase_runtime;
GO
