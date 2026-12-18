import { describe, expect, it } from 'vitest';
import { pivotSummary } from './api';

describe('pivotSummary', () => {
  it('pivots statuses into columns with row and column totals', () => {
    const p = pivotSummary([
      { subdivisionId: 1, subdivisionCode: 'A', propertyTypeId: 1, propertyTypeCode: 'APT', status: 'OPEN', count: 3 },
      { subdivisionId: 1, subdivisionCode: 'A', propertyTypeId: 1, propertyTypeCode: 'APT', status: 'SOLD', count: 2 },
      { subdivisionId: 2, subdivisionCode: 'B', propertyTypeId: 1, propertyTypeCode: 'APT', status: 'OPEN', count: 4 },
    ]);
    expect(p.statuses).toEqual(['OPEN', 'SOLD']);
    expect(p.rows).toHaveLength(2);
    expect(p.rows[0]).toMatchObject({ subdivisionCode: 'A', total: 5, counts: { OPEN: 3, SOLD: 2 } });
    expect(p.totals).toEqual({ OPEN: 7, SOLD: 2 });
    expect(p.total).toBe(9);
  });
  it('handles no rows', () => expect(pivotSummary([])).toEqual({ statuses: [], rows: [], totals: {}, total: 0 }));
});
