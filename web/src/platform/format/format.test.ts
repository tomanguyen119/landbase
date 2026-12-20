import { describe, expect, it } from 'vitest';
import { agingBucketLabel, formatArea, formatDate, formatDateTime, formatVnd } from '.';

describe('platform/format', () => {
  it('formats VND with dot separators', () => expect(formatVnd(3250000000)).toBe('3.250.000.000\u00a0₫'));
  it('formats area with comma decimals', () => expect(formatArea(75.5)).toBe('75,5 m²'));
  it('formats DateOnly without shifting the day', () => expect(formatDate('2026-12-16')).toBe('16/12/2026'));
  it('formats UTC instants in Vietnam time', () => expect(formatDateTime('2026-12-16T17:30:00Z')).toBe('17/12/2026 00:30'));
  it('labels aging buckets built from the tenant thresholds', () => {
    expect(['NOT_DUE', 'D0_30', 'D31_60', 'D181_PLUS', 'NO_DUE_DATE', 'OVERDUE'].map(agingBucketLabel))
      .toEqual(['Chưa đến hạn', '0–30\u00a0ngày', '31–60\u00a0ngày', 'Trên 180\u00a0ngày', 'Chưa có hạn', null]);
  });
  it('shows a dash for missing values', () => {
    expect(formatVnd(null)).toBe('—');
    expect(formatDate(undefined)).toBe('—');
  });
});
