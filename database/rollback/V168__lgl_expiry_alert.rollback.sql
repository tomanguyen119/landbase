-- Rollback of V168 (ADR-115). Removes only what V168 added (the DENYs); the table lgl.LegalExpiryAlert belongs to the model baseline and is
-- kept with its rows (alert history is evidence – drop it only with an approved data-retention decision).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
REVOKE UPDATE ON OBJECT::lgl.LegalExpiryAlert FROM landbase_runtime;
REVOKE DELETE ON OBJECT::lgl.LegalExpiryAlert FROM landbase_runtime;
GO

DELETE FROM dbo.SchemaVersion WHERE Version = 168;   -- lets the migrator apply V168 again later
GO
