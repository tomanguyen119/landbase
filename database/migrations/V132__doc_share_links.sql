-- =============================================================================
-- LANDBASE – V131 external document share links (ADR-070, hand-written)
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
-- The access log of a share link is evidence of who fetched a file from outside: append-only (V103 already denies DELETE on doc).
DENY UPDATE ON OBJECT::doc.ShareLinkAccess TO landbase_runtime;
GO
