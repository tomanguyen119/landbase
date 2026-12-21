import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ProcessStatusFlow } from '../../../domain-ui/processes/components/ProcessStatusFlow';

vi.mock('../../../platform/processes/catalog', async () => (await import('./fixture')).fixtureCatalog);

describe('ProcessStatusFlow (live overlay)', () => {
  afterEach(cleanup);

  it('shows the state of every step from the record status, with text not colour only', async () => {
    render(<MemoryRouter><ProcessStatusFlow processId="txn-sales" status={{ entity: 'SalesTransaction', value: 'DEPOSIT_PENDING' }} /></MemoryRouter>);
    expect(await screen.findByText('Đang ở: Thu tiền đặt cọc')).toBeTruthy();
    // collapsed by default on detail pages: the current step is shown, the diagram opens on demand
    expect(screen.queryByRole('button', { name: /^Báo giá\./ })).toBeNull();
    const toggle = screen.getByRole('button', { name: 'Xem sơ đồ' });
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    fireEvent.click(toggle);
    expect(screen.getByRole('button', { name: 'Ẩn sơ đồ' }).getAttribute('aria-expanded')).toBe('true');
    expect(screen.getByRole('button', { name: /^Báo giá\. .*Trạng thái: Đã hoàn thành/ })).toBeTruthy();
    expect(screen.getByRole('button', { name: /^Thu tiền đặt cọc\. .*Trạng thái: Đang ở bước này/ })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: /^Thu tiền đặt cọc\./ }));
    expect(within(screen.getByTestId('step-details')).getByText('Đang ở bước này')).toBeTruthy();
  });

  it('says when the status is not mapped and renders nothing for an unknown process', async () => {
    const { container } = render(<MemoryRouter>
      <ProcessStatusFlow processId="txn-sales" status={{ entity: 'SalesTransaction', value: 'XYZ' }} />
      <ProcessStatusFlow processId="missing" status={{ entity: 'SalesTransaction', value: 'XYZ' }} />
    </MemoryRouter>);
    expect((await screen.findByRole('status')).textContent).toContain('Trạng thái "XYZ" chưa được ánh xạ vào sơ đồ');
    fireEvent.click(screen.getByRole('button', { name: 'Xem sơ đồ' }));
    expect(container.querySelectorAll('[data-flow-viewport]')).toHaveLength(1);
  });
});
