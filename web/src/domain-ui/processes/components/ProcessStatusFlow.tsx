import { TriangleAlert } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card } from '../../../design-system';
import { FlowDiagram } from '../../../design-system/FlowDiagram';
import type { ModuleKey, ProcessDefinition } from '../../../platform/processes/types';
import { useProcessCatalog } from '../catalogLoader';
import { toFlow } from '../model';
import { computeStepStates, type RecordStatus } from '../status';
import { StepDetails } from './StepDetails';

/**
 * Live workflow overlay for a record detail page (ADR-121): the transaction process with each step marked done / current / pending /
 * blocked / error / skipped, computed only from the step.status mappings of the catalogue (computeStepStates). Usage:
 *   <ProcessStatusFlow processId="txn-sales" status={{ entity: 'SalesTransaction', value: tx.status }} />
 * Pass several statuses (transaction + contract) as an array. Unknown process → nothing rendered; unmapped status → an honest notice.
 */
export function ProcessStatusFlow({ processId, status, className }: {
  processId: string; status: RecordStatus | RecordStatus[] | null | undefined; className?: string;
}) {
  const catalog = useProcessCatalog();
  const process = catalog?.processById(processId);
  if (!catalog || !process) return null;
  return <ProcessStatusFlowView process={process} status={status} className={className} />;
}

export function ProcessStatusFlowView({ process, status, className, defaultOpen = false }: {
  process: ProcessDefinition; status: RecordStatus | RecordStatus[] | null | undefined; className?: string;
  /** Detail pages show the current step and open the diagram on demand, so the business content stays at the top. */
  defaultOpen?: boolean;
}) {
  const { t } = useTranslation();
  const key = (Array.isArray(status) ? status : status ? [status] : []).map((s) => `${s.entity}=${s.value}`).join('|');
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const result = useMemo(() => computeStepStates(process, status), [process, key]);
  const flow = useMemo(() => toFlow(process, result.states, (m: ModuleKey) => t(`processes.module.${m}`)), [process, result, t]);
  const [stepId, setStepId] = useState<string | null>(null);
  const [open, setOpen] = useState(defaultOpen);
  const step = process.steps.find((s) => s.id === stepId);
  const label = (ids: string[]) => ids.map((id) => process.steps.find((s) => s.id === id)?.label ?? id).join(', ');
  const values = (Array.isArray(status) ? status : status ? [status] : []).map((s) => s.value).join(' / ');
  return (
    <Card title={`${t('processes.live.title')}: ${process.title}`} className={className}
      description={result.current.length > 0 ? t('processes.live.current', { steps: label(result.current) }) : undefined}
      actions={<Button size="sm" variant="ghost" aria-expanded={open} onClick={() => setOpen((o) => !o)}>
        {open ? t('processes.live.hide') : t('processes.live.show')}</Button>}>
      {result.unmapped && (
        <p role="status" className="mb-2 flex items-start gap-2 rounded-md border border-warning/30 bg-warning-soft px-3 py-2 text-sm text-warning-fg">
          <TriangleAlert className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />{t('processes.live.unmapped', { value: values })}
        </p>
      )}
      {open && <FlowDiagram nodes={flow.nodes} edges={flow.edges} label={t('processes.detail.diagram', { title: process.title })} heightClass="h-[320px]"
        selectedId={stepId} onSelect={setStepId} />}
      {open && step && (
        <div className="mt-3 rounded-lg border border-line bg-surface p-3">
          <StepDetails step={step} state={result.states[step.id]} onClose={() => setStepId(null)} headingLevel={3} />
        </div>
      )}
    </Card>
  );
}
