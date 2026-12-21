import { useId } from 'react';

/**
 * Logo colours. The mark is theme-invariant (identical in light and dark), so it does not read the theme tokens `--gold` / `--navy` – those
 * differ per theme and from the brand values. Each colour is a CSS custom property with the brand value as fallback, so a surface can
 * re-colour the mark (`--lc-logo-parcel: …`) without touching this file, and nothing changes when none is set.
 */
export const LOGO_COLORS = {
  /** Main parcel gold – the brand gold. */
  parcel: { var: '--lc-logo-parcel', value: '#D4AF6B' },
  /** Shaded parcel (top right). */
  parcelShade: { var: '--lc-logo-parcel-shade', value: '#C99E55' },
  /** Lit parcel (bottom left). */
  parcelLight: { var: '--lc-logo-parcel-light', value: '#E2C48C' },
  /** The core (teal). */
  core: { var: '--lc-logo-core', value: '#5EC8E5' },
  /** Inner shadow of the core (navy at 25 %). */
  coreInk: { var: '--lc-logo-core-ink', value: '#0B1F3B' },
} as const;

const c = (k: keyof typeof LOGO_COLORS) => `var(${LOGO_COLORS[k].var}, ${LOGO_COLORS[k].value})`;

/** `color` = brand colours (default); `mono` = one colour, `currentColor` – any surface, print, embossing, single-colour stamps. */
export type LogoVariant = 'color' | 'mono';

const SKEW = 'translate(32 32) rotate(-28) skewX(18) translate(-32 -32)';
const PARCELS = [
  { x: 6, y: 14, width: 22, height: 16, tone: 'parcel' },
  { x: 31, y: 14, width: 27, height: 16, tone: 'parcelShade' },
  { x: 6, y: 33, width: 22, height: 18, tone: 'parcelLight' },
  { x: 31, y: 33, width: 27, height: 18, tone: 'parcel' },
] as const;

/**
 * LandCore mark: modular land parcels (gold) around a central core (teal) – the platform at the heart of real-estate operations.
 * `variant="mono"` draws the parcels and the core in `currentColor`, separated by a knocked-out gap (a mask, not a background colour),
 * so it stays legible on any surface and in one-colour print. Colour it with a text class (`text-ink`, `text-white`, `text-navy`).
 */
export function LogoMark({ className = 'h-7 w-7', variant = 'color' }: { className?: string; variant?: LogoVariant }) {
  const maskId = `lc-logo-gap-${useId().replace(/:/g, '')}`;
  if (variant === 'mono') {
    return (
      <svg viewBox="0 0 64 64" className={className} aria-hidden focusable="false" data-variant="mono" fill="currentColor">
        <defs>
          <mask id={maskId} maskUnits="userSpaceOnUse" x="0" y="0" width="64" height="64">
            <rect width="64" height="64" fill="white" />
            <rect x="21" y="23" width="17" height="17" rx="1.5" fill="black" />
          </mask>
        </defs>
        <g transform={SKEW}>
          <g mask={`url(#${maskId})`}>
            {PARCELS.map((p) => <rect key={`${p.x}-${p.y}`} x={p.x} y={p.y} width={p.width} height={p.height} rx="1.5" />)}
          </g>
          <rect x="23" y="25" width="13" height="13" rx="1" />
        </g>
      </svg>
    );
  }
  return (
    <svg viewBox="0 0 64 64" className={className} aria-hidden focusable="false" data-variant="color">
      <g transform={SKEW}>
        {PARCELS.map((p) => (
          <rect key={`${p.x}-${p.y}`} x={p.x} y={p.y} width={p.width} height={p.height} rx="1.5" style={{ fill: c(p.tone) }} />
        ))}
        <rect x="23" y="25" width="13" height="13" rx="1" style={{ fill: c('core') }} />
        <rect x="26" y="28" width="7" height="7" rx="0.5" opacity="0.25" style={{ fill: c('coreInk') }} />
      </g>
    </svg>
  );
}

/**
 * Horizontal lockup: mark + wordmark + tagline (tagline hidden when compact).
 * `tone` picks the ink of the colour lockup (light = on navy, dark = on canvas / surface). `variant="mono"` makes the whole lockup
 * `currentColor` (tone is then ignored): set the colour on a parent.
 */
export function Logo({ compact = false, tone = 'light', variant = 'color' }: { compact?: boolean; tone?: 'light' | 'dark'; variant?: LogoVariant }) {
  const mono = variant === 'mono';
  const ink = mono ? 'text-current' : tone === 'light' ? 'text-white' : 'text-navy dark:text-white';
  const sub = mono ? 'text-current opacity-70' : tone === 'light' ? 'text-white/70' : 'text-ink-muted';
  return (
    <span className="inline-flex items-center gap-2" aria-label="LandCore – Land & Real Estate Intelligence Platform">
      <LogoMark className={compact ? 'h-6 w-6' : 'h-9 w-9'} variant={variant} />
      <span className="flex flex-col leading-none">
        <span className={`font-display font-semibold tracking-tight ${compact ? 'text-base' : 'text-2xl'} ${ink}`}>LandCore</span>
        {!compact && <span className={`mt-1 text-[0.55rem] font-medium uppercase tracking-[0.18em] ${sub}`}>Land &amp; Real Estate Intelligence Platform</span>}
      </span>
    </span>
  );
}
