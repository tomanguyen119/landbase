import { describe, expect, it } from 'vitest';
import { canDraftContract, checkSummary, contractActions, legalNoteRequired, templateActions } from './logic';
import type { ContractCheck } from './api';

const all = { create: true, check: true, legalReview: true, signRecord: true, signVerify: true };
const c = (status: string, extra: Partial<{ createdBy: number; salesUserId: number; signedRecordedBy: number | null }> = {}) =>
  ({ status, createdBy: 1, salesUserId: 2, signedRecordedBy: null, ...extra });
const check = (result: ContractCheck['result']) => ({ result }) as ContractCheck;

describe('contractActions', () => {
  it('lets the author draft, check and send to review', () => {
    expect(contractActions(c('DRAFT'), 1, all)).toEqual(['newVersion', 'runChecks', 'submitReview', 'cancel']);
  });
  it('never offers legal review to the author or the seller', () => {
    expect(contractActions(c('LEGAL_REVIEW'), 1, all)).not.toContain('legalReview');
    expect(contractActions(c('LEGAL_REVIEW'), 2, all)).not.toContain('legalReview');
    expect(contractActions(c('LEGAL_REVIEW'), 3, all)).toContain('legalReview');
  });
  it('verifies the signed copy only after it is recorded, and not by its recorder', () => {
    expect(contractActions(c('APPROVED'), 3, all)).toEqual(['runChecks', 'recordSigned', 'cancel']);
    expect(contractActions(c('APPROVED', { signedRecordedBy: 3 }), 3, all)).not.toContain('verifySigned');
    expect(contractActions(c('APPROVED', { signedRecordedBy: 4 }), 3, all)).toContain('verifySigned');
  });
  it('offers nothing on a signed or cancelled contract', () => {
    expect(contractActions(c('SIGNED'), 3, all)).toEqual([]);
    expect(contractActions(c('CANCELLED'), 3, all)).toEqual([]);
  });
  it('follows the permissions', () => {
    expect(contractActions(c('DRAFT'), 1, { ...all, create: false })).toEqual(['runChecks']);
  });
});

describe('checks', () => {
  it('summarises results', () => {
    expect(checkSummary([check('PASS'), check('WARN'), check('FAIL'), check('PASS')])).toEqual({ pass: 2, warn: 1, fail: 1, total: 4 });
  });
  it('requires a legal note on warnings or change requests', () => {
    expect(legalNoteRequired([check('PASS')], 'APPROVE')).toBe(false);
    expect(legalNoteRequired([check('WARN')], 'APPROVE')).toBe(true);
    expect(legalNoteRequired([], 'REQUEST_CHANGES')).toBe(true);
  });
});

describe('templates and deals', () => {
  it('offers template steps by status', () => {
    expect(templateActions('DRAFT', true)).toEqual(['submit', 'discard']);
    expect(templateActions('APPROVED', true)).toEqual(['retire']);
    expect(templateActions('PENDING_APPROVAL', true)).toEqual([]);
    expect(templateActions('DRAFT', false)).toEqual([]);
  });
  it('drafts a contract only from an active deposited deal', () => {
    expect(canDraftContract('DEPOSITED', true)).toBe(true);
    expect(canDraftContract('BOOKED', true)).toBe(false);
    expect(canDraftContract('DEPOSITED', false)).toBe(false);
  });
});
