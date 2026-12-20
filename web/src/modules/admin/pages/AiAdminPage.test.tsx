import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { currentMonth } from '../aiApi';
import { AiAdminPage } from './AiAdminPage';
import { AiEvalPage } from './AiEvalPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const month = currentMonth();
const data: Record<string, unknown> = {
  '/ai/admin/settings': { aiEnabled: true, disabledReason: null, updatedAt: '2026-12-01T02:00:00Z' },
  '/ai/admin/providers': [
    { id: 1, providerCode: 'ANTHROPIC', displayName: 'Anthropic', baseUrl: null, apiKeySecretName: 'AI_KEY_MAIN', dataResidency: 'FOREIGN', isActive: true, secretPresent: true },
    { id: 2, providerCode: 'ANTHROPIC', displayName: 'Dự phòng', baseUrl: null, apiKeySecretName: 'AI_KEY_BACKUP', dataResidency: 'FOREIGN', isActive: true, secretPresent: false },
  ],
  '/ai/admin/models': [{ id: 3, providerId: 1, modelKey: 'model-a', displayName: 'Model A', capabilitiesJson: '{}', maxOutputTokens: 8192, inputCostPerMTok: 3,
    outputCostPerMTok: 15, cacheReadCostPerMTok: 0, cacheWriteCostPerMTok: 0, billingCurrency: 'USD', status: 'ACTIVE' }],
  '/ai/admin/budgets': [{ id: 4, periodMonth: month, costLimit: 100, usedCost: 85, reservedCost: 2, softLimitPct: 80, currency: 'USD' }],
  '/ai/admin/usage/report': { periodMonth: month, groupBy: 'agent', calls: 40, tokensIn: 1000, tokensOut: 500, cost: 85,
    rows: [{ key: 'CONTRACT', label: 'Trợ lý hợp đồng', calls: 30, tokensIn: 800, tokensOut: 400, cost: 60, errors: 1 },
      { key: 'GENERAL', label: 'Trợ lý chung', calls: 10, tokensIn: 200, tokensOut: 100, cost: 25, errors: 0 }] },
};

function mount(permissions: string[], node = <AiAdminPage />) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter>{node}</MemoryRouter></QueryClientProvider>);
}

describe('AiAdminPage (design system)', () => {
  afterEach(cleanup);
  beforeEach(() => {
    http.get.mockReset().mockImplementation((path: string) => (path in data ? Promise.resolve(data[path]) : Promise.reject(new Error(`unexpected ${path}`))));
  });

  it('opens on the overview: AI status, API-key state counts, budget meter and usage charts', async () => {
    mount(['ai.usage.view']);
    expect(screen.getByRole('heading', { level: 1, name: 'Quản trị AI' })).toBeTruthy();
    expect(screen.getByRole('tab', { name: 'Tổng quan', selected: true })).toBeTruthy();
    expect(await screen.findByText('1/2 đã cấu hình khóa API')).toBeTruthy();
    const meter = await screen.findByRole('meter');
    expect(meter.getAttribute('aria-valuenow')).toBe('87');
    expect(screen.getByText('Đạt ngưỡng cảnh báo')).toBeTruthy();
    await waitFor(() => expect(screen.getAllByTestId('bar-hit').length).toBeGreaterThan(0));
    // Request-level history does not exist on the server: said honestly, nothing invented.
    expect(screen.getByText(/chưa có nhật ký từng yêu cầu/)).toBeTruthy();
  });

  it('shows only whether an API key is configured – never a key – in a data table', async () => {
    mount(['ai.usage.view']);
    fireEvent.click(screen.getByRole('tab', { name: 'Nhà cung cấp' }));
    const table = await screen.findByRole('table', { name: 'Nhà cung cấp' });
    expect(await within(table).findByText('Đã cấu hình')).toBeTruthy();
    expect(within(table).getByText('Chưa cấu hình')).toBeTruthy();
    expect(within(table).getByText('AI_KEY_MAIN')).toBeTruthy(); // the NAME of the host secret, as before
    expect(screen.queryByRole('button', { name: 'Tạo' })).toBeNull(); // creating needs ai.admin.manage
  });

  it('switches tabs with the keyboard and keeps the management forms for ai.admin.manage', async () => {
    mount(['ai.usage.view', 'ai.admin.manage']);
    const first = screen.getByRole('tab', { name: 'Tổng quan' });
    fireEvent.keyDown(first, { key: 'ArrowRight' });
    expect(screen.getByRole('tab', { name: 'Bật/tắt', selected: true })).toBeTruthy();
    expect(await screen.findByRole('button', { name: 'Tắt AI' })).toBeTruthy();
    fireEvent.click(screen.getByRole('tab', { name: 'Nhà cung cấp' }));
    expect(await screen.findByRole('button', { name: 'Tạo' })).toBeTruthy();
    expect(screen.getByLabelText(/Tên bí mật chứa khóa API/)).toBeTruthy();
  });

  it('has no overview without ai.usage.view (its data needs that permission)', () => {
    mount(['ai.prompt.manage']);
    expect(screen.queryByRole('tab', { name: 'Tổng quan' })).toBeNull();
    expect(screen.getByRole('tab', { name: 'Bật/tắt', selected: true })).toBeTruthy();
  });
});

describe('AiEvalPage (design system)', () => {
  afterEach(cleanup);

  it('shows the latest run in tables and the run history', async () => {
    const run = { id: 1, suiteCode: 'AI_EVAL', datasetVersion: '3', mode: 'MOCK', providerCode: null, model: null, sourceRevision: 'abcdef1234567', startedAt: '2026-12-01T01:00:00Z',
      finishedAt: '2026-12-01T01:05:00Z', caseCount: 10, passedCount: 9, routingAccuracy: 100, toolAccuracy: 90, numericAccuracy: 100, groundingRate: 95,
      refusalCorrectness: 100, permissionLeaks: 0, injectionWrites: 0, totalCost: null, costCurrency: 'USD', avgLatencyMs: null, p95LatencyMs: null, createdAt: '' };
    http.get.mockReset().mockImplementation((path: string) => Promise.resolve(path.endsWith('/latest')
      ? { run, agents: [{ agent: 'CONTRACT', cases: 4, passed: 3, accuracy: 75 }], categories: [{ category: 'ROUTING', cases: 4, passed: 4 }],
        failed: [{ caseCode: 'C-01', category: 'ROUTING', expectedAgent: 'CONTRACT', actualAgent: 'GENERAL', expectedToolsJson: null, actualToolsJson: '["ctr.contract_list"]',
          passed: false, groundingStatus: null, latencyMs: null, cost: null, failuresJson: '["LEAK_X","ROUTING"]' }] }
      : [run, { ...run, id: 2, finishedAt: '2026-11-30T01:05:00Z', passedCount: 8 }]));
    mount(['ai.usage.view'], <AiEvalPage />);
    expect(await screen.findByRole('table', { name: 'Theo Agent' })).toBeTruthy();
    expect(screen.getByRole('table', { name: 'Theo nhóm kiểm thử' })).toBeTruthy();
    expect(screen.getByText('LEAK_X')).toBeTruthy();
    expect(await screen.findByRole('table', { name: 'Các lần chạy gần đây' })).toBeTruthy();
    expect(screen.getByRole('tab', { name: 'Chạy định kỳ (mô hình giả lập)', selected: true })).toBeTruthy();
    expect(screen.getByRole('link', { name: /Quản trị AI/ }).getAttribute('href')).toBe('/app/admin/ai');
  });
});
