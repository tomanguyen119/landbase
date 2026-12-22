import { Plus, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, Checkbox, DataTable, ErrorState, IconButton, Input, PageHeader, Select, useToast, type DataColumn } from '../../../design-system';
import { useUserLabel } from '../../../domain-ui/UserPicker';
import { codeLabel } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useCreateWf, useDeactivateWf, useLegalEntities, useRoles, useWfDefinitions, useWfDocumentTypes, type WfDefinition, type WfStep } from '../api';
import { AdminEyebrow } from '../components/Settings';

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
  const toast = useToast();
  const empty = { workflowCode: '', workflowName: '', documentType: '', variant: '', legalEntityId: '', priority: 0, allowSelfApproval: false, steps: [newStep(1)] };
  const [f, setF] = useState(empty);
  const setStep = (i: number, s: Partial<WfStep>) => setF({ ...f, steps: f.steps.map((x, j) => (j === i ? { ...x, ...s } : x)) });
  // people, roles and document types by name, never by #id / code (ui-polish 2026-12)
  const who = useUserLabel((defs.data ?? []).flatMap((d) => d.steps.map((s) => s.approverUserId)));
  const roleName = (id: number | null) => roles.data?.find((r) => r.id === id)?.roleName ?? id;
  // ADR-129: rights / administration / security types are always approved by a second person (the server refuses the flag for them too)
  const selfPossible = (code: string) => types.data?.find((x) => x.code === code)?.selfApprovalPossible !== false;
  const docType = (code: string) => types.data?.find((x) => x.code === code)?.name ?? codeLabel(t, 'approval.documentTypes', code);
  const approver = (s: WfStep) => s.approverType === 'ROLE' ? roleName(s.approverRoleId) : s.approverType === 'USER' ? who(s.approverUserId)
    : t(`hr.approverType.${s.approverType}`);
  const columns: DataColumn<WfDefinition>[] = [
    { key: 'code', header: t('admin.name'), sortable: true, value: (d) => d.workflowName, className: 'max-w-72', cell: (d) => (
      <span><span className="block font-medium text-ink">{d.workflowName}</span>
        <span className="block font-mono text-footnote text-ink-subtle">{d.workflowCode} · v{d.versionNo}</span></span>
    ) },
    { key: 'type', header: t('admin.docType'), sortable: true, value: (d) => docType(d.documentType), cell: (d) => (
      <>{docType(d.documentType)}{d.variant && <span className="block text-caption text-ink-muted">{codeLabel(t, 'admin.wfVariant', d.variant)}</span>}
        {d.allowSelfApproval && <span className="mt-1 block"><Badge size="sm" tone="warning">{t('admin.selfApprovalBadge')}</Badge></span>}</>
    ) },
    { key: 'steps', header: t('admin.steps'), className: 'min-w-64', cell: (d) => (
      <ol className="flex flex-col gap-0.5 text-caption">
        {d.steps.map((s) => (
          <li key={s.stepNo}><span className="font-medium text-ink">{s.stepNo}. {s.stepName}</span>
            <span className="text-ink-muted"> · {approver(s)} · {codeLabel(t, 'admin.modeValue', s.approvalMode)}</span></li>
        ))}
      </ol>
    ) },
    { key: 'status', header: t('admin.status'), value: (d) => d.isActive, cell: (d) => (
      <Badge tone={d.isActive ? 'success' : 'neutral'} dot>{d.isActive ? t('admin.active') : t('admin.inactive')}</Badge>
    ) },
    { key: 'actions', header: <span className="sr-only">{t('admin.deactivate')}</span>, align: 'right', cell: (d) => manage && d.isActive && (
      <Button size="sm" variant="ghost" loading={deactivate.isPending && deactivate.variables === d.id} onClick={() => deactivate.mutate(d.id)}>{t('admin.deactivate')}</Button>
    ) },
  ];
  const roleOptions = (roles.data ?? []).map((r) => ({ value: String(r.id), label: r.roleName }));
  return (
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('admin.workflows')} description={t('admin.workflowsHint')} />
      <Card padding="none">
        <DataTable caption={t('admin.workflows')} columns={columns} rows={defs.data ?? []} rowKey={(d) => d.id} loading={defs.isPending}
          error={defs.isError ? defs.error : undefined} onRetry={() => void defs.refetch()} className="[&_td]:align-top" />
        {deactivate.isError && <div className="p-3"><ErrorState error={deactivate.error} /></div>}
      </Card>
      {manage && (
        <Card title={t('admin.newWorkflow')}>
          <form className="grid gap-3 md:grid-cols-2" onSubmit={(e) => {
            e.preventDefault();
            create.mutate({ workflowCode: f.workflowCode, workflowName: f.workflowName, documentType: f.documentType, variant: f.variant || null,
              legalEntityId: f.legalEntityId ? Number(f.legalEntityId) : null, minAmount: null, maxAmount: null, priority: f.priority,
              allowSelfApproval: f.allowSelfApproval && selfPossible(f.documentType),
              steps: f.steps.map((s, i) => ({ ...s, stepNo: i + 1 })) }, { onSuccess: () => { setF(empty); toast.show({ title: t('admin.saved'), tone: 'success' }); } });
          }}>
            <Input label={t('admin.code')} required value={f.workflowCode} onChange={(e) => setF({ ...f, workflowCode: e.target.value })} />
            <Input label={t('admin.name')} required value={f.workflowName} onChange={(e) => setF({ ...f, workflowName: e.target.value })} />
            <Select label={t('admin.docType')} required placeholder="" value={f.documentType} onChange={(e) => setF({ ...f, documentType: e.target.value, variant: '',
                allowSelfApproval: f.allowSelfApproval && selfPossible(e.target.value) })}
              options={(types.data ?? []).map((d) => ({ value: d.code, label: d.name }))} />
            <Select label={t('admin.variant')} placeholder="" value={f.variant} onChange={(e) => setF({ ...f, variant: e.target.value })}
              options={(types.data?.find((d) => d.code === f.documentType)?.variants ?? []).map((v) => ({ value: v, label: v }))} />
            <Select label={t('admin.scope')} value={f.legalEntityId} onChange={(e) => setF({ ...f, legalEntityId: e.target.value })}
              options={[{ value: '', label: t('admin.tenant') }, ...(les.data ?? []).map((l) => ({ value: String(l.id), label: l.legalEntityCode }))]} />
            <Input label={t('admin.priority')} type="number" numeric value={f.priority} onChange={(e) => setF({ ...f, priority: Number(e.target.value) })} />
            <div className="md:col-span-2">
              <Checkbox label={t('admin.allowSelfApproval')} checked={f.allowSelfApproval && selfPossible(f.documentType)}
                disabled={!!f.documentType && !selfPossible(f.documentType)}
                description={f.documentType && !selfPossible(f.documentType) ? t('admin.selfApprovalNotPossible') : t('admin.allowSelfApprovalWarning')}
                onChange={(e) => setF({ ...f, allowSelfApproval: e.target.checked })} />
            </div>
            <fieldset className="grid gap-2 md:col-span-2">
              <legend className="mb-1 text-sm font-medium text-ink">{t('admin.steps')}</legend>
              {f.steps.map((s, i) => (
                <div key={i} className="grid grid-cols-1 gap-3 rounded-md border border-line bg-surface-2/50 p-3 sm:grid-cols-2 lg:grid-cols-[1.5fr_1fr_1fr_0.7fr_0.7fr_auto] lg:items-end">
                  <Input label={`${t('admin.step')} ${i + 1}`} required value={s.stepName} onChange={(e) => setStep(i, { stepName: e.target.value })} />
                  <Select label={t('hr.approverTypeLabel')} value={s.approverType}
                    onChange={(e) => setStep(i, { approverType: e.target.value, approverRoleId: e.target.value === 'ROLE' ? s.approverRoleId : null })}
                    options={APPROVER_TYPES.map((a) => ({ value: a, label: t(`hr.approverType.${a}`) }))} />
                  {s.approverType === 'ROLE' ? (
                    <Select label={t('admin.role')} required placeholder="" value={s.approverRoleId ? String(s.approverRoleId) : ''}
                      onChange={(e) => setStep(i, { approverRoleId: Number(e.target.value) || null })} options={roleOptions} />
                  ) : <span className="hidden lg:block" />}
                  <Select label={t('admin.mode')} value={s.approvalMode} onChange={(e) => setStep(i, { approvalMode: e.target.value })}
                    options={[{ value: 'ANY', label: t('admin.modeValue.ANY') }, { value: 'ALL', label: t('admin.modeValue.ALL') }]} />
                  <Input label={t('admin.sla')} type="number" numeric min={1} value={s.slaHours ?? ''} onChange={(e) => setStep(i, { slaHours: Number(e.target.value) || null })} />
                  {f.steps.length > 1 ? (
                    <IconButton label={`${t('admin.remove')} ${t('admin.step')} ${i + 1}`} icon={<Trash2 />} onClick={() => setF({ ...f, steps: f.steps.filter((_, j) => j !== i) })} />
                  ) : <span />}
                </div>
              ))}
              <div>
                <Button type="button" variant="ghost" icon={<Plus className="h-4 w-4" aria-hidden />}
                  onClick={() => setF({ ...f, steps: [...f.steps, newStep(f.steps.length + 1)] })}>{t('admin.addStep')}</Button>
              </div>
            </fieldset>
            {create.isError && <div className="md:col-span-2"><ErrorState error={create.error} /></div>}
            <div className="flex justify-end md:col-span-2"><Button variant="primary" type="submit" loading={create.isPending}>{t('admin.save')}</Button></div>
          </form>
        </Card>
      )}
    </div>
  );
}
