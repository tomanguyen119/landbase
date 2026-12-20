import { palette } from '../design-system/tokens';
import { useTheme } from '../platform/theme';
import { usePropertyStatusMeta, type StatusMeta } from './propertyStatus';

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
export function StatusBadge({ dimension, code, compact }: { dimension: string; code: string; compact?: boolean }) {
  const meta = usePropertyStatusMeta(dimension, code);
  const mode = useTheme((s) => s.mode);
  const Icon = meta.icon;
  return (
    <span
      className="inline-flex items-center gap-1 whitespace-nowrap rounded border px-1.5 py-0.5 text-xs font-medium"
      style={swatchStyle(meta, mode)}
      title={compact ? meta.label : undefined}
      data-status={code}
    >
      <Icon className="h-3.5 w-3.5 shrink-0" aria-hidden />
      {compact ? meta.short : meta.label}
    </span>
  );
}
