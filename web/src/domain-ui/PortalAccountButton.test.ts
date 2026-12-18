import { describe, expect, it } from 'vitest';
import { toPortalAccountRequest } from './PortalAccountButton';

describe('portal account request', () => {
  it('carries one owner, trimmed text and distinct legal entities', () => {
    const r = toPortalAccountRequest({ userType: 'CUSTOMER', customerId: 7 },
      { userName: ' khach.a ', email: ' a@x.vn ', fullName: ' Nguyễn A ', initialPassword: ' Pass-2027 ' }, [3, 3, 4]);
    expect(r).toEqual({ userType: 'CUSTOMER', customerId: 7, userName: 'khach.a', email: 'a@x.vn', fullName: 'Nguyễn A',
      initialPassword: ' Pass-2027 ', legalEntityIds: [3, 4] });
    expect(toPortalAccountRequest({ userType: 'AGENCY', partnerId: 9 }, { userName: 'f1', email: 'f@x.vn', fullName: 'F1', initialPassword: 'p' }, [1]))
      .toMatchObject({ userType: 'AGENCY', partnerId: 9 });
  });
});
