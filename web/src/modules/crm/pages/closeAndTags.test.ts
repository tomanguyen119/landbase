import { describe, expect, it } from 'vitest';
import type { CatalogueItem } from '../../../platform/catalogue/catalogue';
import { lostReasonCode, lostReasonLabel } from './closeAndTags';

const item = (code: string, label: string, parentCode: string | null = null, isActive = true): CatalogueItem => ({
  id: code.length, typeCode: 'CRM_LOST_REASON', code, label, sortOrder: 0, isActive, parentCode, colorHex: null, isSystem: false, isUsed: false, rowVersion: '',
});

describe('lost reason (ADR-088)', () => {
  const items = [item('PRICE', 'Giá'), item('PRICE_HIGH', 'Giá cao hơn dự án cạnh tranh', 'PRICE'), item('OLD', 'Lý do cũ', null, false)];

  it('sends the detail item when chosen, else the group', () => {
    expect(lostReasonCode('PRICE', '')).toBe('PRICE');
    expect(lostReasonCode('PRICE', 'PRICE_HIGH')).toBe('PRICE_HIGH');
  });

  it('labels a detail item with its group, keeps deactivated labels and unknown codes', () => {
    expect(lostReasonLabel(items, 'PRICE_HIGH')).toBe('Giá › Giá cao hơn dự án cạnh tranh');
    expect(lostReasonLabel(items, 'PRICE')).toBe('Giá');
    expect(lostReasonLabel(items, 'OLD')).toBe('Lý do cũ');
    expect(lostReasonLabel(items, 'GONE')).toBe('GONE');
    expect(lostReasonLabel(items, null)).toBe('');
  });
});
