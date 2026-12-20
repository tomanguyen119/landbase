import { act, fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import '../platform/i18n';
import { ConfirmProvider, useConfirm } from './Confirm';

let api: ReturnType<typeof useConfirm>;
function Grab() { api = useConfirm(); return null; }
const setup = () => render(<ConfirmProvider><Grab /></ConfirmProvider>);

describe('ConfirmProvider', () => {
  it('confirm resolves true on the confirm button and false on cancel', async () => {
    setup();
    let p!: Promise<boolean>;
    act(() => { p = api.confirm({ title: 'Xóa mục này?', tone: 'danger', confirmLabel: 'Xóa' }); });
    expect(screen.getByRole('dialog', { name: 'Xóa mục này?' })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Xóa' }));
    await expect(p).resolves.toBe(true);
    act(() => { p = api.confirm({ title: 'Lần hai' }); });
    fireEvent.click(screen.getByRole('button', { name: 'Hủy' }));
    await expect(p).resolves.toBe(false);
  });

  it('prompt requires text, returns it trimmed, and null on Esc', async () => {
    setup();
    let p!: Promise<string | null>;
    act(() => { p = api.prompt({ title: 'Lý do tranh chấp', label: 'Lý do' }); });
    const ok = screen.getByRole('button', { name: 'Xác nhận' }) as HTMLButtonElement;
    expect(ok.disabled).toBe(true);
    fireEvent.change(screen.getByRole('textbox'), { target: { value: '  ranh giới chồng lấn  ' } });
    expect(ok.disabled).toBe(false);
    fireEvent.click(ok);
    await expect(p).resolves.toBe('ranh giới chồng lấn');
    act(() => { p = api.prompt({ title: 'Lần hai', label: 'Ghi chú' }); });
    fireEvent.keyDown(document.activeElement ?? document.body, { key: 'Escape' });
    await expect(p).resolves.toBeNull();
  });
});
