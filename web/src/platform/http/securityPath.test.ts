import { describe, expect, it } from 'vitest';
import { securityPath } from './client';

describe('securityPath', () => {
  it('targets the security page of the current shell and never loops', () => {
    expect(securityPath('/app/contracts/5')).toBe('/app/security');
    expect(securityPath('/portal')).toBe('/portal/security');
    expect(securityPath('/app/security')).toBeNull();
    expect(securityPath('/auth/login')).toBeNull();
  });
});
