import { describe, expect, it } from 'vitest';
import { isExpired, toNewApiClient } from './apiKeysApi';

describe('toNewApiClient', () => {
  it('trims the name, removes duplicate legal entities and leaves out an empty expiry', () => {
    expect(toNewApiClient('  CRM đối tác ', [2, 1, 2], '')).toEqual({ clientName: 'CRM đối tác', legalEntityIds: [2, 1] });
  });
  it('ends the expiry day at 23:59:59 Vietnam time', () => {
    expect(toNewApiClient('x', [1], '2027-03-31').expiresAt).toBe('2027-03-31T16:59:59.000Z');
  });
});

describe('isExpired', () => {
  it('is false without an expiry and true once it has passed', () => {
    const now = new Date('2027-01-01T00:00:00Z');
    expect(isExpired({ expiresAt: null }, now)).toBe(false);
    expect(isExpired({ expiresAt: '2027-01-02T00:00:00Z' }, now)).toBe(false);
    expect(isExpired({ expiresAt: '2026-12-31T00:00:00Z' }, now)).toBe(true);
  });
});
