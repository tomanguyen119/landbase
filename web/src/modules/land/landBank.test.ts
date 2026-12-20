import { describe, expect, it } from 'vitest';
import type { Parcel } from './api';
import { NONE, summarize, toHectares } from './landBank';

const p = (id: number, areaM2: number, landUsePurpose: string, legalStatus: string, projectId: number | null, province = 'Hà Nội') =>
  ({ id, parcelCode: `P${id}`, parcelName: '', projectId, province, district: null, ward: null, address: null, mapSheetNo: null, parcelNo: null, areaM2,
    landUsePurpose, useTerm: null, certificateNo: null, certificateDocumentId: null, legalStatus, createdBy: 1, statusReason: null, rowVersion: '1' }) as Parcel;

describe('land bank summary', () => {
  const rows = [p(1, 1000.1, 'ODT', 'VERIFIED', 3), p(2, 500.2, 'ODT', 'UNVERIFIED', 3), p(3, 2000, 'LUC', 'DISPUTED', null, ''), p(4, 0.7, ' ', 'VERIFIED', 4)];

  it('totals and groups only stored fields, largest area first', () => {
    const s = summarize(rows, null);
    expect(s.count).toBe(4);
    expect(s.areaM2).toBe(3501);
    expect(s.byPurpose.map((g) => [g.key, g.count, g.areaM2])).toEqual([['LUC', 1, 2000], ['ODT', 2, 1500.3], [NONE, 1, 0.7]]);
    expect(s.byStatus.find((g) => g.key === 'VERIFIED')).toMatchObject({ count: 2, areaM2: 1000.8, sharePct: 28.6 });
    expect(s.byProject.map((g) => g.key)).toEqual([NONE, '3', '4']);
    expect(s.byProvince.map((g) => g.key)).toEqual([NONE, 'Hà Nội']);
    expect(s.inCases).toBeNull();
  });

  it('counts parcels named in investment cases when the cases are readable', () => {
    expect(summarize(rows, new Set([2, 3, 99])).inCases).toEqual({ count: 2, areaM2: 2500.2 });
  });

  it('is empty for an empty register and converts m² to ha only as a unit', () => {
    expect(summarize([], new Set()).byStatus).toEqual([]);
    expect(toHectares(12345.6)).toBe(1.23);
  });
});
