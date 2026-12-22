import { useTranslation } from 'react-i18next';
import { cx } from '../../design-system/utils';
import { LANGUAGES, type Language, isLanguage, setLanguage } from './index';

const LABEL: Record<Language, string> = { vi: 'VI', en: 'EN' };
const NAME: Record<Language, string> = { vi: 'Tiếng Việt', en: 'English' };

/** Vietnamese / English toggle. `tone="navy"` for dark backgrounds (portal bar, login brand panel). */
export function LanguageSwitcher({ tone = 'surface', className }: { tone?: 'surface' | 'navy'; className?: string }) {
  const { i18n, t } = useTranslation();
  const current: Language = isLanguage(i18n.resolvedLanguage) ? i18n.resolvedLanguage : 'vi';
  return (
    <div role="group" aria-label={t('app.language')}
      className={cx('inline-flex shrink-0 items-center rounded-lg border p-0.5 text-xs font-semibold',
        tone === 'navy' ? 'border-white/20 bg-white/5' : 'border-line bg-surface', className)}>
      {LANGUAGES.map((l) => {
        const active = l === current;
        return (
          <button key={l} type="button" lang={l} title={NAME[l]} aria-label={NAME[l]} aria-pressed={active} onClick={() => setLanguage(l)}
            className={cx('min-w-[2.25rem] rounded-md px-2 py-1 transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
              active
                ? tone === 'navy' ? 'bg-[#D4AF6B] text-[#0B1F3B]' : 'bg-[#0B1F3B] text-white dark:bg-primary'
                : tone === 'navy' ? 'text-white/70 hover:text-white' : 'text-ink-muted hover:text-ink')}>
            {LABEL[l]}
          </button>
        );
      })}
    </div>
  );
}
