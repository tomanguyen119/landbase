/**
 * ADR-104: recording checklist inspection results on the handover unit page (API: PUT /hdo/inspections/{id}/results). The rules below mirror
 * InspectionService.RecordResultsAsync so the form can say what is missing before sending; the server checks them again.
 */
export type InspectionResult = {
  id: number; templateItemId: number; seqNo: number; areaCode: string; itemCode: string; itemName: string; resultType: 'PASS_FAIL' | 'NUMBER' | 'TEXT' | string;
  unit: string | null; minValue: number | null; maxValue: number | null; photoRequired: 'NEVER' | 'ON_FAIL' | 'ALWAYS' | string; isMandatory: boolean;
  result: string | null; numericValue: number | null; textValue: string | null; note: string | null; checkedBy: number | null; checkedAt: string | null;
  defectId: number | null; defectNo: string | null; photoDocumentIds: number[];
};
export type Inspection = {
  id: number; inspectionNo: string; itemId: number; propertyId: number; templateId: number; templateCode: string; templateVersionNo: number; templateName: string;
  inspectionKind: string; inspectorUserId: number; customerPresent: boolean; startedAt: string; completedAt: string | null; outcome: string | null; status: string;
  note: string | null; cancelReason: string | null; rowVersion: string; results: InspectionResult[];
};

export const RESULT_VALUES = ['PASS', 'FAIL', 'NOT_APPLICABLE', 'NOT_CHECKED'] as const;

/** One editable line of the form; `photos` counts files chosen now (uploaded on save). */
export type ResultDraft = {
  result: string; numericValue: string; textValue: string; note: string; photos: number;
  defect: { raise: boolean; categoryCode: string; severity: string; blocksHandover: boolean; description: string };
};

export const draftOf = (r: InspectionResult): ResultDraft => ({
  result: r.result ?? '', numericValue: r.numericValue != null ? String(r.numericValue).replace('.', ',') : '', textValue: r.textValue ?? '', note: r.note ?? '',
  photos: 0, defect: { raise: false, categoryCode: '', severity: '', blocksHandover: false, description: '' },
});

const num = (s: string) => (s.trim() === '' ? null : Number(s.trim().replace(/\s/g, '').replace(',', '.')));

/** A line was changed by the user (only those are sent: a line that raised a defect is locked by the server). */
export function draftChanged(r: InspectionResult, d: ResultDraft): boolean {
  const o = draftOf(r);
  return d.result !== o.result || num(d.numericValue) !== num(o.numericValue) || d.textValue.trim() !== o.textValue.trim() || d.note.trim() !== o.note.trim()
    || d.photos > 0 || d.defect.raise;
}

/** The i18n key (under bizGaps.inspection.problems) of what the line still needs, or null when it can be sent. */
export function draftProblem(r: InspectionResult, d: ResultDraft): string | null {
  if (!d.result) return 'resultRequired';
  const checked = d.result === 'PASS' || d.result === 'FAIL';
  if (r.resultType === 'NUMBER' && checked) {
    const v = num(d.numericValue);
    if (v === null || Number.isNaN(v)) return 'valueRequired';
    const out = (r.minValue != null && v < r.minValue) || (r.maxValue != null && v > r.maxValue);
    if (out && d.result === 'PASS') return 'outOfRange';
  }
  if (r.resultType === 'TEXT' && checked && !d.textValue.trim()) return 'textRequired';
  if (d.result === 'FAIL' && !d.note.trim() && !d.defect.raise) return 'failNote';
  if (d.result === 'NOT_APPLICABLE' && !d.note.trim()) return 'naNote';
  if (d.defect.raise && d.result !== 'FAIL') return 'defectOnlyOnFail';
  if (d.defect.raise && !(d.defect.description.trim() || d.note.trim())) return 'defectDescription';
  const hasPhoto = d.photos > 0 || r.photoDocumentIds.length > 0;
  if (!hasPhoto && ((r.photoRequired === 'ALWAYS' && checked) || (r.photoRequired === 'ON_FAIL' && d.result === 'FAIL'))) return 'photoRequired';
  return null;
}

/** Request line for one changed result; photo ids are the documents uploaded for it just before saving. */
export function resultPayload(r: InspectionResult, d: ResultDraft, photoDocumentIds: number[]) {
  const v = num(d.numericValue);
  return {
    templateItemId: r.templateItemId, result: d.result, numericValue: r.resultType === 'NUMBER' && v !== null && !Number.isNaN(v) ? v : undefined,
    textValue: d.textValue.trim() || undefined, note: d.note.trim() || undefined, photoDocumentIds,
    defect: d.defect.raise ? {
      categoryCode: d.defect.categoryCode || undefined, severity: d.defect.severity || undefined, blocksHandover: d.defect.blocksHandover,
      description: d.defect.description.trim() || d.note.trim(), locationArea: r.areaCode || undefined,
    } : undefined,
  };
}

/** Mandatory lines still without a result – completing is refused while any remain (HDO_INSPECTION_INCOMPLETE). */
export const missingMandatory = (results: InspectionResult[]) => results.filter((x) => x.isMandatory && (x.result === null || x.result === 'NOT_CHECKED'));

/** Inspection kinds the unit's current step allows (InspectionService.StartAsync). */
const INTERNAL_STATUSES = ['PENDING_ELIGIBILITY', 'NOT_ELIGIBLE', 'ELIGIBLE', 'AWAITING_REGISTRATION', 'SCHEDULED', 'NOTIFIED', 'POSTPONED', 'REFUSED', 'APPOINTMENT_CANCELLED'];
export function inspectionKinds(itemStatus: string): ('INTERNAL_PRE_HANDOVER' | 'WITH_CUSTOMER')[] {
  if (itemStatus === 'INSPECTING') return ['WITH_CUSTOMER'];
  return INTERNAL_STATUSES.includes(itemStatus) ? ['INTERNAL_PRE_HANDOVER'] : [];
}
export const purposeOfKind = (kind: string) => (kind === 'WITH_CUSTOMER' ? 'SITE_INSPECTION' : 'PRE_HANDOVER_INTERNAL');
