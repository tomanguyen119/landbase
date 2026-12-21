import type { ProcessDefinition, ProcessStep } from '../../../platform/processes/types';

/** Test fixture only (never used by production code). */
const step = (s: Partial<ProcessStep> & Pick<ProcessStep, 'id' | 'label' | 'kind'>): ProcessStep => ({
  purpose: '', owner: '', inputs: [], actions: [], creates: [], updates: [], nextModules: [], exitCriteria: [], source: ['test'], ...s,
});

export const SALES: ProcessDefinition = {
  id: 'txn-sales',
  level: 'transaction',
  title: 'Bán hàng: giữ chỗ đến đặt cọc',
  summary: 'Từ giữ chỗ tới đặt cọc và chuyển hợp đồng.',
  users: ['Nhân viên kinh doanh', 'Kế toán'],
  inputs: ['Sản phẩm đang mở bán'],
  outputs: ['Giao dịch đã đặt cọc'],
  modules: ['sales', 'collection'],
  routes: ['/app/transactions', '/app/holds'],
  enterpriseTypes: ['DEVELOPER', 'DISTRIBUTOR'],
  steps: [
    step({ id: 'start', label: 'Bắt đầu', kind: 'start' }),
    step({ id: 'hold', label: 'Giữ chỗ', kind: 'task', lane: 'Kinh doanh', module: 'sales', route: '/app/holds', purpose: 'Giữ sản phẩm cho khách',
      owner: 'Nhân viên kinh doanh', inputs: ['Khách hàng'], actions: ['Tạo giữ chỗ'], creates: ['Giữ chỗ (sal.Hold)'], nextModules: ['property'],
      exitCriteria: ['Còn hạn giữ chỗ'], documents: ['Phiếu giữ chỗ'],
      commonErrors: [{ problem: 'Sản phẩm đã được giữ', fix: 'Chọn sản phẩm khác' }],
      status: { entity: 'SalesTransaction', field: 'Status', reached: ['QUOTED', 'DEPOSIT_PENDING', 'DEPOSITED', 'CONTRACTED'], current: ['HOLD'] } }),
    step({ id: 'quote', label: 'Báo giá', kind: 'task', lane: 'Kinh doanh', module: 'sales', route: '/app/transactions',
      status: { entity: 'SalesTransaction', field: 'Status', reached: ['DEPOSIT_PENDING', 'DEPOSITED', 'CONTRACTED'], current: ['QUOTED'] } }),
    step({ id: 'approve', label: 'Duyệt chiết khấu', kind: 'approval', lane: 'Quản lý kinh doanh', necessity: 'optional', module: 'workflow' }),
    step({ id: 'deposit', label: 'Thu tiền đặt cọc', kind: 'task', lane: 'Kế toán', module: 'collection', route: '/app/receipts', nextModules: ['accounting'],
      status: { entity: 'SalesTransaction', field: 'Status', reached: ['DEPOSITED', 'CONTRACTED'], current: ['DEPOSIT_PENDING'], failed: ['DEPOSIT_FAILED'] } }),
    step({ id: 'check', label: 'Đủ điều kiện ký?', kind: 'decision', lane: 'Kinh doanh' }),
    step({ id: 'contract', label: 'Chuyển hợp đồng', kind: 'subprocess', lane: 'Pháp chế', module: 'contract', subprocess: 'txn-contract', nextModules: ['contract'],
      status: { entity: 'SalesTransaction', field: 'Status', reached: ['CONTRACTED'] } }),
    step({ id: 'cancel', label: 'Hủy giao dịch', kind: 'exception', lane: 'Kinh doanh', necessity: 'exception', module: 'sales', nextModules: ['finance'],
      status: { entity: 'SalesTransaction', field: 'Status', current: ['CANCELLED'] }, source: ['assumption'] }),
    step({ id: 'end', label: 'Kết thúc', kind: 'end' }),
  ],
  edges: [
    { from: 'start', to: 'hold' }, { from: 'hold', to: 'quote' }, { from: 'quote', to: 'approve', kind: 'optional', label: 'Có chiết khấu' },
    { from: 'quote', to: 'deposit' }, { from: 'approve', to: 'deposit' }, { from: 'deposit', to: 'check' },
    { from: 'check', to: 'contract', label: 'Đủ' }, { from: 'check', to: 'quote', label: 'Thiếu hồ sơ' },
    { from: 'contract', to: 'end' }, { from: 'deposit', to: 'cancel', kind: 'exception', label: 'Khách hủy' }, { from: 'cancel', to: 'end', kind: 'exception' },
  ],
  notes: [{ kind: 'gap', text: 'Chưa có ký điện tử.' }, { kind: 'assumption', text: 'Hạn giữ chỗ 24 giờ.' }],
};

export const CONTRACT: ProcessDefinition = {
  id: 'txn-contract', level: 'transaction', title: 'Ký hợp đồng mua bán', summary: 'Soạn, duyệt, ký HĐMB.', users: ['Pháp chế'], inputs: [], outputs: [],
  modules: ['contract'], routes: ['/app/contracts'],
  steps: [step({ id: 'draft', label: 'Soạn hợp đồng', kind: 'task', module: 'contract', nextModules: ['collection'] })], edges: [],
};

export const SALES_DEPT: ProcessDefinition = {
  id: 'dept-sales', level: 'department', title: 'Phòng kinh doanh', summary: 'Các phân hệ của phòng kinh doanh.', users: [], inputs: [], outputs: [],
  modules: ['crm', 'sales'], children: ['txn-sales', 'txn-contract'], steps: [], edges: [],
};

export const ENTERPRISE: ProcessDefinition = {
  id: 'ent-developer', level: 'enterprise', title: 'Chuỗi giá trị chủ đầu tư', summary: 'Từ quỹ đất đến bàn giao.', users: ['Ban điều hành'],
  inputs: [], outputs: [], modules: ['land', 'project', 'sales'], children: ['dept-sales'], enterpriseTypes: ['DEVELOPER'], steps: [], edges: [],
};

export const FIXTURE: ProcessDefinition[] = [ENTERPRISE, SALES_DEPT, SALES, CONTRACT];

/** A catalogue module with the same exports as platform/processes/catalog. */
export const fixtureCatalog = {
  PROCESSES: FIXTURE,
  processById: (id: string) => FIXTURE.find((p) => p.id === id),
  processesForRoute: (path: string) => FIXTURE.filter((p) => (p.routes ?? []).some((r) => path === r || path.startsWith(`${r}/`))),
};

/** A chain of n steps in 4 lanes with branches – for layout / performance tests. */
export function bigProcess(n = 40): ProcessDefinition {
  const lanes = ['Kinh doanh', 'Kế toán', 'Pháp chế', 'Ban điều hành'];
  const steps = Array.from({ length: n }, (_, i) => step({ id: `s${i}`, label: `Bước số ${i} có tên khá dài để thử xuống dòng`, kind: i % 7 === 3 ? 'decision' : 'task', lane: lanes[i % 4] }));
  const edges = steps.slice(1).map((s, i) => ({ from: `s${Math.max(0, i - (i % 3))}`, to: s.id }));
  edges.push({ from: `s${n - 1}`, to: 's2' }); // a loop back
  return { id: 'big', level: 'module', title: 'Lớn', summary: '', users: [], inputs: [], outputs: [], modules: [], steps, edges };
}
