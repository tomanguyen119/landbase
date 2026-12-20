import { useTranslation } from 'react-i18next';
import { useConfirm, useToast } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useCan } from '../../../platform/permissions/useCan';
import { parcelActions, useParcelAction, type Parcel } from '../api';

/**
 * Four-eyes parcel verification and dispute (ADR-035), with the design-system confirm / reason dialogs instead of window.confirm / prompt.
 * Offered actions are exactly parcelActions(p, me, land.parcel.verify) as before; the server checks again (the author never verifies).
 * A dispute needs a reason (the dialog keeps "Xác nhận" disabled until one is typed; the server requires at least 5 characters).
 */
export function useParcelActions() {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me?.userId);
  const canVerify = useCan('land.parcel.verify');
  const act = useParcelAction();
  const { confirm, prompt } = useConfirm();
  const toast = useToast();

  const run = async (p: Parcel, a: 'verify' | 'dispute') => {
    if (a === 'verify') {
      if (!(await confirm({ title: t('land.verifyAsk', { code: p.parcelCode }), confirmLabel: t('land.act.verify') }))) return;
      act.mutate({ id: p.id, action: a, rowVersion: p.rowVersion },
        { onSuccess: () => toast.show({ tone: 'success', title: t('land.toast.verified', { code: p.parcelCode }) }) });
      return;
    }
    const reason = (await prompt({ title: t('land.disputeTitle', { code: p.parcelCode }), label: t('land.reasonAsk'), required: true, tone: 'danger',
      confirmLabel: t('land.act.dispute') })) ?? '';
    if (reason.trim()) act.mutate({ id: p.id, action: a, rowVersion: p.rowVersion, reason },
      { onSuccess: () => toast.show({ tone: 'success', title: t('land.toast.disputed', { code: p.parcelCode }) }) });
  };

  return { actionsFor: (p: Parcel) => parcelActions(p, me, canVerify), run, act };
}
