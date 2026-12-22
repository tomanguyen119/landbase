import { describe, expect, it } from 'vitest';
import { collapseHistory, withCount, withSelfApproval, type HistoryEntry } from './approvalHistory';

const e = (id: number, action: string, createdAt: string, actorName: string | null = null, comment: string | null = null) =>
  ({ id, action, actorName, comment, createdAt });

describe('collapseHistory', () => {
  it('folds consecutive identical entries of the same minute and keeps the rest', () => {
    const r = collapseHistory([
      e(1, 'SUBMIT', '2026-11-02T08:00:01', 'An'),
      e(2, 'REMIND', '2026-11-03T08:00:01'), e(3, 'REMIND', '2026-11-03T08:00:02'),
      e(4, 'ESCALATE', '2026-11-04T08:00:00'), e(5, 'ESCALATE', '2026-11-04T08:00:00'),
      e(6, 'REMIND', '2026-11-05T08:00:00'),
    ]);
    expect(r.map((x) => [x.id, x.count])).toEqual([[1, 1], [2, 2], [4, 2], [6, 1]]);
    expect(withCount('Nhắc', 2)).toBe('Nhắc ×2');
    expect(withCount('Nhắc', 1)).toBe('Nhắc');
  });
  it('keeps entries with different actors or comments apart', () => {
    expect(collapseHistory([e(1, 'APPROVE', '2026-11-02T08:00', 'An'), e(2, 'APPROVE', '2026-11-02T08:00', 'Bình')])).toHaveLength(2);
    expect(collapseHistory([e(1, 'RETURN', '2026-11-02T08:00', 'An', 'a'), e(2, 'RETURN', '2026-11-02T08:00', 'An', 'b')])).toHaveLength(2);
  });
  it('never folds a self-approval into an ordinary approval and labels it (ADR-129)', () => {
    const entries: HistoryEntry[] = [{ ...e(1, 'APPROVE', '2026-12-22T08:00', 'An'), isSelfApproval: true }, e(2, 'APPROVE', '2026-12-22T08:00', 'An')];
    const r = collapseHistory(entries);
    expect(r).toHaveLength(2);
    expect(withSelfApproval('Duyệt', r[0]!, 'Tự duyệt')).toBe('Duyệt · Tự duyệt');
    expect(withSelfApproval('Duyệt', r[1]!, 'Tự duyệt')).toBe('Duyệt');
  });
});
