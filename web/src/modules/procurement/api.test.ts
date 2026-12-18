import { describe, expect, it } from 'vitest';
import { invoiceReviewActions, itemsTotal, orderActions, requestActions, toItems } from './api';

describe('procurement', () => {
  it('parses item rows and totals like the server', () => {
    const rows = [{ description: ' Thép ', unit: 'tấn', quantity: '10', unitPrice: '15.000.000' }, { description: '', unit: '', quantity: '1', unitPrice: '5' }];
    expect(toItems(rows)).toEqual([{ description: 'Thép', unit: 'tấn', quantity: 10, unitPrice: 15000000 }]);
    expect(itemsTotal(rows)).toBe(150000000);
  });
  it('sends the cost code upper-cased and omits an empty one', () => {
    expect(toItems([{ description: 'Cát', unit: 'm3', quantity: '2', unitPrice: '100', costCode: ' xd.mong ' }])[0]?.costCode).toBe('XD.MONG');
    expect(toItems([{ description: 'Cát', unit: 'm3', quantity: '2', unitPrice: '100', costCode: ' ' }])[0]).not.toHaveProperty('costCode');
  });
  it('offers issue only to a second person', () => {
    const o = { status: 'DRAFT', createdBy: 5, lines: [] };
    expect(orderActions(o, 5, true, true)).toEqual(['cancel']);
    expect(orderActions(o, 6, false, true)).toEqual(['issue']);
    expect(orderActions({ status: 'PARTIALLY_RECEIVED', createdBy: 5, lines: [{ receivedQuantity: 1 } as never] }, 5, true, false)).toEqual(['close']);
    expect(requestActions('APPROVED', true)).toEqual(['close', 'cancel']);
  });
  it('offers invoice review only for a submitted invoice and with the permission', () => {
    expect(invoiceReviewActions({ status: 'SUBMITTED' }, true)).toEqual(['accept', 'reject']);
    expect(invoiceReviewActions({ status: 'SUBMITTED' }, false)).toEqual([]);
    expect(invoiceReviewActions({ status: 'REJECTED' }, true)).toEqual([]);
  });
});
