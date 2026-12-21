import { X } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState, Input, Select, cx, focusRing } from '../../../design-system';
import { CatalogueSelect } from '../../../domain-ui/CatalogueSelect';
import { CATALOGUES, activeItems, catalogueLabel, useCatalogue, type CatalogueItem } from '../../../platform/catalogue/catalogue';
import { useCan } from '../../../platform/permissions/useCan';
import { useAddCustomerTag, useRemoveCustomerTag } from '../api';

/** The code sent for a two-level lost reason: the detail item when one is chosen, else the group (ADR-088). */
export function lostReasonCode(group: string, detail: string): string {
  return detail || group;
}

/** Label of a stored lost reason, with its group in front for a detail item ("Giá › Giá cao hơn dự án cạnh tranh"). */
export function lostReasonLabel(items: readonly CatalogueItem[] | undefined, code: string | null | undefined): string {
  if (!code) return '';
  const item = items?.find((i) => i.code === code);
  if (!item) return code;
  return item.parentCode ? `${catalogueLabel(items, item.parentCode)} › ${item.label}` : item.label;
}

/**
 * Close-as-lost dialog (lead or opportunity): a reason from the tenant catalogue CRM_LOST_REASON is required – a group and, when the group
 * has detail items, optionally one of them – plus an optional note. Deactivated reasons are not offered (the server refuses them anyway).
 */
export function LostDialog({ title, pending, error, onSubmit, onClose }: {
  title: string; pending: boolean; error: unknown; onSubmit: (v: { lostReasonCode: string; note: string | null }) => void; onClose: () => void;
}) {
  const { t } = useTranslation();
  const reasons = useCatalogue(CATALOGUES.lostReason);
  const [group, setGroup] = useState('');
  const [detail, setDetail] = useState('');
  const [note, setNote] = useState('');
  const details = group ? activeItems(reasons.data, group) : [];
  return (
    <Dialog open title={title} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        onSubmit({ lostReasonCode: lostReasonCode(group, detail), note: note.trim() || null });
      }}>
        <CatalogueSelect typeCode={CATALOGUES.lostReason} label={t('crm.lost.reason')} value={group} parentCode={null} required
          allowEmpty={t('crm.lost.chooseReason')} onChange={(v) => { setGroup(v); setDetail(''); }} />
        {details.length > 0 && (
          <CatalogueSelect typeCode={CATALOGUES.lostReason} label={t('crm.lost.detail')} value={detail} parentCode={group}
            allowEmpty={t('crm.lost.noDetail')} onChange={setDetail} />
        )}
        <Input label={t('crm.lost.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} />
        {error != null && <ErrorState error={error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="danger" loading={pending} disabled={!group}>{t('crm.lost.confirm')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** Reopen dialog: the reason is kept in the audit trail (required for opportunities, optional for leads). */
export function ReopenDialog({ title, hint, reasonRequired, pending, error, onSubmit, onClose }: {
  title: string; hint: string; reasonRequired: boolean; pending: boolean; error: unknown; onSubmit: (reason: string | null) => void; onClose: () => void;
}) {
  const { t } = useTranslation();
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={title} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); onSubmit(reason.trim() || null); }}>
        <p className="text-sm text-ink-muted">{hint}</p>
        <Input label={t('crm.lost.reopenReason')} value={reason} onChange={(e) => setReason(e.target.value)} required={reasonRequired} maxLength={1000} />
        {error != null && <ErrorState error={error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={pending} disabled={reasonRequired && !reason.trim()}>{t('crm.lost.reopen')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** One tag as a chip: the tenant's colour as a dot (readable in light and dark), the label as text. */
export function TagChip({ item, code, onRemove, removeLabel }: {
  item: CatalogueItem | undefined; code: string; onRemove?: () => void; removeLabel?: string;
}) {
  const { t } = useTranslation();
  return (
    <span className={cx('inline-flex items-center gap-1 whitespace-nowrap rounded-full border border-line bg-surface px-2 py-0.5 text-caption text-ink', item && !item.isActive && 'opacity-70')}
      title={item && !item.isActive ? `${item.label} (${t('catalogues.inactive')})` : undefined}>
      {/* The tenant's own colour (catalogue data, not a design value) – the label always carries the meaning. */}
      <span aria-hidden className="h-2 w-2 rounded-full bg-ink-muted" style={item?.colorHex ? { backgroundColor: item.colorHex } : undefined} />
      {item?.label ?? code}
      {onRemove && (
        <button type="button" className={cx('ml-0.5 rounded-full text-ink-muted hover:text-danger', focusRing)} aria-label={removeLabel} onClick={onRemove}>
          <X className="h-3 w-3" aria-hidden />
        </button>
      )}
    </span>
  );
}

export function TagChips({ codes }: { codes: readonly string[] }) {
  const tags = useCatalogue(CATALOGUES.customerTag, codes.length > 0);
  if (codes.length === 0) return null;
  return (
    <span className="flex flex-wrap gap-1">
      {codes.map((c) => <TagChip key={c} code={c} item={tags.data?.find((i) => i.code === c)} />)}
    </span>
  );
}

/** Tags of a customer with add / remove for holders of crm.customer.update (audited by the server). */
export function CustomerTagEditor({ customerId, codes }: { customerId: number; codes: readonly string[] }) {
  const { t } = useTranslation();
  const canEdit = useCan('crm.customer.update');
  const tags = useCatalogue(CATALOGUES.customerTag);
  const add = useAddCustomerTag(customerId);
  const remove = useRemoveCustomerTag(customerId);
  const [pick, setPick] = useState('');
  const options = activeItems(tags.data).filter((i) => !codes.includes(i.code));
  return (
    <div className="flex flex-col gap-2">
      <div className="flex flex-wrap gap-1">
        {codes.length === 0 && <span className="text-sm text-ink-muted">{t('crm.tags.none')}</span>}
        {codes.map((c) => (
          <TagChip key={c} code={c} item={tags.data?.find((i) => i.code === c)} removeLabel={t('crm.tags.remove', { tag: catalogueLabel(tags.data, c) })}
            onRemove={canEdit ? () => remove.mutate(c) : undefined} />
        ))}
      </div>
      {canEdit && (
        // a quiet "+ Gắn thẻ" pill: choosing a tag adds it at once (no resting select + disabled button in the read view; ui-polish 2026-12)
        <label className="relative inline-flex w-fit">
          <span className="sr-only">{t('crm.tags.add')}</span>
          <select className={cx('min-h-7 cursor-pointer appearance-none rounded-full border border-dashed border-line-strong bg-transparent px-3 py-0 text-xs font-medium text-ink-muted hover:text-ink [@media(pointer:coarse)]:min-h-11', focusRing)}
            value={pick} disabled={tags.isPending || add.isPending || options.length === 0}
            onChange={(e) => { const v = e.target.value; if (!v) return; setPick(v); add.mutate(v, { onSettled: () => setPick('') }); }}>
            <option value="">{options.length ? `+ ${t('crm.tags.add')}` : t('crm.tags.noMore')}</option>
            {options.map((o) => <option key={o.code} value={o.code}>{o.label}</option>)}
          </select>
        </label>
      )}
      {add.isError && <ErrorState error={add.error} />}
      {remove.isError && <ErrorState error={remove.error} />}
    </div>
  );
}

/** List filter: toggle tags (inactive ones included, they still filter old records) and choose "any" / "all". */
export function TagFilter({ value, match, onChange }: {
  value: readonly string[]; match: 'ANY' | 'ALL'; onChange: (tags: string[], match: 'ANY' | 'ALL') => void;
}) {
  const { t } = useTranslation();
  const tags = useCatalogue(CATALOGUES.customerTag);
  const items = tags.data ?? [];
  if (items.length === 0) return null;
  return (
    <div className="flex flex-wrap items-center gap-2 text-sm" role="group" aria-label={t('crm.tags.filter')}>
      <span className="text-caption text-ink-muted">{t('crm.tags.filter')}:</span>
      {items.map((i) => {
        const on = value.includes(i.code);
        return (
          <button key={i.code} type="button" aria-pressed={on}
            className={cx('rounded-full border px-2.5 py-0.5 text-caption transition-colors duration-fast', focusRing,
              on ? 'border-primary bg-primary-soft text-primary-dark' : 'border-line bg-surface text-ink hover:bg-surface-2')}
            onClick={() => onChange(on ? value.filter((c) => c !== i.code) : [...value, i.code], match)}>
            <span aria-hidden className="mr-1 inline-block h-2 w-2 rounded-full bg-ink-muted" style={i.colorHex ? { backgroundColor: i.colorHex } : undefined} />
            {i.label}{!i.isActive && ` (${t('catalogues.inactive')})`}
          </button>
        );
      })}
      {value.length > 1 && (
        <Select label={t('crm.tags.match')} hideLabel className="w-40" value={match} onChange={(e) => onChange([...value], e.target.value as 'ANY' | 'ALL')}
          options={[{ value: 'ANY', label: t('crm.tags.matchAny') }, { value: 'ALL', label: t('crm.tags.matchAll') }]} />
      )}
    </div>
  );
}
