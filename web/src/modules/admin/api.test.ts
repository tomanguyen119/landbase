import { describe, expect, it } from 'vitest';
import { groupPermissions, parseRuleValue, ruleActions, toScope, type Permission } from './api';

describe('admin helpers', () => {
  it('builds ScopeJson v1', () => {
    expect(toScope(true, [1])).toEqual({ v: 1, all: true });
    expect(toScope(false, [2, 2, 3])).toEqual({ v: 1, legalEntityIds: [2, 3] });
    expect(() => toScope(false, [])).toThrow();
  });
  it('accepts only JSON objects as rule values', () => {
    expect(parseRuleValue('{"a":1}')).toEqual({ a: 1 });
    expect(parseRuleValue('[1]')).toEqual([1]);
    expect(parseRuleValue('1')).toBeNull();
    expect(parseRuleValue('{bad')).toBeNull();
  });
  it('groups permissions by module', () => {
    const p = (permissionCode: string, moduleCode: string) => ({ permissionCode, moduleCode }) as Permission;
    expect(groupPermissions([p('sal.b', 'SAL'), p('core.a', 'PL'), p('sal.a', 'SAL')]).map(([m, l]) => [m, l.map((x) => x.permissionCode)]))
      .toEqual([['PL', ['core.a']], ['SAL', ['sal.a', 'sal.b']]]);
  });
  it('offers maker-checker steps', () => {
    expect(ruleActions('DRAFT')).toEqual(['submit']);
    expect(ruleActions('PENDING_APPROVAL')).toEqual(['approve', 'reject']);
    expect(ruleActions('REJECTED')).toEqual([]);
  });
});
