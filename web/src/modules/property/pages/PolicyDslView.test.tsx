import { cleanup, render } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import '../../../platform/i18n';
import { PolicyDslView } from './PolicyDslView';

afterEach(cleanup);

describe('PolicyDslView', () => {
  it('reads a condition as Vietnamese sentences', () => {
    const { container } = render(<PolicyDslView kind="condition" value={{ v: 1, all: [
      { fact: 'property.direction', op: 'in', value: ['SE', 'S'] }, { fact: 'property.areaM2', op: 'gte', value: 80 }] }} />);
    const text = container.textContent ?? '';
    expect(text).toContain('Hướng thuộc Đông Nam, Nam');
    expect(text).toContain('Diện tích ≥ 80 m²');
    expect(text).toContain('Thỏa tất cả điều kiện');
  });
  it('says when a policy has no condition', () => {
    const { container } = render(<PolicyDslView kind="condition" value={{ v: 1 }} />);
    expect(container.textContent).toContain('Áp dụng cho mọi trường hợp');
  });
  it('reads a calculation', () => {
    const { container } = render(<PolicyDslView kind="calculation" value={{ v: 1, effect: 'PRICE_REDUCTION', type: 'PCT_OF_BASE', base: 'LIST_PRICE_EX_VAT', pct: 3 }} />);
    expect(container.textContent).toContain('Giảm giá · 3 % trên giá niêm yết chưa VAT');
  });
});
