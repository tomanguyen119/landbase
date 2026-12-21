import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { codeLabel } from '../../../platform/format';
import { Button, Card, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { useCreateWf, useDeactivateWf, useLegalEntities, useRoles, useWfDefinitions, useWfDocumentTypes, type WfStep } from '../api';
import { inputCls, th } from './shared';
import { useUserLabel } from '../../../domain-ui/UserPicker';

/** Approver types offered by the editor (ADR-011; DEPARTMENT_HEAD / DIRECT_MANAGER come from the submitter's org chart, ADR-074).
 * Whoever is resolved must still hold the document type's approve permission on the legal entity and is never the submitter. */
const APPROVER_TYPES = ['ROLE', 'TENANT_ADMIN', 'DEPARTMENT_HEAD', 'DIRECT_MANAGER'];

const newStep = (n: number): WfStep => ({ stepNo: n, stepName: `Bước ${n}`, approvalMode: 'ANY', approverType: 'ROLE', approverRoleId: null,
  approverUserId: null, minAmount: null, slaHours: 24, allowDelegate: true });

/** Approval workflows (ADR-011): which roles approve which document type, in order; a new definition replaces the active one of the same code. */
export function WorkflowsPage() {
  const { t } = useTranslation();
  const defs = useWfDefinitions();
  const types = useWfDocumentTypes();
  const roles = useRoles();
  const les = useLegalEntities();
  const manage = useCan('wf.definition.manage');
  const create = useCreateWf();
  const deactivate = useDeactivateWf();
  const empty = { workflowCode: '', workflowName: '', documentType: '', variant: '', legalEntityId: '', priority: 0, steps: [newStep(1)] };
  const [f, setF] = useState(empty);
  const setStep = (i: number, s: Partial<WfStep>) => setF({ ...f, steps: f.steps.map((x, j) => (j === i ? { ...x, ...s } : x)) });
  const who = useUserLabel((defs.data ?? []).flatMap((d) => d.steps.map((s) => s.approverUserId)));
  const roleName = (id: number | null) => roles.data?.find((r) => r.id === id)?.roleName ?? id;
  // document types by their names from the workflow catalogue (or the approval labels), never the code
  const docType = (code: string) => types.data?.find((x) => x.code === code)?.name ?? codeLabel(t, 'approval.documentTypes', code);
  const approver = (s: WfStep) => s.approverType === 'ROLE' ? roleName(s.approverRoleId) : s.approverType === 'USER' ? who(s.approverUserId)
    : t(`hr.approverType.${s.approverType}`);
  return (
    <>
      <PageHeader title={t('admin.workflows')} />
      <div className="grid gap-4">
        <Card>
          {defs.isPending ? <Loading /> : defs.isError ? <ErrorState error={defs.error} onRetry={() => void defs.refetch()} /> : (
            <table className="w-full text-sm">
              <thead><tr className={th}><th>{t('admin.name')}</th><th>{t('admin.docType')}</th><th>{t('admin.steps')}</th><th>{t('admin.status')}</th><th /></tr></thead>
              <tbody>{defs.data.map((d) => (
                <tr key={d.id} className="border-t border-line align-top">
                  <td className="max-w-72 py-2.5 pr-4"><div className="font-medium text-ink">{d.workflowName}</div>
                    <div className="font-mono text-[11px] text-ink-subtle">{d.workflowCode} · v{d.versionNo}</div></td>
                  <td className="py-2.5 pr-4">{docType(d.documentType)}{d.variant && <div className="text-xs text-ink-muted">{codeLabel(t, 'admin.wfVariant', d.variant)}</div>}</td>
                  <td className="min-w-64 py-2.5 pr-4 text-xs">
                    <ol className="flex flex-col gap-0.5">{d.steps.map((s) => (
                      <li key={s.stepNo}><span className="font-medium text-ink">{s.stepNo}. {s.stepName}</span>
                        <span className="text-ink-muted"> · {approver(s)} · {codeLabel(t, 'admin.modeValue', s.approvalMode)}</span></li>))}</ol>
                  </td>
                  <td><span className={d.isActive ? 'lb-pill bg-success-soft text-success-fg' : 'lb-pill bg-surface-2 text-ink-muted'}>{d.isActive ? t('admin.active') : t('admin.inactive')}</span></td>
                  <td className="text-right">{manage && d.isActive && <Button variant="ghost" loading={deactivate.isPending && deactivate.variables === d.id} onClick={() => deactivate.mutate(d.id)}>{t('admin.deactivate')}</Button>}</td>
                </tr>))}</tbody>
            </table>
          )}
          {deactivate.isError && <ErrorState error={deactivate.error} />}
        </Card>
        {manage && (
          <Card title={t('admin.newWorkflow')}>
            <form className="grid gap-2 md:grid-cols-2" onSubmit={(e) => {
              e.preventDefault();
              create.mutate({ workflowCode: f.workflowCode, workflowName: f.workflowName, documentType: f.documentType, variant: f.variant || null,
                legalEntityId: f.legalEntityId ? Number(f.legalEntityId) : null, minAmount: null, maxAmount: null, priority: f.priority,
                steps: f.steps.map((s, i) => ({ ...s, stepNo: i + 1 })) }, { onSuccess: () => setF(empty) });
            }}>
              <Field label={t('admin.code')} required value={f.workflowCode} onChange={(e) => setF({ ...f, workflowCode: e.target.value })} />
              <Field label={t('admin.name')} required value={f.workflowName} onChange={(e) => setF({ ...f, workflowName: e.target.value })} />
              <label className="grid gap-1 text-sm">{t('admin.docType')}
                <select className={inputCls} required value={f.documentType} onChange={(e) => setF({ ...f, documentType: e.target.value, variant: '' })}>
                  <option value="" />
                  {types.data?.map((d) => <option key={d.code} value={d.code}>{d.name}</option>)}
                </select>
              </label>
              <label className="grid gap-1 text-sm">{t('admin.variant')}
                <select className={inputCls} value={f.variant} onChange={(e) => setF({ ...f, variant: e.target.value })}>
                  <option value="" />
                  {types.data?.find((d) => d.code === f.documentType)?.variants?.map((v) => <option key={v}>{v}</option>)}
                </select>
              </label>
              <label className="grid gap-1 text-sm">{t('admin.scope')}
                <select className={inputCls} value={f.legalEntityId} onChange={(e) => setF({ ...f, legalEntityId: e.target.value })}>
                  <option value="">{t('admin.tenant')}</option>
                  {les.data?.map((l) => <option key={l.id} value={l.id}>{l.legalEntityCode}</option>)}
                </select>
              </label>
              <Field label={t('admin.priority')} type="number" value={f.priority} onChange={(e) => setF({ ...f, priority: Number(e.target.value) })} />
              <div className="grid gap-2 md:col-span-2">
                {f.steps.map((s, i) => (
                  <div key={i} className="grid grid-cols-2 gap-2 rounded border border-line p-2 md:grid-cols-6">
                    <Field label={`${t('admin.step')} ${i + 1}`} required value={s.stepName} onChange={(e) => setStep(i, { stepName: e.target.value })} />
                    <label className="grid gap-1 text-sm">{t('hr.approverTypeLabel')}
                      <select className={inputCls} value={s.approverType}
                        onChange={(e) => setStep(i, { approverType: e.target.value, approverRoleId: e.target.value === 'ROLE' ? s.approverRoleId : null })}>
                        {APPROVER_TYPES.map((a) => <option key={a} value={a}>{t(`hr.approverType.${a}`)}</option>)}
                      </select>
                    </label>
                    {s.approverType === 'ROLE' && (
                      <label className="grid gap-1 text-sm">{t('admin.role')}
                        <select className={inputCls} required value={s.approverRoleId ?? ''} onChange={(e) => setStep(i, { approverRoleId: Number(e.target.value) || null })}>
                          <option value="" />
                          {roles.data?.map((r) => <option key={r.id} value={r.id}>{r.roleName}</option>)}
                        </select>
                      </label>
                    )}
                    <label className="grid gap-1 text-sm">{t('admin.mode')}
                      <select className={inputCls} value={s.approvalMode} onChange={(e) => setStep(i, { approvalMode: e.target.value })}>
                        <option value="ANY">{t('admin.modeValue.ANY')}</option><option value="ALL">{t('admin.modeValue.ALL')}</option>
                      </select>
                    </label>
                    <Field label={t('admin.sla')} type="number" min={1} value={s.slaHours ?? ''} onChange={(e) => setStep(i, { slaHours: Number(e.target.value) || null })} />
                    {f.steps.length > 1 && <Button type="button" onClick={() => setF({ ...f, steps: f.steps.filter((_, j) => j !== i) })}>{t('admin.remove')}</Button>}
                  </div>
                ))}
                <Button type="button" onClick={() => setF({ ...f, steps: [...f.steps, newStep(f.steps.length + 1)] })}>{t('admin.addStep')}</Button>
              </div>
              {create.isError && <div className="md:col-span-2"><ErrorState error={create.error} /></div>}
              <Button variant="primary" type="submit" loading={create.isPending}>{t('admin.save')}</Button>
            </form>
          </Card>
        )}
      </div>
    </>
  );
}
