import { describe, expect, it } from 'vitest';
import type { DocumentFieldReference } from './api';
import { fieldRows, fieldToken, templateFileProblem } from './docgenLogic';
import { shortHash, withLatestFlag, type GeneratedDocument } from '../../domain-ui/documentGeneration';

const ref: DocumentFieldReference = {
  documentType: 'DEPOSIT_AGREEMENT', label: 'Thỏa thuận đặt cọc', sourceLabel: 'Giao dịch', wordsSuffix: '.words',
  groups: [{ code: 'buyer', label: 'Bên mua', fields: [{ code: 'buyer.fullName', label: 'Họ tên', kind: 'Text', pii: false },
    { code: 'buyer.idNumber', label: 'Số giấy tờ', kind: 'Text', pii: true }] },
  { code: 'deposit', label: 'Đặt cọc', fields: [{ code: 'deposit.amount', label: 'Số tiền cọc', kind: 'Money', pii: false }] }],
  blocks: [{ code: 'installments', label: 'Lịch thanh toán', fields: [{ code: 'dueDate', label: 'Hạn thanh toán', kind: 'Date', pii: false }] }],
  customFields: [{ code: 'cf.NGAN_HANG', label: 'Ngân hàng bảo lãnh', entityType: 'CONTRACT', dataType: 'TEXT' }],
};

describe('field reference rows', () => {
  it('lists tokens, adds the words companion of money fields, marks personal data and shows block fields inside their block', () => {
    const rows = fieldRows(ref);
    expect(rows.map((r) => r.token)).toEqual(['{{buyer.fullName}}', '{{buyer.idNumber}}', '{{deposit.amount}}', '{{deposit.amount.words}}',
      '{{dueDate}}', '{{cf.NGAN_HANG}}']);
    expect(rows.find((r) => r.token === '{{buyer.idNumber}}')?.pii).toBe(true);
    expect(rows.find((r) => r.token === '{{dueDate}}')?.group).toContain('{{#installments}} … {{/installments}}');
  });
  it('searches tokens and labels without accents', () => {
    expect(fieldRows(ref, 'ngan hang').map((r) => r.token)).toEqual(['{{cf.NGAN_HANG}}']);
    expect(fieldRows(ref, 'so tien').map((r) => r.token)).toEqual(['{{deposit.amount}}', '{{deposit.amount.words}}']);
    expect(fieldToken('x.y')).toBe('{{x.y}}');
  });
});

describe('template file pre-check', () => {
  const file = (name: string, size = 10) => new File([new Uint8Array(size)], name);
  it('accepts .docx only, refuses macro-enabled files and files over 5 MB', () => {
    expect(templateFileProblem(null)).toBe('none');
    expect(templateFileProblem(file('mau.docx'))).toBeNull();
    expect(templateFileProblem(file('mau.DOCM'))).toBe('macro');
    expect(templateFileProblem(file('mau.pdf'))).toBe('notDocx');
    expect(templateFileProblem(file('mau.docx', 5 * 1024 * 1024 + 1))).toBe('tooLarge');
  });
});

describe('generated documents list', () => {
  const g = (id: number, documentId: number, documentVersionNo: number) => ({ id, documentId, documentVersionNo, dataSha256: 'a'.repeat(64) }) as GeneratedDocument;
  it('orders newest first and flags the latest generation of each stored document', () => {
    const rows = withLatestFlag([g(1, 10, 1), g(2, 10, 2), g(3, 11, 1)]);
    expect(rows.map((r) => [r.id, r.latest])).toEqual([[3, true], [2, true], [1, false]]);
    expect(shortHash('a'.repeat(64))).toBe(`${'a'.repeat(12)}…`);
  });
});
