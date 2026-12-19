import { describe, expect, it } from 'vitest';
import vi from '../platform/i18n/vi.json';
import { useAiContextStore } from '../platform/ai-context/aiContextStore';
import { AI_PRESETS, presetsFor } from './aiPresets';

const MASTER_AGENTS = ['EXECUTIVE', 'INVESTMENT', 'LEGAL', 'PROJECT', 'PROPERTY', 'CRM', 'SALES', 'CONTRACT', 'COLLECTION', 'CFO', 'ACCOUNTING',
  'CUSTOMER_SERVICE', 'PROCUREMENT', 'HANDOVER'];

describe('contextual AI presets (ADR-099)', () => {
  it('covers every detail screen type with a known agent and Vietnamese texts', () => {
    for (const type of ['prj.Project', 'prop.Property', 'crm.Customer', 'crm.Lead', 'crm.Opportunity', 'sal.Transaction', 'sal.Quotation', 'ctr.Contract',
      'col.PaymentSchedule', 'cs.Ticket', 'hdo.HandoverItem', 'pur.PurchaseOrder', 'pur.Supplier', 'ast.Asset', 'land.Parcel', 'ivm.InvestmentCase',
      'gl.JournalEntry']) {
      expect(presetsFor(type).length, type).toBeGreaterThan(0);
    }
    const actions = vi.aiAgents.actions as Record<string, { label: string; question: string }>;
    for (const presets of Object.values(AI_PRESETS)) {
      for (const p of presets) {
        expect(MASTER_AGENTS).toContain(p.agent);
        expect(actions[p.key]?.label, p.key).toBeTruthy();
        expect(actions[p.key]?.question, p.key).toBeTruthy();
        expect((vi.aiAgents.agents as Record<string, string>)[p.agent]).toBeTruthy();
      }
    }
    expect(presetsFor('khong.Co')).toEqual([]);
    expect(presetsFor(null)).toEqual([]);
  });

  it('asking opens the assistant once with the question, agent and record', () => {
    const s = useAiContextStore.getState();
    s.setOpen(false);
    s.ask('Kiểm tra hợp đồng', 'CONTRACT', { type: 'ctr.Contract', id: 7 });
    expect(useAiContextStore.getState().open).toBe(true);
    const p = useAiContextStore.getState().take();
    expect(p).toMatchObject({ question: 'Kiểm tra hợp đồng', agent: 'CONTRACT', entity: { type: 'ctr.Contract', id: 7 } });
    expect(useAiContextStore.getState().take()).toBeNull();
  });

  it('has the error texts of the prompt administration', () => {
    const errors = vi.errors as Record<string, string>;
    for (const code of ['AI_PROMPT_DRAFT_EXISTS', 'AI_PROMPT_UNSAFE_TEXT', 'AI_PROMPT_VERSION_FROZEN']) expect(errors[code]).toBeTruthy();
  });
});
