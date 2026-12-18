import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../platform/i18n';
import { UserPicker, useUserNames } from './UserPicker';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../platform/http/client', () => ({ http }));

function Saved({ id }: { id: number }) {
  const names = useUserNames([id, null, id]);
  return <UserPicker label="Người nhận" className="" value={id} currentName={names.data?.[id]} onChange={() => {}} />;
}

function Host({ initial, name }: { initial: number | null; name?: string }) {
  const [v, setV] = useState<number | null>(initial);
  return <><UserPicker label="Người phụ trách" className="" value={v} currentName={name} onChange={setV} /><output data-testid="val">{String(v)}</output></>;
}

describe('custom field pickers (ADR-084)', () => {
  afterEach(cleanup);

  it('picks an internal user by name instead of typing an id', async () => {
    http.get.mockReset().mockResolvedValue([{ id: 42, userName: 'lan.nt', fullName: 'Nguyễn Thị Lan' }]);
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(<QueryClientProvider client={qc}><Host initial={7} name="Trần Văn Bảy" /></QueryClientProvider>);
    expect(screen.getByTestId('user-picker-current').textContent).toBe('Trần Văn Bảy');
    fireEvent.change(screen.getByLabelText(/Người phụ trách – Tìm người dùng/), { target: { value: 'Lan' } });
    const select = await screen.findByLabelText('Người phụ trách – Chọn người dùng');
    expect(http.get).toHaveBeenCalledWith('/core/user-directory', { q: 'Lan' }, expect.anything());
    fireEvent.change(select, { target: { value: '42' } });
    expect(screen.getByTestId('val').textContent).toBe('42');
    expect(screen.getByTestId('user-picker-current').textContent).toBe('Nguyễn Thị Lan');
    fireEvent.click(screen.getByRole('button', { name: 'Bỏ chọn' }));
    expect(screen.getByTestId('val').textContent).toBe('null');
  });

  it('shows the name of a saved user id from the directory (automation recipient)', async () => {
    http.get.mockReset().mockResolvedValue([{ id: 9, userName: 'dat.pham', fullName: 'Phạm Văn Đạt' }]);
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(<QueryClientProvider client={qc}><Saved id={9} /></QueryClientProvider>);
    expect(await screen.findByText('Phạm Văn Đạt')).toBeTruthy();
    expect(http.get).toHaveBeenCalledWith('/core/user-directory', { ids: '9' }, expect.anything());
  });
});
