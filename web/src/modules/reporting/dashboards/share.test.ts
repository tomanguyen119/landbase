import { describe, expect, it } from 'vitest';
import type { Widget } from './api';
import { shareBase } from './widgets';

const kpi = (id: number, filters: { column: string; op: string; value: unknown }[], over: Partial<Widget> = {}): Widget => ({
  id, title: `W${id}`, type: 'KPI', savedReportId: null, savedReportName: null, dataset: 'INVENTORY', datasetName: null,
  definition: { dimensions: [], measures: [{ column: 'Id', agg: 'count' }], filters: filters as never, sort: [], limit: 1 },
  visual: null, x: 0, y: 0, w: 3, h: 2, accessible: true, filters: ['PROJECT', 'LEGAL_ENTITY'], ...over,
});

describe('shareBase – a KPI shown as a part of another KPI on the same dashboard', () => {
  const total = kpi(1, []);
  const onSale = kpi(2, [{ column: 'SalesStatus', op: 'eq', value: 'AVAILABLE' }]);
  it('finds the unfiltered total of the same dataset and measure', () => {
    expect(shareBase(onSale, [total, onSale])?.id).toBe(1);
    expect(shareBase(total, [total, onSale])).toBeNull();
  });
  it('picks the closest parent when conditions nest', () => {
    const a = { column: 'A', op: 'eq', value: 1 }, b = { column: 'B', op: 'eq', value: 2 };
    const parent = kpi(3, [a]); const child = kpi(4, [a, b]);
    expect(shareBase(child, [total, parent, child])?.id).toBe(3);
  });
  it('never pairs different datasets, measures, dashboard filters or non-additive aggregates', () => {
    expect(shareBase(onSale, [kpi(5, [], { dataset: 'LEADS' }), onSale])).toBeNull();
    expect(shareBase(onSale, [kpi(6, [], { filters: ['DATE', 'PROJECT', 'LEGAL_ENTITY'] }), onSale])).toBeNull();
    const avg = kpi(7, [{ column: 'X', op: 'eq', value: 1 }]); avg.definition!.measures = [{ column: 'Price', agg: 'avg' }];
    const avgTotal = kpi(8, []); avgTotal.definition!.measures = [{ column: 'Price', agg: 'avg' }];
    expect(shareBase(avg, [avgTotal, avg])).toBeNull();
    expect(shareBase(kpi(9, [{ column: 'Other', op: 'eq', value: 1 }]), [kpi(10, [{ column: 'Z', op: 'eq', value: 1 }])])).toBeNull();
  });
});
