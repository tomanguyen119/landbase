import { describe, expect, it } from 'vitest';
import { unknownPlaceholders } from './dueTerms';

describe('due-term phrases (BQ-185)', () => {
  it('accepts the known placeholders', () => {
    expect(unknownPlaceholders('Trong vòng {days} ngày, trước {date}, khi {milestone}')).toEqual([]);
  });
  it('reports unknown ones once', () => {
    expect(unknownPlaceholders('Sau {ngay} ngày {ngay} và {days}')).toEqual(['{ngay}']);
  });
});
