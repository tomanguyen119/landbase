import { describe, expect, it } from 'vitest';
import { visibleNavigation } from './navigation';

describe('visibleNavigation', () => {
  it('hides items and empty groups the user has no permission for', () => {
    const groups = visibleNavigation([]);
    expect(groups.map((g) => g.label)).toEqual(['nav.overview']);
  });
  it('shows the product group with prop.property.view', () => {
    const groups = visibleNavigation(['prop.property.view']);
    expect(groups.flatMap((g) => g.items.map((i) => i.to))).toEqual(['/app', '/app/inventory', '/app/properties']);
  });
});
