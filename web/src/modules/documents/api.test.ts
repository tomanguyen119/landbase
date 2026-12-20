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

describe('preview and icons', () => {
  it('previews raster images and PDFs only', async () => {
    const { previewKind } = await import('./api');
    expect(previewKind('image/jpeg', 'a.jpg')).toBe('image');
    expect(previewKind('image/png')).toBe('image');
    expect(previewKind('image/svg+xml', 'a.svg')).toBe('none');
    expect(previewKind('application/pdf', 'a.pdf')).toBe('pdf');
    expect(previewKind('application/octet-stream', 'scan.PDF')).toBe('pdf');
    expect(previewKind('application/vnd.openxmlformats-officedocument.wordprocessingml.document', 'a.docx')).toBe('none');
  });
  it('groups files for their icon', async () => {
    const { fileFamily } = await import('./api');
    expect(fileFamily('application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', 'a.xlsx')).toBe('sheet');
    expect(fileFamily('application/msword', 'a.doc')).toBe('word');
    expect(fileFamily('application/zip', 'a.zip')).toBe('archive');
    expect(fileFamily('application/octet-stream', 'x.bin')).toBe('other');
  });
});
