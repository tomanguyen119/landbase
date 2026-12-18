-- =============================================================================
-- LANDBASE – V119 Customer service slice 1 (cs) (hand-written; design: 10 §7.4 (cs keeps tickets and customer channels), 03 §3; ADR-027)
-- A ticket follows NEW → ASSIGNED → IN_PROGRESS ⇄ WAITING_CUSTOMER → RESOLVED → CLOSED (customer confirmation recorded) or back to
-- IN_PROGRESS (reopen, counted); NEW / ASSIGNED → CANCELLED with a reason. What the ticket is about, its priority and its SLA deadlines are fixed
-- at creation. The activity log is append-only. A complaint about a unit moves the unit's open-complaint counter (prop, never below zero).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

GRANT SELECT, INSERT, UPDATE ON SCHEMA::cs TO landbase_runtime;
GO
DENY DELETE ON OBJECT::cs.Ticket TO landbase_runtime;
DENY DELETE, UPDATE ON OBJECT::cs.TicketActivity TO landbase_runtime;
DENY UPDATE ON OBJECT::cs.Ticket (TenantId, LegalEntityId, TicketNo, CustomerId, ProjectId, PropertyId, Category, Priority, Channel,
    FirstResponseDueAt, ResolutionDueAt, CreatedAt, CreatedBy) TO landbase_runtime;
GO

IF OBJECT_ID(N'cs.TicketNo', N'SO') IS NULL CREATE SEQUENCE cs.TicketNo AS bigint START WITH 1 INCREMENT BY 1 CACHE 20;
GO
GRANT UPDATE ON OBJECT::cs.TicketNo TO landbase_runtime;
GO

CREATE OR ALTER TRIGGER cs.TR_Ticket_Transition ON cs.Ticket AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
               WHERE (i.Status <> d.Status
                      AND NOT ((d.Status = 'NEW' AND i.Status IN ('ASSIGNED', 'CANCELLED'))
                            OR (d.Status = 'ASSIGNED' AND i.Status IN ('IN_PROGRESS', 'CANCELLED'))
                            OR (d.Status = 'IN_PROGRESS' AND i.Status IN ('WAITING_CUSTOMER', 'RESOLVED'))
                            OR (d.Status = 'WAITING_CUSTOMER' AND i.Status IN ('IN_PROGRESS', 'RESOLVED'))
                            OR (d.Status = 'RESOLVED' AND i.Status IN ('CLOSED', 'IN_PROGRESS'))))
                  OR (d.Status = 'RESOLVED' AND i.Status = 'IN_PROGRESS' AND i.ReopenCount <> d.ReopenCount + 1)
                  OR (NOT (d.Status = 'RESOLVED' AND i.Status = 'IN_PROGRESS') AND i.ReopenCount <> d.ReopenCount)
                  OR (d.FirstRespondedAt IS NOT NULL AND (i.FirstRespondedAt IS NULL OR i.FirstRespondedAt <> d.FirstRespondedAt))
                  OR (d.Status IN ('CLOSED', 'CANCELLED') AND (i.IsDeleted <> d.IsDeleted OR ISNULL(i.CustomerRating, 0) <> ISNULL(d.CustomerRating, 0)
                      OR ISNULL(i.AssignedUserId, 0) <> ISNULL(d.AssignedUserId, 0))))
        THROW 51140, 'CS_TICKET_TRANSITION: invalid ticket change.', 1;
END;
GO

-- Open complaints of a unit (10 §2.3 derived counter): +1 when a complaint about the unit is opened, -1 when it is closed or cancelled.
CREATE OR ALTER PROCEDURE prop.usp_AdjustOpenComplaintCount @PropertyId bigint, @Delta int, @UserId bigint = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Delta NOT IN (-1, 1) THROW 51039, 'PROP_COUNTER: the open-complaint counter moves by one.', 1;
    UPDATE prop.Property SET OpenComplaintCount = OpenComplaintCount + @Delta, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
    WHERE Id = @PropertyId AND IsDeleted = 0 AND OpenComplaintCount + @Delta >= 0;
    IF @@ROWCOUNT <> 1 THROW 51039, 'PROP_COUNTER: unknown property or counter below zero.', 1;
    SELECT OpenComplaintCount FROM prop.Property WHERE Id = @PropertyId;
END;
GO
GRANT EXECUTE ON OBJECT::prop.usp_AdjustOpenComplaintCount TO landbase_runtime;
GO
