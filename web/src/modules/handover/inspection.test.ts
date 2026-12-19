import { describe, expect, it } from 'vitest';
import { draftChanged, draftOf, draftProblem, inspectionKinds, missingMandatory, purposeOfKind, resultPayload, type InspectionResult } from './inspection';

const line = (over: Partial<InspectionResult> = {}): InspectionResult => ({ id: 0, templateItemId: 11, seqNo: 1, areaCode: 'WC', itemCode: 'WC-01', itemName: 'Thiết bị vệ sinh',
  resultType: 'PASS_FAIL', unit: null, minValue: null, maxValue: null, photoRequired: 'NEVER', isMandatory: true, result: null, numericValue: null, textValue: null,
  note: null, checkedBy: null, checkedAt: null, defectId: null, defectNo: null, photoDocumentIds: [], ...over });

describe('inspection result lines (ADR-104)', () => {
  it('needs a result, and a note for fail / not applicable', () => {
    const r = line();
    expect(draftProblem(r, draftOf(r))).toBe('resultRequired');
    expect(draftProblem(r, { ...draftOf(r), result: 'PASS' })).toBeNull();
    expect(draftProblem(r, { ...draftOf(r), result: 'FAIL' })).toBe('failNote');
    expect(draftProblem(r, { ...draftOf(r), result: 'FAIL', note: 'Bồn cầu nứt' })).toBeNull();
    expect(draftProblem(r, { ...draftOf(r), result: 'NOT_APPLICABLE' })).toBe('naNote');
  });
  it('checks measured values against the range', () => {
    const r = line({ resultType: 'NUMBER', minValue: 2.6, maxValue: 3.2, unit: 'm' });
    expect(draftProblem(r, { ...draftOf(r), result: 'PASS' })).toBe('valueRequired');
    expect(draftProblem(r, { ...draftOf(r), result: 'PASS', numericValue: '3,5' })).toBe('outOfRange');
    expect(draftProblem(r, { ...draftOf(r), result: 'PASS', numericValue: '2,9' })).toBeNull();
    expect(resultPayload(r, { ...draftOf(r), result: 'PASS', numericValue: '2,9' }, []).numericValue).toBe(2.9);
  });
  it('asks for photos as the template requires', () => {
    const r = line({ photoRequired: 'ON_FAIL' });
    expect(draftProblem(r, { ...draftOf(r), result: 'FAIL', note: 'x' })).toBe('photoRequired');
    expect(draftProblem(r, { ...draftOf(r), result: 'FAIL', note: 'x', photos: 1 })).toBeNull();
    expect(draftProblem(line({ photoRequired: 'ON_FAIL', photoDocumentIds: [4] }), { ...draftOf(r), result: 'FAIL', note: 'x' })).toBeNull();
  });
  it('raises a defect only for a failed line, described by the note when empty', () => {
    const r = line();
    const d = { ...draftOf(r), result: 'FAIL', note: 'Gạch bong', defect: { raise: true, categoryCode: '', severity: 'MAJOR', blocksHandover: true, description: '' } };
    expect(draftProblem(r, d)).toBeNull();
    expect(resultPayload(r, d, [7]).defect).toEqual({ categoryCode: undefined, severity: 'MAJOR', blocksHandover: true, description: 'Gạch bong', locationArea: 'WC' });
    expect(draftProblem(r, { ...d, result: 'PASS' })).toBe('defectOnlyOnFail');
  });
  it('sends only changed lines and lists unchecked mandatory ones', () => {
    const done = line({ result: 'PASS' });
    expect(draftChanged(done, draftOf(done))).toBe(false);
    expect(draftChanged(done, { ...draftOf(done), note: 'ok' })).toBe(true);
    expect(missingMandatory([done, line({ templateItemId: 12 }), line({ templateItemId: 13, isMandatory: false })]).map((x) => x.templateItemId)).toEqual([12]);
  });
  it('offers the internal check before the visit and the customer check while inspecting', () => {
    expect(inspectionKinds('SCHEDULED')).toEqual(['INTERNAL_PRE_HANDOVER']);
    expect(inspectionKinds('INSPECTING')).toEqual(['WITH_CUSTOMER']);
    expect(inspectionKinds('HANDED_OVER')).toEqual([]);
    expect(purposeOfKind('WITH_CUSTOMER')).toBe('SITE_INSPECTION');
  });
});
