/** LandCore mark: modular land parcels (gold) around a central core (teal) – the platform at the heart of real-estate operations. */
export function LogoMark({ className = 'h-7 w-7' }: { className?: string }) {
  return (
    <svg viewBox="0 0 64 64" className={className} aria-hidden focusable="false">
      <g transform="translate(32 32) rotate(-28) skewX(18) translate(-32 -32)">
        <rect x="6" y="14" width="22" height="16" rx="1.5" fill="#D4AF6B" />
        <rect x="31" y="14" width="27" height="16" rx="1.5" fill="#C99E55" />
        <rect x="6" y="33" width="22" height="18" rx="1.5" fill="#E2C48C" />
        <rect x="31" y="33" width="27" height="18" rx="1.5" fill="#D4AF6B" />
        <rect x="23" y="25" width="13" height="13" rx="1" fill="#5EC8E5" />
        <rect x="26" y="28" width="7" height="7" rx="0.5" fill="#0B1F3B" opacity="0.25" />
      </g>
    </svg>
  );
}

/** Horizontal lockup: mark + wordmark + tagline (tagline hidden when compact). */
export function Logo({ compact = false, tone = 'light' }: { compact?: boolean; tone?: 'light' | 'dark' }) {
  const ink = tone === 'light' ? 'text-white' : 'text-navy dark:text-white';
  return (
    <span className="inline-flex items-center gap-2" aria-label="LandCore – Land & Real Estate Intelligence Platform">
      <LogoMark className={compact ? 'h-6 w-6' : 'h-9 w-9'} />
      <span className="flex flex-col leading-none">
        <span className={`font-display font-semibold tracking-tight ${compact ? 'text-base' : 'text-2xl'} ${ink}`}>LandCore</span>
        {!compact && <span className={`mt-1 text-[0.55rem] font-medium uppercase tracking-[0.18em] ${tone === 'light' ? 'text-white/70' : 'text-ink-muted'}`}>Land &amp; Real Estate Intelligence Platform</span>}
      </span>
    </span>
  );
}
