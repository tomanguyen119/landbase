-- =============================================================================
-- LANDBASE – V131 HR organisation slice 1 (hr) (hand-written; design: 01 §3 M02; ADR-074)
-- Departments per legal entity (tree, head), positions catalogue, employee profile 1–1 with an internal user (department, position, direct
-- manager). Source of the workflow approver types DEPARTMENT_HEAD / DIRECT_MANAGER. No payroll, salary, insurance, tax or personal ID data.
-- Nothing is deleted: departments / positions are deactivated, employees are marked LEFT.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::hr TO landbase_runtime;
GO
DENY DELETE ON OBJECT::hr.Department TO landbase_runtime;
DENY DELETE ON OBJECT::hr.Position TO landbase_runtime;
DENY DELETE ON OBJECT::hr.EmployeeProfile TO landbase_runtime;
DENY UPDATE ON OBJECT::hr.Department (TenantId, LegalEntityId, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::hr.Position (TenantId, PositionCode, CreatedAt, CreatedBy) TO landbase_runtime;
DENY UPDATE ON OBJECT::hr.EmployeeProfile (TenantId, UserId, CreatedAt, CreatedBy) TO landbase_runtime;
GO

-- A parent department belongs to the same tenant and legal entity (the service also refuses cycles; the CHECK refuses the self-parent).
CREATE OR ALTER TRIGGER hr.TR_Department_Parent ON hr.Department AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN hr.Department p ON p.Id = i.ParentDepartmentId
               WHERE p.TenantId <> i.TenantId OR p.LegalEntityId <> i.LegalEntityId)
        THROW 51740, 'HR_DEPARTMENT_PARENT: parent department of another legal entity.', 1;
END;
GO
