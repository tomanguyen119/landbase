import { describe, expect, it } from 'vitest';
import {
  allowedActions, availableCommands, depth, emptyDraft, fromVersion, insertPlaceholder, newLeaf, toBody, unknownPlaceholders, type Action, type Catalog, type Rule, type Trigger,
} from './automationRulesApi';
import vi from '../../platform/i18n/vi.json';

const lead: Trigger = {
  code: 'LEAD_CREATED', label: 'Có lead mới', module: 'CRM', kind: 'EVENT', eventType: 'Lead.Created', entityType: 'crm.Lead',
  fields: [{ key: 'lead_code', label: 'Mã lead', type: 'STRING', values: null }, { key: 'source_channel', label: 'Nguồn', type: 'ENUM', values: ['WEBSITE', 'FACEBOOK'] },
    { key: 'has_phone', label: 'Có SĐT', type: 'BOOL', values: null }],
  hasCustomer: false, hasOwner: true, canCreateTask: true, offsetUnit: null, offsetMin: 0, offsetMax: 0,
};
const property: Trigger = { ...lead, code: 'PROPERTY_STATUS_CHANGED', module: 'PROPERTY', entityType: 'prop.Property', hasOwner: false, canCreateTask: false };
const catalog: Pick<Catalog, 'operators'> = { operators: { STRING: ['EQ', 'CONTAINS'], ENUM: ['EQ', 'IN'], NUMBER: ['GT'], DATE: ['EQ'], BOOL: ['EQ'], ID: ['EQ'] } };

describe('automation rule builder helpers', () => {
  it('sends an empty condition as null and drops blank optional texts', () => {
    const d = { ...emptyDraft(lead), name: ' Lead mới ', actions: [{ type: 'NOTIFY' as const, recipient: 'OWNER' as const, title: 'Lead {lead_code}', body: '' }] };
    expect(toBody(d)).toEqual({ name: 'Lead mới', description: undefined, projectId: undefined, triggerCode: 'LEAD_CREATED', triggerOffset: undefined,
      condition: null, actions: [{ type: 'NOTIFY', recipient: 'OWNER', title: 'Lead {lead_code}' }], maxPerHour: 60, changeNote: undefined });
  });

  it('builds typed condition rows and measures the depth of AND/OR groups', () => {
    expect(newLeaf(lead.fields[1]!, catalog)).toEqual({ field: 'source_channel', operator: 'EQ', value: 'WEBSITE' });
    expect(newLeaf(lead.fields[2]!, catalog)).toEqual({ field: 'has_phone', operator: 'EQ', value: true });
    expect(depth({ op: 'AND', items: [] })).toBe(1);
    expect(depth({ op: 'OR', items: [newLeaf(lead.fields[0]!, catalog), { op: 'AND', items: [newLeaf(lead.fields[2]!, catalog)] }] })).toBe(2);
  });

  it('inserts variables at the caret and flags unknown ones', () => {
    expect(insertPlaceholder('Lead  mới', 'lead_code', 5)).toBe('Lead {lead_code} mới');
    expect(insertPlaceholder('Lead', 'lead_code')).toBe('Lead{lead_code}');
    expect(unknownPlaceholders('Chào {customer_name} {lead_code} {phone}', lead, false)).toEqual(['customer_name', 'phone']);
    expect(unknownPlaceholders('Chào {customer_name}', lead, true)).toEqual([]);
  });

  it('offers only the actions an event supports – never approval, price, ledger, money or status changes', () => {
    expect(allowedActions(lead)).toEqual(['NOTIFY', 'CREATE_TASK', 'SET_FIELD']);
    expect(allowedActions({ ...lead, hasCustomer: true })).toEqual(['NOTIFY', 'SEND_MESSAGE', 'CREATE_TASK', 'SET_FIELD']);
    expect(allowedActions(property)).toEqual(['NOTIFY']);
    expect(Object.keys(vi.automations.action).filter((k) => k !== '-').sort()).toEqual(['CREATE_TASK', 'NOTIFY', 'SEND_MESSAGE', 'SET_FIELD']);
  });

  it('hides activate from whoever wrote or submitted the version (four eyes)', () => {
    const version = { id: 1, versionNo: 1, triggerCode: 'LEAD_CREATED', triggerOffset: null, condition: {}, actions: [], maxPerHour: 60, status: 'SUBMITTED' as const,
      createdBy: 7, updatedBy: null, createdAt: '', submittedBy: 7, submittedAt: '', activatedBy: null, activatedAt: null, rejectedBy: null, rejectReason: null,
      changeNote: null };
    const rule: Rule = { id: 1, name: 'A', description: null, legalEntityId: 1, projectId: null, status: 'DRAFT', activeVersionId: null, pausedAt: null,
      createdBy: 7, createdAt: '', versions: [version] };
    expect(availableCommands(rule, { userId: 7, canManage: true, canActivate: true })).toEqual([]);
    expect(availableCommands(rule, { userId: 8, canManage: false, canActivate: true })).toEqual(['activate']);
    expect(availableCommands({ ...rule, status: 'ACTIVE', versions: [{ ...version, status: 'ACTIVE' }] }, { userId: 8, canManage: true, canActivate: true }))
      .toEqual(['pause']);
    expect(fromVersion(rule, version).condition).toEqual({ op: 'AND', items: [] });
  });

  it('re-opens a stored task action with its assignee and user (stored as recipient)', () => {
    const version = { id: 1, versionNo: 1, triggerCode: 'LEAD_CREATED', triggerOffset: null, condition: {}, maxPerHour: 60, status: 'DRAFT' as const,
      actions: [{ type: 'CREATE_TASK', delayMinutes: 0, recipient: 'USER', userId: 3, subject: 'Gọi lead', dueInHours: 4 },
        { type: 'NOTIFY', delayMinutes: 0, recipient: 'USER', userId: 3, title: 'Lead mới' }] as Action[],
      createdBy: 7, updatedBy: null, createdAt: '', submittedBy: null, submittedAt: null, activatedBy: null, activatedAt: null, rejectedBy: null, rejectReason: null,
      changeNote: null };
    const rule: Rule = { id: 1, name: 'A', description: null, legalEntityId: 1, projectId: null, status: 'DRAFT', activeVersionId: null, pausedAt: null,
      createdBy: 7, createdAt: '', versions: [version] };
    const [task, notify] = fromVersion(rule, version).actions;
    expect(task).toMatchObject({ type: 'CREATE_TASK', assignee: 'USER', userId: 3 });
    expect(task).not.toHaveProperty('recipient');
    expect(notify).toMatchObject({ type: 'NOTIFY', recipient: 'USER', userId: 3 });
  });
});
