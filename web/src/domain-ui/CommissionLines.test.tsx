import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../platform/i18n';
import { LineTable, unitLabel, type Line, type UnitTotal } from './CommissionLines';

afterEach(cleanup);

const u = (x: Partial<UnitTotal>): UnitTotal => ({ propertyId: 9, transactionId: 1, transactionNo: 'GD1', amount: 1, lines: 1, ...x });

describe('statement per-unit label', () => {
  it('shows project and unit codes, never the internal id when the code is known', () => {
    expect(unitLabel(u({ propertyCode: 'A-1201', projectCode: 'SHR' }))).toBe('SHR · A-1201');
    expect(unitLabel(u({ propertyCode: 'A-1201' }))).toBe('A-1201');
    expect(unitLabel(u({}))).toBe('#9');
    expect(unitLabel(u({ propertyId: null }))).toBe('–');
  });
});

const line = (x: Partial<Line>): Line => ({
  id: 1, legalEntityId: 1, partnerId: 7, partnerName: 'Đại lý A', policyId: 4, policyCode: 'CS-01', policyVersionNo: 2, transactionId: 41, transactionNo: 'GD0041',
  projectId: 1, propertyId: 9, lineType: 'STAGE', stageKey: 'DEPOSIT_PAID_30', periodKey: null, amount: 15_000_000, baseAmount: 50_000_000, status: 'EARNED',
  earnedOn: '2026-12-05', statementId: null, statementNo: null, reason: null, reverseReason: null, evidenceJson: '{"a":1}', createdAt: '2026-12-05T03:00:00Z', ...x,
});

describe('LineTable (wave 2 DataTable)', () => {
  it('renders the same columns, money right-aligned in tabular figures, status as a badge', () => {
    render(<LineTable lines={[line({}), line({ id: 2, amount: -2_000_000, status: 'REVERSED', lineType: 'MANUAL', stageKey: null, reason: 'Điều chỉnh' })]} />);
    const table = screen.getByRole('table', { name: 'Dòng hoa hồng' });
    for (const h of ['Giao dịch', 'Đại lý', 'Loại', 'Giai đoạn / kỳ', 'Chính sách', 'Ngày đủ điều kiện', 'Trạng thái'])
      expect(within(table).getByRole('columnheader', { name: h })).toBeTruthy();
    const amount = within(table).getByText('15.000.000 ₫').closest('td')!;
    expect(amount.className).toContain('num');
    expect(amount.className).toContain('text-right');
    expect(within(table).getByText('-2.000.000 ₫').className).toContain('text-danger');
    expect(within(table).getAllByText('CS-01 v2')).toHaveLength(2);
  });

  it('hides the partner column for one partner and offers evidence / remove only where allowed', () => {
    const onEvidence = vi.fn();
    const onRemove = vi.fn();
    render(<LineTable showPartner={false} onEvidence={onEvidence} onRemove={onRemove}
      lines={[line({}), line({ id: 3, lineType: 'MANUAL', status: 'IN_STATEMENT', evidenceJson: '{}' })]} />);
    expect(screen.queryByRole('columnheader', { name: 'Đại lý' })).toBeNull();
    const evidence = screen.getAllByRole('button', { name: 'Căn cứ' });
    expect(evidence).toHaveLength(1);
    fireEvent.click(evidence[0]!);
    expect(onEvidence).toHaveBeenCalledWith(expect.objectContaining({ id: 1 }));
    fireEvent.click(screen.getByRole('button', { name: 'Bỏ' }));
    expect(onRemove).toHaveBeenCalledWith(expect.objectContaining({ id: 3 }));
  });
});
