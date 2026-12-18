import { describe, expect, it } from 'vitest';
import { departmentTree, descendantsOf, type Department } from './api';

const d = (id: number, parent: number | null, code: string, sortOrder = 0): Department => ({ id, legalEntityId: 1, parentDepartmentId: parent,
  departmentCode: code, departmentName: code, headUserId: null, headName: null, sortOrder, isActive: true, employeeCount: 0, rowVersion: '1' });

describe('org chart helpers', () => {
  const list = [d(3, 1, 'KT-TH'), d(1, null, 'BGD'), d(2, 1, 'KT', -1), d(4, 9, 'MO'), d(5, 2, 'KT-CN')];
  it('orders departments as a tree with depth; orphans become roots', () => {
    expect(departmentTree(list).map((x) => `${x.depth}:${x.departmentCode}`)).toEqual(['0:BGD', '1:KT', '2:KT-CN', '1:KT-TH', '0:MO']);
  });
  it('lists a department and its descendants (never valid as its new parent)', () => {
    expect([...descendantsOf(list, 2)].sort()).toEqual([2, 5]);
    expect([...descendantsOf(list, 1)].sort()).toEqual([1, 2, 3, 5]);
  });
});
