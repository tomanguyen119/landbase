import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore, type Me } from '../../../platform/auth/authStore';
import { ProcessCenterPage } from '../pages/ProcessCenterPage';

vi.mock('../../../platform/processes/catalog', async () => (await import('./fixture')).fixtureCatalog);

const me = (permissions: string[]): Me => ({ userId: 7, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [], permissions, stepUpUntil: null });

function mount(path: string, permissions: string[] = []) {
  useAuthStore.setState({ me: me(permissions) });
  const router = createMemoryRouter([
    { path: '/app/processes', element: <ProcessCenterPage /> },
    { path: '/app/processes/:id', element: <ProcessCenterPage /> },
    { path: '*', element: <h1>Màn hình khác</h1> },
  ], { initialEntries: [path] });
  render(<RouterProvider router={router} />);
  return router;
}

// Page tests re-render the whole page per interaction; allow for slow shared CI machines.
describe('Business Process Center (ADR-121)', { timeout: 30000 }, () => {
  beforeEach(() => { useAuthStore.setState({ me: null }); });
  afterEach(cleanup);

  it('shows the 4-level tree and drills down from enterprise to transaction', () => {
    const router = mount('/app/processes');
    expect(screen.getByRole('heading', { level: 1, name: 'Trung tâm quy trình nghiệp vụ' })).toBeTruthy();
    const tree = screen.getByRole('navigation', { name: 'Danh sách quy trình' });
    expect(within(tree).getAllByRole('link').map((a) => a.textContent)).toEqual([
      'Chuỗi giá trị chủ đầu tưDoanh nghiệp', 'Phòng kinh doanhPhòng ban', 'Bán hàng: giữ chỗ đến đặt cọcGiao dịch', 'Ký hợp đồng mua bánGiao dịch',
    ]);
    // Default: the first root (enterprise level) with its children as drill-down cards.
    expect(screen.getByRole('heading', { level: 2, name: 'Chuỗi giá trị chủ đầu tư' })).toBeTruthy();
    const kids = screen.getByRole('region', { name: 'Quy trình con (đi sâu một cấp)' });
    fireEvent.click(within(kids).getByRole('link', { name: /Phòng kinh doanh/ }));
    expect(router.state.location.pathname).toBe('/app/processes/dept-sales');
    fireEvent.click(within(screen.getByRole('region', { name: 'Quy trình con (đi sâu một cấp)' })).getByRole('link', { name: /Bán hàng/ }));
    expect(router.state.location.pathname).toBe('/app/processes/txn-sales');
    const path = screen.getByRole('navigation', { name: 'Vị trí trong cây quy trình' });
    expect(within(path).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['Chuỗi giá trị chủ đầu tư', 'Phòng kinh doanh', 'Bán hàng: giữ chỗ đến đặt cọc']);
  });

  it('labels gaps and assumptions and shows the step details with the permitted screen link', () => {
    mount('/app/processes/txn-sales', ['sal.transaction.view']);
    expect(screen.getByText('Chưa có trong hệ thống')).toBeTruthy();
    expect(screen.getByText('Giả định – chờ xác nhận')).toBeTruthy();
    expect(screen.getByText('Chọn một bước trên sơ đồ để xem chi tiết.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: /^Giữ chỗ\./ }));
    const details = screen.getByTestId('step-details');
    for (const title of ['Mục đích', 'Người phụ trách', 'Điều kiện đầu vào', 'Thao tác', 'Dữ liệu tạo mới', 'Dữ liệu cập nhật', 'Phân hệ tiếp nhận',
      'Điều kiện chuyển bước', 'Tài liệu', 'Lỗi thường gặp và cách xử lý']) expect(within(details).getByRole('heading', { name: title })).toBeTruthy();
    expect(within(details).getByText('Giữ sản phẩm cho khách')).toBeTruthy();
    expect(within(details).getByText('Giữ chỗ (sal.Hold)')).toBeTruthy();
    expect(within(details).getByText('Còn hạn giữ chỗ')).toBeTruthy();
    expect(within(details).getByText('Phiếu giữ chỗ')).toBeTruthy();
    expect(within(details).getByText('Sản phẩm')).toBeTruthy(); // next module "property"
    expect(within(details).getByText('Chọn sản phẩm khác')).toBeTruthy();
    expect(within(details).getByRole('link', { name: 'Mở màn hình' }).getAttribute('href')).toBe('/app/holds');
    // The step is kept in the URL; closing removes it.
    fireEvent.click(within(details).getByRole('button', { name: 'Đóng chi tiết bước' }));
    expect(screen.queryByTestId('step-details')).toBeNull();
  });

  it('hides "Mở màn hình" without permission and marks assumption steps', () => {
    mount('/app/processes/txn-sales?step=deposit', ['sal.transaction.view']);
    const details = screen.getByTestId('step-details');
    expect(within(details).queryByRole('link', { name: 'Mở màn hình' })).toBeNull();
    expect(within(details).getByText('Bạn chưa có quyền mở màn hình này.')).toBeTruthy();
    cleanup();
    mount('/app/processes/txn-sales?step=cancel');
    expect(within(screen.getByTestId('step-details')).getAllByText('Giả định – chờ xác nhận nghiệp vụ').length).toBeGreaterThan(0);
  });

  it('opens a subprocess from its step', () => {
    const router = mount('/app/processes/txn-sales?step=contract');
    fireEvent.click(screen.getByRole('button', { name: 'Mở quy trình con' }));
    expect(router.state.location.pathname).toBe('/app/processes/txn-contract');
  });

  it('searches without accents and filters by department, module and business model', () => {
    const router = mount('/app/processes');
    fireEvent.change(screen.getByRole('searchbox', { name: 'Tìm quy trình, bước, phòng ban' }), { target: { value: 'dat coc' } });
    const list = () => within(screen.getByRole('navigation', { name: 'Danh sách quy trình' })).getAllByRole('link').map((a) => a.textContent);
    expect(list()).toEqual(['Bán hàng: giữ chỗ đến đặt cọcGiao dịch']);
    expect(router.state.location.search).toContain('q=dat+coc');
    fireEvent.change(screen.getByRole('searchbox', { name: 'Tìm quy trình, bước, phòng ban' }), { target: { value: '' } });
    fireEvent.change(screen.getByRole('combobox', { name: 'Loại hình doanh nghiệp' }), { target: { value: 'BROKERAGE' } });
    expect(list()).toEqual(['Phòng kinh doanhPhòng ban', 'Ký hợp đồng mua bánGiao dịch']);
    expect(screen.getByText('Loại hình doanh nghiệp: Môi giới')).toBeTruthy();
    fireEvent.change(screen.getByRole('combobox', { name: 'Loại hình doanh nghiệp' }), { target: { value: '' } });
    fireEvent.change(screen.getByRole('combobox', { name: 'Phòng ban' }), { target: { value: 'Pháp chế' } });
    expect(list()).toEqual(['Bán hàng: giữ chỗ đến đặt cọcGiao dịch']);
    fireEvent.change(screen.getByRole('combobox', { name: 'Phòng ban' }), { target: { value: '' } });
    fireEvent.change(screen.getByRole('combobox', { name: 'Phân hệ' }), { target: { value: 'hr' } });
    expect(screen.getAllByText('Không có quy trình phù hợp bộ lọc.').length).toBeGreaterThan(0);
    fireEvent.click(screen.getByRole('button', { name: 'Xóa bộ lọc' }));
    expect(screen.getAllByRole('link').length).toBeGreaterThan(3);
  });

  it('shows the inter-module data flow and the flows of a module', () => {
    mount('/app/processes?view=data');
    const diagram = screen.getByRole('group', { name: 'Sơ đồ luồng dữ liệu giữa các phân hệ' });
    expect(within(diagram).getByRole('button', { name: /^Bán hàng\./ })).toBeTruthy();
    fireEvent.click(within(diagram).getByRole('button', { name: /^Hợp đồng\./ }));
    const panel = screen.getByRole('heading', { level: 2, name: 'Hợp đồng' }).closest('section')!;
    expect(within(panel).getByText('Gửi dữ liệu tới')).toBeTruthy();
    expect(within(panel).getByText('Thu tiền')).toBeTruthy(); // contract → collection (Soạn hợp đồng)
    expect(within(panel).getByText(/Soạn hợp đồng/)).toBeTruthy();
    expect(within(panel).getByText('Nhận dữ liệu từ')).toBeTruthy();
  });

  it('says so when the process does not exist', () => {
    mount('/app/processes/nope');
    expect(screen.getByText(/Không tìm thấy quy trình này/)).toBeTruthy();
  });
});
