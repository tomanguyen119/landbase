import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAiContextStore } from '../../../platform/ai-context/aiContextStore';
import { useAuthStore } from '../../../platform/auth/authStore';
import { PARCEL_SECTIONS, ParcelInfoPanel } from './ParcelInfoPanel';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const parcel = { id: 7, parcelCode: 'HN-001', parcelName: 'Khu đất Đông Anh', projectId: 3, province: 'Hà Nội', district: null, ward: 'Phúc Thịnh',
  address: 'Thôn 1', mapSheetNo: '12', parcelNo: '345', areaM2: 12345.6, landUsePurpose: 'ODT', useTerm: 'Lâu dài', certificateNo: 'CS 01234',
  certificateDocumentId: 55, legalStatus: 'VERIFIED', verifiedAt: '2026-11-01T03:00:00Z', note: null, statusReason: null };

function routes(path: string) {
  if (path === '/land/parcels/7') return parcel;
  if (path === '/prj/projects/3') return { id: 3, projectCode: 'DA-01', projectName: 'Dự án Đông Anh', status: 'ACTIVE', address: null, landAreaM2: null };
  if (path === '/lgl/legal-documents') return { items: [{ id: 1, typeName: 'Quyết định giao đất', documentNo: 'QĐ-12', issuedBy: 'UBND', issuedDate: '2025-05-02', status: 'VERIFIED', isExpired: false, masked: false }], total: 1 };
  if (path === '/ivm/cases') return [{ id: 9, caseNo: 'PA-01', title: 'Phương án A', status: 'APPROVED', parcels: [{ parcelId: 7 }] }, { id: 10, caseNo: 'PA-02', title: 'Khác', status: 'DRAFT', parcels: [{ parcelId: 8 }] }];
  if (path === '/doc/documents/55') return { id: 55, title: 'GCN HN-001.pdf', category: 'LEGAL', currentVersionNo: 1 };
  if (path === '/core/audit-log') return { items: [{ id: 1, createdAt: '2026-11-01T03:00:00Z', action: 'VERIFY', userFullName: 'Trần B', userName: 'b' }], total: 1 };
  throw new Error(`unexpected ${path}`);
}

function renderPanel() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter><ParcelInfoPanel parcelId={7} /></MemoryRouter></QueryClientProvider>);
}
const section = (id: string) => document.querySelector(`[data-section="${id}"]`) as HTMLElement;
const me = (permissions: string[]) => useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });

describe('ParcelInfoPanel (ADR-110)', () => {
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });
  beforeEach(() => { http.get.mockReset().mockImplementation(async (path: string) => routes(path)); });

  it('fills every section from existing APIs or says why there is no data', async () => {
    me(['land.parcel.view', 'prj.project.view', 'lgl.document.view', 'ivm.case.view', 'doc.document.view', 'core.audit.view', 'ai.assistant.use']);
    renderPanel();
    await screen.findByRole('heading', { name: 'Khu đất Đông Anh' });
    expect([...document.querySelectorAll('[data-section]')].map((s) => s.getAttribute('data-section'))).toEqual([...PARCEL_SECTIONS]);
    expect(within(section('area')).getByText(/12\.345,6 m²/)).toBeTruthy();
    expect(within(section('landUse')).getByText('ODT')).toBeTruthy();
    expect(within(section('location')).getByText(/chưa có ranh giới/)).toBeTruthy();
    await waitFor(() => expect(within(section('legal')).getByText('QĐ-12')).toBeTruthy());
    await waitFor(() => expect(within(section('projects')).getByText(/Dự án Đông Anh/)).toBeTruthy());
    expect(within(section('projects')).getByText('PA-01')).toBeTruthy();
    expect(within(section('projects')).queryByText('PA-02')).toBeNull();
    await waitFor(() => expect(within(section('documents')).getByText('GCN HN-001.pdf')).toBeTruthy());
    await waitFor(() => expect(within(section('history')).getByText(/Xác minh · Trần B/)).toBeTruthy());
    for (const id of ['owner', 'planning', 'transactions']) expect(section(id).querySelector('[data-nodata]'), id).not.toBeNull();
    expect(within(section('planning')).getByText(/CR-UI-002/)).toBeTruthy();
    expect(within(section('ai')).getByText(/suy luận, cần xác minh/)).toBeTruthy();
    // The assistant knows which parcel is on screen (AI context protocol).
    expect(useAiContextStore.getState().entity).toEqual({ type: 'land.Parcel', id: 7, label: 'HN-001' });
    expect(http.get).toHaveBeenCalledWith('/core/audit-log', expect.objectContaining({ entityName: 'land.Parcel', entityId: 7 }), expect.anything());
    expect(http.post).not.toHaveBeenCalled();
  });

  it('does not call APIs the user may not read and explains the missing permission', async () => {
    me(['land.parcel.view']);
    renderPanel();
    await screen.findByRole('heading', { name: 'Khu đất Đông Anh' });
    expect(within(section('legal')).getByText(/lgl\.document\.view/)).toBeTruthy();
    expect(within(section('history')).getByText(/core\.audit\.view/)).toBeTruthy();
    expect(within(section('documents')).getByText(/doc\.document\.view/)).toBeTruthy();
    expect(within(section('ai')).getByText(/ai\.assistant\.use/)).toBeTruthy();
    expect(http.get.mock.calls.map((c) => c[0])).toEqual(['/land/parcels/7']);
  });

  it('needs the parcel view permission', () => {
    me([]);
    renderPanel();
    expect(screen.getByText(/land\.parcel\.view/)).toBeTruthy();
    expect(http.get).not.toHaveBeenCalled();
  });
});
