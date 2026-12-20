import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, ErrorState } from '../../../design-system';
import { agingBucketLabel } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { parseThresholds, useAgingSetting, useSaveAgingSetting } from '../studio';

/** ADR-096 (BQ-171): the tenant's receivable aging buckets (days past the due date), shown to whoever may change business rules. */
export function AgingSettingCard() {
  const { t } = useTranslation();
  const canEdit = useCan('core.rule.manage');
  const q = useAgingSetting();
  const save = useSaveAgingSetting();
  const [text, setText] = useState<string | null>(null);
  if (!canEdit || q.isPending || q.isError) return null;
  const value = text ?? q.data.thresholds.join(', ');
  const parsed = parseThresholds(value);
  return (
    <Card title={t('reportStudio.aging.title')} className="mt-4">
      <p className="mb-2 text-xs text-ink-muted">{t('reportStudio.aging.hint')}</p>
      <div className="flex flex-wrap items-end gap-2 text-sm">
        <label className="flex flex-col gap-1">{t('reportStudio.aging.thresholds')}
          <input className="rounded-md border border-line-strong bg-surface px-2 py-1.5" value={value} onChange={(e) => setText(e.target.value)} /></label>
        <Button variant="primary" disabled={!parsed || text === null} loading={save.isPending}
          onClick={() => parsed && save.mutate({ thresholds: parsed }, { onSuccess: () => setText(null) })}>{t('app.save')}</Button>
      </div>
      {!parsed && <p className="mt-1 text-xs text-danger">{t('reportStudio.aging.invalid')}</p>}
      <p className="mt-2 text-xs text-ink-muted">{t('reportStudio.aging.buckets', { list: q.data.buckets.map((b) => agingBucketLabel(b) ?? b).join(' · ') })}
        {q.data.isDefault ? ` · ${t('reportStudio.aging.isDefault')}` : ''}</p>
      {save.isError && <ErrorState error={save.error} />}
    </Card>
  );
}
