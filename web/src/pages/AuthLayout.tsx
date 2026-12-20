import type { FormEvent, ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { LogoMark } from '../design-system/Logo';

/** LandCore wordmark with the platform line (sign-in pages). */
export function BrandLockup({ inverse = false }: { inverse?: boolean }) {
  const { t } = useTranslation();
  return (
    <span className="inline-flex items-center gap-3" aria-label={`LandCore – ${t('auth.brand.tagline')}`} role="img">
      <LogoMark className="h-10 w-10" />
      <span className="flex flex-col leading-tight" aria-hidden>
        <span className={`text-title-sm font-semibold tracking-tight ${inverse ? 'text-on-primary' : 'text-ink'}`}>LandCore</span>
        <span className={`text-caption font-medium ${inverse ? 'text-on-primary/80' : 'text-ink-muted'}`}>{t('auth.brand.tagline')}</span>
      </span>
    </span>
  );
}

/** Decorative parcel grid of the brand panel (current colour, no data). */
function ParcelPattern() {
  return (
    <svg aria-hidden focusable="false" className="pointer-events-none absolute inset-0 h-full w-full opacity-[0.12]" preserveAspectRatio="xMidYMid slice" viewBox="0 0 400 600">
      <g fill="none" stroke="currentColor" strokeWidth="1.2">
        <path d="M-20 120 L180 60 L260 180 L60 260 Z" />
        <path d="M180 60 L380 20 L440 150 L260 180 Z" />
        <path d="M60 260 L260 180 L320 330 L110 400 Z" />
        <path d="M260 180 L440 150 L460 300 L320 330 Z" />
        <path d="M110 400 L320 330 L360 500 L150 560 Z" />
        <path d="M-40 330 L60 260 L110 400 L-10 450 Z" />
      </g>
      <circle cx="260" cy="180" r="5" fill="currentColor" />
      <circle cx="320" cy="330" r="3.5" fill="currentColor" />
    </svg>
  );
}

/**
 * Sign-in, password reset and change-password pages (wave 2): a brand panel (desktop) beside one focused card – LandCore, "Land & Real
 * Estate Intelligence Platform", and a small "Powered by xFlow AI". The form keeps its own fields and submit logic.
 */
export function AuthLayout({ title, description, onSubmit, children, footer }: {
  title: string; description?: ReactNode; onSubmit: (e: FormEvent) => void; children: ReactNode; footer?: ReactNode;
}) {
  const { t } = useTranslation();
  return (
    <div className="flex min-h-screen bg-canvas text-ink">
      <aside className="relative hidden w-[44%] max-w-xl flex-col justify-between overflow-hidden bg-primary-dark p-10 text-on-primary lg:flex">
        <ParcelPattern />
        <div className="relative"><BrandLockup inverse /></div>
        <div className="relative max-w-sm">
          <p className="text-title font-semibold tracking-tight">{t('auth.brand.headline')}</p>
          <p className="mt-3 text-body text-on-primary/85">{t('auth.brand.lead')}</p>
        </div>
        <p className="relative text-footnote text-on-primary/80">{t('auth.brand.poweredBy')}</p>
      </aside>
      <main className="flex flex-1 flex-col items-center justify-center px-4 py-10 sm:px-6">
        <div className="mb-8 lg:hidden"><BrandLockup /></div>
        <form onSubmit={onSubmit} noValidate={false}
          className="flex w-full max-w-sm flex-col gap-4 rounded-xl border border-line bg-surface p-6 shadow-card sm:p-8">
          <div>
            <h1 className="text-title-sm text-ink">{title}</h1>
            {description && <div className="mt-1 text-sm text-ink-muted">{description}</div>}
          </div>
          {children}
        </form>
        {footer && <div className="mt-4 text-sm">{footer}</div>}
        <p className="mt-10 text-footnote text-ink-subtle lg:hidden">{t('auth.brand.poweredBy')}</p>
      </main>
    </div>
  );
}
