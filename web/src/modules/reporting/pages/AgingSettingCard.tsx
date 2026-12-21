import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, ErrorState, Input, useToast } from '../../../design-system';
import { agingBucketLabel } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { parseThresholds, useAgingSetting, useSaveAgingSetting } from '../studio';

/** ADR-096 (BQ-171): the tenant's receivable aging buckets (days past the due date), shown to whoever may change business rules. */
export function AgingSettingCard() {
  const { t } = useTranslation();
  const canEdit = useCan('core.rule.manage');
  const q = useAgingSetting();
  const save = useSaveAgingSetting();
  const toast = useToast().show;
  const [text, setText] = useState<string | null>(null);
  if (!canEdit || q.isPending || q.isError) return null;
  const value = text ?? q.data.thresholds.join(', ');
  const parsed = parseThresholds(value);
  return (
    <Card title={t('reportStudio.aging.title')} className="mt-4">
      <p className="mb-3 text-caption text-ink-muted">{t('reportStudio.aging.hint')}</p>
      <div className="flex flex-wrap items-end gap-2 text-sm">
        <Input label={t('reportStudio.aging.thresholds')} className="w-full sm:w-72" value={value} onChange={(e) => setText(e.target.value)}
          error={!parsed ? t('reportStudio.aging.invalid') : undefined} />
        <Button variant="primary" disabled={!parsed || text === null} loading={save.isPending}
          onClick={() => parsed && save.mutate({ thresholds: parsed }, { onSuccess: () => { setText(null); toast({ tone: 'success', title: t('reportStudio.aging.savedToast') }); } })}>{t('app.save')}</Button>
      </div>
      <p className="num mt-2 text-caption text-ink-muted">{t('reportStudio.aging.buckets', { list: q.data.buckets.map((b) => agingBucketLabel(b) ?? b).join(' · ') })}
        {q.data.isDefault ? ` · ${t('reportStudio.aging.isDefault')}` : ''}</p>
      {save.isError && <ErrorState error={save.error} />}
    </Card>
  );
}
