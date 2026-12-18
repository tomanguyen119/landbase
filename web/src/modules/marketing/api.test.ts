import { describe, expect, it } from 'vitest';
import { campaignActions, needsReason } from './api';

describe('campaignActions', () => {
  it('offers the lifecycle steps of each status to managers only', () => {
    expect(campaignActions('DRAFT', true)).toEqual(['activate', 'cancel']);
    expect(campaignActions('ACTIVE', true)).toEqual(['pause', 'end']);
    expect(campaignActions('PAUSED', true)).toEqual(['resume', 'end']);
    expect(campaignActions('ENDED', true)).toEqual([]);
    expect(campaignActions('ACTIVE', false)).toEqual([]);
  });
  it('asks a reason for pause and cancel', () => {
    expect([needsReason('pause'), needsReason('cancel'), needsReason('end')]).toEqual([true, true, false]);
  });
});
