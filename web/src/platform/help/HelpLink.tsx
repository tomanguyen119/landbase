import { CircleHelp } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { guideFor, helpBase } from './guides';

/** ADR-098: "Hướng dẫn" in the shell header – opens the guide of the current screen in a new tab, so the work on screen stays. */
export function HelpLink() {
  const { t } = useTranslation();
  const { pathname } = useLocation();
  return (
    <Link to={`${helpBase(pathname)}/${guideFor(pathname)}`} target="_blank" rel="noopener"
      className="flex h-9 items-center gap-1.5 rounded-lg px-2 text-sm text-white/80 transition-colors duration-150 hover:bg-white/10 hover:text-white sm:px-2.5" title={t('help.link')}>
      <CircleHelp className="h-4 w-4" aria-hidden />
      <span className="hidden lg:inline">{t('help.link')}</span>
    </Link>
  );
}
