import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState } from '../../../design-system';
import { useChangeProjectStatus, type Project } from '../api';
import { projectStatusTargets, statusReasonValid } from '../status';

const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/** ADR-104: change the status of a project with a written reason (the API requires it; the change is audited). */
export function ProjectStatusDialog({ project, onClose }: { project: Project; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useChangeProjectStatus(project.id);
  const targets = projectStatusTargets(project.status);
  const [status, setStatus] = useState(targets[0] ?? '');
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('bizGaps.project.changeStatus')} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ status, reason: reason.trim(), rowVersion: project.rowVersion }, { onSuccess: onClose });
      }}>
        <p className="text-sm text-ink-muted">{t('bizGaps.project.current', { status: t(`bizGaps.projectStatuses.${project.status}`, { defaultValue: project.status }) })}</p>
        <label className="grid gap-1 text-sm font-medium">{t('bizGaps.project.newStatus')}
          <select className={inputCls} value={status} required onChange={(e) => setStatus(e.target.value)}>
            {targets.map((s) => <option key={s} value={s}>{t(`bizGaps.projectStatuses.${s}`)}</option>)}
          </select>
        </label>
        <label className="grid gap-1 text-sm font-medium">{t('bizGaps.reason')}
          <textarea className={inputCls} rows={3} maxLength={1000} required value={reason} onChange={(e) => setReason(e.target.value)} />
        </label>
        {(status === 'COMPLETED' || status === 'CANCELLED') && <p className="text-xs text-danger">{t('bizGaps.project.terminalWarning')}</p>}
        <p className="text-xs text-ink-muted">{t('bizGaps.project.statusHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!status || !statusReasonValid(reason)}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
