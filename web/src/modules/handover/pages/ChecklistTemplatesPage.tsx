import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, controlCls, cx, DataTable, ErrorState, FilterBar, Input, PageHeader, Select, useToast, type DataColumn } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  blankChecklistItem, type ChecklistTemplate, useChecklistTemplate, useChecklistTemplateAction, useChecklistTemplates, useDefectCategories, useSaveChecklistTemplate, type ChecklistItem,
} from '../api';

/** Dense cell control of the item editor grid (desktop-first configuration screen). */
const cell = cx(controlCls, 'px-1.5 py-1');
const statusTone = { DRAFT: 'neutral', ACTIVE: 'success', RETIRED: 'warning' } as const;
type Form = { templateCode: string; templateName: string; purpose: string; items: ChecklistItem[] };
const emptyForm = (): Form => ({ templateCode: '', templateName: '', purpose: 'SITE_INSPECTION', items: [blankChecklistItem([])] });

/** Inspection checklist templates for handover (ADR-023): drafts are edited here; activating one replaces the active version of the same code. */
export function ChecklistTemplatesPage() {
  const { t } = useTranslation();
  const manage = useCan('hdo.config.manage');
  const [status, setStatus] = useState('');
  const list = useChecklistTemplates(status);
  const [sel, setSel] = useState<number | null>(null);
  const detail = useChecklistTemplate(sel);
  const save = useSaveChecklistTemplate();
  const act = useChecklistTemplateAction();
  const cats = useDefectCategories();
  const [edit, setEdit] = useState<{ id: number | null; rowVersion?: string; form: Form } | null>(null);
  const setItem = (i: number, patch: Partial<ChecklistItem>) => edit && setEdit({ ...edit, form: { ...edit.form, items: edit.form.items.map((x, j) => (j === i ? { ...x, ...patch } : x)) } });
  const numOrNull = (v: string) => (v.trim() === '' ? null : Number(v));
  const toast = useToast();
  const columns: DataColumn<ChecklistTemplate>[] = [
    { key: 'code', header: t('hdoTpl.code'), cell: (x) => <span className="font-mono">{x.templateCode}</span> },
    { key: 'version', header: t('hdoTpl.version'), numeric: true, cell: (x) => `v${x.versionNo}` },
    { key: 'name', header: t('hdoTpl.name'), value: (x) => x.templateName },
    { key: 'purpose', header: t('hdoTpl.purpose'), value: (x) => t(`hdoTpl.purposeValue.${x.purpose}`) },
    { key: 'status', header: t('col.statusLabel'), cell: (x) => <Badge tone={statusTone[x.status as keyof typeof statusTone] ?? 'neutral'}>{t(`hdoTpl.status.${x.status}`)}</Badge> },
    { key: 'activated', header: t('hdoTpl.activatedAt'), cell: (x) => <span className="num whitespace-nowrap">{formatDateTime(x.activatedAt)}</span> },
    { key: 'actions', header: <span className="sr-only">{t('hdoTpl.view')}</span>, align: 'right', cell: (x) => (
      <span className="flex justify-end gap-1">
        <Button size="sm" onClick={() => setSel(x.id)}>{t('hdoTpl.view')}</Button>
        {manage && x.status === 'DRAFT' && <Button size="sm" loading={act.isPending} onClick={() => act.mutate({ id: x.id, action: 'activate', rowVersion: x.rowVersion },
          { onSuccess: () => toast.show({ tone: 'success', title: t('hdo.mobile.done', { action: t('hdoTpl.activate') }) }) })}>{t('hdoTpl.activate')}</Button>}
        {manage && x.status === 'ACTIVE' && <Button size="sm" loading={act.isPending} onClick={() => act.mutate({ id: x.id, action: 'retire', rowVersion: x.rowVersion },
          { onSuccess: () => toast.show({ tone: 'success', title: t('hdo.mobile.done', { action: t('hdoTpl.retire') }) }) })}>{t('hdoTpl.retire')}</Button>}
      </span>
    ) },
  ];
  const itemColumns: DataColumn<ChecklistItem>[] = [
    { key: 'seq', header: '#', numeric: true, value: (i) => i.seqNo },
    { key: 'area', header: t('hdoTpl.area'), value: (i) => i.areaCode },
    { key: 'code', header: t('hdoTpl.itemCode'), cell: (i) => <span className="font-mono">{i.itemCode}</span> },
    { key: 'name', header: t('hdoTpl.itemName'), cell: (i) => <>{i.itemName}{i.criteria && <div className="text-caption text-ink-muted">{i.criteria}</div>}</> },
    { key: 'type', header: t('hdoTpl.resultType'), cell: (i) => <>{i.resultType}{i.resultType === 'NUMBER' && <span className="num">{` [${i.minValue ?? '–'}; ${i.maxValue ?? '–'}] ${i.unit ?? ''}`}</span>}</> },
    { key: 'photo', header: t('hdoTpl.photo'), value: (i) => t(`hdoTpl.photoRule.${i.photoRequired}`) },
    { key: 'mandatory', header: t('hdoTpl.mandatory'), align: 'center', cell: (i) => (i.isMandatory ? '✓' : '') },
  ];

  return (
    <>
      <PageHeader title={t('hdoTpl.title')} actions={manage && <Button variant="primary" onClick={() => { save.reset(); setEdit({ id: null, form: emptyForm() }); }}>{t('hdoTpl.new')}</Button>}
        toolbar={(
          <FilterBar className="w-full" resultCount={list.data?.length}
            active={status ? [{ key: 'status', label: t(`hdoTpl.status.${status}`), onRemove: () => setStatus('') }] : []} onClearAll={() => setStatus('')}>
            <Select label={t('col.statusLabel')} hideLabel className="w-full sm:w-56" value={status} placeholder={t('hdoTpl.allStatuses')}
              options={['DRAFT', 'ACTIVE', 'RETIRED'].map((s) => ({ value: s, label: t(`hdoTpl.status.${s}`) }))} onChange={(e) => setStatus(e.target.value)} />
          </FilterBar>
        )} />
      <div className="grid gap-4">
        <Card padding="none">
          <DataTable caption={t('hdoTpl.title')} columns={columns} rows={list.data ?? []} rowKey={(x) => x.id} loading={list.isPending}
            error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('hdoTpl.none')}
            onRowClick={(x) => setSel(x.id)} rowLabel={(x) => `${x.templateCode} v${x.versionNo}`} selectedKey={sel} />
          {act.isError && <div className="p-3"><ErrorState error={act.error} /></div>}
        </Card>

        {sel && detail.data && !edit && (
          <Card title={`${detail.data.templateCode} v${detail.data.versionNo} · ${detail.data.templateName}`}>
            {manage && detail.data.status === 'DRAFT' && (
              <Button onClick={() => { save.reset(); setEdit({ id: detail.data.id, rowVersion: detail.data.rowVersion, form: { templateCode: detail.data.templateCode,
                templateName: detail.data.templateName, purpose: detail.data.purpose, items: detail.data.items } }); }}>{t('hdoTpl.edit')}</Button>
            )}
            <DataTable className="mt-2" caption={`${detail.data.templateCode} v${detail.data.versionNo}`} columns={itemColumns} rows={detail.data.items}
              rowKey={(i) => i.seqNo} density="compact" />
          </Card>
        )}

        {edit && (
          <Card title={edit.id ? t('hdoTpl.edit') : t('hdoTpl.new')}>
            <form className="grid gap-2" onSubmit={(e) => {
              e.preventDefault();
              save.mutate({ id: edit.id, body: { templateCode: edit.form.templateCode.trim().toUpperCase(), templateName: edit.form.templateName.trim(), purpose: edit.form.purpose,
                projectId: null, items: edit.form.items.map((x, i) => ({ ...x, seqNo: i + 1 })), rowVersion: edit.rowVersion } },
              { onSuccess: (r) => { setEdit(null); setSel(r.id); toast.show({ tone: 'success', title: t('hdo.mobile.done', { action: t('hdoTpl.saveDraft') }) }); } });
            }}>
              <div className="grid max-w-2xl grid-cols-1 gap-3 sm:grid-cols-3">
                <Input label={t('hdoTpl.code')} required disabled={!!edit.id} value={edit.form.templateCode} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, templateCode: e.target.value } })} />
                <Input label={t('hdoTpl.name')} required value={edit.form.templateName} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, templateName: e.target.value } })} />
                <Select label={t('hdoTpl.purpose')} value={edit.form.purpose} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, purpose: e.target.value } })}
                  options={['SITE_INSPECTION', 'PRE_HANDOVER_INTERNAL'].map((p) => ({ value: p, label: t(`hdoTpl.purposeValue.${p}`) }))} />
              </div>
              <div className="overflow-x-auto scrollbar-thin">
                <table className="w-full min-w-[60rem] border-separate border-spacing-x-1 border-spacing-y-1 text-sm">
                  <thead><tr className="text-left text-caption text-ink-muted"><th>{t('hdoTpl.area')}</th><th>{t('hdoTpl.itemCode')}</th><th>{t('hdoTpl.itemName')}</th><th>{t('hdoTpl.criteria')}</th>
                    <th>{t('hdoTpl.resultType')}</th><th>min</th><th>max</th><th>{t('hdoTpl.unit')}</th><th>{t('hdoTpl.photo')}</th><th>{t('hdoTpl.category')}</th><th>{t('hdoTpl.mandatory')}</th><th /></tr></thead>
                  <tbody>{edit.form.items.map((x, i) => (
                    <tr key={i}>
                      <td><input className={`${cell} w-20`} required aria-label={t('hdoTpl.area')} value={x.areaCode} onChange={(e) => setItem(i, { areaCode: e.target.value.toUpperCase() })} /></td>
                      <td><input className={`${cell} w-24`} required aria-label={t('hdoTpl.itemCode')} value={x.itemCode} onChange={(e) => setItem(i, { itemCode: e.target.value.toUpperCase() })} /></td>
                      <td><input className={cell} required aria-label={t('hdoTpl.itemName')} value={x.itemName} onChange={(e) => setItem(i, { itemName: e.target.value })} /></td>
                      <td><input className={cell} aria-label={t('hdoTpl.criteria')} value={x.criteria ?? ''} onChange={(e) => setItem(i, { criteria: e.target.value || null })} /></td>
                      <td><select className={cell} aria-label={t('hdoTpl.resultType')} value={x.resultType}
                        onChange={(e) => setItem(i, { resultType: e.target.value, ...(e.target.value !== 'NUMBER' ? { minValue: null, maxValue: null } : {}) })}>
                        {['PASS_FAIL', 'NUMBER', 'TEXT'].map((r) => <option key={r}>{r}</option>)}</select></td>
                      <td><input className={`${cell} w-16`} type="number" step="any" disabled={x.resultType !== 'NUMBER'} aria-label="min" value={x.minValue ?? ''} onChange={(e) => setItem(i, { minValue: numOrNull(e.target.value) })} /></td>
                      <td><input className={`${cell} w-16`} type="number" step="any" disabled={x.resultType !== 'NUMBER'} aria-label="max" value={x.maxValue ?? ''} onChange={(e) => setItem(i, { maxValue: numOrNull(e.target.value) })} /></td>
                      <td><input className={`${cell} w-14`} aria-label={t('hdoTpl.unit')} value={x.unit ?? ''} onChange={(e) => setItem(i, { unit: e.target.value || null })} /></td>
                      <td><select className={cell} aria-label={t('hdoTpl.photo')} value={x.photoRequired} onChange={(e) => setItem(i, { photoRequired: e.target.value })}>
                        {['NEVER', 'ON_FAIL', 'ALWAYS'].map((r) => <option key={r} value={r}>{t(`hdoTpl.photoRule.${r}`)}</option>)}</select></td>
                      <td><select className={cell} aria-label={t('hdoTpl.category')} value={x.defaultCategoryCode ?? ''} onChange={(e) => setItem(i, { defaultCategoryCode: e.target.value || null })}>
                        <option value="">–</option>{cats.data?.map((c) => <option key={c.id} value={c.categoryCode}>{c.categoryName}</option>)}</select></td>
                      <td><input type="checkbox" aria-label={t('hdoTpl.mandatory')} checked={x.isMandatory} onChange={(e) => setItem(i, { isMandatory: e.target.checked })} /></td>
                      <td><Button type="button" variant="ghost" aria-label={t('hdo.mobile.removeItem', { n: i + 1 })} onClick={() => setEdit({ ...edit, form: { ...edit.form, items: edit.form.items.filter((_, j) => j !== i) } })}>×</Button></td>
                    </tr>
                  ))}</tbody>
                </table>
              </div>
              <div className="flex flex-wrap gap-2">
                <Button type="button" onClick={() => setEdit({ ...edit, form: { ...edit.form, items: [...edit.form.items, blankChecklistItem(edit.form.items)] } })}>{t('hdoTpl.addItem')}</Button>
                <Button variant="primary" type="submit" loading={save.isPending}>{t('hdoTpl.saveDraft')}</Button>
                <Button type="button" onClick={() => setEdit(null)}>{t('hdoTpl.cancel')}</Button>
              </div>
              {save.isError && <ErrorState error={save.error} />}
            </form>
          </Card>
        )}
      </div>
    </>
  );
}
