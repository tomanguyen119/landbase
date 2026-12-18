import { describe, expect, it } from 'vitest';
import { isOpen, stepNeedsText, ticketSteps } from './api';

describe('ticketSteps', () => {
  it('follows the service flow; closing has its own form after RESOLVED', () => {
    expect(ticketSteps('NEW')).toEqual(['cancel']);
    expect(ticketSteps('ASSIGNED')).toEqual(['start', 'cancel']);
    expect(ticketSteps('IN_PROGRESS')).toEqual(['wait-customer', 'resolve']);
    expect(ticketSteps('RESOLVED')).toEqual(['reopen']);
    expect(ticketSteps('CLOSED')).toEqual([]);
  });
  it('asks a text for every step but start', () => {
    expect(stepNeedsText('start')).toBe(false);
    expect(stepNeedsText('resolve')).toBe(true);
    expect([isOpen('RESOLVED'), isOpen('CLOSED'), isOpen('CANCELLED')]).toEqual([true, false, false]);
  });
});
