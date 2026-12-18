import { describe, expect, it } from 'vitest';
import { sortUnits, type AgencyUnit } from './api';

const u = (propertyCode: string, available: boolean) => ({ propertyCode, available }) as AgencyUnit;

describe('agency portal units', () => {
  it('lists available units first, then by code', () => {
    expect(sortUnits([u('B2', false), u('A2', true), u('A1', true)], false).map((x) => x.propertyCode)).toEqual(['A1', 'A2', 'B2']);
  });
  it('can show only the available units', () => {
    expect(sortUnits([u('B2', false), u('A1', true)], true).map((x) => x.propertyCode)).toEqual(['A1']);
  });
});
