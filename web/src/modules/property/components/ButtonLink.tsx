import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { cx, focusRing } from '../../../design-system';

/**
 * A router link that looks like a design-system Button (primary / secondary / ghost). Proposed for promotion to the design system
 * (wave 2, a13; same component as modules/project/components/ButtonLink): several screens need "open X" actions that must stay real links (middle-click, copy address).
 */
export function ButtonLink({ to, children, variant = 'secondary', icon, className }: {
  to: string; children: ReactNode; variant?: 'primary' | 'secondary' | 'ghost'; icon?: ReactNode; className?: string;
}) {
  return (
    <Link to={to} className={cx(
      'inline-flex min-h-8 items-center gap-2 rounded-md px-3 py-1.5 text-sm font-medium transition-colors duration-fast ease-standard',
      focusRing,
      variant === 'primary' && 'bg-primary text-on-primary shadow-card hover:bg-primary-dark',
      variant === 'secondary' && 'border border-line-strong bg-surface text-ink shadow-card hover:bg-surface-2',
      variant === 'ghost' && 'text-primary hover:bg-primary-soft',
      className,
    )}>
      {icon && <span aria-hidden className="inline-flex [&>svg]:h-4 [&>svg]:w-4">{icon}</span>}
      {children}
    </Link>
  );
}
