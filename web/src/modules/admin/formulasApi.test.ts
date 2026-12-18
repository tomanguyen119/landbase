import { describe, expect, it } from 'vitest';
import { emptyVersionDraft, formatValue, functionToken, highlight, insertToken, lineColumn, toInputs, toInputValue, versionBody } from './formulasApi';

const err = (position: number, length: number, code = 'FORMULA_UNDECLARED_VARIABLE') => ({ code, message: code, position, length });

describe('formula builder helpers', () => {
  it('inserts a palette token at the caret, spacing it from neighbouring words', () => {
    expect(insertToken('GIA_BAN *', 9, 9, 'THUE_SUAT')).toEqual({ text: 'GIA_BAN * THUE_SUAT', caret: 19 });
    expect(insertToken('GIA_BAN', 7, 7, 'THUE')).toEqual({ text: 'GIA_BAN THUE', caret: 12 });
    expect(insertToken('A + B', 4, 5, 'MAX(')).toEqual({ text: 'A + MAX(', caret: 8 });
    expect(insertToken('(X)', 1, 1, 'GIA')).toEqual({ text: '(GIA X)', caret: 4 });
    expect(insertToken('', 3, 9, '+')).toEqual({ text: '+', caret: 1 });
  });

  it('inserts FORMULA("") with the caret between the quotes', () => {
    const f = functionToken('FORMULA');
    const r = insertToken('A * ', 4, 4, f.token);
    expect(r.text).toBe('A * FORMULA("")');
    expect(r.caret - f.back).toBe(13);
    expect(functionToken('ROUND')).toEqual({ token: 'ROUND(', back: 0 });
  });

  it('splits the expression into highlighted error runs', () => {
    expect(highlight('GIA_BAN * XYZ', [err(10, 3)]).map((s) => [s.text, s.error?.code ?? null])).toEqual([
      ['GIA_BAN * ', null], ['XYZ', 'FORMULA_UNDECLARED_VARIABLE'],
    ]);
    // zero-length error at the end (missing operand) shows a placeholder; overlapping errors keep the first
    expect(highlight('A +', [err(3, 0, 'FORMULA_SYNTAX')]).map((s) => s.text)).toEqual(['A +', ' ']);
    expect(highlight('ABCDEF', [err(2, 3), err(1, 2)]).map((s) => s.text)).toEqual(['A', 'BC', 'DEF']);
    expect(highlight('A', [])).toEqual([{ text: 'A', error: null }]);
  });

  it('reports line and column of an error', () => {
    expect(lineColumn('A +\nB * C', 6)).toEqual({ line: 2, column: 3 });
    expect(lineColumn('X', 0)).toEqual({ line: 1, column: 1 });
  });

  it('sends simulator numbers as exact text and blanks as missing', () => {
    expect(toInputValue(' 3,000,000,000 ', 'DECIMAL')).toBe('3000000000');
    expect(toInputValue('0.1', 'DECIMAL')).toBe('0.1');
    expect(toInputValue('', 'DECIMAL')).toBeNull();
    expect(toInputValue('true', 'BOOLEAN')).toBe(true);
    expect(toInputValue('FAST', 'STRING')).toBe('FAST');
    expect(toInputs({ A: '1', B: '', C: 'x' }, [{ code: 'A', dataType: 'DECIMAL' }, { code: 'B', dataType: 'DECIMAL' }])).toEqual({ A: '1' });
  });

  it('formats exact decimals with Vietnamese grouping', () => {
    expect(formatValue('240000000.0', 'DECIMAL')).toBe('240.000.000,0');
    expect(formatValue('-1234', 'INTEGER')).toBe('-1.234');
    expect(formatValue('2027-01-01', 'DATE')).toBe('2027-01-01');
    expect(formatValue(null, 'DECIMAL')).toBe('—');
  });

  it('builds a version body with nulls for empty optional fields (default rounding: up, ADR-092)', () => {
    const d = { ...emptyVersionDraft('2027-01-01'), expression: 'A * B', resultDecimals: '-3', scopeLegalEntityId: 'x' };
    expect(versionBody(d, 'rv')).toEqual({ expression: 'A * B', conditionExpression: null, effectiveFrom: '2027-01-01', effectiveTo: null,
      resultDecimals: -3, roundingMode: 'UP', scopeLegalEntityId: null, scopeProjectId: null, legalBasis: null, changeNote: null, rowVersion: 'rv' });
  });
});
