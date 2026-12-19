import type { InvestmentCase, Parcel } from './api';

/**
 * ADR-104 parcel form. Vietnam has two administrative tiers since 01/7/2025 (ADR-093): the form offers province → commune from the list in force
 * and no "Quận/huyện" field. An old district typed before stays stored and readable; an edit sends it back unchanged so it is not lost.
 */
export type ParcelForm = {
  parcelCode: string; parcelName: string; provinceCode: string; communeCode: string; address: string; mapSheetNo: string; parcelNo: string; areaM2: string;
  landUsePurpose: string; useTerm: string; certificateNo: string; certificateDocumentId: string; note: string;
};

export const emptyParcelForm: ParcelForm = { parcelCode: '', parcelName: '', provinceCode: '', communeCode: '', address: '', mapSheetNo: '', parcelNo: '',
  areaM2: '', landUsePurpose: '', useTerm: '', certificateNo: '', certificateDocumentId: '', note: '' };

export function parcelToForm(p: Parcel): ParcelForm {
  return { parcelCode: p.parcelCode, parcelName: p.parcelName, provinceCode: p.provinceCode ?? '', communeCode: p.communeCode ?? '', address: p.address ?? '',
    mapSheetNo: p.mapSheetNo ?? '', parcelNo: p.parcelNo ?? '', areaM2: String(p.areaM2).replace('.', ','), landUsePurpose: p.landUsePurpose,
    useTerm: p.useTerm ?? '', certificateNo: p.certificateNo ?? '', certificateDocumentId: p.certificateDocumentId ? String(p.certificateDocumentId) : '',
    note: p.note ?? '' };
}

/** "1.234,5" → 1234.5 (Vietnamese number entry). */
export const parseArea = (s: string) => Number(s.replace(/\s/g, '').replace(/\./g, '').replace(',', '.'));

const opt = (s: string) => s.trim() || undefined;

/**
 * Request body for create (original = undefined) or edit. Province / commune names are left empty so the server stores the official names of
 * the chosen codes; when the codes did not change on an edit, the stored names (and the legacy district) are kept as they were.
 */
export function parcelBody(f: ParcelForm, original?: Parcel) {
  const sameUnits = !!original && (original.provinceCode ?? '') === f.provinceCode && (original.communeCode ?? '') === f.communeCode;
  return {
    ...(original ? { rowVersion: original.rowVersion, projectId: original.projectId ?? undefined } : { parcelCode: f.parcelCode.trim() }),
    parcelName: f.parcelName.trim(),
    provinceCode: opt(f.provinceCode), communeCode: opt(f.communeCode),
    province: sameUnits ? original!.province : undefined,
    ward: sameUnits ? original!.ward ?? undefined : undefined,
    district: original?.district ?? undefined,
    address: opt(f.address), mapSheetNo: opt(f.mapSheetNo), parcelNo: opt(f.parcelNo), areaM2: parseArea(f.areaM2), landUsePurpose: f.landUsePurpose.trim(),
    useTerm: opt(f.useTerm), certificateNo: opt(f.certificateNo), certificateDocumentId: f.certificateDocumentId ? Number(f.certificateDocumentId) : undefined,
    note: opt(f.note),
  };
}

/** Legal fields whose change sends a VERIFIED parcel back to "Chưa xác minh" (ParcelService.UpdateAsync). */
export function parcelLegalChanged(f: ParcelForm, p: Parcel): boolean {
  const b = parcelBody(f, p);
  return b.areaM2 !== p.areaM2 || b.landUsePurpose !== p.landUsePurpose || (b.certificateNo ?? null) !== p.certificateNo
    || (b.certificateDocumentId ?? null) !== p.certificateDocumentId || (b.useTerm ?? null) !== p.useTerm || (b.mapSheetNo ?? null) !== p.mapSheetNo
    || (b.parcelNo ?? null) !== p.parcelNo;
}

/** Only a draft case can be edited (IVM_CASE_LOCKED otherwise). */
export const caseEditable = (status: string, canManage: boolean) => canManage && status === 'DRAFT';

export type CaseForm = { title: string; total: string; revenue: string; profit: string; irr: string; payback: string; assumptions: string; feasibilityDocumentId: string };

/** Billions of đồng as typed ("1,2" for 1.2 tỷ). */
const toBillions = (v: number) => String(v / 1_000_000_000).replace('.', ',');

export function caseToForm(c: InvestmentCase): CaseForm {
  return { title: c.title, total: toBillions(c.totalInvestment), revenue: toBillions(c.expectedRevenue), profit: toBillions(c.expectedProfit),
    irr: c.irrPct != null ? String(c.irrPct).replace('.', ',') : '', payback: c.paybackMonths != null ? String(c.paybackMonths) : '',
    assumptions: c.assumptions ?? '', feasibilityDocumentId: c.feasibilityDocumentId ? String(c.feasibilityDocumentId) : '' };
}
