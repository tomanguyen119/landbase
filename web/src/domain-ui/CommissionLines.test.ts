import { describe, expect, it } from 'vitest';
import { unitLabel, type UnitTotal } from './CommissionLines';

const u = (x: Partial<UnitTotal>): UnitTotal => ({ propertyId: 9, transactionId: 1, transactionNo: 'GD1', amount: 1, lines: 1, ...x });

describe('statement per-unit label', () => {
  it('shows project and unit codes, never the internal id when the code is known', () => {
    expect(unitLabel(u({ propertyCode: 'A-1201', projectCode: 'SHR' }))).toBe('SHR · A-1201');
    expect(unitLabel(u({ propertyCode: 'A-1201' }))).toBe('A-1201');
    expect(unitLabel(u({}))).toBe('#9');
    expect(unitLabel(u({ propertyId: null }))).toBe('–');
  });
});
