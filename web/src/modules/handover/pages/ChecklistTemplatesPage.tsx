import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  blankChecklistItem, useChecklistTemplate, useChecklistTemplateAction, useChecklistTemplates, useDefectCategories, useSaveChecklistTemplate, type ChecklistItem,
} from '../api';

const cell = 'rounded border border-line bg-surface px-1 py-0.5 text-sm';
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

  return (
    <>
      <PageHeader title={t('hdoTpl.title')} actions={manage && <Button variant="primary" onClick={() => { save.reset(); setEdit({ id: null, form: emptyForm() }); }}>{t('hdoTpl.new')}</Button>} />
      <div className="grid gap-4">
        <Card>
          <select className={cell} aria-label={t('col.statusLabel')} value={status} onChange={(e) => setStatus(e.target.value)}>
            <option value="">{t('hdoTpl.allStatuses')}</option>{['DRAFT', 'ACTIVE', 'RETIRED'].map((s) => <option key={s} value={s}>{t(`hdoTpl.status.${s}`)}</option>)}
          </select>
          {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} onRetry={() => void list.refetch()} /> : list.data.length === 0
            ? <EmptyState>{t('hdoTpl.none')}</EmptyState> : (
              <table className="mt-2 w-full text-sm">
                <thead><tr className="text-left text-ink-muted"><th>{t('hdoTpl.code')}</th><th>{t('hdoTpl.version')}</th><th>{t('hdoTpl.name')}</th><th>{t('hdoTpl.purpose')}</th>
                  <th>{t('col.statusLabel')}</th><th>{t('hdoTpl.activatedAt')}</th><th /></tr></thead>
                <tbody>{list.data.map((x) => (
                  <tr key={x.id} className="border-t border-line">
                    <td className="font-mono">{x.templateCode}</td><td>v{x.versionNo}</td><td>{x.templateName}</td><td>{t(`hdoTpl.purposeValue.${x.purpose}`)}</td>
                    <td>{t(`hdoTpl.status.${x.status}`)}</td><td>{formatDateTime(x.activatedAt)}</td>
                    <td className="flex gap-1 py-1">
                      <Button onClick={() => setSel(x.id)}>{t('hdoTpl.view')}</Button>
                      {manage && x.status === 'DRAFT' && <Button loading={act.isPending} onClick={() => act.mutate({ id: x.id, action: 'activate', rowVersion: x.rowVersion })}>{t('hdoTpl.activate')}</Button>}
                      {manage && x.status === 'ACTIVE' && <Button loading={act.isPending} onClick={() => act.mutate({ id: x.id, action: 'retire', rowVersion: x.rowVersion })}>{t('hdoTpl.retire')}</Button>}
                    </td>
                  </tr>
                ))}</tbody>
              </table>
            )}
          {act.isError && <ErrorState error={act.error} />}
        </Card>

        {sel && detail.data && !edit && (
          <Card title={`${detail.data.templateCode} v${detail.data.versionNo} · ${detail.data.templateName}`}>
            {manage && detail.data.status === 'DRAFT' && (
              <Button onClick={() => { save.reset(); setEdit({ id: detail.data.id, rowVersion: detail.data.rowVersion, form: { templateCode: detail.data.templateCode,
                templateName: detail.data.templateName, purpose: detail.data.purpose, items: detail.data.items } }); }}>{t('hdoTpl.edit')}</Button>
            )}
            <table className="mt-2 w-full text-sm">
              <thead><tr className="text-left text-ink-muted"><th>#</th><th>{t('hdoTpl.area')}</th><th>{t('hdoTpl.itemCode')}</th><th>{t('hdoTpl.itemName')}</th>
                <th>{t('hdoTpl.resultType')}</th><th>{t('hdoTpl.photo')}</th><th>{t('hdoTpl.mandatory')}</th></tr></thead>
              <tbody>{detail.data.items.map((i) => (
                <tr key={i.seqNo} className="border-t border-line"><td>{i.seqNo}</td><td>{i.areaCode}</td><td className="font-mono">{i.itemCode}</td>
                  <td>{i.itemName}{i.criteria && <div className="text-xs text-ink-muted">{i.criteria}</div>}</td>
                  <td>{i.resultType}{i.resultType === 'NUMBER' && ` [${i.minValue ?? '–'}; ${i.maxValue ?? '–'}] ${i.unit ?? ''}`}</td>
                  <td>{t(`hdoTpl.photoRule.${i.photoRequired}`)}</td><td>{i.isMandatory ? '✓' : ''}</td></tr>
              ))}</tbody>
            </table>
          </Card>
        )}

        {edit && (
          <Card title={edit.id ? t('hdoTpl.edit') : t('hdoTpl.new')}>
            <form className="grid gap-2" onSubmit={(e) => {
              e.preventDefault();
              save.mutate({ id: edit.id, body: { templateCode: edit.form.templateCode.trim().toUpperCase(), templateName: edit.form.templateName.trim(), purpose: edit.form.purpose,
                projectId: null, items: edit.form.items.map((x, i) => ({ ...x, seqNo: i + 1 })), rowVersion: edit.rowVersion } },
              { onSuccess: (r) => { setEdit(null); setSel(r.id); } });
            }}>
              <div className="grid max-w-2xl grid-cols-3 gap-2">
                <Field label={t('hdoTpl.code')} required disabled={!!edit.id} value={edit.form.templateCode} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, templateCode: e.target.value } })} />
                <Field label={t('hdoTpl.name')} required value={edit.form.templateName} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, templateName: e.target.value } })} />
                <label className="grid gap-1 text-sm font-medium">{t('hdoTpl.purpose')}
                  <select className={cell} value={edit.form.purpose} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, purpose: e.target.value } })}>
                    {['SITE_INSPECTION', 'PRE_HANDOVER_INTERNAL'].map((p) => <option key={p} value={p}>{t(`hdoTpl.purposeValue.${p}`)}</option>)}
                  </select></label>
              </div>
              <div className="overflow-x-auto">
                <table className="w-full text-sm">
                  <thead><tr className="text-left text-ink-muted"><th>{t('hdoTpl.area')}</th><th>{t('hdoTpl.itemCode')}</th><th>{t('hdoTpl.itemName')}</th><th>{t('hdoTpl.criteria')}</th>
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
                      <td><Button type="button" onClick={() => setEdit({ ...edit, form: { ...edit.form, items: edit.form.items.filter((_, j) => j !== i) } })}>×</Button></td>
                    </tr>
                  ))}</tbody>
                </table>
              </div>
              <div className="flex gap-2">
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
