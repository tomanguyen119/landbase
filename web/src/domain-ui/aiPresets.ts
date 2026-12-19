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
