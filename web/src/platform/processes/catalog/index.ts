/**
 * TEMPORARY STUB written by Agent 10 (Business Process Center UI) so the viewer builds in its worktree.
 * The real catalogue is written by Agent 08 in this folder – the integrator MUST take Agent 08's version of this file.
 * The viewer only relies on these three exports: PROCESSES, processById, processesForRoute.
 */
import type { ProcessDefinition } from '../types';

export const PROCESSES: ProcessDefinition[] = [
  {
    id: 'txn-sales-deposit',
    level: 'transaction',
    title: 'Giữ chỗ → đặt cọc',
    summary: 'Bản mẫu tạm thời (stub) – thay bằng danh mục quy trình của Agent 08.',
    users: ['Nhân viên kinh doanh'],
    inputs: ['Sản phẩm đang mở bán'],
    outputs: ['Giao dịch đặt cọc'],
    modules: ['sales'],
    routes: ['/app/transactions'],
    steps: [
      { id: 'start', label: 'Bắt đầu', kind: 'start', purpose: '', owner: '', inputs: [], actions: [], creates: [], updates: [], nextModules: [],
        exitCriteria: [], source: ['assumption'] },
      { id: 'deposit', label: 'Đặt cọc', kind: 'task', lane: 'Kinh doanh', module: 'sales', route: '/app/transactions', purpose: 'Ghi nhận đặt cọc',
        owner: 'Nhân viên kinh doanh', inputs: [], actions: [], creates: [], updates: [], nextModules: ['collection'], exitCriteria: [],
        status: { entity: 'SalesTransaction', field: 'Status', reached: ['DEPOSITED'], current: ['DRAFT'] }, source: ['assumption'] },
      { id: 'end', label: 'Kết thúc', kind: 'end', purpose: '', owner: '', inputs: [], actions: [], creates: [], updates: [], nextModules: [],
        exitCriteria: [], source: ['assumption'] },
    ],
    edges: [{ from: 'start', to: 'deposit' }, { from: 'deposit', to: 'end' }],
    notes: [{ kind: 'assumption', text: 'Dữ liệu tạm – chờ danh mục quy trình thật.' }],
  },
];

const byId = new Map(PROCESSES.map((p) => [p.id, p]));
export const processById = (id: string): ProcessDefinition | undefined => byId.get(id);

const matches = (path: string, prefix: string) => path === prefix || path.startsWith(`${prefix}/`);
/** Processes whose `routes` contain a prefix of the pathname. */
export function processesForRoute(pathname: string): ProcessDefinition[] {
  const path = pathname.length > 1 ? pathname.replace(/\/+$/, '') : pathname;
  return PROCESSES.filter((p) => (p.routes ?? []).some((r) => matches(path, r)));
}
