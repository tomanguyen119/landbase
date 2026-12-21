import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Dialog, ErrorState, Select, Skeleton, Switch } from '../../../design-system';
import { PROJECT_TYPES, useCustomizeTemplate, useSaveTemplateStage, useStageTemplate, type StageTemplateStage } from '../api';

/**
 * LD-041: the lifecycle stage template of a project type. Until the enterprise customises it, the standard template applies (read-only here);
 * "customise" copies it into the enterprise's data, where each stage can be turned off or marked "closing needs a second person". The template
 * shapes only lifecycles initialised afterwards; the server re-checks the permission (prj.lifecycle.manage) and audits every change.
 */
export function StageTemplatesDialog({ initialType, onClose }: { initialType: string; onClose: () => void }) {
  const { t } = useTranslation();
  const [type, setType] = useState(initialType);
  const q = useStageTemplate(type);
  const customize = useCustomizeTemplate();
  const save = useSaveTemplateStage();
  const toggle = (s: StageTemplateStage, change: Partial<Pick<StageTemplateStage, 'isActive' | 'requiresSecondApproval'>>) => {
    if (s.id === null || s.rowVersion === null) return;
    save.mutate({ id: s.id, stageName: s.stageName, sortOrder: s.sortOrder, isActive: change.isActive ?? s.isActive,
      requiresSecondApproval: change.requiresSecondApproval ?? s.requiresSecondApproval, rowVersion: s.rowVersion });
  };
  return (
    <Dialog open size="lg" title={t('ld041.templates')} description={t('ld041.templatesHint')} onClose={onClose}>
      <div className="flex flex-col gap-3">
        <Select label={t('ld041.projectType')} value={type} onChange={(e) => setType(e.target.value)}
          options={PROJECT_TYPES.map((x) => ({ value: x, label: t(`project.types.${x}`, { defaultValue: x }) }))} />
        {q.isPending ? <Skeleton lines={5} /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : (
          <>
            <div className="flex flex-wrap items-center justify-between gap-2 text-sm">
              <Badge tone={q.data.customized ? 'success' : 'neutral'}>{q.data.customized ? t('ld041.customized') : t('ld041.standard')}</Badge>
              {!q.data.customized && (
                <Button size="sm" variant="primary" loading={customize.isPending} onClick={() => customize.mutate(type)}>{t('ld041.customize')}</Button>
              )}
            </div>
            <ol className="flex flex-col divide-y divide-line" aria-label={t('ld041.templates')}>
              {q.data.stages.map((s) => (
                <li key={s.stageCode} className="flex flex-wrap items-center justify-between gap-2 py-2 text-sm">
                  <span className="flex min-w-0 flex-col">
                    <span className={s.isActive ? '' : 'text-ink-muted line-through'}>{s.stageName}</span>
                    <span className="font-mono text-caption text-ink-muted">{s.stageCode} · {t('ld041.checkCount', { count: s.checks.length })}</span>
                  </span>
                  <span className="flex flex-wrap items-center gap-3">
                    <Switch size="sm" label={t('ld041.secondApproval')} checked={s.requiresSecondApproval} disabled={!q.data.customized || save.isPending}
                      onChange={(v) => toggle(s, { requiresSecondApproval: v })} />
                    <Switch size="sm" label={t('ld041.active')} checked={s.isActive} disabled={!q.data.customized || save.isPending}
                      onChange={(v) => toggle(s, { isActive: v })} />
                  </span>
                </li>
              ))}
            </ol>
          </>
        )}
        {customize.isError && <ErrorState error={customize.error} />}
        {save.isError && <ErrorState error={save.error} />}
        <div className="flex justify-end border-t border-line pt-3">
          <Button type="button" onClick={onClose}>{t('app.close')}</Button>
        </div>
      </div>
    </Dialog>
  );
}
