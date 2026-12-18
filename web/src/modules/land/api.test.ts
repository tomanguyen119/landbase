import { describe, expect, it } from 'vitest';
import { billions, caseActions, parcelActions } from './api';

describe('land helpers', () => {
  it('never offers verification to the author', () => {
    expect(parcelActions({ legalStatus: 'UNVERIFIED', createdBy: 1 }, 1, true)).toEqual(['dispute']);
    expect(parcelActions({ legalStatus: 'UNVERIFIED', createdBy: 2 }, 1, true)).toEqual(['verify', 'dispute']);
    expect(parcelActions({ legalStatus: 'VERIFIED', createdBy: 2 }, 1, true)).toEqual(['dispute']);
    expect(parcelActions({ legalStatus: 'DISPUTED', createdBy: 2 }, 1, true)).toEqual(['verify']);
    expect(parcelActions({ legalStatus: 'UNVERIFIED', createdBy: 2 }, 1, false)).toEqual([]);
  });
  it('offers case actions by status', () => {
    expect(caseActions('DRAFT', true)).toEqual(['submit', 'cancel']);
    expect(caseActions('APPROVED', true)).toEqual([]);
  });
  it('reads amounts in billions', () => {
    expect(billions('1.200')).toBe(1_200_000_000_000);
    expect(billions('2,5')).toBe(2_500_000_000);
  });
});
