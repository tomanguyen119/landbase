import type { ReactNode } from 'react';
import { cx, initials } from './utils';

/** `signed` = a signed contract / won deal (indigo token, ui-polish 2026-12). */
export type Tone = 'neutral' | 'primary' | 'success' | 'warning' | 'danger' | 'info' | 'ai' | 'map' | 'signed';

const tones: Record<Tone, { box: string; dot: string }> = {
  neutral: { box: 'bg-surface-2 text-ink-muted border-line', dot: 'bg-ink-subtle' },
  primary: { box: 'bg-primary-soft text-primary-dark border-primary/20', dot: 'bg-primary' },
  success: { box: 'bg-success-soft text-success-fg border-success/20', dot: 'bg-success' },
  warning: { box: 'bg-warning-soft text-warning-fg border-warning/25', dot: 'bg-warning' },
  danger: { box: 'bg-danger-soft text-danger-fg border-danger/20', dot: 'bg-danger' },
  info: { box: 'bg-info-soft text-info-fg border-info/20', dot: 'bg-info' },
  ai: { box: 'bg-ai-soft text-ai border-ai/20', dot: 'bg-ai' },
  map: { box: 'bg-map-accent-soft text-map-accent-fg border-map-accent/25', dot: 'bg-map-accent' },
  signed: { box: 'bg-signed-soft text-signed-fg border-signed/25', dot: 'bg-signed' },
};

/** Badge: a short status or label. Meaning never by colour alone – the text says it; `dot` adds a leading marker. */
export function Badge({ tone = 'neutral', children, dot, icon, size = 'md', className, title }: {
  tone?: Tone; children: ReactNode; dot?: boolean; icon?: ReactNode; size?: 'sm' | 'md'; className?: string; title?: string;
}) {
  return (
    <span title={title} className={cx('inline-flex max-w-full items-center gap-1 whitespace-nowrap rounded-full border font-medium',
      size === 'sm' ? 'px-1.5 py-px text-footnote' : 'px-2 py-0.5 text-caption', tones[tone].box, className)}>
      {dot && <span aria-hidden className={cx('h-1.5 w-1.5 shrink-0 rounded-full', tones[tone].dot)} />}
      {icon && <span aria-hidden className="inline-flex [&>svg]:h-3 [&>svg]:w-3">{icon}</span>}
      <span className="truncate">{children}</span>
    </span>
  );
}

const avatarTones = ['bg-primary-soft text-primary-dark', 'bg-map-accent-soft text-map-accent-fg', 'bg-ai-soft text-ai', 'bg-success-soft text-success-fg',
  'bg-warning-soft text-warning-fg', 'bg-info-soft text-info-fg'];
const hash = (s: string) => Array.from(s).reduce((h, c) => (h * 31 + c.codePointAt(0)!) >>> 0, 7);
const avatarSizes = { xs: 'h-5 w-5 text-[0.5625rem]', sm: 'h-7 w-7 text-footnote', md: 'h-9 w-9 text-caption', lg: 'h-12 w-12 text-body' } as const;

/** Avatar: a photo when given, otherwise initials on a token tint chosen from the name (stable per person). */
export function Avatar({ name: rawName, src, size = 'md', className }: { name: string | null | undefined; src?: string | null; size?: keyof typeof avatarSizes;
  className?: string }) {
  const name = rawName ?? '';
  const cls = cx('inline-flex shrink-0 select-none items-center justify-center overflow-hidden rounded-full font-semibold', avatarSizes[size], className);
  if (src) return <img src={src} alt={name} className={cx(cls, 'object-cover')} />;
  return (
    <span role="img" aria-label={name} title={name} className={cx(cls, avatarTones[hash(name) % avatarTones.length])}>
      <span aria-hidden>{initials(name)}</span>
    </span>
  );
}
