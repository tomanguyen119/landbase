import { describe, expect, it } from 'vitest';
import { showValue, toLegalEntityForm, toLegalEntityUpdate, type LegalEntityDetail } from './adminGapsApi';

const detail: LegalEntityDetail = { id: 1, legalEntityCode: 'LE1', legalName: 'Công ty A', shortName: null, taxCode: '0101234567', enterpriseRegNo: null,
  registeredAddress: 'Hà Nội', legalRepName: null, legalRepTitle: null, entityType: 'PROJECT_COMPANY', isDeveloper: true, hasForeignInvestment: false,
  baseCurrencyCode: 'VND', accountingRegime: 'TT99', status: 'ACTIVE', rowVersion: 'AAAA' };

describe('legal entity edit', () => {
  it('round-trips the detail and sends empty text as null', () => {
    const f = { ...toLegalEntityForm(detail), taxCode: '  ', legalRepName: ' Nguyễn Văn A ' };
    const body = toLegalEntityUpdate(f, 'AAAA');
    expect(body.taxCode).toBeNull();
    expect(body.shortName).toBeNull();
    expect(body.legalRepName).toBe('Nguyễn Văn A');
    expect(body.rowVersion).toBe('AAAA');
    expect(body.isDeveloper).toBe(true);
  });
});

describe('showValue', () => {
  it('formats JSON values for the change table', () => {
    expect(showValue(null)).toBe('–');
    expect(showValue('x')).toBe('x');
    expect(showValue(true)).toBe('Có');
    expect(showValue(12)).toBe('12');
    expect(showValue({ a: 1 })).toBe('{"a":1}');
  });
});
