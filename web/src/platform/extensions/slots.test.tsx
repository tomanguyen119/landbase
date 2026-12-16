import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { Slot, registerSlot, slotPanels } from './slots';

describe('extension slots', () => {
  it('renders registered panels once each, with the slot props', () => {
    const Panel = ({ transactionId, isActive }: { transactionId: number; isActive: boolean }) => <p>tx {transactionId} {String(isActive)}</p>;
    registerSlot('sales.transaction.detail', Panel);
    registerSlot('sales.transaction.detail', Panel);
    expect(slotPanels('sales.transaction.detail')).toHaveLength(1);
    render(<Slot name="sales.transaction.detail" props={{ transactionId: 42, isActive: true }} />);
    expect(screen.getByText('tx 42 true')).toBeTruthy();
  });
});
