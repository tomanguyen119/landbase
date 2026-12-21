import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { HttpError } from '../../../platform/http/errors';
import { useAuthStore } from '../../../platform/auth/authStore';
import '../../../platform/i18n';
import { ProjectDetailPage } from './ProjectDetailPage';
import { ProjectListPage } from './ProjectListPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const project = {
  id: 4, legalEntityId: 1, projectCode: 'DA-04', projectName: 'Khu đô thị Sông Xanh', shortName: null, projectType: 'RESIDENTIAL_APARTMENT', provinceCode: '79',
  wardCode: null, address: null, landAreaM2: 12000, grossFloorAreaM2: null, plannedUnits: 320, projectDirectorUserId: null, startDate: null,
  expectedHandoverDate: null, status: 'IN_PROGRESS', description: null, createdAt: '2026-01-01T00:00:00Z', rowVersion: 'r',
  phases: [{ id: 1, projectId: 4, phaseCode: 'GD1', phaseName: 'Giai đoạn 1', sortOrder: 1, plannedStart: null, plannedEnd: null, status: 'COMPLETED', rowVersion: 'p' }],
};

function setup(permissions: string[], path: string, element: ReactNode, url: string, extra: Record<string, unknown> = {}) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const routes: Record<string, unknown> = {
    '/prj/projects': { items: [project], page: 1, pageSize: 50, total: 1 },
    '/prj/projects/4': project,
    '/prj/projects/4/subdivisions': [],
    '/prj/projects/4/members': [],
    '/prop/status-catalog': { dimensions: [], transitions: [], constraints: [] },
    '/prop/inventory/summary': [],
    ...extra,
  };
  http.get.mockReset().mockImplementation((p: string) => {
    if (p in routes) return routes[p] instanceof Error ? Promise.reject(routes[p]) : Promise.resolve(routes[p]);
    if (p.startsWith('/core/custom-fields')) return Promise.resolve([]);
    return Promise.reject(new Error(`unexpected ${p}`));
  });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={[url]}>
        <Routes>
          <Route path={path} element={element} />
          <Route path="/app/projects/:id" element={<p>Trang dự án</p>} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('ProjectListPage', () => {
  afterEach(cleanup);
  it('shows projects in a DataTable and opens a row with Enter', async () => {
    setup(['prj.project.view'], '/app/projects', <ProjectListPage />, '/app/projects');
    const table = await screen.findByRole('table', { name: 'Dự án' });
    expect(within(table).getByRole('columnheader', { name: /Mã/ })).toBeTruthy();
    const row = await within(table).findByRole('row', { name: 'DA-04 – Khu đô thị Sông Xanh' });
    expect(screen.getByText('1 dự án')).toBeTruthy();
    expect(within(row).getByText('Căn hộ chung cư')).toBeTruthy();
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByText('Trang dự án')).toBeTruthy();
  });
});

describe('ProjectDetailPage', () => {
  afterEach(cleanup);
  const path = '/app/projects/:id';

  it('renders the header facts and the section tabs', async () => {
    setup(['prj.project.view'], path, <ProjectDetailPage />, '/app/projects/4');
    expect(await screen.findByRole('heading', { name: 'Khu đô thị Sông Xanh' })).toBeTruthy();
    const tabs = screen.getByRole('tablist', { name: 'Các phần của dự án' });
    expect(within(tabs).getAllByRole('tab').map((t) => t.textContent)).toEqual(
      expect.arrayContaining([expect.stringContaining('Tổng quan'), expect.stringContaining('Pháp lý'), expect.stringContaining('Đầu tư & ngân sách')]),
    );
    const facts = document.querySelector('dl[aria-label="Số liệu chính của dự án"]') as HTMLElement;
    expect(within(facts).getByText('1/1')).toBeTruthy();
  });

  it('members: no tab and no request without prj.member.manage; a 403 is a calm note, not an error box', async () => {
    setup(['prj.project.view'], path, <ProjectDetailPage />, '/app/projects/4?tab=members');
    await screen.findByRole('heading', { name: 'Khu đô thị Sông Xanh' });
    expect(screen.queryByRole('tab', { name: /Thành viên/ })).toBeNull();
    expect(http.get.mock.calls.some(([p]) => String(p).endsWith('/members'))).toBe(false);
    cleanup();

    setup(['prj.project.view', 'prj.member.manage'], path, <ProjectDetailPage />, '/app/projects/4?tab=members', {
      '/prj/projects/4/members': new HttpError(403, 'FORBIDDEN', 'Forbidden'),
    });
    expect(await screen.findByText('Bạn không có quyền xem thành viên của dự án này.')).toBeTruthy();
    expect(screen.queryByText('FORBIDDEN')).toBeNull();
  });

  it('investment tab is honest: no figures, names CR-UI-013, budget only with bud.budget.view', async () => {
    setup(['prj.project.view'], path, <ProjectDetailPage />, '/app/projects/4?tab=investment');
    expect(await screen.findByText('Chưa có dữ liệu cơ cấu vốn và giải ngân')).toBeTruthy();
    expect(screen.getByText(/CR-UI-013/)).toBeTruthy();
    expect(screen.queryByRole('link', { name: /ngân sách/i })).toBeNull();
    expect(http.get.mock.calls.some(([p]) => String(p).startsWith('/bud/') || String(p).startsWith('/ivm/'))).toBe(false);
  });

  it('investment tab with ivm.case.view: approved case of THIS project headlines, other projects and cancelled cases are left out', async () => {
    const c = (id: number, projectId: number | null, status: string, total: number, approvedAt: string | null) => ({
      id, caseNo: `PA-${id}`, title: `Phương án ${id}`, projectId, totalInvestment: total, expectedRevenue: 0, expectedProfit: 0, irrPct: null, paybackMonths: null, status, approvedAt,
    });
    setup(['prj.project.view', 'ivm.case.view'], path, <ProjectDetailPage />, '/app/projects/4?tab=investment', {
      '/ivm/cases': [c(1, 4, 'APPROVED', 1e9, '2026-01-01T00:00:00Z'), c(2, 4, 'APPROVED', 2e9, '2026-06-01T00:00:00Z'), c(3, 9, 'APPROVED', 9e9, '2026-07-01T00:00:00Z'), c(4, 4, 'CANCELLED', 5e9, null)],
    });
    expect(await screen.findByText(/phương án đã duyệt gần nhất PA-2/)).toBeTruthy();
    const table = screen.getByRole('table', { name: 'Phương án đầu tư của dự án' });
    expect(within(table).queryByText('PA-3')).toBeNull();
    expect(within(table).queryByText('PA-4')).toBeNull();
    expect(within(table).getByText('PA-1')).toBeTruthy();
    expect(screen.getByText(/CR-UI-013/)).toBeTruthy();
  });

  it('legal documents are only fetched and shown with lgl.document.view', async () => {
    setup(['prj.project.view'], path, <ProjectDetailPage />, '/app/projects/4?tab=legal');
    await screen.findByRole('heading', { name: 'Khu đô thị Sông Xanh' });
    expect(screen.queryByText('Hồ sơ pháp lý của dự án')).toBeNull();
    expect(http.get.mock.calls.some(([p]) => p === '/lgl/legal-documents')).toBe(false);
    cleanup();

    setup(['prj.project.view', 'lgl.document.view'], path, <ProjectDetailPage />, '/app/projects/4?tab=legal', {
      '/lgl/legal-documents': { items: [], page: 1, pageSize: 100, total: 0 },
    });
    expect(await screen.findByText('Hồ sơ pháp lý của dự án')).toBeTruthy();
    expect(http.get).toHaveBeenCalledWith('/lgl/legal-documents', { projectId: 4, page: 1, pageSize: 100 }, expect.anything());
  });
  it('lifecycle tab (ADR-113): empty project offers the template only with prj.lifecycle.manage', async () => {
    const empty = { projectId: 4, projectStatus: 'PLANNING', stages: [], currentStageCode: null, completedStages: 0, skippedStages: 0, totalStages: 0 };
    setup(['prj.project.view'], path, <ProjectDetailPage />, '/app/projects/4?tab=lifecycle', { '/prj/projects/4/lifecycle': empty });
    expect(await screen.findByText('Dự án chưa có vòng đời')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Khởi tạo vòng đời' })).toBeNull();
    cleanup();
    setup(['prj.project.view', 'prj.lifecycle.manage'], path, <ProjectDetailPage />, '/app/projects/4?tab=lifecycle', { '/prj/projects/4/lifecycle': empty });
    expect(await screen.findByRole('button', { name: 'Khởi tạo vòng đời' })).toBeTruthy();
  });

  it('lifecycle tab: shows the current stage, its checklist and only the allowed actions', async () => {
    const chk = (id: number, name: string, status: string, isRequired = true) => ({ id, stageId: 10, projectId: 4, checkCode: `C${id}`, checkName: name, sortOrder: id,
      isRequired, requiresEvidence: false, status, evidenceDocumentId: null, doneBy: null, doneAt: null, note: null, rowVersion: 'c' });
    const stage = (id: number, name: string, status: string, checks: unknown[], open: number) => ({ id, projectId: 4, stageCode: `S${id}`, stageName: name, sortOrder: id,
      plannedStart: null, plannedEnd: null, actualStart: null, actualEnd: null, ownerUserId: null, status, completedBy: null, completedAt: null, statusReason: null,
      note: null, rowVersion: 's', checks, openRequiredChecks: open });
    const lc = { projectId: 4, projectStatus: 'PLANNING', currentStageCode: 'S10', completedStages: 1, skippedStages: 0, totalStages: 2,
      stages: [stage(9, 'Nghiên cứu thị trường', 'COMPLETED', [], 0), stage(10, 'Thẩm định pháp lý đất', 'IN_PROGRESS', [chk(1, 'Pháp lý đã xác minh', 'PENDING')], 1)] };
    setup(['prj.project.view', 'prj.lifecycle.manage'], path, <ProjectDetailPage />, '/app/projects/4?tab=lifecycle', { '/prj/projects/4/lifecycle': lc });
    expect(await screen.findByText('Đang thực hiện: Thẩm định pháp lý đất')).toBeTruthy();
    expect(screen.getByText(/còn 1 mục bắt buộc chưa xong/)).toBeTruthy();
    const list = screen.getByRole('list', { name: 'Danh mục kiểm tra – Thẩm định pháp lý đất' });
    expect(within(list).getByText('Pháp lý đã xác minh')).toBeTruthy();
    expect(within(list).getByRole('button', { name: 'Không áp dụng' })).toBeTruthy();
    // Required check pending: no "Hoàn thành" yet; the completed stage is never reopened – it offers only an adjustment stage (LD-041).
    expect(screen.queryByRole('button', { name: 'Hoàn thành' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Mở lại' })).toBeNull();
    expect(screen.getAllByRole('button', { name: 'Lập giai đoạn điều chỉnh' })).toHaveLength(1);
  });
  it('status dialog offers only the moves the server allows (ADR-113)', async () => {
    setup(['prj.project.view', 'prj.project.status.change'], path, <ProjectDetailPage />, '/app/projects/4?tab=structure', {
      '/prj/projects/4/status-targets': ['PRE_DEVELOPMENT', 'SUSPENDED', 'CANCELLED'],
    });
    fireEvent.click(await screen.findByRole('button', { name: 'Đổi trạng thái' }));
    const select = (await screen.findByLabelText(/Trạng thái mới/)) as HTMLSelectElement;
    await screen.findByRole('option', { name: 'Chuẩn bị đầu tư' });
    expect([...select.options].map((o) => o.textContent)).toEqual(['Chuẩn bị đầu tư', 'Tạm dừng', 'Đã hủy']);
  });
});
