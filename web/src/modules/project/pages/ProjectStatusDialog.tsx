import { AlertTriangle } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Dialog, ErrorState, Select, Skeleton, Textarea, useToast } from '../../../design-system';
import { useChangeProjectStatus, useProjectStatusTargets, type Project } from '../api';
import { projectStatusTone, statusReasonValid } from '../status';

/** ADR-104: change the status of a project with a written reason (the API requires it; the change is audited). */
export function ProjectStatusDialog({ project, onClose }: { project: Project; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useChangeProjectStatus(project.id);
  // ADR-113: only the moves the server's status machine allows from the current status.
  const allowed = useProjectStatusTargets(project.id);
  const targets = allowed.data ?? [];
  const [picked, setPicked] = useState('');
  const status = targets.includes(picked) ? picked : targets[0] ?? '';
  const setStatus = setPicked;
  const [reason, setReason] = useState('');
  const label = (s: string) => t(`bizGaps.projectStatuses.${s}`, { defaultValue: s });
  return (
    <Dialog open title={t('bizGaps.project.changeStatus')} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ status, reason: reason.trim(), rowVersion: project.rowVersion }, {
          onSuccess: () => { toast.show({ title: t('project.statusChanged'), tone: 'success' }); onClose(); },
        });
      }}>
        <p className="flex flex-wrap items-center gap-2 text-sm text-ink-muted">
          {t('project.currentStatus')}
          <Badge tone={projectStatusTone(project.status)} dot>{label(project.status)}</Badge>
        </p>
        {allowed.isPending && <Skeleton lines={1} />}
        {allowed.isError && <ErrorState error={allowed.error} />}
        {allowed.isSuccess && targets.length === 0 && <p className="text-sm text-ink-muted">{t('audit02.noStatusTargets')}</p>}
        <Select label={t('bizGaps.project.newStatus')} value={status} required onChange={(e) => setStatus(e.target.value)}
          options={targets.map((s) => ({ value: s, label: label(s) }))} />
        <Textarea label={t('bizGaps.reason')} rows={3} maxLength={1000} required value={reason} onChange={(e) => setReason(e.target.value)}
          hint={t('bizGaps.project.statusHint')} />
        {(status === 'COMPLETED' || status === 'CANCELLED') && (
          <p role="note" className="flex items-start gap-2 rounded-md border border-danger/20 bg-danger-soft p-2 text-caption text-danger-fg">
            <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden />
            {t('bizGaps.project.terminalWarning')}
          </p>
        )}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!status || !statusReasonValid(reason)}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
