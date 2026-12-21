import { LcHelp } from '../../design-system/icons';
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
      className={`flex h-9 items-center gap-1.5 rounded-md px-2 text-sm transition-colors duration-fast hover:bg-white/10 sm:px-2.5 ${focusRing}`} title={t('help.link')}>
      <LcHelp className="h-4 w-4" aria-hidden />
      <span className="hidden lg:inline">{t('help.link')}</span>
    </Link>
  );
}
