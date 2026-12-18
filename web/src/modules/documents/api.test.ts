import { describe, expect, it } from 'vitest';
import { fileSize } from './api';

describe('documents', () => {
  it('formats file sizes', () => {
    expect(fileSize(500)).toBe('500 B');
    expect(fileSize(2048)).toBe('2.0 KB');
    expect(fileSize(3 * 1024 * 1024)).toBe('3.0 MB');
  });
});
