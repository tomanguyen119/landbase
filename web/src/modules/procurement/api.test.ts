import { describe, expect, it } from 'vitest';
import { itemsTotal, orderActions, requestActions, toItems } from './api';

describe('procurement', () => {
  it('parses item rows and totals like the server', () => {
    const rows = [{ description: ' Thép ', unit: 'tấn', quantity: '10', unitPrice: '15.000.000' }, { description: '', unit: '', quantity: '1', unitPrice: '5' }];
    expect(toItems(rows)).toEqual([{ description: 'Thép', unit: 'tấn', quantity: 10, unitPrice: 15000000 }]);
    expect(itemsTotal(rows)).toBe(150000000);
  });
  it('offers issue only to a second person', () => {
    const o = { status: 'DRAFT', createdBy: 5, lines: [] };
    expect(orderActions(o, 5, true, true)).toEqual(['cancel']);
    expect(orderActions(o, 6, false, true)).toEqual(['issue']);
    expect(orderActions({ status: 'PARTIALLY_RECEIVED', createdBy: 5, lines: [{ receivedQuantity: 1 } as never] }, 5, true, false)).toEqual(['close']);
    expect(requestActions('APPROVED', true)).toEqual(['close', 'cancel']);
  });
});
