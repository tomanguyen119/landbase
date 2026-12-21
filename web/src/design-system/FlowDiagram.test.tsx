import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../platform/i18n';
import { FlowDiagram, spatialNext, wrapLabel, type FlowEdge, type FlowNode } from './FlowDiagram';
import { layoutFlow, overlaps, readingOrder } from './FlowDiagramLayout';
import type { StepKind } from '../platform/processes/types';

// Self-contained fixture (the design system may not import modules – architecture.test.ts).
type Step = { id: string; label: string; kind: StepKind; lane?: string; necessity?: 'required' | 'optional' | 'exception' };
type Proc = { steps: Step[]; edges: FlowEdge[] };
const SALES: Proc = {
  steps: [
    { id: 'start', label: 'Bắt đầu', kind: 'start' },
    { id: 'hold', label: 'Giữ chỗ', kind: 'task', lane: 'Kinh doanh' },
    { id: 'quote', label: 'Báo giá', kind: 'task', lane: 'Kinh doanh' },
    { id: 'approve', label: 'Duyệt chiết khấu', kind: 'approval', lane: 'Quản lý kinh doanh', necessity: 'optional' },
    { id: 'deposit', label: 'Thu tiền đặt cọc', kind: 'task', lane: 'Kế toán' },
    { id: 'check', label: 'Đủ điều kiện ký?', kind: 'decision', lane: 'Kinh doanh' },
    { id: 'contract', label: 'Chuyển hợp đồng', kind: 'subprocess', lane: 'Pháp chế' },
    { id: 'cancel', label: 'Hủy giao dịch', kind: 'exception', lane: 'Kinh doanh', necessity: 'exception' },
    { id: 'end', label: 'Kết thúc', kind: 'end' },
  ],
  edges: [
    { from: 'start', to: 'hold' }, { from: 'hold', to: 'quote' }, { from: 'quote', to: 'approve', kind: 'optional', label: 'Có chiết khấu' },
    { from: 'quote', to: 'deposit' }, { from: 'approve', to: 'deposit' }, { from: 'deposit', to: 'check' },
    { from: 'check', to: 'contract', label: 'Đủ' }, { from: 'check', to: 'quote', label: 'Thiếu hồ sơ' },
    { from: 'contract', to: 'end' }, { from: 'deposit', to: 'cancel', kind: 'exception', label: 'Khách hủy' }, { from: 'cancel', to: 'end', kind: 'exception' },
  ],
};
/** n steps in 4 lanes with branches and one loop back. */
function bigProcess(n = 40): Proc {
  const lanes = ['Kinh doanh', 'Kế toán', 'Pháp chế', 'Ban điều hành'];
  const steps: Step[] = Array.from({ length: n }, (_, i) => ({ id: `s${i}`, label: `Bước số ${i} có tên khá dài để thử xuống dòng`, kind: i % 7 === 3 ? 'decision' : 'task', lane: lanes[i % 4] }));
  const edges: FlowEdge[] = steps.slice(1).map((s, i) => ({ from: `s${Math.max(0, i - (i % 3))}`, to: s.id }));
  edges.push({ from: `s${n - 1}`, to: 's2' });
  return { steps, edges };
}

const toFlow = (p: Proc): { nodes: FlowNode[]; edges: FlowEdge[] } => ({
  nodes: p.steps.map((s) => ({ id: s.id, label: s.label, kind: s.kind, lane: s.lane, optional: (s.necessity ?? 'required') !== 'required' })),
  edges: p.edges,
});
const layoutOf = (p: Proc, dir: 'LR' | 'TB' = 'LR') => layoutFlow(p.steps.map((s) => ({ id: s.id, lane: s.lane })), p.edges, dir);
const viewport = (c: HTMLElement) => c.querySelector('[data-flow-viewport]')!.getAttribute('transform')!;

describe('FlowDiagram layout (ADR-121)', () => {
  afterEach(cleanup);

  it.each(['LR', 'TB'] as const)('places every node of the fixture without overlap (%s)', (dir) => {
    for (const p of [SALES, bigProcess(40)]) {
      const l = layoutOf(p, dir);
      expect(l.nodes).toHaveLength(p.steps.length);
      for (let i = 0; i < l.nodes.length; i++)
        for (let j = i + 1; j < l.nodes.length; j++) expect(overlaps(l.nodes[i]!, l.nodes[j]!), `${l.nodes[i]!.id} / ${l.nodes[j]!.id}`).toBe(false);
      for (const n of l.nodes) {
        expect(n.x).toBeGreaterThanOrEqual(0);
        expect(n.y).toBeGreaterThanOrEqual(0);
        expect(n.x + n.w).toBeLessThanOrEqual(l.width);
        expect(n.y + n.h).toBeLessThanOrEqual(l.height);
      }
    }
  });

  it('ranks follow the edges, keeps each node inside its swim lane and flags the loop back as a back edge', () => {
    const l = layoutOf(SALES);
    const rank = (id: string) => l.nodes.find((n) => n.id === id)!.rank;
    expect(rank('start')).toBe(0);
    expect(rank('hold')).toBeLessThan(rank('quote'));
    expect(rank('deposit')).toBeGreaterThan(rank('approve'));
    expect(l.edges.find((e) => e.from === 'check' && e.to === 'quote')!.back).toBe(true);
    expect(l.lanes.map((x) => x.name)).toEqual(['', 'Kinh doanh', 'Quản lý kinh doanh', 'Kế toán', 'Pháp chế']);
    for (const n of l.nodes) {
      const lane = l.lanes[n.lane]!;
      expect(n.y).toBeGreaterThanOrEqual(lane.y);
      expect(n.y + n.h).toBeLessThanOrEqual(lane.y + lane.h);
    }
    expect(readingOrder(l)[0]).toBe('start');
  });

  it('lays out 40 nodes quickly', () => {
    const p = bigProcess(40);
    const t0 = performance.now();
    for (let i = 0; i < 20; i++) layoutOf(p);
    expect((performance.now() - t0) / 20).toBeLessThan(25);
  });

  it('wraps long labels to two lines with an ellipsis', () => {
    expect(wrapLabel('Giữ chỗ', 22)).toEqual(['Giữ chỗ']);
    const lines = wrapLabel('Kiểm tra điều kiện pháp lý của dự án trước khi mở bán ra thị trường', 22);
    expect(lines).toHaveLength(2);
    expect(lines[1]!.endsWith('…')).toBe(true);
    expect(lines.every((x) => x.length <= 22)).toBe(true);
  });

  it('moves spatially with the arrow keys', () => {
    const l = layoutOf(SALES);
    expect(spatialNext(l, 'start', 'ArrowRight')).toBe('hold');
    expect(spatialNext(l, 'start', 'ArrowLeft')).toBeNull();
  });
});

describe('FlowDiagram component', () => {
  afterEach(cleanup);

  it('renders every step as a named, focusable button with kind, state and lane in its label', () => {
    const f = toFlow(SALES);
    f.nodes[1]!.state = 'done';
    f.nodes[2]!.state = 'current';
    render(<FlowDiagram nodes={f.nodes} edges={f.edges} label="Sơ đồ bán hàng" />);
    const group = screen.getByRole('group', { name: 'Sơ đồ bán hàng' });
    const buttons = within(group).getAllByRole('button');
    expect(buttons).toHaveLength(SALES.steps.length);
    expect(screen.getByRole('button', { name: /^Giữ chỗ\. Loại: Công việc\. Trạng thái: Đã hoàn thành\. Phụ trách: Kinh doanh/ })).toBeTruthy();
    expect(screen.getByRole('button', { name: /^Duyệt chiết khấu\. Loại: Phê duyệt\..*Tùy chọn/ })).toBeTruthy();
    // Roving tab stop: one node in the Tab order.
    expect(buttons.filter((b) => b.getAttribute('tabindex') === '0')).toHaveLength(1);
    // Legend: the states present, by text (not colour only).
    const legend = screen.getByRole('group', { name: 'Chú giải sơ đồ' });
    expect(within(legend).getByText('Đã hoàn thành')).toBeTruthy();
    expect(within(legend).getByText('Đang ở bước này')).toBeTruthy();
  });

  it('zooms with the buttons, the keyboard and Ctrl + wheel, and fits to the screen', () => {
    const f = toFlow(SALES);
    const { container } = render(<FlowDiagram nodes={f.nodes} edges={f.edges} label="Sơ đồ" />);
    const zoom = () => Number(screen.getByTestId('flow-zoom').textContent!.replace('%', ''));
    const fitted = zoom();
    fireEvent.click(screen.getByRole('button', { name: 'Phóng to' }));
    expect(zoom()).toBeGreaterThan(fitted);
    fireEvent.click(screen.getByRole('button', { name: 'Thu nhỏ' }));
    fireEvent.click(screen.getByRole('button', { name: 'Thu nhỏ' }));
    expect(zoom()).toBeLessThan(fitted);
    fireEvent.click(screen.getByRole('button', { name: 'Kích thước thật (100%)' }));
    expect(zoom()).toBe(100);
    fireEvent.click(screen.getByRole('button', { name: 'Vừa màn hình' }));
    expect(zoom()).toBe(fitted);
    const host = container.querySelector('svg[role="group"]')!.parentElement!;
    fireEvent.keyDown(host, { key: '+' });
    expect(zoom()).toBeGreaterThan(fitted);
    fireEvent.keyDown(host, { key: '0' });
    expect(zoom()).toBe(fitted);
    // A plain wheel scrolls the page; Ctrl + wheel (trackpad pinch) zooms.
    act(() => { host.dispatchEvent(new WheelEvent('wheel', { deltaY: -200, bubbles: true, cancelable: true })); });
    expect(zoom()).toBe(fitted);
    act(() => { host.dispatchEvent(new WheelEvent('wheel', { deltaY: -200, ctrlKey: true, bubbles: true, cancelable: true })); });
    expect(zoom()).toBeGreaterThan(fitted);
  });

  it('pans by dragging the background but not when pressing a node', () => {
    const f = toFlow(SALES);
    const { container } = render(<FlowDiagram nodes={f.nodes} edges={f.edges} label="Sơ đồ" />);
    const svg = container.querySelector('svg[role="group"]')!;
    const before = viewport(container);
    fireEvent.pointerDown(svg, { pointerId: 1, clientX: 100, clientY: 100 });
    fireEvent.pointerMove(svg, { pointerId: 1, clientX: 160, clientY: 130 });
    fireEvent.pointerUp(svg, { pointerId: 1 });
    const after = viewport(container);
    expect(after).not.toBe(before);
    const [bx, by] = before.match(/translate\(([-\d.]+),([-\d.]+)\)/)!.slice(1).map(Number);
    const [ax, ay] = after.match(/translate\(([-\d.]+),([-\d.]+)\)/)!.slice(1).map(Number);
    expect(ax! - bx!).toBeCloseTo(60);
    expect(ay! - by!).toBeCloseTo(30);
    const node = screen.getByRole('button', { name: /^Giữ chỗ/ });
    fireEvent.pointerDown(node, { pointerId: 2, clientX: 0, clientY: 0 });
    fireEvent.pointerMove(svg, { pointerId: 2, clientX: 50, clientY: 50 });
    expect(viewport(container)).toBe(after);
  });

  it('is keyboard operable: arrows move between nodes, Enter and Space open the details', () => {
    const f = toFlow(SALES);
    const onSelect = vi.fn();
    render(<FlowDiagram nodes={f.nodes} edges={f.edges} label="Sơ đồ" onSelect={onSelect} />);
    const start = screen.getByRole('button', { name: /^Bắt đầu/ });
    act(() => start.focus());
    fireEvent.keyDown(start, { key: 'ArrowRight' });
    const hold = screen.getByRole('button', { name: /^Giữ chỗ/ });
    expect(document.activeElement).toBe(hold);
    expect(hold.getAttribute('tabindex')).toBe('0');
    fireEvent.keyDown(hold, { key: 'Enter' });
    expect(onSelect).toHaveBeenLastCalledWith('hold');
    fireEvent.keyDown(hold, { key: 'End' });
    expect(document.activeElement).not.toBe(hold);
    fireEvent.keyDown(document.activeElement!, { key: ' ' });
    expect(onSelect).toHaveBeenCalledTimes(2);
    fireEvent.click(screen.getByRole('button', { name: /^Báo giá/ }));
    expect(onSelect).toHaveBeenLastCalledWith('quote');
  });

  it('marks the selected node as pressed and renders 40 nodes fast', () => {
    const p = bigProcess(40);
    const f = toFlow(p);
    const t0 = performance.now();
    render(<FlowDiagram nodes={f.nodes} edges={f.edges} label="Lớn" selectedId="s5" />);
    const ms = performance.now() - t0;
    expect(screen.getAllByRole('button', { pressed: true }).map((b) => b.getAttribute('data-flow-node'))).toEqual(['s5']);
    expect(ms).toBeLessThan(3000);
  });
});
