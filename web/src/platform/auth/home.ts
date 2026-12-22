/** Home route of each user type: staff use /app, customers /portal (ADR-043), agencies /agency (ADR-044), suppliers /vendor (ADR-046). */
export function homeOf(userType: string | undefined): string {
  return userType === 'CUSTOMER' ? '/portal' : userType === 'AGENCY' ? '/agency' : userType === 'VENDOR' ? '/vendor' : userType === 'INTERNAL' ? '/app' : '/auth/login';
}

/** Whether a ?next= target after login is a route of the app (never an external URL); /qr-login = the phone's QR confirmation (ADR-128). */
export const isAppRoute = (next: string | null | undefined): next is string =>
  !!next && (/^\/(app|portal|agency|vendor)(\/|$)/.test(next) || next === '/qr-login');
