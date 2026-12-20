import { CircleHelp } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { focusRing } from '../../design-system/utils';
import { guideFor, helpBase } from './guides';

/** ADR-098: "Hướng dẫn" in the shell header – opens the guide of the current screen in a new tab, so the work on screen stays. */
export function HelpLink() {
  const { t } = useTranslation();
  const { pathname } = useLocation();
  return (
    <Link to={`${helpBase(pathname)}/${guideFor(pathname)}`} target="_blank" rel="noopener"
      className={`flex items-center gap-1 rounded px-2 py-1 text-sm hover:bg-white/10 ${focusRing}`} title={t('help.link')}>
      <CircleHelp className="h-4 w-4" aria-hidden />
      <span className="hidden sm:inline">{t('help.link')}</span>
    </Link>
  );
}
