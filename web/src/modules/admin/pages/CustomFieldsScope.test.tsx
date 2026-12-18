import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { idList, toggleId } from '../customFieldsApi';
import { ScopePicker } from './CustomFieldsPage';

describe('custom field scope pickers (ADR-084)', () => {
  afterEach(cleanup);

  it('limits a field to projects with a checklist, keeping ids that are no longer listed', () => {
    const onChange = vi.fn();
    render(<ScopePicker label="Chỉ áp dụng cho dự án" value="9" loading={false} onChange={onChange}
      options={[{ id: 1, label: 'DA1 – Dự án Một' }, { id: 2, label: 'DA2 – Dự án Hai' }]} />);
    expect(screen.getByText('Đã chọn 1')).toBeTruthy();
    expect((screen.getByLabelText('#9') as HTMLInputElement).checked).toBe(true);
    fireEvent.click(screen.getByLabelText('DA2 – Dự án Hai'));
    expect(onChange).toHaveBeenCalledWith('9, 2');
  });
});

describe('custom field scope ids', () => {
  it('parses and toggles the comma list', () => {
    expect(idList('3, 5;5 x 0 7')).toEqual([3, 5, 7]);
    expect(toggleId('3, 5', 7, true)).toBe('3, 5, 7');
    expect(toggleId('3, 5', 3, false)).toBe('5');
    expect(toggleId('', 4, true)).toBe('4');
  });
});
