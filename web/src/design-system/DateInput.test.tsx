import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { DateInput, displayToIso, isoToDisplay, maskDate, MonthInput, monthLabel, shiftMonth } from './DateInput';

afterEach(cleanup);

function Host({ initial = '', min, spy }: { initial?: string; min?: string; spy: (v: string) => void }) {
  const [v, setV] = useState(initial);
  return <DateInput aria-label="Ngày" value={v} min={min} name="d" onChange={(e) => { spy(e.target.value); setV(e.target.value); }} />;
}

describe('DateInput (dd/MM/yyyy)', () => {
  it('converts between ISO and the Vietnamese order, rejecting impossible days', () => {
    expect(isoToDisplay('2026-04-24')).toBe('24/04/2026');
    expect(displayToIso('24/04/2026')).toBe('2026-04-24');
    expect(displayToIso('1-2-2026')).toBe('2026-02-01');
    expect(displayToIso('31/02/2026')).toBeNull();
    expect(maskDate('24042026')).toBe('24/04/2026');
  });
  it('shows the value as dd/mm/yyyy and reports typed dates as ISO through a real change event', () => {
    const spy = vi.fn();
    render(<Host initial="2026-04-24" spy={spy} />);
    const box = screen.getByLabelText('Ngày') as HTMLInputElement;
    expect(box.value).toBe('24/04/2026');
    fireEvent.change(box, { target: { value: '05122026' } });
    expect(spy).toHaveBeenLastCalledWith('2026-12-05');
    expect(box.value).toBe('05/12/2026');
  });
  it('ignores partial and out-of-range dates, and clearing reports an empty value', () => {
    const spy = vi.fn();
    render(<Host initial="2026-04-24" min="2026-01-01" spy={spy} />);
    const box = screen.getByLabelText('Ngày') as HTMLInputElement;
    fireEvent.change(box, { target: { value: '05/12/20' } });
    fireEvent.change(box, { target: { value: '05/12/2020' } });
    expect(spy).not.toHaveBeenCalled();
    fireEvent.blur(box);
    expect(box.value).toBe('24/04/2026');
    fireEvent.change(box, { target: { value: '' } });
    expect(spy).toHaveBeenLastCalledWith('');
  });
});

function MonthHarness({ spy }: { spy: (v: string) => void }) {
  const [v, setV] = useState('2026-12');
  return <MonthInput aria-label="Kỳ" value={v} onChange={(e) => { spy(e.target.value); setV(e.target.value); }} />;
}

describe('MonthInput (Tháng M/yyyy)', () => {
  it('labels and steps months in Vietnamese whatever the browser language', () => {
    expect(monthLabel('2026-04')).toBe('Tháng 4/2026');
    expect(monthLabel('')).toBe('');
    expect(shiftMonth('2026-12', 1)).toBe('2027-01');
    expect(shiftMonth('2026-01', -1)).toBe('2025-12');
    const spy = vi.fn();
    render(<MonthHarness spy={spy} />);
    expect(screen.getByRole('button', { name: 'Kỳ' }).textContent).toBe('Tháng 12/2026');
    fireEvent.click(screen.getByRole('button', { name: 'Tháng sau' }));
    expect(spy).toHaveBeenLastCalledWith('2027-01');
    expect(screen.getByRole('button', { name: 'Kỳ' }).textContent).toBe('Tháng 1/2027');
  });
});
