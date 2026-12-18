import { describe, expect, it } from 'vitest';
import { codeFromLabel, emptyDraft, move, toBody } from './customFieldsApi';

describe('custom field administration', () => {
  it('suggests an unaccented upper-case code from the label', () => {
    expect(codeFromLabel('Hướng ban công')).toBe('HUONG_BAN_CONG');
    expect(codeFromLabel('Đường nội khu (m)')).toBe('DUONG_NOI_KHU_M');
    expect(codeFromLabel('3 mặt tiền')).toBe('F_3_MAT_TIEN');
  });

  it('moves items for drag-and-drop ordering', () => {
    expect(move([1, 2, 3, 4], 0, 2)).toEqual([2, 3, 1, 4]);
    expect(move([1, 2, 3], 2, 0)).toEqual([3, 1, 2]);
    expect(move([1, 2], 0, 5)).toEqual([1, 2]);
  });

  it('builds a request body with settings only for the chosen type', () => {
    const d = { ...emptyDraft(), fieldCode: 'nghe_nghiep', label: ' Nghề nghiệp ', dataType: 'SELECT' as const, decimals: '2', maxLength: '10',
      defaultValue: 'bac_si', scopeProjectIds: '3, 5;x', options: [{ code: 'bac_si', label: 'Bác sĩ', isActive: true, usageCount: 0, isNew: true }] };
    const b = toBody('CUSTOMER', d, 'rv');
    expect(b).toMatchObject({ entityType: 'CUSTOMER', fieldCode: 'NGHE_NGHIEP', label: 'Nghề nghiệp', decimals: null, maxLength: null, defaultValue: 'BAC_SI',
      scopeProjectIds: [3, 5], options: [{ code: 'BAC_SI', label: 'Bác sĩ', isActive: true }], rowVersion: 'rv' });
    const n = toBody('PROPERTY', { ...emptyDraft(), fieldCode: 'DT', label: 'DT', dataType: 'NUMBER', decimals: '1', minValue: '0', defaultValue: '2.5' });
    expect(n).toMatchObject({ decimals: 1, minValue: 0, maxValue: null, defaultValue: 2.5, options: null });
  });
});
