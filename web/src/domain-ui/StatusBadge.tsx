import { palette } from '../design-system/tokens';
import { cx } from '../design-system/utils';
import { useTheme } from '../platform/theme';
import { usePropertyStatusMeta, type StatusMeta } from './propertyStatus';

/**
 * Colours of a property status from the status palette (08 §2.2): the tenant picks a palette token, never a free hex value.
 * Applied through the CSSOM (style property), which the CSP (style-src 'self') allows.
 */
export function swatchStyle(meta: StatusMeta, mode: 'light' | 'dark', withBorder = true): React.CSSProperties {
  const s = palette[meta.token][mode];
  return {
    color: s.fg,
    backgroundColor: s.bg,
    borderColor: withBorder ? s.border : 'transparent',
    borderStyle: meta.pattern === 'dashed' ? 'dashed' : 'solid',
    backgroundImage: meta.pattern === 'striped' ? `repeating-linear-gradient(135deg, transparent 0 6px, ${s.border}22 6px 12px)` : undefined,
    textDecoration: meta.pattern === 'struck' ? 'line-through' : undefined,
  };
}

/** Colour + icon + label – never colour alone (08 §2.2). */
export function StatusBadge({ dimension, code, compact, className }: { dimension: string; code: string; compact?: boolean; className?: string }) {
  const meta = usePropertyStatusMeta(dimension, code);
  const mode = useTheme((s) => s.mode);
  const Icon = meta.icon;
  return (
    <span
      className={cx('inline-flex max-w-full items-center gap-1 whitespace-nowrap rounded-sm border px-1.5 py-0.5 text-caption font-medium leading-4', className)}
      style={swatchStyle(meta, mode)}
      title={compact ? meta.label : undefined}
      data-status={code}
    >
      <Icon className="h-3.5 w-3.5 shrink-0" aria-hidden />
      <span className="truncate">{compact ? meta.short : meta.label}</span>
      {compact && <span className="sr-only">{meta.label}</span>}
    </span>
  );
}
