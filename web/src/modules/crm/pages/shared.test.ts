import { describe, expect, it } from 'vitest';
import { HttpError } from '../../../platform/http/errors';
import { LEAD_NEXT } from '../api';
import { duplicateCandidates, splitCodes } from './shared';

describe('crm helpers', () => {
  it('reads visible duplicate candidates only from CRM_DUPLICATE_SUSPECTED', () => {
    expect(duplicateCandidates(new HttpError(409, 'CRM_DUPLICATE_SUSPECTED', 'x', { candidates: ['12', '15'] }))).toEqual([12, 15]);
    expect(duplicateCandidates(new HttpError(409, 'CRM_DUPLICATE_SUSPECTED', 'x', { candidates: [] }))).toEqual([]);
    expect(duplicateCandidates(new HttpError(409, 'CONFLICT', 'x'))).toBeNull();
    expect(duplicateCandidates(new Error('x'))).toBeNull();
  });
  it('splits consent purpose codes', () => {
    expect(splitCodes(' contract, Marketing ,,')).toEqual(['CONTRACT', 'MARKETING']);
  });
  it('never offers CONVERTED or DUPLICATE as a manual lead status', () => {
    const targets = Object.values(LEAD_NEXT).flat();
    expect(targets).not.toContain('CONVERTED');
    expect(targets).not.toContain('DUPLICATE');
    expect(LEAD_NEXT.NEW).toEqual(['LOST']);
  });
});
