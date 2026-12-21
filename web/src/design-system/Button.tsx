import { Loader2 } from 'lucide-react';
import { forwardRef, type ButtonHTMLAttributes, type ReactNode } from 'react';
import { cx, focusRing } from './utils';

export type ButtonVariant = 'primary' | 'secondary' | 'ghost' | 'danger' | 'soft';
export type ButtonSize = 'sm' | 'md' | 'lg';

const variants: Record<ButtonVariant, string> = {
  primary: 'bg-primary text-on-primary shadow-card hover:bg-primary-dark active:bg-primary-dark',
  secondary: 'bg-surface text-ink border border-line-strong shadow-card hover:border-ink-subtle/50 hover:bg-surface-2 active:bg-line',
  ghost: 'text-ink-muted hover:bg-surface-2 hover:text-ink active:bg-line',
  danger: 'bg-danger text-on-danger shadow-card hover:opacity-90 active:opacity-80',
  soft: 'bg-primary-soft text-primary-dark hover:bg-primary-soft/70',
};
// md: 36px row (ui-polish 2026-12), 44px tap target on touch screens.
const sizes: Record<ButtonSize, string> = {
  sm: 'h-7 gap-1.5 rounded-sm px-2.5 text-caption font-medium',
  md: 'min-h-9 [@media(pointer:coarse)]:min-h-11 gap-2 rounded-md px-3 py-1.5 text-sm font-medium',
  lg: 'h-10 gap-2 rounded-md px-4 text-body font-semibold',
};

export type ButtonProps = ButtonHTMLAttributes<HTMLButtonElement> & {
  variant?: ButtonVariant;
  size?: ButtonSize;
  loading?: boolean;
  /** Icon before the label (decorative – the label names the action). */
  icon?: ReactNode;
};

/** Button (ADR-108): primary – one per view; secondary – default; ghost – toolbars; danger – destructive; soft – tinted secondary. */
export const Button = forwardRef<HTMLButtonElement, ButtonProps>(function Button(
  { variant = 'secondary', size = 'md', loading, icon, className, children, disabled, ...rest },
  ref,
) {
  return (
    <button
      ref={ref}
      {...rest}
      disabled={disabled || loading}
      aria-busy={loading || undefined}
      className={cx(
        'inline-flex select-none items-center justify-center whitespace-nowrap transition-[background-color,border-color,color,box-shadow,opacity] duration-fast ease-standard disabled:cursor-not-allowed disabled:opacity-60',
        focusRing,
        sizes[size],
        variants[variant],
        className,
      )}
    >
      {loading ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : icon}
      {children}
    </button>
  );
});

export type IconButtonProps = Omit<ButtonHTMLAttributes<HTMLButtonElement>, 'children'> & {
  /** Vietnamese name of the action – becomes aria-label and the tooltip title. */
  label: string;
  icon: ReactNode;
  variant?: Exclude<ButtonVariant, 'soft'> | 'soft';
  size?: ButtonSize;
  /** Pressed state for toggle buttons (aria-pressed). */
  pressed?: boolean;
};

const iconSizes: Record<ButtonSize, string> = { sm: 'h-7 w-7 rounded-sm', md: 'h-8 w-8 rounded-md', lg: 'h-10 w-10 rounded-md' };

/** Square icon-only button; always named (aria-label). 44px touch target on coarse pointers. */
export const IconButton = forwardRef<HTMLButtonElement, IconButtonProps>(function IconButton(
  { label, icon, variant = 'ghost', size = 'md', pressed, className, title, ...rest },
  ref,
) {
  return (
    <button
      ref={ref}
      type="button"
      {...rest}
      aria-label={label}
      title={title ?? label}
      aria-pressed={pressed}
      className={cx(
        'inline-flex shrink-0 items-center justify-center transition-colors duration-fast ease-standard disabled:cursor-not-allowed disabled:opacity-60 [@media(pointer:coarse)]:min-h-11 [@media(pointer:coarse)]:min-w-11',
        focusRing,
        iconSizes[size],
        variants[variant],
        pressed && 'bg-primary-soft text-primary-dark',
        className,
      )}
    >
      <span aria-hidden className="inline-flex [&>svg]:h-4 [&>svg]:w-4">{icon}</span>
    </button>
  );
});
