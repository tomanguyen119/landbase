import { useCallback } from 'react';
import { useTranslation } from 'react-i18next';
import { useConfirm } from '../../design-system';
import { isHttpError } from '../../platform/http/errors';

/** FIN_BUDGET_CONTROL = REQUIRE_APPROVAL refused the commitment because no reason was given (LD-020, BR-FIN-02). */
export const OVER_BUDGET_APPROVAL_REQUIRED = 'BUD_OVER_BUDGET_APPROVAL_REQUIRED';
/** Limits of overBudgetReason checked by the server (BudgetControl): at least 5, at most 1000 characters once trimmed. */
export const OVER_BUDGET_REASON_MIN = 5;
export const OVER_BUDGET_REASON_MAX = 1000;

export const isOverBudgetApprovalRequired = (e: unknown) => isHttpError(e) && e.code === OVER_BUDGET_APPROVAL_REQUIRED;

/**
 * Runs a commitment (issue an order, put a contract in force, approve a variation). When the server answers BUD_OVER_BUDGET_APPROVAL_REQUIRED,
 * asks the approver for "Lý do vượt ngân sách" in a dialog – the server's message with the figures is shown above the field – and sends the same
 * action again with overBudgetReason. Cancelling the dialog sends nothing. Any other error stays in the mutation's state (shown by the page).
 * `reset` clears that state before the dialog so the refusal is not shown behind it as if it were final.
 */
export function useOverBudgetApproval() {
  const { t } = useTranslation();
  const { prompt } = useConfirm();
  return useCallback(async (send: (overBudgetReason?: string) => Promise<unknown>, o: { confirmLabel: string; reset?: () => void }) => {
    try {
      await send();
      return;
    } catch (e) {
      if (!isOverBudgetApprovalRequired(e)) return;
      o.reset?.();
      const reason = await prompt({ title: t('pur.overBudget.title'), message: (e as Error).message, label: t('pur.overBudget.label'),
        confirmLabel: o.confirmLabel, cancelLabel: t('app.back'), required: true, minLength: OVER_BUDGET_REASON_MIN, maxLength: OVER_BUDGET_REASON_MAX });
      if (!reason?.trim()) return;
      await send(reason.trim()).catch(() => undefined);
    }
  }, [t, prompt]);
}
