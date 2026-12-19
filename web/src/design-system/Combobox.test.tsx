import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../platform/i18n';
import { HttpError } from '../platform/http/errors';
import { Combobox, type ComboPage } from './Combobox';

const projects = [
  { value: 1, code: 'PK1', label: 'Dự án Phú Khang', hint: 'đang hoạt động' },
  { value: 2, code: 'PK2', label: 'Dự án Phú Lâm' },
  { value: 3, code: 'SG1', label: 'Sài Gòn Riverside' },
];
const search = (q: string): ComboPage => ({ items: projects.filter((p) => `${p.code} ${p.label}`.toLowerCase().includes(q.toLowerCase())), total: 3 });

function Host(p: { load: (q: string, s: AbortSignal) => Promise<ComboPage<number | string>>; allowCustom?: boolean; debounceMs?: number; minChars?: number;
  initial?: number | string | null }) {
  const [v, setV] = useState<number | string | null>(p.initial ?? null);
  const [key] = useState(() => Math.random());
  return (
    <form data-testid="form" onSubmit={(e) => e.preventDefault()}>
      <Combobox<number | string> label="Dự án" value={v} onChange={setV} load={p.load} queryKey={['t', key]} debounceMs={p.debounceMs ?? 0}
        minChars={p.minChars} allowCustom={p.allowCustom ? (q) => q.toUpperCase() : undefined} name="projectId" required />
      <span data-testid="val">{String(v)}</span>
    </form>
  );
}
const mount = (ui: React.ReactElement) =>
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>{ui}</QueryClientProvider>);
const box = () => screen.getByRole('combobox', { name: 'Dự án' });
const val = () => screen.getByTestId('val').textContent;

describe('Combobox (ADR-105)', () => {
  afterEach(cleanup);

  it('searches the server with the debounced text and shows code + name', async () => {
    const load = vi.fn((q: string) => Promise.resolve(search(q)));
    mount(<Host load={load} debounceMs={150} />);
    fireEvent.change(box(), { target: { value: 'p' } });
    fireEvent.change(box(), { target: { value: 'ph' } });
    fireEvent.change(box(), { target: { value: 'phú l' } });
    expect(await screen.findByRole('option', { name: /PK2.*Dự án Phú Lâm/ })).toBeTruthy();
    // Only the settled text reached the server (no request per keystroke).
    expect(load.mock.calls.map((c) => c[0])).not.toContain('ph');
    expect(load).toHaveBeenLastCalledWith('phú l', expect.anything());
    expect(box().getAttribute('aria-expanded')).toBe('true');
    expect(screen.getAllByRole('option')).toHaveLength(1);
  });

  it('chooses with the mouse; the value is the id and the box shows code – name', async () => {
    mount(<Host load={(q) => Promise.resolve(search(q))} />);
    fireEvent.change(box(), { target: { value: 'sài' } });
    fireEvent.click(await screen.findByRole('option', { name: /SG1/ }));
    expect(val()).toBe('3');
    expect((box() as HTMLInputElement).value).toBe('SG1 – Sài Gòn Riverside');
    expect(box().getAttribute('aria-expanded')).toBe('false');
    // The hidden form field carries the id, not the text.
    expect((screen.getByTestId('form') as HTMLFormElement).elements.namedItem('projectId')).toHaveProperty('value', '3');
  });

  it('moves with ↑/↓, chooses with Enter (without submitting the form) and closes with Esc', async () => {
    const submit = vi.fn();
    mount(<Host load={(q) => Promise.resolve(search(q))} />);
    screen.getByTestId('form').addEventListener('submit', submit);
    fireEvent.keyDown(box(), { key: 'ArrowDown' });
    await screen.findAllByRole('option');
    expect(box().getAttribute('aria-activedescendant')).toMatch(/-0$/);
    fireEvent.keyDown(box(), { key: 'ArrowDown' });
    fireEvent.keyDown(box(), { key: 'ArrowDown' });
    fireEvent.keyDown(box(), { key: 'ArrowUp' });
    expect(screen.getAllByRole('option')[1]!.id).toBe(box().getAttribute('aria-activedescendant'));
    fireEvent.keyDown(box(), { key: 'Enter' });
    expect(val()).toBe('2');
    expect(submit).not.toHaveBeenCalled();
    fireEvent.keyDown(box(), { key: 'ArrowDown' });
    await screen.findAllByRole('option');
    fireEvent.keyDown(box(), { key: 'End' });
    expect(screen.getAllByRole('option')[2]!.id).toBe(box().getAttribute('aria-activedescendant'));
    fireEvent.keyDown(box(), { key: 'Escape' });
    expect(screen.queryByRole('listbox')).toBeNull();
    expect(val()).toBe('2');
  });

  it('clears the choice with the clear button', async () => {
    mount(<Host load={(q) => Promise.resolve(search(q))} />);
    fireEvent.change(box(), { target: { value: 'pk1' } });
    fireEvent.click(await screen.findByRole('option', { name: /PK1/ }));
    expect(val()).toBe('1');
    fireEvent.click(screen.getByRole('button', { name: 'Bỏ chọn Dự án' }));
    expect(val()).toBe('null');
    expect((box() as HTMLInputElement).value).toBe('');
    expect(screen.queryByRole('button', { name: 'Bỏ chọn Dự án' })).toBeNull();
  });

  it('shows empty, minimum-length and error states', async () => {
    const { unmount } = mount(<Host load={(q) => Promise.resolve(search(q))} minChars={2} />);
    fireEvent.change(box(), { target: { value: 'x' } });
    expect((await screen.findByRole('status')).textContent).toBe('Gõ ít nhất 2 ký tự để tìm');
    fireEvent.change(box(), { target: { value: 'xyz' } });
    await waitFor(() => expect(screen.getByRole('status').textContent).toBe('Không tìm thấy kết quả phù hợp'));
    unmount();
    mount(<Host load={() => Promise.reject(new HttpError(500, 'INTERNAL_ERROR', 'Lỗi máy chủ'))} />);
    fireEvent.change(box(), { target: { value: 'a' } });
    await waitFor(() => expect(screen.getByRole('status').textContent).toContain('Không tải được danh sách'), { timeout: 4000 });   // one retry on 5xx
  });

  it('accepts typed text when free values are allowed (cost codes)', async () => {
    mount(<Host load={() => Promise.resolve({ items: [] })} allowCustom />);
    fireEvent.change(box(), { target: { value: 'xd.mong' } });
    fireEvent.click(await screen.findByRole('option', { name: /Dùng mã “xd.mong”/ }));
    expect(val()).toBe('XD.MONG');
  });

  it('falls back to a number box when the user may not search the list (403), so nobody loses a feature', async () => {
    mount(<Host load={() => Promise.reject(new HttpError(403, 'FORBIDDEN', 'Không có quyền'))} />);
    fireEvent.change(box(), { target: { value: 'a' } });
    const id = await screen.findByLabelText('Dự án');
    await waitFor(() => expect(screen.queryByRole('combobox')).toBeNull());
    expect(screen.getByText(/không có quyền tra cứu/)).toBeTruthy();
    fireEvent.change(screen.getByLabelText('Dự án'), { target: { value: '12a' } });
    expect(val()).toBe('12');
    expect(id).toBeTruthy();
  });

  it('shows "#id" for a value set from outside when no resolver is given', () => {
    mount(<Host load={(q) => Promise.resolve(search(q))} initial={42} />);
    expect((box() as HTMLInputElement).value).toBe('#42');
  });
});
