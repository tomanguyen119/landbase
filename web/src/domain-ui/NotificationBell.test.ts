import { describe, expect, it } from 'vitest';
import { badge } from './NotificationBell';

describe('notification badge', () => {
  it('hides zero and caps large counts', () => {
    expect(badge(0)).toBe('');
    expect(badge(7)).toBe('7');
    expect(badge(12)).toBe('9+');
    expect(badge(120)).toBe('9+');
  });
});
