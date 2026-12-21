import type { TFunction } from 'i18next';
import { describe, expect, it } from 'vitest';
import { agingBucketLabel, codeLabel, humanizeCode, shortCompanyName, elapsedSince, formatArea, formatRelative, formatDate, formatDateTime, formatVnd } from '.';

describe('platform/format', () => {
  it('formats VND with dot separators', () => expect(formatVnd(3250000000)).toBe('3.250.000.000\u00a0₫'));
  it('formats area with comma decimals', () => expect(formatArea(75.5)).toBe('75,5 m²'));
  it('formats DateOnly without shifting the day', () => expect(formatDate('2026-12-16')).toBe('16/12/2026'));
  it('formats UTC instants in Vietnam time', () => expect(formatDateTime('2026-12-16T17:30:00Z')).toBe('17/12/2026 00:30'));
  it('labels aging buckets built from the tenant thresholds', () => {
    expect(['NOT_DUE', 'D0_30', 'D31_60', 'D181_PLUS', 'NO_DUE_DATE', 'OVERDUE'].map(agingBucketLabel))
      .toEqual(['Chưa đến hạn', '0–30\u00a0ngày', '31–60\u00a0ngày', 'Trên 180\u00a0ngày', 'Chưa có hạn', null]);
  });
  it('formats recent instants relative to now, older ones as a date', () => {
    const now = new Date('2026-12-20T12:00:00Z');
    expect(formatRelative('2026-12-20T11:59:30Z', now)).toBe('vừa xong');
    expect(formatRelative('2026-12-20T09:00:00Z', now)).toBe('3 giờ trước');
    expect(formatRelative('2026-12-18T12:00:00Z', now)).toBe('2 ngày trước');
    expect(formatRelative('2026-11-01T12:00:00Z', now)).toBe('01/11/2026');
  });
  it('shows a dash for missing values', () => {
    expect(formatVnd(null)).toBe('—');
    expect(formatDate(undefined)).toBe('—');
  });
});

describe('elapsedSince', () => {
  const now = new Date('2026-12-21T05:00:00Z');
  it('gives a bare duration once the moment has passed', () => {
    expect(elapsedSince('2026-12-21T04:35:00', now)?.text).toBe('25 phút');
    expect(elapsedSince('2026-12-21T02:00:00', now)?.text).toBe('3 giờ');
    expect(elapsedSince('2026-12-19T04:00:00', now)).toMatchObject({ text: '2 ngày' });
    expect(elapsedSince('2026-12-22T00:00:00', now)).toBeNull();
  });
});

describe('shortCompanyName', () => {
  it('drops the legal form only', () => {
    expect(shortCompanyName('Công ty TNHH Thang máy Á Châu')).toBe('Thang máy Á Châu');
    expect(shortCompanyName('Công ty Cổ phần Xây dựng Hòa Bình')).toBe('Xây dựng Hòa Bình');
    expect(shortCompanyName('Công ty CP Thiết bị Điện')).toBe('Thiết bị Điện');
    expect(shortCompanyName('CTCP Cảnh quan Xanh')).toBe('Cảnh quan Xanh');
    expect(shortCompanyName('Công ty TNHH MTV Dịch vụ ABC')).toBe('Dịch vụ ABC');
    expect(shortCompanyName('Hộ kinh doanh Minh Anh')).toBe('Hộ kinh doanh Minh Anh');
    expect(shortCompanyName('Công ty TNHH')).toBe('Công ty TNHH');
  });
});

describe('humanizeCode / codeLabel', () => {
  it('never leaves an ALL_CAPS code on screen', () => {
    expect(humanizeCode('IT_EQUIPMENT')).toBe('It equipment');
    expect(humanizeCode('Thiết bị')).toBe('Thiết bị');
    expect(humanizeCode('A1')).toBe('A1');
    const t = ((k: string, o?: { defaultValue?: string }) => (k === 'x.KNOWN' ? 'Đã biết' : o?.defaultValue ?? k)) as unknown as TFunction;
    expect(codeLabel(t, 'x', 'KNOWN')).toBe('Đã biết');
    expect(codeLabel(t, 'x', 'NEW_THING')).toBe('New thing');
    expect(codeLabel(t, 'x', null)).toBe('—');
  });
});
