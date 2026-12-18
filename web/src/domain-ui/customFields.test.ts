import { describe, expect, it } from 'vitest';
import { changedValues, filterParams, fromDraft, groupFields, toDraft, validateDraft, type CustomFieldItem } from './customFields';

const field = (over: Partial<CustomFieldItem>): CustomFieldItem => ({
  fieldId: 1, code: 'X', label: 'X', dataType: 'TEXT', isRequired: false, decimals: null, minValue: null, maxValue: null, maxLength: null,
  validationPreset: null, helpText: null, groupName: null, displayOrder: 10, isSensitive: false, options: [], defaultValue: null, value: null,
  displayValue: null, ...over,
});

describe('custom field drafts', () => {
  it('converts values to inputs and back per type', () => {
    expect(toDraft(field({ dataType: 'BOOLEAN', value: false }))).toBe('false');
    expect(toDraft(field({ dataType: 'MULTI_SELECT', value: ['A', 'B'] }))).toEqual(['A', 'B']);
    expect(toDraft(field({ dataType: 'NUMBER', value: null, defaultValue: 5 }), true)).toBe('5');
    expect(fromDraft({ dataType: 'MONEY' }, '1 500 000')).toBe(1500000);
    expect(fromDraft({ dataType: 'NUMBER' }, 'abc')).toBe('abc');
    expect(fromDraft({ dataType: 'BOOLEAN' }, 'true')).toBe(true);
    expect(fromDraft({ dataType: 'TEXT' }, '  ')).toBeNull();
    expect(fromDraft({ dataType: 'MULTI_SELECT' }, [])).toBeNull();
  });

  it('checks required, decimals, range and length before sending', () => {
    const fields = [
      field({ code: 'REQ', isRequired: true }),
      field({ code: 'NUM', dataType: 'NUMBER', decimals: 1, minValue: 0, maxValue: 500 }),
      field({ code: 'TXT', maxLength: 3 }),
    ];
    expect(Object.keys(validateDraft(fields, { REQ: '', NUM: '12.55', TXT: 'abcd' })).sort()).toEqual(['NUM', 'REQ', 'TXT']);
    expect(validateDraft(fields, { REQ: 'x', NUM: '501', TXT: 'ab' }).NUM?.key).toBe('customFields.err.max');
    expect(validateDraft(fields, { REQ: 'x', NUM: '12.5', TXT: 'ab' })).toEqual({});
  });

  it('sends only changed fields, null to clear', () => {
    const fields = [field({ code: 'A', value: 'x' }), field({ code: 'B', dataType: 'NUMBER', value: 2 }), field({ code: 'C', dataType: 'MULTI_SELECT', value: ['P'] })];
    expect(changedValues(fields, { A: 'x', B: '3', C: [] })).toEqual({ B: 3, C: null });
  });

  it('groups fields keeping the ungrouped ones first', () => {
    const g = groupFields([{ groupName: 'Phong thủy' }, { groupName: null }, { groupName: 'Phong thủy' }]);
    expect(g.map((x) => [x.group, x.fields.length])).toEqual([[null, 1], ['Phong thủy', 2]]);
  });

  it('builds cf.* list query parameters', () => {
    expect(filterParams([
      { code: 'HUONG', value: 'DONG_NAM', min: '', max: '' },
      { code: 'DIEN_TICH', value: '', min: '10', max: ' 20 ' },
      { code: '', value: 'ignored', min: '', max: '' },
    ])).toEqual({ 'cf.HUONG': 'DONG_NAM', 'cf.DIEN_TICH.min': '10', 'cf.DIEN_TICH.max': '20' });
  });

  it('asks for records without a value ("Chưa nhập") instead of a value', () => {
    expect(filterParams([{ code: 'NGAN_HANG', value: 'VCB', min: '', max: '', empty: true }])).toEqual({ 'cf.NGAN_HANG.empty': 'true' });
  });
});
