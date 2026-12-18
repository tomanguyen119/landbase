import { describe, expect, it } from 'vitest';
import { remaining } from './api';

describe('vendor portal', () => {
  it('computes what is still to deliver', () => {
    expect(remaining({ seq: 1, description: 'x', unit: 'm3', quantity: 10, unitPrice: 1, receivedQuantity: 4 })).toBe(6);
    expect(remaining({ seq: 1, description: 'x', unit: 'm3', quantity: 10, unitPrice: 1, receivedQuantity: 12 })).toBe(0);
  });
});
