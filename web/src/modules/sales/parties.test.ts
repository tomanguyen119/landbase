import { describe, expect, it } from 'vitest';
import { partiesProblem, type PartyDraft } from './api';

const buyer = (pct: number | null): PartyDraft => ({ customerId: 1, customerName: 'A', partyRole: 'BUYER', ownershipPct: pct });
describe('partiesProblem', () => {
  it('accepts a buyer and a co-buyer summing to 100', () => {
    expect(partiesProblem([buyer(60), { customerId: 2, customerName: 'B', partyRole: 'CO_BUYER', ownershipPct: 40 }], 1)).toBeNull();
  });
  it('needs the transaction customer as the only buyer', () => {
    expect(partiesProblem([{ ...buyer(100), customerId: 2 }], 1)).toBe('buyer');
  });
  it('gives shares to owners only and checks the total', () => {
    expect(partiesProblem([buyer(100), { customerId: 3, customerName: 'C', partyRole: 'GUARANTOR', ownershipPct: 10 }], 1)).toBe('share');
    expect(partiesProblem([buyer(90)], 1)).toBe('sum');
  });
});
