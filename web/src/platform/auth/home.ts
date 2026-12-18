/** Home route of each user type: staff use /app, customers /portal (ADR-043); other types have no web shell yet. */
export function homeOf(userType: string | undefined): string {
  return userType === 'CUSTOMER' ? '/portal' : userType === 'INTERNAL' ? '/app' : '/auth/login';
}

/** Whether a ?next= target after login is a route of the app (never an external URL). */
export const isAppRoute = (next: string | null | undefined): next is string => !!next && /^\/(app|portal)(\/|$)/.test(next);
