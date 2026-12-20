/**
 * Contextual AI buttons (ADR-099): for each record type on a detail screen, the preset questions and the agent each one is meant for. The
 * texts live in vi.json under aiAgents.actions.<key> (label, question). The server routes to the agent only when the user may use it, and the
 * agent only reads, suggests or drafts.
 */
export type AiPreset = { key: string; agent: string };

export const AI_PRESETS: Record<string, AiPreset[]> = {
  'prj.Project': [{ key: 'projectProgress', agent: 'PROJECT' }, { key: 'projectInventory', agent: 'PROPERTY' }],
  'prop.Property': [{ key: 'propertyStatus', agent: 'PROPERTY' }],
  'crm.Customer': [{ key: 'customerAnalysis', agent: 'CRM' }],
  'crm.Lead': [{ key: 'leadAnalysis', agent: 'CRM' }],
  'crm.Opportunity': [{ key: 'opportunityAnalysis', agent: 'CRM' }],
  'sal.Transaction': [{ key: 'transactionStatus', agent: 'SALES' }],
  'sal.Quotation': [{ key: 'quotationExplain', agent: 'SALES' }],
  'ctr.Contract': [{ key: 'contractCheck', agent: 'CONTRACT' }],
  'col.PaymentSchedule': [{ key: 'scheduleStatus', agent: 'COLLECTION' }],
  'cs.Ticket': [{ key: 'ticketSummary', agent: 'CUSTOMER_SERVICE' }],
  'hdo.HandoverItem': [{ key: 'handoverReadiness', agent: 'HANDOVER' }],
  'hdo.HandoverPlan': [{ key: 'handoverPlan', agent: 'HANDOVER' }],
  'pur.PurchaseOrder': [{ key: 'orderStatus', agent: 'PROCUREMENT' }],
  'pur.Supplier': [{ key: 'supplierReview', agent: 'PROCUREMENT' }],
  'ast.Asset': [{ key: 'assetReview', agent: 'ACCOUNTING' }],
  'land.Parcel': [{ key: 'parcelReview', agent: 'INVESTMENT' }],
  'ivm.InvestmentCase': [{ key: 'caseReview', agent: 'INVESTMENT' }],
  'gl.JournalEntry': [{ key: 'journalExplain', agent: 'ACCOUNTING' }],
  'mkt.Campaign': [{ key: 'campaignPerformance', agent: 'CRM' }],
  'agy.AgencyContract': [{ key: 'agencyPerformance', agent: 'SALES' }],
  'lgl.LegalDocument': [{ key: 'legalDocument', agent: 'LEGAL' }],
};

export const presetsFor = (type: string | undefined | null): AiPreset[] => (type ? AI_PRESETS[type] ?? [] : []);

/**
 * Starter questions of the assistant panel (empty conversation). Each one maps to a tool an existing agent already has (Agents.cs) – natural-
 * language parcel search (land.parcel_list), legal deadlines (lgl.deadline_list), document search by title (doc.search_documents: metadata
 * only, no file content), overdue instalments (col.installment_aging), inventory (prop.inventory_summary), the user's own approvals
 * (wf.my_pending_approvals). Shown only to a user who holds one of `perms` (the tool's own view permission); the server checks again and
 * routes to the agent only when the user may use it. Texts: vi.json ai.suggestions.<key>. `agent` undefined = normal routing.
 */
export type AiSuggestion = { key: string; agent?: string; tool: string; perms: string[] };

export const AI_SUGGESTIONS: AiSuggestion[] = [
  { key: 'parcelSearch', agent: 'INVESTMENT', tool: 'land.parcel_list', perms: ['land.parcel.view'] },
  { key: 'parcelDisputed', agent: 'INVESTMENT', tool: 'land.parcel_list', perms: ['land.parcel.view'] },
  { key: 'legalDeadlines', agent: 'LEGAL', tool: 'lgl.deadline_list', perms: ['lgl.document.view'] },
  { key: 'documentSearch', tool: 'doc.search_documents', perms: ['doc.document.view'] },
  { key: 'overdueInstallments', agent: 'COLLECTION', tool: 'col.installment_aging', perms: ['col.schedule.view'] },
  { key: 'inventorySummary', agent: 'PROPERTY', tool: 'prop.inventory_summary', perms: ['prop.property.view'] },
  { key: 'myApprovals', tool: 'wf.my_pending_approvals', perms: [] },
];

/** The suggestions a user with these permissions may be offered. */
export const suggestionsFor = (permissions: readonly string[]): AiSuggestion[] =>
  AI_SUGGESTIONS.filter((s) => s.perms.length === 0 || s.perms.some((p) => permissions.includes(p)));
