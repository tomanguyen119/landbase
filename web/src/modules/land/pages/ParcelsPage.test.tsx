import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { ParcelsPage } from './ParcelsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const base = { parcelName: 'Khu đất Đông Anh', province: 'Hà Nội', district: null, ward: 'Phúc Thịnh', address: null, useTerm: 'Lâu dài', certificateNo: 'CS 01',
  certificateDocumentId: null, statusReason: null, rowVersion: '11', note: null, addressCodeStatus: 'VALID' };
const parcels = [
  { ...base, id: 7, parcelCode: 'HN-001', projectId: 3, mapSheetNo: '12', parcelNo: '345', areaM2: 12345.6, landUsePurpose: 'ODT', legalStatus: 'UNVERIFIED', createdBy: 2 },
  { ...base, id: 8, parcelCode: 'HN-002', projectId: null, mapSheetNo: '12', parcelNo: '346', areaM2: 800, landUsePurpose: 'LUC', legalStatus: 'VERIFIED', createdBy: 1,
    verifiedAt: '2026-11-01T03:00:00Z' },
];

function routes(path: string) {
  if (path === '/land/parcels') return parcels;
  if (path === '/prj/projects') return { items: [{ id: 3, projectCode: 'DA-01', projectName: 'Dự án Đông Anh' }] };
  if (path === '/core/audit-log') return { items: [{ id: 1, createdAt: '2026-11-01T03:00:00Z', action: 'CREATE', userFullName: 'Trần B', userName: 'b' }], total: 1 };
  if (path === '/ivm/cases') return [{ id: 9, caseNo: 'PA-01', title: 'Phương án A', status: 'APPROVED', parcels: [{ parcelId: 7 }] }];
  throw new Error(`unexpected ${path}`);
}
const me = (permissions: string[], userId = 1) =>
  useAuthStore.setState({ me: { userId, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });

function renderPage(url = '/app/land/parcels') {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}><MemoryRouter initialEntries={[url]}><ToastProvider><ConfirmProvider><ParcelsPage /></ConfirmProvider></ToastProvider></MemoryRouter></QueryClientProvider>,
  );
}

describe('ParcelsPage (wave 2 design system)', () => {
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });
  beforeEach(() => {
    http.get.mockReset().mockImplementation(async (path: string) => routes(path));
    http.post.mockReset().mockImplementation(async () => ({}));
  });

  it('renders the register as a data table with sheet / parcel number, right-aligned area, badges and project code', async () => {
    me(['land.parcel.view', 'prj.project.view']);
    renderPage();
    const table = await screen.findByRole('table', { name: 'Danh sách thửa đất' });
    await within(table).findByText('HN-001');
    const headers = within(table).getAllByRole('columnheader').map((h) => h.textContent);
    expect(headers).toEqual(expect.arrayContaining(['Mã thửa', 'Số tờ', 'Số thửa', 'Diện tích (m²)', 'Mục đích SD (mã)', 'Tình trạng pháp lý', 'Ngày xác minh', 'Dự án']));
    const area = within(table).getByText('12.345,6');
    expect(area.closest('td')!.className).toMatch(/text-right/);
    expect(area.closest('td')!.className).toMatch(/num/);
    expect(within(table).getByText('Chưa xác minh')).toBeTruthy();
    expect(within(table).getByText('01/11/2026')).toBeTruthy();
    await waitFor(() => expect(within(table).getByText('DA-01')).toBeTruthy());
    expect(screen.queryByRole('button', { name: 'Xác minh' })).toBeNull(); // no land.parcel.verify
  });

  it('opens the quick view drawer from the keyboard, with the map link, history and cases', async () => {
    me(['land.parcel.view', 'prj.project.view', 'core.audit.view', 'ivm.case.view']);
    renderPage();
    const row = await screen.findByRole('row', { name: 'Xem nhanh thửa HN-001' });
    row.focus();
    fireEvent.keyDown(row, { key: 'Enter' });
    const drawer = await screen.findByRole('dialog', { name: 'Thửa HN-001' });
    expect(within(drawer).getByRole('link', { name: /Xem trên bản đồ/ }).getAttribute('href')).toBe('/app/map?parcel=HN-001');
    await waitFor(() => expect(within(drawer).getByText(/Tạo thửa · Trần B/)).toBeTruthy());
    await waitFor(() => expect(within(drawer).getByText('PA-01')).toBeTruthy());
    expect(within(drawer).getByText(/Dự án Đông Anh/)).toBeTruthy();
    expect(drawer.querySelector('[data-section="documents"] [data-nodata]')).not.toBeNull();
    expect(http.get).toHaveBeenCalledWith('/core/audit-log', expect.objectContaining({ entityName: 'land.Parcel', entityId: 7 }), expect.anything());
  });

  it('verifies through the confirm dialog (not window.confirm); the author is not offered verification', async () => {
    me(['land.parcel.view', 'land.parcel.verify'], 2);
    const native = vi.spyOn(window, 'confirm');
    renderPage();
    const table = await screen.findByRole('table', { name: 'Danh sách thửa đất' });
    await within(table).findByText('HN-001');
    // user 2 created HN-001: only "Đánh dấu tranh chấp" there; HN-002 is already verified.
    expect(within(table).queryByRole('button', { name: 'Xác minh' })).toBeNull();
    cleanup();
    me(['land.parcel.view', 'land.parcel.verify'], 1);
    renderPage();
    const t2 = await screen.findByRole('table', { name: 'Danh sách thửa đất' });
    fireEvent.click(await within(t2).findByRole('button', { name: 'Xác minh' }));
    const dialog = await screen.findByRole('dialog', { name: 'Xác nhận đã đối chiếu thửa HN-001 với giấy tờ gốc?' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác minh' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/land/parcels/7/verify', { rowVersion: '11', reason: undefined }));
    expect(native).not.toHaveBeenCalled();
    native.mockRestore();
  });

  it('a dispute needs a reason; cancelling sends nothing', async () => {
    me(['land.parcel.view', 'land.parcel.verify'], 1);
    renderPage();
    const table = await screen.findByRole('table', { name: 'Danh sách thửa đất' });
    await within(table).findByText('HN-002');
    const disputeButtons = within(table).getAllByRole('button', { name: 'Đánh dấu tranh chấp' });
    fireEvent.click(disputeButtons[1]!);
    let dialog = await screen.findByRole('dialog', { name: 'Đánh dấu tranh chấp thửa HN-002' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Hủy' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.post).not.toHaveBeenCalled();
    fireEvent.click(disputeButtons[1]!);
    dialog = await screen.findByRole('dialog', { name: 'Đánh dấu tranh chấp thửa HN-002' });
    const ok = within(dialog).getByRole('button', { name: 'Đánh dấu tranh chấp' }) as HTMLButtonElement;
    expect(ok.disabled).toBe(true);
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Ranh giới chồng lấn' } });
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/land/parcels/8/dispute', { rowVersion: '11', reason: 'Ranh giới chồng lấn' }));
  });

  it('land bank tab groups the register and says what is not stored, with the change requests', async () => {
    me(['land.parcel.view']);
    renderPage('/app/land/parcels?view=bank');
    const bank = await screen.findByTestId('land-bank');
    expect(within(bank).getByText('13.145,6 m²')).toBeTruthy();
    expect(screen.getByRole('tab', { name: 'Quản lý quỹ đất' }).getAttribute('aria-selected')).toBe('true');
    expect(within(bank).getByRole('table', { name: 'Theo mục đích sử dụng đất' })).toBeTruthy();
    expect(bank.querySelector('[data-nodata="CR-UI-003"]')).not.toBeNull();
    expect(bank.querySelectorAll('[data-nodata="CR-UI-003b"]')).toHaveLength(2);
    expect(within(bank).getByText(/ivm\.case\.view/)).toBeTruthy();
    expect(http.get.mock.calls.map((c) => c[0])).toEqual(['/land/parcels']);
  });
});
