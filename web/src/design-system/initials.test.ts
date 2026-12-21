import { describe, expect, it } from 'vitest';
import { initials } from './index';

describe('initials', () => {
  it('takes the first and last word', () => expect(initials('Lý Ngọc Chi')).toBe('LC'));
  it('skips a bracketed suffix and punctuation', () => {
    expect(initials('Công ty CP Cảnh quan Cây Xanh Miền Nam (mẫu)')).toBe('CN');
    expect(initials('Công ty TNHH "Sao Việt", chi nhánh')).toBe('CN');
  });
  it('falls back to ? when nothing is left', () => { expect(initials('  ')).toBe('?'); expect(initials('(—)')).toBe('?'); });
});
