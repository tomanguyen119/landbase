import { describe, expect, it } from 'vitest';
import type { InvestmentCase, Parcel } from './api';
import { caseEditable, caseToForm, emptyParcelForm, parcelBody, parcelLegalChanged, parcelToForm } from './edit';

const parcel: Parcel = { id: 7, parcelCode: 'T-01', parcelName: 'Khu A', projectId: 3, province: 'Tỉnh Bắc Ninh', district: 'Huyện Tiên Du', ward: 'Xã Phật Tích',
  address: null, mapSheetNo: '12', parcelNo: '345', areaM2: 1250.5, landUsePurpose: 'ODT', useTerm: '50 năm', certificateNo: 'CS001', certificateDocumentId: 9,
  legalStatus: 'VERIFIED', createdBy: 1, statusReason: null, rowVersion: '42', note: null, provinceCode: '24', communeCode: '07300' };

describe('parcel form (ADR-104)', () => {
  it('creates with codes only: no district, names filled by the server', () => {
    const b = parcelBody({ ...emptyParcelForm, parcelCode: ' t-9 ', parcelName: 'Khu B', provinceCode: '01', communeCode: '00004', areaM2: '1.234,5', landUsePurpose: 'ODT' });
    expect(b).toMatchObject({ parcelCode: 't-9', provinceCode: '01', communeCode: '00004', areaM2: 1234.5 });
    expect(b.district).toBeUndefined();
    expect(b.province).toBeUndefined();
    expect(b.ward).toBeUndefined();
  });
  it('keeps the old district and names on an edit that does not move the parcel', () => {
    const b = parcelBody(parcelToForm(parcel), parcel);
    expect(b).toMatchObject({ rowVersion: '42', projectId: 3, district: 'Huyện Tiên Du', province: 'Tỉnh Bắc Ninh', ward: 'Xã Phật Tích', areaM2: 1250.5 });
    expect('parcelCode' in b).toBe(false);
  });
  it('lets the server rename the location when the commune changes (district kept for reading)', () => {
    const b = parcelBody({ ...parcelToForm(parcel), communeCode: '07303' }, parcel);
    expect(b.ward).toBeUndefined();
    expect(b.province).toBeUndefined();
    expect(b.district).toBe('Huyện Tiên Du');
  });
  it('flags legal changes of a parcel (re-verification)', () => {
    expect(parcelLegalChanged(parcelToForm(parcel), parcel)).toBe(false);
    expect(parcelLegalChanged({ ...parcelToForm(parcel), parcelName: 'Tên mới' }, parcel)).toBe(false);
    expect(parcelLegalChanged({ ...parcelToForm(parcel), areaM2: '1300' }, parcel)).toBe(true);
    expect(parcelLegalChanged({ ...parcelToForm(parcel), certificateNo: 'CS002' }, parcel)).toBe(true);
  });
});

describe('investment case edit', () => {
  it('is offered for drafts only, to case managers', () => {
    expect(caseEditable('DRAFT', true)).toBe(true);
    expect(caseEditable('PENDING_APPROVAL', true)).toBe(false);
    expect(caseEditable('DRAFT', false)).toBe(false);
  });
  it('shows money in billions as typed', () => {
    const c = { title: 'PA1', totalInvestment: 1_200_000_000_000, expectedRevenue: 1_500_500_000_000, expectedProfit: 300_000_000_000, irrPct: 14.5,
      paybackMonths: 48, assumptions: null, feasibilityDocumentId: 5 } as InvestmentCase;
    expect(caseToForm(c)).toMatchObject({ total: '1200', revenue: '1500,5', irr: '14,5', payback: '48', feasibilityDocumentId: '5' });
  });
});
