import { useId, type FormEvent, type InputHTMLAttributes, type ReactNode } from 'react';
import { LanguageSwitcher } from '../platform/i18n/LanguageSwitcher';
import { useTranslation } from 'react-i18next';
import { FileSignature, LayoutGrid, MapPinned, ShieldCheck } from 'lucide-react';
import { LogoMark } from '../design-system/Logo';
import { cx } from '../design-system/utils';

/**
 * LandCore brand colours of the sign-in screens (theme-invariant: the brand panel looks the same in light and dark mode, like the logo).
 * Deep Navy, Refined Gold, Tech Teal, Cool Gray, Off White.
 */
export const BRAND = { navy: '#0B1F3B', gold: '#D4AF6B', teal: '#5EC8E5', gray: '#E5EAF1', offWhite: '#F8FAFC' } as const;

/** LandCore wordmark with the platform line (sign-in pages). `inverse` = on the navy brand surface. */
export function BrandLockup({ inverse = false, size = 'md' }: { inverse?: boolean; size?: 'sm' | 'md' }) {
  const { t } = useTranslation();
  return (
    <span className="inline-flex items-center gap-3" aria-label={`LandCore – ${t('auth.brand.tagline')}`} role="img">
      <LogoMark className={size === 'sm' ? 'h-9 w-9' : 'h-11 w-11'} />
      <span className="flex flex-col leading-none" aria-hidden>
        <span className={cx('font-semibold tracking-tight', size === 'sm' ? 'text-xl' : 'text-[1.65rem]',
          inverse ? 'text-white' : 'text-[#0B1F3B] dark:text-ink')}>LandCore</span>
        <span className={cx('mt-1.5 text-[0.6rem] font-semibold uppercase tracking-[0.22em]', inverse ? 'text-[#D4AF6B]' : 'text-ink-muted')}>
          {t('auth.brand.tagline')}
        </span>
      </span>
    </span>
  );
}

/**
 * Master-plan motif of the brand panel: a land-parcel grid in Cool Gray, a few highlighted plots, gold "avenues" with a soft glow and teal
 * nodes where they cross. Decorative only (aria-hidden); drawn in SVG so it stays crisp and costs no image request.
 */
export function MasterPlanMotif({ className, dense = false }: { className?: string; dense?: boolean }) {
  const uid = useId().replace(/:/g, '');
  const block = 104;
  const gap = 16;
  const blocks: ReactNode[] = [];
  for (let r = -1; r < 10; r++)
    for (let c = -1; c < 9; c++) {
      const x = c * (block + gap);
      const y = r * (block + gap);
      const split = (r * 7 + c * 3) % 3;   // a different subdivision per block, deterministic
      const lines = split === 0 ? `M${x + block / 2} ${y}v${block}M${x} ${y + block / 2}h${block}`
        : split === 1 ? `M${x + block / 3} ${y}v${block}M${x + (2 * block) / 3} ${y}v${block}`
        : `M${x} ${y + block / 3}h${block}M${x} ${y + (2 * block) / 3}h${block}M${x + block / 2} ${y + block / 3}v${block / 3}`;
      blocks.push(
        <g key={`${r}-${c}`}>
          <rect x={x} y={y} width={block} height={block} rx="3" />
          <path d={lines} />
        </g>,
      );
    }
  const plots = [[5, 6], [7, 6], [6, 3], [4, 7], [8, 4], [2, 7]] as const;
  const avenue = (i: number) => i * (block + gap) - gap / 2;   // centre line of the road before block i
  return (
    <svg aria-hidden focusable="false" className={cx('pointer-events-none absolute inset-0 h-full w-full', className)}
      preserveAspectRatio="xMidYMid slice" viewBox="0 0 960 1080">
      <defs>
        <filter id={`${uid}-glow`} x="-20%" y="-20%" width="140%" height="140%">
          <feGaussianBlur stdDeviation="5" result="b" />
          <feMerge><feMergeNode in="b" /><feMergeNode in="SourceGraphic" /></feMerge>
        </filter>
        <linearGradient id={`${uid}-gold`} gradientUnits="userSpaceOnUse" x1="0" y1="0" x2="960" y2="1080">
          <stop offset="0" stopColor={BRAND.gold} stopOpacity="0" />
          <stop offset="0.35" stopColor={BRAND.gold} stopOpacity="0.95" />
          <stop offset="0.7" stopColor="#E9CF9A" stopOpacity="0.85" />
          <stop offset="1" stopColor={BRAND.gold} stopOpacity="0" />
        </linearGradient>
        <radialGradient id={`${uid}-fade`} cx={dense ? 0.75 : 0.85} cy={dense ? 0.3 : 0.78} r={dense ? 0.9 : 0.85}>
          <stop offset="0" stopColor="white" stopOpacity="1" />
          <stop offset="0.55" stopColor="white" stopOpacity="0.55" />
          <stop offset="1" stopColor="white" stopOpacity="0.06" />
        </radialGradient>
        <mask id={`${uid}-mask`}><rect width="960" height="1080" fill={`url(#${uid}-fade)`} /></mask>
      </defs>
      <g mask={`url(#${uid}-mask)`} transform="translate(480 540) rotate(-14) translate(-520 -560)">
        <g fill="none" stroke={BRAND.gray} strokeOpacity={dense ? 0.14 : 0.1} strokeWidth="1">{blocks}</g>
        <g fill={BRAND.gold} fillOpacity="0.07" stroke={BRAND.gold} strokeOpacity="0.45" strokeWidth="1.2">
          {plots.map(([r, c]) => <rect key={`${r}-${c}`} x={c * (block + gap) + 6} y={r * (block + gap) + 6} width={block - 12} height={block - 12} rx="2" />)}
        </g>
        <g fill="none" stroke={`url(#${uid}-gold)`} strokeWidth="2.4" strokeLinecap="round" filter={`url(#${uid}-glow)`}>
          <path d={`M120 ${avenue(7)}H1100`} />
          <path d={`M${avenue(6)} 260V1200`} />
          <path d="M200 1180C420 900 700 860 1080 520" />
        </g>
        <g fill={BRAND.teal}>
          {([[7, 6], [7, 3], [4, 6], [7, 8], [9, 6]] as const).map(([r, c]) => (
            <circle key={`${r}-${c}`} cx={avenue(c)} cy={avenue(r)} r={r === 7 && c === 6 ? 5 : 3} fillOpacity={r === 7 && c === 6 ? 1 : 0.75} />
          ))}
        </g>
      </g>
    </svg>
  );
}

const POINTS = [
  { key: 'land', icon: MapPinned },
  { key: 'sales', icon: LayoutGrid },
  { key: 'contract', icon: FileSignature },
  { key: 'governance', icon: ShieldCheck },
] as const;

/** The navy brand panel (desktop, ≥ 1024 px). */
function BrandPanel() {
  const { t } = useTranslation();
  return (
    <aside className="relative hidden w-[46%] max-w-[760px] flex-col justify-between overflow-hidden p-12 text-white lg:flex xl:p-16"
      style={{ backgroundColor: BRAND.navy, backgroundImage: 'radial-gradient(120% 80% at 85% 10%, rgba(94,200,229,0.16), transparent 55%), radial-gradient(90% 70% at 0% 100%, rgba(212,175,107,0.14), transparent 60%)' }}>
      <MasterPlanMotif />
      {/* keeps the text side calm: the plan fades in towards the right */}
      <div aria-hidden className="pointer-events-none absolute inset-0 bg-gradient-to-r from-[#0B1F3B] via-[#0B1F3B]/75 to-transparent" />
      <div className="relative"><BrandLockup inverse /></div>
      <div className="relative max-w-lg">
        <p className="text-xs font-semibold uppercase tracking-[0.28em] text-[#D4AF6B]">{t('auth.brand.eyebrow')}</p>
        <p className="mt-4 text-[2.1rem] font-semibold leading-[1.15] tracking-tight xl:text-[2.5rem]">{t('auth.brand.headline')}</p>
        <p className="mt-5 text-base leading-relaxed text-[#E5EAF1]/80">{t('auth.brand.lead')}</p>
        <ul className="mt-9 grid gap-3.5 text-sm text-[#E5EAF1]" aria-label={t('auth.brand.pointsLabel')}>
          {POINTS.map(({ key, icon: Icon }) => (
            <li key={key} className="flex items-center gap-3">
              <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg border border-[#D4AF6B]/40 bg-[#D4AF6B]/10 text-[#D4AF6B]">
                <Icon className="h-4 w-4" aria-hidden />
              </span>
              {t(`auth.brand.points.${key}`)}
            </li>
          ))}
        </ul>
      </div>
      <div className="relative flex items-center justify-between text-xs text-[#E5EAF1]/70">
        <span>{t('auth.brand.copyright', { year: new Date().getFullYear() })}</span>
        <span>{t('auth.brand.poweredBy')}</span>
      </div>
    </aside>
  );
}

/** Phone / tablet: the brand panel collapses into a navy header band. */
function BrandHeader() {
  const { t } = useTranslation();
  return (
    <header className="relative overflow-hidden px-5 pb-16 pt-8 text-white sm:px-8 lg:hidden" style={{ backgroundColor: BRAND.navy }}>
      <MasterPlanMotif dense />
      <div aria-hidden className="pointer-events-none absolute inset-0 bg-gradient-to-r from-[#0B1F3B] via-[#0B1F3B]/70 to-transparent" />
      <div className="relative mx-auto flex w-full max-w-[440px] flex-col gap-3">
        <div className="flex items-start justify-between gap-3">
          <BrandLockup inverse size="sm" />
          <LanguageSwitcher tone="navy" />
        </div>
        <p className="max-w-xs text-sm leading-snug text-[#E5EAF1]/80">{t('auth.brand.headline')}</p>
      </div>
    </header>
  );
}

/**
 * Sign-in, QR confirmation, password reset and change-password pages: the LandCore brand panel (desktop) or header band (phone) beside one
 * focused card. With `onSubmit` the card is the form; without it the page puts its own forms / panels inside. `corner` is a slot in the top
 * right corner (e.g. the language switcher).
 */
export function AuthLayout({ title, description, onSubmit, children, footer, corner }: {
  title: string; description?: ReactNode; onSubmit?: (e: FormEvent) => void; children: ReactNode; footer?: ReactNode; corner?: ReactNode;
}) {
  const { t } = useTranslation();
  const body = (
    <>
      <div className="mb-6">
        <h1 className="text-[1.45rem] font-semibold sm:text-[1.6rem] leading-tight tracking-tight text-[#0B1F3B] dark:text-ink">{title}</h1>
        {description && <div className="mt-1.5 text-sm text-ink-muted">{description}</div>}
      </div>
      <div className="flex flex-col gap-4">{children}</div>
    </>
  );
  const card = 'relative w-full rounded-2xl border border-[#E5EAF1] bg-white p-6 shadow-[0_30px_70px_-35px_rgba(11,31,59,0.45)] dark:border-line dark:bg-surface sm:p-9';
  return (
    <div className="flex min-h-screen flex-col bg-[#F8FAFC] text-ink dark:bg-canvas lg:flex-row">
      <BrandPanel />
      <BrandHeader />
      <main className="relative flex flex-1 flex-col items-center px-4 pb-10 sm:px-8 lg:justify-center lg:py-12">
        {corner ? <div className="absolute right-4 top-4 z-10 sm:right-6 sm:top-6 max-lg:-top-12">{corner}</div>
          : <div className="absolute right-6 top-6 z-10 hidden lg:block"><LanguageSwitcher /></div>}
        <div className="-mt-10 w-full max-w-[440px] lg:mt-0">
          {onSubmit ? <form onSubmit={onSubmit} className={card}>{body}</form> : <div className={card}>{body}</div>}
          {footer && <div className="mt-5 text-center text-sm">{footer}</div>}
          <p className="mt-8 text-center text-xs text-ink-muted lg:hidden">{t('auth.brand.poweredBy')}</p>
        </div>
      </main>
    </div>
  );
}

/**
 * Text field of the sign-in screens: taller than the application's fields, with an optional leading icon and a trailing control (e.g. show
 * password). The label is always visible and tied to the input; hint and error are announced through aria-describedby.
 */
export function AuthInput({ label, hint, error, icon, trailing, id, className, ...rest }: InputHTMLAttributes<HTMLInputElement> & {
  label: string; hint?: string; error?: string; icon?: ReactNode; trailing?: ReactNode;
}) {
  const auto = useId();
  const inputId = id ?? auto;
  const hintId = hint ? `${inputId}-hint` : undefined;
  const errorId = error ? `${inputId}-error` : undefined;
  return (
    <div className={cx('flex flex-col gap-1.5', className)}>
      <label htmlFor={inputId} className="text-sm font-medium text-[#0B1F3B] dark:text-ink">
        {label}
      </label>
      <div className="relative flex items-center">
        {icon && <span className="pointer-events-none absolute left-3.5 flex text-ink-subtle [&>svg]:h-[18px] [&>svg]:w-[18px]">{icon}</span>}
        <input id={inputId} {...rest} aria-invalid={error ? true : undefined} aria-describedby={[hintId, errorId].filter(Boolean).join(' ') || undefined}
          className={cx('block h-12 w-full min-w-0 rounded-xl border bg-white text-[0.95rem] text-ink placeholder:text-ink-subtle',
            'transition-[border-color,box-shadow] duration-fast ease-standard dark:bg-surface',
            error ? 'border-danger' : 'border-[#D5DCE6] hover:border-[#B7C2D1] dark:border-line-strong',
            'focus:border-[#0B1F3B] focus:outline-none focus:ring-4 focus:ring-[#5EC8E5]/35 dark:focus:border-[#5EC8E5]',
            icon ? 'pl-11' : 'pl-3.5', trailing ? 'pr-12' : 'pr-3.5')} />
        {trailing && <span className="absolute right-1.5 flex">{trailing}</span>}
      </div>
      {hint && !error && <p id={hintId} className="text-xs text-ink-muted">{hint}</p>}
      {error && <p id={errorId} className="text-xs font-medium text-danger-fg">{error}</p>}
    </div>
  );
}

/** Primary action of the sign-in screens: deep navy with a gold focus ring (contrast 15:1). */
export const authPrimaryButton =
  'h-12 w-full rounded-xl !bg-[#0B1F3B] text-[0.95rem] font-semibold !text-white shadow-[0_10px_24px_-12px_rgba(11,31,59,0.8)] ' +
  'hover:!bg-[#16335E] active:!bg-[#0A1A33] focus-visible:!outline-[#D4AF6B] dark:!bg-[#D4AF6B] dark:!text-[#0B1F3B] dark:hover:!bg-[#DDBD80]';

/** Text links of the sign-in screens (brand navy, teal in dark mode). */
export const authLink = 'rounded-sm font-medium text-[#0B1F3B] underline-offset-4 hover:underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus dark:text-[#5EC8E5]';
