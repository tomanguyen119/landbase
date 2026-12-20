import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

/** Honest "no data" line with the reason (no API yet, no permission, nothing recorded). */
export function NoData({ reason }: { reason: ReactNode }) {
  const { t } = useTranslation();
  return <p className="text-sm text-ink-muted" data-nodata><span className="font-medium">{t('land.detail.noData')}</span> – {reason}</p>;
}
