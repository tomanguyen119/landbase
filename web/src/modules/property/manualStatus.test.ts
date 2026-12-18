import { describe, expect, it } from 'vitest';
import { manualTargets } from './api';

const statuses = { sales: 'AVAILABLE', payment: 'NONE', construction: 'NOT_STARTED', handover: 'NOT_READY', legal: 'X', occupancy: 'NOT_IN_USE', warranty: 'NOT_STARTED' };
describe('manualTargets', () => {
  it('offers only prop COMMAND transitions with prop.status.change from the current status', () => {
    const t = [
      { dimension: 'CONSTRUCTION', from: 'NOT_STARTED', to: 'FOUNDATION', triggerKind: 'COMMAND', sources: ['prop'], permission: 'prop.status.change' },
      { dimension: 'CONSTRUCTION', from: 'NOT_STARTED', to: 'FOUNDATION', triggerKind: 'EVENT', sources: ['prj'], permission: null },
      { dimension: 'CONSTRUCTION', from: 'FOUNDATION', to: 'STRUCTURE', triggerKind: 'COMMAND', sources: ['prop'], permission: 'prop.status.change' },
      { dimension: 'SALES', from: 'AVAILABLE', to: 'LOCKED', triggerKind: 'COMMAND', sources: ['prop'], permission: 'prop.property.lock' },
    ];
    expect(manualTargets(t, statuses)).toEqual([{ dimension: 'CONSTRUCTION', to: 'FOUNDATION' }]);
  });
});
