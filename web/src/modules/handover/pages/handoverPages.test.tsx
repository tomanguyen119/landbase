import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import type { HandoverItem, HandoverPlan, Paged } from '../api';
import type { Inspection } from '../inspection';
import { DefectsCard } from './DefectsCard';
import { HandoverItemPage } from './HandoverItemPage';
import { HandoverPlansPage } from './HandoverPlansPage';
import { InspectionCard } from './InspectionCard';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), upload: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));
// Cards with their own server data are not under test here.
vi.mock('../../../domain-ui/GeneratedDocuments', () => ({ GeneratedDocumentsCard: () => null }));
vi.mock('../../../domain-ui/AiContextActions', () => ({ AiContextActions: () => null, AiAskButtons: () => null }));
vi.mock('../../../platform/pickers', () => ({ UserPicker: () => null, SalesTransactionPicker: () => null }));

function screenWidth(px: number) {
  window.matchMedia = ((query: string) => {
    const max = Number(/max-width:\s*([\d.]+)px/.exec(query)?.[1] ?? Infinity);
    return { matches: px <= max, media: query, onchange: null, addEventListener: () => {}, removeEventListener: () => {}, addListener: () => {},
      removeListener: () => {}, dispatchEvent: () => false } as unknown as MediaQueryList;
  }) as typeof window.matchMedia;
}
const me = (permissions: string[]) => useAuthStore.setState({ me: { userId: 7, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });

function mount(node: ReactNode, path = '/', route = '*') {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}><ToastProvider><ConfirmProvider>
      <MemoryRouter initialEntries={[path]}><Routes><Route path={route} element={node} /><Route path="/app/handover-plans/:id" element={<h1>Kế hoạch mở</h1>} /></Routes></MemoryRouter>
    </ConfirmProvider></ToastProvider></QueryClientProvider>,
  );
}

const item = (patch: Partial<HandoverItem> = {}): HandoverItem => ({
  id: 5, planId: 2, planNo: 'KH-01', legalEntityId: 1, projectId: 1, propertyId: 30, propertyCode: 'A-1201', transactionId: 4, transactionNo: 'GD-04', contractId: 6,
  contractNo: 'HD-06', customerId: 9, attemptNo: 1, plannedDate: '2026-12-01', status: 'MINUTES_DRAFTING', isActive: true, latestEligibilityCheckId: null,
  appointmentAt: null, appointmentLocation: null, noticeChannel: null, noticeSentAt: null, noticeDocumentId: null, inspectionStartedAt: null, inspectionNote: null,
  actualHandoverAt: null, completedBy: null, reasonCode: null, reason: null, postponedUntil: null, createdBy: 1, createdAt: '2026-11-01T00:00:00Z', rowVersion: 'rv1',
  latestCheck: null, checks: [], inspections: [], defects: [], history: [],
  minutes: [{ id: 9, minutesNo: 'BB-09', status: 'SIGNED', handoverDate: '2026-12-10', developerSignerUserId: 3, signedDocumentId: 44, createdBy: 2, voidReason: null } as HandoverItem['minutes'][number]],
  ...patch,
});

describe('Handover screens (wave 2, mobile-first)', () => {
  beforeEach(() => { screenWidth(1440); for (const f of Object.values(http)) f.mockReset(); });
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });

  it('plans list: DataTable with headers, opens a plan from the keyboard', async () => {
    me(['hdo.plan.view']);
    const plans: Paged<HandoverPlan> = { page: 1, pageSize: 20, total: 1, items: [
      { id: 2, planNo: 'KH-01', planName: 'Bàn giao block A', plannedStart: '2026-12-01', plannedEnd: '2026-12-31', status: 'APPROVED', itemCount: 4, handedOverCount: 1 } as HandoverPlan] };
    http.get.mockImplementation(async (path: string) => { if (path === '/hdo/plans') return plans; throw new Error(path); });
    mount(<HandoverPlansPage />);
    const table = await screen.findByRole('table', { name: 'Kế hoạch bàn giao' });
    expect(within(table).getAllByRole('columnheader').map((h) => h.textContent)).toContain('Tiến độ');
    const row = await within(table).findByRole('row', { name: /KH-01/ });
    expect(within(row).getByText('1/4 căn (25%)').closest('td')?.className).toContain('num');
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByRole('heading', { name: 'Kế hoạch mở' })).toBeTruthy();
  });

  it('unit page: "Hoàn tất bàn giao" asks in the design-system dialog (not window.confirm) and calls the same API', async () => {
    me(['hdo.handover.complete']);
    const confirmSpy = vi.spyOn(window, 'confirm');
    http.get.mockResolvedValue(item());
    http.post.mockResolvedValue(item({ status: 'HANDED_OVER' }));
    mount(<HandoverItemPage />, '/app/handover-items/5', '/app/handover-items/:id');
    fireEvent.click(await screen.findByRole('button', { name: 'Hoàn tất bàn giao' }));
    const dialog = await screen.findByRole('dialog', { name: /Hoàn tất bàn giao\?/ });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Hủy' }));
    expect(http.post).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Hoàn tất bàn giao' }));
    fireEvent.click(within(await screen.findByRole('dialog', { name: /Hoàn tất bàn giao\?/ })).getByRole('button', { name: 'Hoàn tất bàn giao' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/hdo/items/5/complete', { rowVersion: 'rv1' }));
    expect(confirmSpy).not.toHaveBeenCalled();
    expect(await screen.findByText(/Đã thực hiện: Hoàn tất bàn giao/)).toBeTruthy();
    confirmSpy.mockRestore();
  });

  it('voiding minutes asks for the reason in a dialog and keeps the 5-character rule', async () => {
    me(['hdo.minutes.sign']);
    http.get.mockResolvedValue(item());
    http.post.mockResolvedValue(item());
    mount(<HandoverItemPage />, '/app/handover-items/5', '/app/handover-items/:id');
    fireEvent.click(await screen.findByRole('button', { name: 'Hủy biên bản' }));
    const dialog = await screen.findByRole('dialog', { name: 'Hủy biên bản' });
    const ok = within(dialog).getAllByRole('button', { name: 'Hủy biên bản' }).at(-1)!;
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'sai' } });
    fireEvent.click(ok);
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.post).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Hủy biên bản' }));
    const d2 = await screen.findByRole('dialog', { name: 'Hủy biên bản' });
    fireEvent.change(within(d2).getByRole('textbox'), { target: { value: 'Sai chỉ số đồng hồ điện' } });
    fireEvent.click(within(d2).getAllByRole('button', { name: 'Hủy biên bản' }).at(-1)!);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/hdo/minutes/9/void', { reason: 'Sai chỉ số đồng hồ điện' }));
  });

  it('phone (390 px): the unit actions sit in a sticky bottom bar with 44 px buttons; the header has none', async () => {
    screenWidth(390);
    me(['hdo.handover.complete']);
    http.get.mockResolvedValue(item());
    mount(<HandoverItemPage />, '/app/handover-items/5', '/app/handover-items/:id');
    const bar = await screen.findByTestId('hdo-action-bar');
    expect(bar.className).toContain('sticky');
    expect(bar.className).toContain('[&_button]:min-h-11');
    expect(within(bar).getByRole('button', { name: 'Hoàn tất bàn giao' })).toBeTruthy();
    expect(screen.getAllByRole('button', { name: 'Hoàn tất bàn giao' })).toHaveLength(1);
  });

  it('checklist: big result toggles, camera capture for photos, upload through the existing document API, then the same results call', async () => {
    me(['hdo.inspection.perform']);
    const insp: Inspection = {
      id: 3, inspectionNo: 'KT-03', itemId: 5, propertyId: 30, templateId: 1, templateCode: 'CL', templateVersionNo: 1, templateName: 'Checklist', inspectionKind: 'WITH_CUSTOMER',
      inspectorUserId: 7, customerPresent: true, startedAt: '2026-12-10T02:00:00Z', completedAt: null, outcome: null, status: 'IN_PROGRESS', note: null, cancelReason: null,
      rowVersion: 'ri', results: [{ id: 1, templateItemId: 11, seqNo: 1, areaCode: 'PK', itemCode: 'PK-01', itemName: 'Sàn gỗ phòng khách', resultType: 'PASS_FAIL', unit: null,
        minValue: null, maxValue: null, photoRequired: 'ALWAYS', isMandatory: true, result: null, numericValue: null, textValue: null, note: null, checkedBy: null, checkedAt: null,
        defectId: null, defectNo: null, photoDocumentIds: [] }],
    };
    http.get.mockImplementation(async (path: string) => {
      if (path === '/hdo/inspections/3') return insp;
      if (path === '/hdo/defect-categories') return [];
      throw new Error(path);
    });
    http.upload.mockResolvedValue({ id: 501 });
    http.put.mockResolvedValue({ ...insp, rowVersion: 'ri2' });
    const it0 = item({ status: 'INSPECTING', inspections: [{ id: 3, inspectionNo: 'KT-03', inspectionKind: 'WITH_CUSTOMER', status: 'IN_PROGRESS', outcome: null,
      startedAt: '2026-12-10T02:00:00Z', completedAt: null, inspectorUserId: 7 }] });
    mount(<InspectionCard item={it0} />);
    fireEvent.click(screen.getByRole('button', { name: 'Ghi kết quả' }));
    const dialog = await screen.findByRole('dialog');
    const pass = await within(dialog).findByRole('radio', { name: 'Đạt' });
    fireEvent.click(pass);
    expect((pass as HTMLInputElement).checked).toBe(true);
    expect(within(dialog).getByText('Hạng mục này bắt buộc ảnh.')).toBeTruthy();
    const camera = within(dialog).getByLabelText('Ảnh PK-01 – Chụp ảnh') as HTMLInputElement;
    expect(camera.getAttribute('capture')).toBe('environment');
    expect(camera.accept).toBe('image/*');
    const photo = new File(['x'], 'san-go.jpg', { type: 'image/jpeg' });
    fireEvent.change(camera, { target: { files: [photo] } });
    expect(within(dialog).getByText('san-go.jpg')).toBeTruthy();
    expect(within(dialog).getByTestId('hdo-checked-count').textContent).toBe('Đã kiểm 1/1');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu kết quả (1)' }));
    await waitFor(() => expect(http.put).toHaveBeenCalled());
    expect(http.upload).toHaveBeenCalledWith('/doc/documents', expect.any(FormData));
    expect(http.put).toHaveBeenCalledWith('/hdo/inspections/3/results', { rowVersion: 'ri', results: [expect.objectContaining({ templateItemId: 11, result: 'PASS', photoDocumentIds: [501] })] });
  });

  it('new defect: photos from the camera and from files are both uploaded, then the same create call', async () => {
    me(['hdo.defect.manage']);
    http.get.mockImplementation(async (path: string) => {
      if (path === '/hdo/defect-categories') return [{ id: 1, categoryCode: 'SAN', categoryName: 'Sàn', defaultSeverity: 'MAJOR', slaDays: 7, isActive: true }];
      throw new Error(path);
    });
    let n = 600;
    http.upload.mockImplementation(async () => ({ id: ++n }));
    http.post.mockResolvedValue({ id: 1, defectNo: 'L-01' });
    mount(<DefectsCard item={item({ status: 'INSPECTING' })} />);
    fireEvent.click(screen.getByRole('button', { name: 'Ghi nhận lỗi' }));
    const dialog = await screen.findByRole('dialog', { name: 'Ghi nhận lỗi' });
    await within(dialog).findByRole('option', { name: 'SAN – Sàn' });
    fireEvent.change(within(dialog).getByLabelText(/Hạng mục/), { target: { value: 'SAN' } });
    fireEvent.change(within(dialog).getByLabelText(/Mô tả/), { target: { value: 'Sàn bị phồng' } });
    fireEvent.change(within(dialog).getByLabelText('Ảnh hiện trạng – Chụp ảnh'), { target: { files: [new File(['a'], 'cam.jpg', { type: 'image/jpeg' })] } });
    fireEvent.change(within(dialog).getByLabelText('Ảnh hiện trạng – Chọn tệp'), { target: { files: [new File(['b'], 'old.png', { type: 'image/png' })] } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Bỏ tệp old.png' }));
    fireEvent.change(within(dialog).getByLabelText('Ảnh hiện trạng – Chọn tệp'), { target: { files: [new File(['c'], 'old2.png', { type: 'image/png' })] } });
    fireEvent.click(within(dialog).getAllByRole('button', { name: 'Ghi nhận lỗi' }).at(-1)!);
    await waitFor(() => expect(http.post).toHaveBeenCalled());
    expect(http.upload).toHaveBeenCalledTimes(2);
    expect(http.post).toHaveBeenCalledWith('/hdo/defects', expect.objectContaining({ itemId: 5, categoryCode: 'SAN', severity: 'MAJOR', description: 'Sàn bị phồng',
      photoDocumentIds: [601, 602] }));
  });
});
