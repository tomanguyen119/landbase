import { describe, expect, it } from 'vitest';
import { missingParameters, netPayable, validatePayeeProfile, type TaxParameter } from './tax';

const param = (ruleCode: string, configured: boolean): TaxParameter => ({ ruleCode, name: ruleCode, configured, versionId: null, versionNo: null,
  effectiveFrom: null, effectiveTo: null, valueJson: null, legalReference: null });

describe('commission tax (ADR-080)', () => {
  it('lists only parameters without an approved version – never assumes a value', () => {
    expect(missingParameters([param('COMMISSION_VAT_EXPECTED_RATE', true), param('COMMISSION_PIT_WITHHOLD_RATE', false)])).toEqual(['COMMISSION_PIT_WITHHOLD_RATE']);
    expect(missingParameters(undefined)).toEqual([]);
  });
  it('net payable = before VAT + invoice VAT − PIT withheld', () => {
    expect(netPayable(10_000_000, 1_000_000, null)).toBe(11_000_000);
    expect(netPayable(10_000_000, null, 1_000_000)).toBe(9_000_000);
    expect(netPayable(-10_000_000, -1_000_000, 0)).toBe(-11_000_000);
  });
  it('an individual needs a PII document and the legal acknowledgement; an employee needs a code', () => {
    expect(validatePayeeProfile({ payeeType: 'DOANH_NGHIEP' })).toEqual([]);
    const ind = validatePayeeProfile({ payeeType: 'CA_NHAN' });
    expect(ind).toContain('commission.tax.err.identityDoc');
    expect(ind).toContain('commission.tax.err.acknowledge');
    expect(validatePayeeProfile({ payeeType: 'CA_NHAN', identityDocumentId: 5, acknowledgeLegalWarning: true, pitCommitmentYear: 2026 }))
      .toEqual(['commission.tax.err.commitment']);
    expect(validatePayeeProfile({ payeeType: 'NHAN_VIEN', employeeCode: '' })).toEqual(['commission.tax.err.employeeCode']);
    expect(validatePayeeProfile({ payeeType: 'NHAN_VIEN', employeeCode: 'nv001' })).toEqual([]);
  });
});
