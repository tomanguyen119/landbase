import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState } from '../../../design-system';
import { UserPicker } from '../../../domain-ui/UserPicker';
import { useAssignLead, type Lead } from '../api';
import { reassignTarget } from '../reassign';

const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/**
 * ADR-104: hand a lead to another salesperson (crm.lead.assign). The picker lists only active internal users of the tenant – the same rule the
 * API checks. The API records who changed the assignee and when (audit); it takes no reason.
 */
export function ReassignLeadDialog({ lead, currentName, onClose }: { lead: Lead; currentName: string | null; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useAssignLead(lead.id);
  const [userId, setUserId] = useState<number | null>(null);
  const target = reassignTarget(lead.assignedUserId, userId);
  return (
    <Dialog open title={t('bizGaps.lead.reassign')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        if (target !== null) m.mutate({ assignedUserId: target, rowVersion: lead.rowVersion }, { onSuccess: onClose });
      }}>
        <p className="text-sm text-ink-muted">{t('bizGaps.lead.currentAssignee', { name: currentName ?? '—' })}</p>
        <div className="flex flex-col gap-1 text-sm font-medium">
          <span>{t('bizGaps.lead.newAssignee')}</span>
          <UserPicker value={userId} onChange={setUserId} className={inputCls} label={t('bizGaps.lead.newAssignee')} />
        </div>
        {userId !== null && target === null && <p className="text-xs text-danger">{t('bizGaps.lead.sameAssignee')}</p>}
        <p className="text-xs text-ink-muted">{t('bizGaps.lead.reassignHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={target === null}>{t('bizGaps.lead.reassignConfirm')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
