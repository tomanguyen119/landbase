-- =============================================================================
-- LANDBASE – V149 Document generation from .docx merge templates (ctr; hand-written; ADR-085)
-- A merge template is a version of ctr.ContractTemplate with a document type and the fields checked at upload: what was checked is what is
-- approved, so the type, the field list and the personal-data flag never change after insert (the file is already frozen once out of DRAFT,
-- V112). A generation is append-only: re-generating adds a new version of the document and a new row, never overwrites.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DENY UPDATE ON OBJECT::ctr.ContractTemplate (DocumentType, MergeFieldsJson, ContainsPii) TO landbase_runtime;
DENY UPDATE ON OBJECT::ctr.GeneratedDocument TO landbase_runtime;
DENY DELETE ON OBJECT::ctr.GeneratedDocument TO landbase_runtime;
GO
