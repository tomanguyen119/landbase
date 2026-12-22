import { describe, expect, it } from 'vitest';
import { homeOf, isAppRoute } from './home';

describe('home routes', () => {
  it('sends each user type to its own shell', () => {
    expect(homeOf('INTERNAL')).toBe('/app');
    expect(homeOf('CUSTOMER')).toBe('/portal');
    expect(homeOf('AGENCY')).toBe('/agency');
    expect(homeOf('VENDOR')).toBe('/vendor');
    expect(homeOf('SYSTEM')).toBe('/auth/login');
  });
  it('accepts only in-app next targets', () => {
    expect(isAppRoute('/portal/tickets')).toBe(true);
    expect(isAppRoute('/app')).toBe(true);
    expect(isAppRoute('/agency/units')).toBe(true);
    expect(isAppRoute('/vendor/orders/1')).toBe(true);
    expect(isAppRoute('//evil.example')).toBe(false);
    expect(isAppRoute('/application')).toBe(false);
    expect(isAppRoute(null)).toBe(false);
    // ADR-128: the phone's QR confirmation, and nothing that merely starts like it
    expect(isAppRoute('/qr-login')).toBe(true);
    expect(isAppRoute('/qr-login-evil')).toBe(false);
    expect(isAppRoute('/qr-login?x=//evil.example')).toBe(false);
  });
});
