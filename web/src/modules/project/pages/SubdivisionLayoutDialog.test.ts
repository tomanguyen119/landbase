import { describe, expect, it } from 'vitest';
import { layoutProblem } from './SubdivisionLayoutDialog';

const w = (code: string, fromUnit: string, toUnit: string) => ({ code, name: `Dãy ${code}`, fromUnit, toUnit, note: '' });

describe('layoutProblem (V180 floor layout)', () => {
  it('accepts two wings on each side of the corridor', () => {
    expect(layoutProblem([w('A', '01', '10'), w('B', '11', '20')])).toBeNull();
  });
  it('rejects overlapping ranges, reversed ranges, duplicate or invalid codes, missing fields and no wing', () => {
    expect(layoutProblem([w('A', '01', '10'), w('B', '10', '20')])).toBe('project.layout.errOverlap');
    expect(layoutProblem([w('A', '10', '9')])).toBe('project.layout.errRange');
    expect(layoutProblem([w('A', '01', '05'), w('a', '06', '09')])).toBe('project.layout.errDuplicate');
    expect(layoutProblem([w('A-1', '01', '05')])).toBe('project.layout.errCode');
    expect(layoutProblem([w('A', '', '05')])).toBe('project.layout.errRequired');
    expect(layoutProblem([])).toBe('project.layout.errCount');
  });
});
