import { describe, expect, it } from 'vitest';
import { canCommit, type PropertyImportResult } from './importApi';

const base: PropertyImportResult = { projectId: 1, totalRows: 2, validRows: 2, errorRows: 0, fileErrors: [], rows: [], createdIds: [] };

describe('canCommit', () => {
  it('only after a clean preview', () => {
    expect(canCommit(undefined)).toBe(false);
    expect(canCommit(base)).toBe(true);
    expect(canCommit({ ...base, errorRows: 1, validRows: 1 })).toBe(false);
    expect(canCommit({ ...base, fileErrors: ['x'] })).toBe(false);
    expect(canCommit({ ...base, validRows: 0, totalRows: 0 })).toBe(false);
  });
});
