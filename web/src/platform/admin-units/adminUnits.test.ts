import { describe, expect, it } from 'vitest';
import { filterUnits, foldVi, type AdminUnit } from './adminUnits';

const u = (code: string, fullName: string): AdminUnit => ({
  level: 'COMMUNE', code, name: fullName, fullName, unitType: 'PHUONG', parentCode: '79', effectiveFrom: '2025-07-01', effectiveTo: null, isCurrent: true,
});

describe('administrative unit search', () => {
  it('folds Vietnamese accents and đ', () => {
    expect(foldVi('  Phường  Đông Hoà ')).toBe('phuong dong hoa');
    expect(foldVi('Hòa')).toBe(foldVi('Hoà'));
  });
  it('matches by code prefix or accent-free name', () => {
    const list = [u('25920', 'Phường Tân Hiệp'), u('25942', 'Phường Dĩ An'), u('26734', 'Phường Bến Thành')];
    expect(filterUnits(list, 'tan hiep').map((x) => x.code)).toEqual(['25920']);
    expect(filterUnits(list, 'DĨ AN').map((x) => x.code)).toEqual(['25942']);
    expect(filterUnits(list, '267').map((x) => x.code)).toEqual(['26734']);
    expect(filterUnits(list, '')).toHaveLength(3);
    expect(filterUnits(undefined, 'x')).toEqual([]);
  });
});
