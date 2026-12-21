import { describe, expect, it } from 'vitest';
import { sortUnits, type AgencyUnit } from './api';

const u = (propertyCode: string, available: boolean) => ({ propertyCode, available }) as AgencyUnit;

describe('agency portal units', () => {
  it('lists units in code order (block, floor, unit) whatever their state', () => {
    expect(sortUnits([u('B2', false), u('A2', true), u('A1', true)], false).map((x) => x.propertyCode)).toEqual(['A1', 'A2', 'B2']);
    expect(sortUnits([u('A2', true), u('A1', false)], false).map((x) => x.propertyCode)).toEqual(['A1', 'A2']);
    expect(sortUnits([u('S1-1001', true), u('S1-0902', false), u('S1-902', true)], false).map((x) => x.propertyCode)).toEqual(['S1-0902', 'S1-902', 'S1-1001']);
  });
  it('can show only the available units', () => {
    expect(sortUnits([u('B2', false), u('A1', true)], true).map((x) => x.propertyCode)).toEqual(['A1']);
  });
});
