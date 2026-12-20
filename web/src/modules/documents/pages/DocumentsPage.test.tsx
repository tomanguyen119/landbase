import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import type { Doc, DocVersion, ShareLink } from '../api';
import { DocumentsPage } from './DocumentsPage';
import { ShareLinksDialog } from './ShareLinksDialog';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), upload: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const v = (n: number, fileName: string, contentType: string): DocVersion => ({
  versionNo: n, fileName, contentType, fileSize: 2048, sha256: 'ab'.repeat(32), scanStatus: 'NOT_SCANNED', changeNote: null, uploadedBy: 1, createdAt: '2026-12-01T03:00:00Z',
});
const doc: Doc = { id: 4, legalEntityId: 1, title: 'Sổ đỏ thửa 12', category: 'LEGAL', confidentiality: 'LEGAL_CONFIDENTIAL', description: null,
  currentVersionNo: 2, status: 'ACTIVE', createdAt: '2026-12-01T03:00:00Z' };
const withVersions: Doc = { ...doc, versions: [v(2, 'so-do.jpg', 'image/jpeg'), v(1, 'so-do.pdf', 'application/pdf')] };

function setup(ui: ReactNode, permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter><ToastProvider><ConfirmProvider>{ui}</ConfirmProvider></ToastProvider></MemoryRouter></QueryClientProvider>);
}

function mockApi() {
  http.get.mockReset().mockImplementation((path: string, params?: Record<string, unknown>) => {
    if (path === '/doc/documents') return Promise.resolve({ items: [doc], page: 1, pageSize: 50, total: 1 });
    if (path === '/doc/documents/4') return Promise.resolve(withVersions);
    if (path === '/doc/documents/4/download-url') return Promise.resolve({ url: `/api/v1/doc/files/tok${params?.version ?? ''}`, expiresAt: '2026-12-20T10:05:00Z', versionNo: 2 });
    return Promise.reject(new Error(`unexpected ${path}`));
  });
}

describe('DocumentsPage (wave 2)', () => {
  afterEach(cleanup);

  it('lists documents in a DataTable with a confidentiality badge and says search is by title only', async () => {
    mockApi();
    setup(<DocumentsPage />, ['doc.document.view']);
    const row = await screen.findByRole('row', { name: 'Xem chi tiết tài liệu Sổ đỏ thửa 12' });
    expect(within(row).getByText('Mật pháp lý')).toBeTruthy();
    expect(within(row).getByText('v2')).toBeTruthy();
    expect(screen.getByRole('searchbox', { name: 'Tìm theo tiêu đề' }) ?? null).toBeTruthy();
    expect(screen.getByText(/Chỉ tìm theo tiêu đề/)).toBeTruthy();
    expect(screen.queryByText(/OCR/)).toBeNull();
    // No upload button without doc.document.upload.
    expect(screen.queryByRole('button', { name: 'Tải tài liệu lên' })).toBeNull();
  });

  it('opens the drawer from the keyboard; images preview inline through the signed link, PDFs say why they cannot', async () => {
    mockApi();
    setup(<DocumentsPage />, ['doc.document.view']);
    const row = await screen.findByRole('row', { name: 'Xem chi tiết tài liệu Sổ đỏ thửa 12' });
    row.focus();
    fireEvent.keyDown(row, { key: 'Enter' });
    const drawer = await screen.findByRole('dialog', { name: 'Sổ đỏ thửa 12' });
    // Nothing is requested until the user asks for the preview (a preview is an audited download).
    expect(http.get).not.toHaveBeenCalledWith('/doc/documents/4/download-url', expect.anything());
    fireEvent.click(await within(drawer).findByRole('button', { name: 'Xem trước' }));
    const img = await within(drawer).findByRole('img', { name: 'Ảnh xem trước so-do.jpg' });
    expect(img.getAttribute('src')).toBe('/api/v1/doc/files/tok2');
    expect(http.get).toHaveBeenCalledWith('/doc/documents/4/download-url', { version: 2 });

    fireEvent.click(within(drawer).getByRole('tab', { name: /Phiên bản/ }));
    const list = within(drawer).getByRole('list', { name: 'Phiên bản' });
    expect(within(list).getAllByRole('listitem')).toHaveLength(2);
    expect(within(list).getAllByText('2.0 KB')).toHaveLength(2);
    fireEvent.click(within(list).getByRole('button', { name: 'Xem trước phiên bản 1' }));
    expect(await within(drawer).findByText('Chưa xem PDF ngay trong trang được')).toBeTruthy();
    expect(within(drawer).queryByRole('img')).toBeNull();
  });

  it('uploads a dropped file with the same API call and offers the camera on phones', async () => {
    mockApi();
    http.upload.mockReset().mockResolvedValue({ id: 4, title: 'Biên bản', category: 'OTHER', confidentiality: 'INTERNAL', currentVersionNo: 1, status: 'ACTIVE' });
    setup(<DocumentsPage />, ['doc.document.view', 'doc.document.upload']);
    fireEvent.click(await screen.findByRole('button', { name: 'Tải tài liệu lên' }));
    const dlg = await screen.findByRole('dialog', { name: 'Tải tài liệu lên' });
    fireEvent.change(within(dlg).getByLabelText(/Tiêu đề/), { target: { value: '  Biên bản  ' } });
    const camera = within(dlg).getByLabelText('Chụp ảnh', { selector: 'input' });
    expect(camera.getAttribute('capture')).toBe('environment');
    expect(camera.getAttribute('accept')).toBe('image/*,application/pdf');
    const file = new File(['x'], 'bien-ban.pdf', { type: 'application/pdf' });
    fireEvent.drop(within(dlg).getByTestId('file-dropzone'), { dataTransfer: { files: [file] } });
    expect(within(dlg).getByText('bien-ban.pdf')).toBeTruthy();
    fireEvent.click(within(dlg).getByRole('button', { name: 'Tải lên' }));
    await waitFor(() => expect(http.upload).toHaveBeenCalledTimes(1));
    const [path, form] = http.upload.mock.calls[0] as [string, FormData];
    expect(path).toBe('/doc/documents');
    expect(form.get('title')).toBe('Biên bản');
    expect(form.get('category')).toBe('OTHER');
    expect(form.get('confidentiality')).toBe('INTERNAL');
    expect((form.get('file') as File).name).toBe('bien-ban.pdf');
  });
});

describe('ShareLinksDialog (wave 2)', () => {
  afterEach(cleanup);
  const link: ShareLink = { id: 8, documentId: 4, versionNo: 2, expiresAt: '2026-12-25T00:00:00Z', maxDownloads: 3, downloadCount: 1, note: 'Ngân hàng',
    status: 'ACTIVE', state: 'ACTIVE', createdAt: '2026-12-18T00:00:00Z', revokedAt: null };

  it('revokes only after the confirm dialog', async () => {
    http.get.mockReset().mockResolvedValue({ items: [link], maxDays: 7 });
    http.post.mockReset().mockResolvedValue({ ...link, status: 'REVOKED', state: 'REVOKED' });
    setup(<ShareLinksDialog doc={{ ...withVersions, confidentiality: 'INTERNAL' }} open onClose={() => {}} />, ['doc.document.share']);
    const table = await screen.findByRole('table', { name: 'Các link đã tạo' });
    fireEvent.click(await within(table).findByRole('button', { name: 'Thu hồi' }));
    let confirm = await screen.findByRole('dialog', { name: 'Thu hồi link này? Người nhận sẽ không tải được nữa.' });
    fireEvent.click(within(confirm).getByRole('button', { name: 'Hủy' }));
    await waitFor(() => expect(screen.queryByRole('dialog', { name: /Thu hồi link này/ })).toBeNull());
    expect(http.post).not.toHaveBeenCalled();
    fireEvent.click(within(table).getByRole('button', { name: 'Thu hồi' }));
    confirm = await screen.findByRole('dialog', { name: /Thu hồi link này/ });
    fireEvent.click(within(confirm).getByRole('button', { name: 'Thu hồi' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/doc/share-links/8/revoke'));
  });
});
