import { useTranslation } from 'react-i18next';
import { Card, PageHeader } from '../design-system';
import { useAuthStore } from '../platform/auth/authStore';

export function HomePage() {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  return (
    <>
      <PageHeader title={t('home.welcome')} />
      <Card>
        <p className="text-sm text-ink-muted">{t('home.hint')}</p>
        {me && <p className="mt-2 text-xs text-ink-subtle">#{me.userId} · {me.userType}</p>}
      </Card>
    </>
  );
}
