import { describe, expect, it } from 'vitest';
import { formatArea, formatDate, formatDateTime, formatVnd } from '.';

describe('platform/format', () => {
  it('formats VND with dot separators', () => expect(formatVnd(3250000000)).toBe('3.250.000.000\u00a0₫'));
  it('formats area with comma decimals', () => expect(formatArea(75.5)).toBe('75,5 m²'));
  it('formats DateOnly without shifting the day', () => expect(formatDate('2026-12-16')).toBe('16/12/2026'));
  it('formats UTC instants in Vietnam time', () => expect(formatDateTime('2026-12-16T17:30:00Z')).toBe('17/12/2026 00:30'));
  it('shows a dash for missing values', () => {
    expect(formatVnd(null)).toBe('—');
    expect(formatDate(undefined)).toBe('—');
  });
});
