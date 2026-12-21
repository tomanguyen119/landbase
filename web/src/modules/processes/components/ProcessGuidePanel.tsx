import { ArrowRight } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ButtonLink, Select } from '../../../design-system';
import { DetailSection } from '../../../design-system/DetailSection';
import { FlowDiagram } from '../../../design-system/FlowDiagram';
import type { ModuleKey, ProcessDefinition } from '../../../platform/processes/types';
import { guideOf, toFlow } from '../../../domain-ui/processes/model';
import { Bullets, ModuleChips, ProcessNotes, StepDetails } from '../../../domain-ui/processes/components/StepDetails';

/**
 * Body of the "Sơ đồ nghiệp vụ" drawer: one process of the current screen (a picker when several match), its diagram, and the Business
 * Process Guide – what the module is for, who uses it, inputs, steps, outputs, where the data goes next, transition conditions, common errors
 * and how to fix them. Everything comes from the catalogue; empty parts say "Chưa ghi nhận".
 */
export function ProcessGuidePanel({ processes }: { processes: ProcessDefinition[] }) {
  const { t } = useTranslation();
  const [id, setId] = useState(processes[0]?.id ?? '');
  const process = processes.find((p) => p.id === id) ?? processes[0];
  const [stepId, setStepId] = useState<string | null>(null);
  const moduleLabel = (m: ModuleKey) => t(`processes.module.${m}`);
  const flow = useMemo(() => (process ? toFlow(process, undefined, moduleLabel) : null), [process]); // eslint-disable-line react-hooks/exhaustive-deps
  const guide = useMemo(() => (process ? guideOf(process) : null), [process]);
  if (!process || !flow || !guide) return null;
  const step = process.steps.find((s) => s.id === stepId);
  const none = t('processes.guide.none');
  return (
    <div className="flex flex-col gap-3" data-testid="process-guide">
      {processes.length > 1 && (
        <Select label={t('processes.guide.pick')} value={process.id} onChange={(e) => { setId(e.target.value); setStepId(null); }}
          options={processes.map((p) => ({ value: p.id, label: p.title }))} />
      )}
      <div>
        <p className="text-caption font-medium text-ink-muted">{t(`processes.level.${process.level}`)}</p>
        <h3 className="text-headline text-ink">{process.title}</h3>
      </div>
      <FlowDiagram nodes={flow.nodes} edges={flow.edges} label={t('processes.detail.diagram', { title: process.title })} heightClass="h-[300px]"
        selectedId={stepId} onSelect={setStepId} legend={false} />
      {step && (
        <div className="rounded-lg border border-line bg-surface p-3">
          <StepDetails step={step} onClose={() => setStepId(null)} headingLevel={3} />
        </div>
      )}
      <ProcessNotes notes={process.notes} />
      <div>
        <DetailSection id="purpose" title={t('processes.guide.purpose')}><p className="text-sm text-ink">{process.summary || none}</p></DetailSection>
        <DetailSection id="users" title={t('processes.guide.users')}><Bullets items={process.users} empty={none} /></DetailSection>
        <DetailSection id="inputs" title={t('processes.guide.inputs')}><Bullets items={process.inputs} empty={none} /></DetailSection>
        <DetailSection id="steps" title={t('processes.guide.steps')}>
          {guide.steps.length === 0 ? <p className="text-sm text-ink-subtle">{none}</p> : (
            <ol className="list-decimal space-y-1 pl-5 text-sm text-ink marker:text-ink-subtle">
              {guide.steps.map((s) => (
                <li key={s.id}>
                  <button type="button" className="text-left font-medium text-primary hover:underline" onClick={() => setStepId(s.id)}>{s.label}</button>
                  {s.owner && <span className="text-ink-muted"> – {s.owner}</span>}
                </li>
              ))}
            </ol>
          )}
        </DetailSection>
        <DetailSection id="outputs" title={t('processes.guide.outputs')}><Bullets items={process.outputs} empty={none} /></DetailSection>
        <DetailSection id="next" title={t('processes.guide.next')}><ModuleChips modules={guide.nextModules} /></DetailSection>
        <DetailSection id="transitions" title={t('processes.guide.transitions')}>
          {guide.transitions.length === 0 ? <p className="text-sm text-ink-subtle">{none}</p> : (
            <dl className="flex flex-col gap-1.5 text-sm">
              {guide.transitions.map((s) => (
                <div key={s.id}>
                  <dt className="font-medium text-ink">{s.label}</dt>
                  <dd><Bullets items={s.exitCriteria} /></dd>
                </div>
              ))}
            </dl>
          )}
        </DetailSection>
        <DetailSection id="errors" title={t('processes.guide.errors')}>
          {guide.errors.length === 0 ? <p className="text-sm text-ink-subtle">{none}</p> : (
            <table className="w-full text-left text-sm">
              <thead className="text-caption text-ink-muted">
                <tr><th scope="col" className="py-1 pr-2 font-medium">{t('processes.guide.errors')}</th><th scope="col" className="py-1 font-medium">{t('processes.guide.fix')}</th></tr>
              </thead>
              <tbody>
                {guide.errors.map((e, i) => (
                  <tr key={i} className="border-t border-line align-top">
                    <td className="py-1.5 pr-2 text-ink">{e.problem}<div className="text-footnote text-ink-subtle">{e.step}</div></td>
                    <td className="py-1.5 text-ink">{e.fix}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </DetailSection>
      </div>
      <div><ButtonLink to={`/app/processes/${encodeURIComponent(process.id)}`} icon={<ArrowRight />}>{t('processes.guide.openCenter')}</ButtonLink></div>
    </div>
  );
}
