/** Home route of each user type: staff use /app, customers /portal (ADR-043), agencies /agency (ADR-044); vendors have no web shell yet. */
export function homeOf(userType: string | undefined): string {
  return userType === 'CUSTOMER' ? '/portal' : userType === 'AGENCY' ? '/agency' : userType === 'INTERNAL' ? '/app' : '/auth/login';
}

/** Whether a ?next= target after login is a route of the app (never an external URL). */
export const isAppRoute = (next: string | null | undefined): next is string => !!next && /^\/(app|portal|agency)(\/|$)/.test(next);
