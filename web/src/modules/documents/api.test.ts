import { describe, expect, it } from 'vitest';
import { absoluteShareUrl, fileSize, shareDurations } from './api';

describe('documents', () => {
  it('formats file sizes', () => {
    expect(fileSize(500)).toBe('500 B');
    expect(fileSize(2048)).toBe('2.0 KB');
    expect(fileSize(3 * 1024 * 1024)).toBe('3.0 MB');
  });
});

describe('share links', () => {
  it('offers durations up to the configured maximum only', () => {
    expect(shareDurations(7)).toEqual([1, 24, 72, 168]);
    expect(shareDurations(1)).toEqual([1, 24]);
    expect(shareDurations(30)).toEqual([1, 24, 72, 168, 336, 720]);
  });
  it('builds the absolute link for the recipient', () => {
    expect(absoluteShareUrl('/api/v1/public/doc-share/abc_-', 'https://erp.example.vn')).toBe('https://erp.example.vn/api/v1/public/doc-share/abc_-');
  });
});
