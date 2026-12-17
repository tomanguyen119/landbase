import { describe, expect, it } from 'vitest';
import type { EligibilityCheck, HandoverMinutes } from './api';
import { canConfirm, groupResults, itemActions, planActions, planProgress } from './logic';

const all = { prepare: true, confirm: true, appointment: true, inspection: true, minutes: true, complete: true };
const check = (createdBy: number, status: EligibilityCheck['status'] = 'DRAFT') => ({ status, createdBy }) as EligibilityCheck;
const minutes = (createdBy: number, status: HandoverMinutes['status'] = 'SIGNED') => ({ status, createdBy }) as HandoverMinutes;

describe('itemActions', () => {
  it('lets the preparer prepare but never confirm their own check', () => {
    expect(itemActions({ status: 'PENDING_ELIGIBILITY', latestCheck: check(7), minutes: [] }, 7, all)).toEqual(['prepare']);
    expect(itemActions({ status: 'NOT_ELIGIBLE', latestCheck: check(7), minutes: [] }, 8, all)).toEqual(['prepare', 'confirm']);
    expect(itemActions({ status: 'PENDING_ELIGIBILITY', latestCheck: check(7, 'CONFIRMED'), minutes: [] }, 8, all)).toEqual(['prepare']);
  });

  it('requires a notice before inspection and minutes before completion', () => {
    expect(itemActions({ status: 'SCHEDULED', latestCheck: null, minutes: [] }, 1, all)).toEqual(['notify', 'postpone', 'cancelAppointment']);
    expect(itemActions({ status: 'NOTIFIED', latestCheck: null, minutes: [] }, 1, all)).toContain('startInspection');
    expect(itemActions({ status: 'MINUTES_DRAFTING', latestCheck: null, minutes: [] }, 1, all)).toEqual(['minutes', 'refuse']);
    expect(itemActions({ status: 'MINUTES_DRAFTING', latestCheck: null, minutes: [minutes(1, 'VOIDED')] }, 1, all)).toContain('minutes');
  });

  it('never offers completion to the recorder of the signed minutes', () => {
    expect(itemActions({ status: 'MINUTES_DRAFTING', latestCheck: null, minutes: [minutes(5)] }, 5, all)).toEqual([]);
    expect(itemActions({ status: 'MINUTES_DRAFTING', latestCheck: null, minutes: [minutes(5)] }, 6, all)).toEqual(['complete']);
    expect(itemActions({ status: 'MINUTES_DRAFTING', latestCheck: null, minutes: [minutes(5)] }, 6, { ...all, complete: false })).toEqual([]);
  });

  it('offers nothing on a handed-over unit and a re-check after refusal', () => {
    expect(itemActions({ status: 'HANDED_OVER', latestCheck: null, minutes: [minutes(5)] }, 6, all)).toEqual([]);
    expect(itemActions({ status: 'REFUSED', latestCheck: null, minutes: [] }, 6, all)).toEqual(['recheck']);
  });
});

describe('plan helpers', () => {
  it('offers the plan steps by status', () => {
    expect(planActions({ status: 'DRAFT', itemCount: 0 }, true)).toEqual(['submit', 'cancel']);
    expect(planActions({ status: 'IN_PROGRESS', itemCount: 3 }, true)).toEqual(['addItem']);
    expect(planActions({ status: 'APPROVED', itemCount: 0 }, false)).toEqual([]);
    expect(planProgress({ itemCount: 4, handedOverCount: 1 })).toBe(25);
    expect(planProgress({ itemCount: 0, handedOverCount: 0 })).toBe(0);
  });

  it('groups results and checks who confirms', () => {
    expect(groupResults([{ groupCode: 'A', n: 1 }, { groupCode: 'B', n: 2 }, { groupCode: 'A', n: 3 }]).map(([g, r]) => [g, r.length]))
      .toEqual([['A', 2], ['B', 1]]);
    expect(canConfirm(null, 1, true)).toBe(false);
    expect(canConfirm(check(1), null, true)).toBe(false);
    expect(canConfirm(check(1), 2, false)).toBe(false);
  });
});
