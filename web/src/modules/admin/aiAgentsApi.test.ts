import { describe, expect, it } from 'vitest';
import { splitList, toRequest, usageParams, type AgentPromptVersion } from './aiAgentsApi';

describe('agent prompt administration helpers', () => {
  it('splits lists without blanks or repeats', () => {
    expect(splitList('ctr.contract.view, lgl.document.view,\n ctr.contract.view, ')).toEqual(['ctr.contract.view', 'lgl.document.view']);
    expect(splitList('Không duyệt, không ký\nKhông chi tiền', /\n/)).toEqual(['Không duyệt, không ký', 'Không chi tiền']);
  });

  it('turns a version into an editable request with a new note', () => {
    const v = { id: 0, agentCode: 'CONTRACT', versionNo: 1, status: 'ACTIVE', source: 'CODE', displayName: 'Trợ lý hợp đồng', role: 'r', scope: 's',
      systemPrompt: 'p', toolCodes: ['ctr.contract_list'], requiredPermissions: ['ctr.contract.view'], maxActionLevel: 'READ', memoryPolicy: 'CONVERSATION',
      guardrails: ['g'], lexicon: ['hop dong'], contextTypes: ['ctr.Contract'], changeNote: null, createdBy: null, createdAt: null, confirmedBy: null,
      confirmedAt: null } satisfies AgentPromptVersion;
    const r = toRequest(v, 'Thêm hướng dẫn');
    expect(r).toMatchObject({ displayName: 'Trợ lý hợp đồng', toolCodes: ['ctr.contract_list'], maxActionLevel: 'READ', changeNote: 'Thêm hướng dẫn' });
    r.toolCodes.push('x');
    expect(v.toolCodes).toEqual(['ctr.contract_list']);
  });

  it('sends only the filters that were chosen', () => {
    expect(usageParams({ periodMonth: '2026-12', groupBy: 'agent', agentCode: ' ', feature: 'ASSISTANT' }))
      .toEqual({ periodMonth: '2026-12', groupBy: 'agent', feature: 'ASSISTANT' });
  });
});
