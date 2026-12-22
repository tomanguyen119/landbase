import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import '../../../platform/i18n';
import { WorkflowsPage } from './WorkflowsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const types = [
  { code: 'PRICE_LIST', name: 'Bảng giá', moduleCode: 'M04', approvePermission: 'prop.pricelist.approve', variants: [], supportsReturn: true, selfApprovalPossible: true },
  { code: 'ROLE_ASSIGNMENT', name: 'Gán vai trò có quyền trọng yếu', moduleCode: 'PL', approvePermission: 'core.role.assignment.approve', variants: [],
    supportsReturn: false, selfApprovalPossible: false },
];
const def = { id: 7, workflowCode: 'BANG_GIA', workflowName: 'Duyệt bảng giá', documentType: 'PRICE_LIST', variant: null, legalEntityId: null, minAmount: null,
  maxAmount: null, priority: 0, versionNo: 2, isActive: true, allowSelfApproval: true,
  steps: [{ stepNo: 1, stepName: 'Giám đốc', approvalMode: 'ANY', approverType: 'TENANT_ADMIN', approverRoleId: null, approverUserId: null, minAmount: null, slaHours: 24, allowDelegate: true }] };

function renderPage() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter><ToastProvider><ConfirmProvider><WorkflowsPage /></ConfirmProvider></ToastProvider></MemoryRouter></QueryClientProvider>);
}

describe('workflow definitions – self-approval (ADR-129)', () => {
  beforeEach(() => {
    useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: true, workingLegalEntityIds: [1], permissions: ['wf.definition.manage'], stepUpUntil: null } });
    http.get.mockImplementation((path: string) => Promise.resolve(
      path === '/wf/definitions' ? [def] : path === '/wf/document-types' ? types : []));
    http.post.mockResolvedValue({ id: 8 });
  });
  afterEach(() => { cleanup(); vi.clearAllMocks(); useAuthStore.setState({ me: null }); });

  it('marks a definition that lets the maker approve', async () => {
    renderPage();
    expect(await screen.findByText('Cho phép tự duyệt')).toBeTruthy();
  });

  it('offers the option with its warning, and sends it only when ticked', async () => {
    renderPage();
    await screen.findByText('Duyệt bảng giá');
    const box = screen.getByRole('checkbox', { name: /Cho phép người lập tự duyệt/ }) as HTMLInputElement;
    expect(screen.getByText(/Bỏ qua nguyên tắc 4 mắt/)).toBeTruthy();
    fireEvent.change(screen.getByRole('combobox', { name: /^Loại chứng từ/ }), { target: { value: 'PRICE_LIST' } });
    expect(box.disabled).toBe(false);
    fireEvent.click(box);
    expect(box.checked).toBe(true);
    fireEvent.submit(box.closest('form')!);
    await waitFor(() => expect(http.post).toHaveBeenCalled());
    expect(http.post.mock.calls[0]![0]).toBe('/wf/definitions');
    expect(http.post.mock.calls[0]![1]).toMatchObject({ documentType: 'PRICE_LIST', allowSelfApproval: true });
  });

  it('cannot be enabled for a type that grants rights', async () => {
    renderPage();
    await screen.findByText('Duyệt bảng giá');
    const box = screen.getByRole('checkbox', { name: /Cho phép người lập tự duyệt/ }) as HTMLInputElement;
    fireEvent.click(box);
    fireEvent.change(screen.getByRole('combobox', { name: /^Loại chứng từ/ }), { target: { value: 'ROLE_ASSIGNMENT' } });
    expect(box.disabled).toBe(true);
    expect(box.checked).toBe(false);
    expect(screen.getByText(/luôn cần người thứ hai duyệt/)).toBeTruthy();
    fireEvent.submit(box.closest('form')!);
    await waitFor(() => expect(http.post).toHaveBeenCalled());
    expect(http.post.mock.calls[0]![1]).toMatchObject({ documentType: 'ROLE_ASSIGNMENT', allowSelfApproval: false });
  });
});
