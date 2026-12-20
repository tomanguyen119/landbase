import { describe, expect, it } from 'vitest';
import { humaniseServerText } from './serverText';

describe('humaniseServerText', () => {
  it('names cited rules and reformats en-US amounts', () => {
    expect(humaniseServerText('Các mốc thu không vượt trần theo quy tắc COL_PAYMENT_CAPS.', { COL_PAYMENT_CAPS: 'Trần thu tiền theo tiến độ' }))
      .toBe('Các mốc thu không vượt trần theo quy tắc “Trần thu tiền theo tiến độ”.');
    expect(humaniseServerText('Lịch 8 đợt khớp (đã trừ cọc 432,000,000 đ).', {})).toBe('Lịch 8 đợt khớp (đã trừ cọc 432.000.000\u00a0₫).');
  });
  it('leaves unknown codes and other numbers alone', () => {
    expect(humaniseServerText('Mã KH00000004, mã UNKNOWN_RULE, 12,5 %', {})).toBe('Mã KH00000004, mã UNKNOWN_RULE, 12,5 %');
  });
});
