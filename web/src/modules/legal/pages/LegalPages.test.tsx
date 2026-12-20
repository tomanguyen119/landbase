import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import type { DocType, LegalDocument, SalesGateView } from '../api';
import { LegalDocumentsPage } from './LegalDocumentsPage';
import { LegalDocumentTypesPage } from './LegalDocumentTypesPage';
import { SalesGatePage } from './SalesGatePage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), upload: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const base: LegalDocument = {
  id: 1, legalEntityId: 1, projectId: 7, subdivisionId: null, typeId: 3, typeCode: 'GPXD', typeName: 'Giấy phép xây dựng', category: 'CONSTRUCTION',
  documentNo: 'GP-01', issuedBy: 'Sở Xây dựng', issuedDate: '2025-01-10', effectiveFrom: null, expiryDate: '2026-01-10', summary: null, documentId: 9,
  status: 'EXPIRED', verifiedBy: 4, verifiedAt: '2025-01-12T08:00:00Z', supersededById: null, createdBy: 2, createdAt: '2025-01-11T08:00:00Z',
  isExpired: true, daysToExpiry: null, masked: false, rowVersion: 'AA==',
};
const soon: LegalDocument = { ...base, id: 2, documentNo: 'QD-02', status: 'VERIFIED', expiryDate: '2027-01-05', isExpired: false, daysToExpiry: 16 };
const noExpiry: LegalDocument = { ...base, id: 3, documentNo: 'GCN-03', status: 'DRAFT', expiryDate: null, isExpired: false, daysToExpiry: null,
  verifiedBy: null, verifiedAt: null };

function setup(ui: ReactNode, permissions: string[], route = '/') {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}><MemoryRouter initialEntries={[route]}><ToastProvider><ConfirmProvider>{ui}</ConfirmProvider></ToastProvider></MemoryRouter></QueryClientProvider>,
  );
}

describe('LegalDocumentsPage (wave 2)', () => {
  afterEach(cleanup);

  it('lists documents in a DataTable with status badges and expiry highlighting only where an expiry date exists', async () => {
    http.get.mockReset().mockImplementation((path: string) => Promise.resolve(
      path === '/prj/projects' ? { items: [{ id: 7, projectCode: 'DA1', projectName: 'Dự án 1' }], page: 1, pageSize: 200, total: 1 }
        : path === '/lgl/document-types' ? [] : { items: [base, soon, noExpiry], page: 1, pageSize: 50, total: 3 }));
    setup(<LegalDocumentsPage />, ['lgl.document.view']);
    await screen.findByRole('option', { name: 'DA1 · Dự án 1' });
    fireEvent.change(screen.getByLabelText('Chọn dự án', { selector: 'select' }), { target: { value: '7' } });
    await screen.findByText('GCN-03');
    const table = screen.getByRole('table', { name: 'Giấy tờ pháp lý' });
    const rows = within(table).getAllByRole('row');
    expect(rows).toHaveLength(4);
    expect(within(rows[1]!).getByText('Quá hạn')).toBeTruthy();
    expect(within(rows[2]!).getByText('Sắp hết hạn')).toBeTruthy();
    expect(within(rows[2]!).getByText('còn 16 ngày')).toBeTruthy();
    expect(within(rows[3]!).queryByText('Quá hạn')).toBeNull();
    expect(within(rows[3]!).queryByText('Sắp hết hạn')).toBeNull();
    expect(within(rows[1]!).getByText('Hết hạn')).toBeTruthy(); // status badge EXPIRED
    expect(within(rows[3]!).getByText('Nháp')).toBeTruthy();
  });

  it('opens the quick view with the timeline from the keyboard (Enter on the row)', async () => {
    http.get.mockReset().mockImplementation((path: string) => Promise.resolve(
      path === '/prj/projects' ? { items: [{ id: 7, projectCode: 'DA1', projectName: 'Dự án 1' }], page: 1, pageSize: 200, total: 1 }
        : path === '/lgl/document-types' ? [] : { items: [base], page: 1, pageSize: 50, total: 1 }));
    setup(<LegalDocumentsPage />, ['lgl.document.view', 'lgl.document.verify']);
    await screen.findByRole('option', { name: 'DA1 · Dự án 1' });
    fireEvent.change(screen.getByLabelText('Chọn dự án', { selector: 'select' }), { target: { value: '7' } });
    const row = await screen.findByRole('row', { name: 'Xem chi tiết giấy tờ GP-01' });
    row.focus();
    fireEvent.keyDown(row, { key: 'Enter' });
    const drawer = await screen.findByRole('dialog', { name: 'GPXD · GP-01' });
    const timeline = within(drawer).getByRole('list', { name: 'Dòng thời gian' });
    const items = within(timeline).getAllByRole('listitem').map((li) => li.textContent);
    expect(items[0]).toContain('Cơ quan cấp ký ban hành');
    expect(items.some((x) => x?.includes('Đã xác minh'))).toBe(true);
    expect(items[items.length - 1]).toContain('Đã hết hạn');
    // EXPIRED documents can be revoked by a verifier, from the drawer as well.
    expect(within(drawer).getByRole('button', { name: 'Thu hồi' })).toBeTruthy();
  });
});

describe('LegalDocumentTypesPage (wave 2)', () => {
  afterEach(cleanup);
  const type: DocType = { id: 5, typeCode: 'GPXD', typeName: 'Giấy phép xây dựng', category: 'CONSTRUCTION', hasExpiry: true, status: 'ACTIVE', rowVersion: 'AQ==' };

  it('asks in a dialog before deactivating; cancelling sends nothing, confirming sends the same PUT as before', async () => {
    http.get.mockReset().mockResolvedValue([type]);
    http.put.mockReset().mockResolvedValue({ ...type, status: 'INACTIVE' });
    setup(<LegalDocumentTypesPage />, ['lgl.doctype.manage']);
    fireEvent.click(await screen.findByRole('button', { name: 'Ngừng dùng' }));
    let dlg = await screen.findByRole('dialog', { name: /Ngừng dùng loại giấy tờ GPXD\?/ });
    fireEvent.click(within(dlg).getByRole('button', { name: 'Hủy' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.put).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Ngừng dùng' }));
    dlg = await screen.findByRole('dialog', { name: /Ngừng dùng loại giấy tờ GPXD\?/ });
    fireEvent.click(within(dlg).getByRole('button', { name: 'Ngừng dùng' }));
    await waitFor(() => expect(http.put).toHaveBeenCalledWith('/lgl/document-types/5', {
      typeCode: 'GPXD', typeName: 'Giấy phép xây dựng', category: 'CONSTRUCTION', hasExpiry: true, status: 'INACTIVE', rowVersion: 'AQ==' }));
  });
});

describe('SalesGatePage (wave 2)', () => {
  afterEach(cleanup);
  const gate: SalesGateView = {
    subdivisionId: 11, projectId: 7, subdivisionCode: 'PK1', subdivisionName: 'Phân khu 1', currentLevel: 'CLOSED', ruleConfigured: true, ruleVersionId: 3,
    ruleProblem: null, readyLevel: 'CLOSED',
    levels: [{ level: 'CLOSED', ready: true, gaps: [] }, { level: 'HOLD', ready: false, gaps: [{ gateLevel: 'HOLD', requirementCode: 'GPXD', reason: 'DOCUMENT_EXPIRED' }] },
      { level: 'DEPOSIT', ready: false, gaps: [] }, { level: 'CONTRACT', ready: false, gaps: [] }],
    requirements: [{ gateLevel: 'HOLD', code: 'GPXD', name: 'Giấy phép xây dựng', checkId: 1 }],
    checks: [{ id: 1, gateLevel: 'HOLD', requirementCode: 'GPXD', requirementName: 'Giấy phép xây dựng', required: true, status: 'SATISFIED', legalDocumentId: 1,
      documentNo: 'GP-01', documentStatus: 'EXPIRED', documentExpiryDate: '2026-01-10', preparedBy: 2, preparedAt: null, confirmedBy: null, confirmedAt: null,
      note: null, problem: 'DOCUMENT_EXPIRED', rowVersion: 'AA==' }],
    pendingDecision: null, decisions: [], warnings: ['HOLD/GPXD: giấy tờ GP-01 đã hết hạn.'],
  };

  it('shows the missing-documents warning computed by the server and the checklist as a DataTable', async () => {
    http.get.mockReset().mockImplementation((path: string) => Promise.resolve(
      path === '/prj/projects' ? { items: [], page: 1, pageSize: 200, total: 0 } : path.endsWith('/subdivisions') ? [] : gate));
    setup(<SalesGatePage />, ['lgl.salesgate.view'], '/?projectId=7&subdivisionId=11');
    const panel = await screen.findByRole('region', { name: 'Hồ sơ còn thiếu để mở mức Giữ chỗ' });
    expect(within(panel).getByText('Giấy phép xây dựng')).toBeTruthy();
    expect(within(panel).getByText(/Giấy tờ đã hết hạn/)).toBeTruthy();
    const table = screen.getByRole('table', { name: 'Danh mục hồ sơ' });
    expect(within(table).getByText('Đạt')).toBeTruthy();
    expect(screen.getByText('HOLD/GPXD: giấy tờ GP-01 đã hết hạn.')).toBeTruthy();
  });

  it('shows no missing-documents panel when every level is ready', async () => {
    const ready = { ...gate, levels: gate.levels.map((l) => ({ ...l, ready: true, gaps: [] })), warnings: [] };
    http.get.mockReset().mockImplementation((path: string) => Promise.resolve(
      path === '/prj/projects' ? { items: [], page: 1, pageSize: 200, total: 0 } : path.endsWith('/subdivisions') ? [] : ready));
    setup(<SalesGatePage />, ['lgl.salesgate.view'], '/?projectId=7&subdivisionId=11');
    await screen.findByRole('table', { name: 'Danh mục hồ sơ' });
    expect(screen.queryByRole('region', { name: /Hồ sơ còn thiếu/ })).toBeNull();
  });
});
