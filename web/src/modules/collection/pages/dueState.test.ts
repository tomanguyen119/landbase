import { describe, expect, it } from 'vitest';
import { dueState } from './shared';

const today = new Date(2026, 11, 21);

describe('dueState', () => {
  it('never says "chưa đến hạn" and "quá hạn" together', () => {
    expect(dueState({ status: 'NOT_DUE', dueDate: '2026-12-19', daysPastDue: 2 }, today)).toEqual({ status: 'DUE', note: { key: 'dueAgo', days: 2 } });
    expect(dueState({ status: 'OVERDUE', dueDate: '2026-11-01', daysPastDue: 50 }, today)).toEqual({ status: 'OVERDUE', note: { key: 'daysPastDue', days: 50 } });
  });
  it('counts down to the due date', () => {
    expect(dueState({ status: 'NOT_DUE', dueDate: '2026-12-31', daysPastDue: 0 }, today)).toEqual({ status: 'NOT_DUE', note: { key: 'dueIn', days: 10 } });
    expect(dueState({ status: 'DUE', dueDate: '2026-12-21', daysPastDue: 0 }, today)).toEqual({ status: 'DUE', note: { key: 'dueToday', days: 0 } });
    expect(dueState({ status: 'NOT_DUE', dueDate: '2026-12-21', daysPastDue: 0 }, today)).toEqual({ status: 'DUE', note: { key: 'dueToday', days: 0 } });
    expect(dueState({ status: 'NOT_DUE', dueDate: null, daysPastDue: 0 }, today)).toEqual({ status: 'NOT_DUE', note: null });
  });
});
