import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { canMarkNotApplicable, type LegalRiskDashboard } from '../api';
import { LegalRiskDashboardPage } from './LegalRiskDashboardPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const dashboard: LegalRiskDashboard = {
  asOf: '2026-12-21', withinDays: 30, high: 1, medium: 1, low: 0,
  projects: [{ projectId: 7, projectCode: 'DA1', projectName: 'Dự án 1', draft: 0, verified: 2, expiringSoon: 1, lapsed: 0, revoked: 1, gatesOpen: 1,
    gatesAboveDossier: 1, pendingDecisions: 0, riskLevel: 'H' }],
  items: [
    { severity: 'H', code: 'GATE_ABOVE_DOSSIER', projectId: 7, subdivisionId: 11, legalDocumentId: null, message: 'Phân khu T1: cổng đang mở HOLD' },
    { severity: 'M', code: 'DOCUMENT_EXPIRING', projectId: 7, subdivisionId: null, legalDocumentId: 3, message: 'Bảo lãnh BL-1 hết hạn sau 5 ngày' },
  ],
};

describe('LegalRiskDashboardPage (ADR-115)', () => {
  afterEach(cleanup);

  it('shows the server-computed risks by severity with a link to the sales gate', async () => {
    useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1],
      permissions: ['lgl.risk.view'], stepUpUntil: null });
    http.get.mockReset().mockImplementation((path: string) => Promise.resolve(
      path === '/prj/projects' ? { items: [{ id: 7, projectCode: 'DA1', projectName: 'Dự án 1' }], page: 1, pageSize: 200, total: 1 } : dashboard));
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter><LegalRiskDashboardPage /></MemoryRouter></QueryClientProvider>);
    const table = await screen.findByRole('table', { name: 'Danh sách rủi ro' });
    const rows = within(table).getAllByRole('row');
    expect(within(rows[1]!).getByText('Cổng mở vượt hồ sơ')).toBeTruthy();
    expect(within(rows[1]!).getByRole('link').getAttribute('href')).toBe('/app/sales-gate?projectId=7&subdivisionId=11');
    expect(within(rows[2]!).getByText('Giấy tờ sắp hết hạn')).toBeTruthy();
    expect(screen.getByRole('table', { name: 'Theo dự án' })).toBeTruthy();
    expect(http.get).toHaveBeenCalledWith('/lgl/risk-dashboard', { projectId: undefined, withinDays: 30 }, expect.anything());
  });

  it('offers "not applicable" only for internal steps or legal items the rule marks waivable', () => {
    expect(canMarkNotApplicable({ requirementKind: 'LEGAL_MANDATORY', notApplicableAllowed: false })).toBe(false);
    expect(canMarkNotApplicable({ requirementKind: 'LEGAL_MANDATORY', notApplicableAllowed: true })).toBe(true);
    expect(canMarkNotApplicable({ requirementKind: 'INTERNAL', notApplicableAllowed: true })).toBe(true);
  });
});
