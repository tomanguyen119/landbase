import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import type { BizCatalogue, BizConfig, Recommendation } from '../../../platform/businessModel/api';
import '../../../platform/i18n';
import { BusinessModelPage } from './BusinessModelPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const catalogue: BizCatalogue = {
  version: 'BMC-TEST', roleTemplates: [],
  enterpriseTypes: [
    { code: 'DEVELOPER', name: 'Chủ đầu tư dự án bất động sản', description: 'CĐT', required: ['sales'], recommended: [], roles: ['CEO'], gaps: [] },
    { code: 'LEASING', name: 'Công ty cho thuê bất động sản', description: 'Cho thuê', required: ['crm'], recommended: [], roles: [], gaps: ['Hợp đồng thuê'] },
  ],
  modules: [],
};
const config = (p: Partial<BizConfig> = {}): BizConfig => ({
  versionNo: 0, catalogueVersion: 'BMC-TEST', enterpriseTypes: [], primaryEnterpriseType: null, notes: null, setupCompletedAt: null, legalEntityProfiles: [],
  modules: [
    { key: 'admin', name: 'Quản trị hệ thống', menuGroup: 'Quản trị', description: '', isCore: true, dependsOn: [], enabled: true, reason: null, changedAt: null },
    { key: 'land', name: 'Đất đai', menuGroup: 'Đất đai & đầu tư', description: 'Sổ thửa đất', isCore: false, dependsOn: [], enabled: false,
      reason: 'Không làm đất', changedAt: '2026-12-20T00:00:00Z' },
  ], ...p,
});
const recommendation: Recommendation = {
  catalogueVersion: 'BMC-TEST', enterpriseTypes: ['LEASING'], menuGroups: [], workflows: [{ code: 'PAYMENT_REQUEST', module: 'finance', adminRoute: '/app/admin/workflows' }],
  dashboards: [], reports: [], gaps: ['Công ty cho thuê bất động sản: Hợp đồng thuê'],
  roles: [{ code: 'CEO', name: 'Chủ tịch / Tổng giám đốc', department: 'Ban điều hành', existsInTenant: false, adminRoute: '/app/admin/roles' }],
  modules: [{ key: 'crm', name: 'Khách hàng (CRM)', menuGroup: 'Khách hàng & giao dịch', level: 'REQUIRED', because: ['LEASING'], currentlyEnabled: true }],
};

function setup(cfg: BizConfig, perms: string[]) {
  useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: true, workingLegalEntityIds: [1], permissions: perms, stepUpUntil: null } });
  http.get.mockImplementation((path: string) => Promise.resolve(
    path.endsWith('/catalogue') ? catalogue : path.endsWith('/recommendation') ? recommendation : path.endsWith('/history')
      ? { items: [], page: 1, pageSize: 20, total: 0 } : path === '/core/legal-entities' ? [] : cfg));
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter><ToastProvider><ConfirmProvider><BusinessModelPage /></ConfirmProvider></ToastProvider></MemoryRouter></QueryClientProvider>);
}

describe('business model page (ADR-112)', () => {
  afterEach(() => { cleanup(); vi.clearAllMocks(); useAuthStore.setState({ me: null }); });

  it('opens the wizard on first setup, shows the recommendation with gaps and applies with a reason and the version seen', async () => {
    http.post.mockResolvedValue({ config: config({ versionNo: 1 }), recommendation, enabled: ['crm'], disabled: ['land'] });
    setup(config(), ['core.bizconfig.view', 'core.bizconfig.manage']);
    expect(await screen.findByText('Chưa thiết lập')).toBeTruthy();
    fireEvent.click(screen.getByLabelText('Công ty cho thuê bất động sản'));
    fireEvent.click(screen.getByRole('button', { name: 'Tiếp' }));
    expect(await screen.findByText('Công ty cho thuê bất động sản: Hợp đồng thuê')).toBeTruthy();
    expect(screen.getByText(/Chủ tịch \/ Tổng giám đốc \(CEO\) · chưa tạo/)).toBeTruthy();
    expect(http.get).toHaveBeenCalledWith('/core/business-model/recommendation', { types: 'LEASING' }, expect.anything());
    fireEvent.click(screen.getByRole('button', { name: 'Tiếp' }));
    fireEvent.change(screen.getByLabelText(/Lý do thay đổi/), { target: { value: 'Thiết lập cho công ty cho thuê' } });
    fireEvent.click(screen.getByRole('button', { name: 'Áp dụng khuyến nghị' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/core/business-model/apply-recommendation', expect.objectContaining({
      enterpriseTypes: ['LEASING'], disableNotRecommended: true, reason: 'Thiết lập cho công ty cho thuê', expectedVersionNo: 0 })));
  });

  it('lists modules with their state; a viewer cannot switch them and core modules have no switch', async () => {
    setup(config({ setupCompletedAt: '2026-12-20T00:00:00Z', enterpriseTypes: ['DEVELOPER'], primaryEnterpriseType: 'DEVELOPER', versionNo: 3 }),
      ['core.bizconfig.view']);
    expect(await screen.findByText('Sổ thửa đất')).toBeTruthy();
    expect(screen.getByText('Lõi – luôn bật')).toBeTruthy();
    expect(screen.getByText('Không làm đất')).toBeTruthy();
    const sw = screen.getByRole('switch', { name: 'Đang tắt' });
    expect((sw as HTMLButtonElement).disabled).toBe(true);
  });
});
