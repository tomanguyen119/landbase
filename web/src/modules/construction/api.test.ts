import { describe, expect, it } from 'vitest';
import { milestoneActions } from './api';

const all = { manage: true, report: true, confirm: true };
describe('milestoneActions', () => {
  it('reports or cancels a planned milestone', () => {
    expect(milestoneActions({ status: 'PLANNED', reportedBy: null }, 1, all)).toEqual(['report', 'cancel']);
    expect(milestoneActions({ status: 'PLANNED', reportedBy: null }, 1, { ...all, manage: false })).toEqual(['report']);
  });
  it('never offers confirmation to the reporter', () => {
    expect(milestoneActions({ status: 'REPORTED', reportedBy: 1 }, 1, all)).toEqual(['send-back']);
    expect(milestoneActions({ status: 'REPORTED', reportedBy: 2 }, 1, all)).toEqual(['confirm', 'send-back']);
  });
  it('never revokes a confirmed milestone: only a correction milestone is offered (LD-026)', () => {
    expect(milestoneActions({ status: 'CONFIRMED', reportedBy: 2 }, 1, all)).toEqual(['correct']);
    expect(milestoneActions({ status: 'CONFIRMED', reportedBy: 2 }, 1, { ...all, manage: false })).toEqual([]);
  });
});
