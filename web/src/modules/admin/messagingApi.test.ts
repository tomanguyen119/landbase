import { describe, expect, it } from 'vitest';
import { parseTemplateData } from './messagingApi';

describe('parseTemplateData', () => {
  it('reads key=value lines, keeps "=" inside values and skips blank or malformed lines', () => {
    expect(parseTemplateData('customer_name = Nguyễn Văn A\n\nnote=a=b\nbad line\n=x')).toEqual({ customer_name: 'Nguyễn Văn A', note: 'a=b' });
  });
});
