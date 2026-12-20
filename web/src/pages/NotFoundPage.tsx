import { Compass } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { EmptyState, cx, focusRing } from '../design-system';

export function NotFoundPage() {
  const { t } = useTranslation();
  return (
    <div className="flex min-h-[60vh] items-center justify-center p-4">
      <EmptyState icon={<Compass />} title={t('help.page404.title')} description={<><span className="num">404</span> · {t('help.page404.hint')}</>}
        action={<Link className={cx('rounded-md bg-primary px-3 py-1.5 text-sm font-medium text-on-primary hover:bg-primary-dark', focusRing)} to="/app">{t('help.page404.home')}</Link>} />
    </div>
  );
}
