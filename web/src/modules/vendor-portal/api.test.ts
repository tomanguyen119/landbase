import { describe, expect, it } from 'vitest';
import { remaining } from './api';

describe('vendor portal', () => {
  it('computes what is still to deliver', () => {
    expect(remaining({ seq: 1, description: 'x', unit: 'm3', quantity: 10, unitPrice: 1, receivedQuantity: 4 })).toBe(6);
    expect(remaining({ seq: 1, description: 'x', unit: 'm3', quantity: 10, unitPrice: 1, receivedQuantity: 12 })).toBe(0);
  });
});

describe('vendor invoice form', () => {
  it('reads whole đồng with separators and refuses fractions', async () => {
    const { parseDong, invoiceTotal } = await import('./api');
    expect(parseDong('1.500.000')).toBe(1500000);
    expect(parseDong('1 500 000')).toBe(1500000);
    expect(parseDong('abc')).toBeNaN();
    expect(parseDong('10,5')).toBeNaN();
    expect(invoiceTotal({ amountBeforeTax: '75.000.000', vatAmount: '7.500.000' })).toBe(82500000);
  });
});
