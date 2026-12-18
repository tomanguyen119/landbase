import { describe, expect, it } from 'vitest';
import { importForm } from './adminUnitsApi';

describe('administrative unit import form', () => {
  it('sends the file with the decision data and leaves empty optional fields out', () => {
    const file = new File(['Mã,Tên'], 'ds.csv', { type: 'text/csv' });
    const f = importForm({ file, sourceDocument: ' 19/2025/QĐ-TTg ', effectiveFrom: '2025-07-01', expectedProvinceCount: '34', expectedCommuneCount: '', note: '' });
    expect(f.get('sourceDocument')).toBe('19/2025/QĐ-TTg');
    expect(f.get('expectedProvinceCount')).toBe('34');
    expect(f.has('expectedCommuneCount')).toBe(false);
    expect(f.has('note')).toBe(false);
    expect((f.get('file') as File).name).toBe('ds.csv');
  });
});
