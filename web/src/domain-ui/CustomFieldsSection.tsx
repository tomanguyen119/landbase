import { Lock, Pencil } from 'lucide-react';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, ErrorState, Loading } from '../design-system';
import { formatNumber, formatVnd } from '../platform/format';
import { isHttpError } from '../platform/http/errors';
import { UserPicker } from './UserPicker';
import {
  changedValues, groupFields, toDraft, useCustomFieldValues, useSaveCustomFieldValues, validateDraft,
  type CustomFieldEntityType, type CustomFieldItem, type DraftValue,
} from './customFields';
import { DateInput } from '../design-system/DateInput';

const inputCls = 'w-full rounded-md border border-line-strong bg-surface px-3 py-1.5 text-sm text-ink focus:outline focus:outline-2 focus:outline-primary';

/**
 * Custom fields of one record (ADR-079): read view, edit with client-side checks and the server's per-field messages. Renders nothing when the
 * tenant has defined no applicable field. Who may see / edit is decided by the server from the record's own permissions.
 */
export function CustomFieldsSection({ entityType, entityId, className }: { entityType: CustomFieldEntityType; entityId: number; className?: string }) {
  const { t } = useTranslation();
  const q = useCustomFieldValues(entityType, entityId);
  const save = useSaveCustomFieldValues(entityType, entityId);
  const [drafts, setDrafts] = useState<Record<string, DraftValue> | null>(null);
  const [errors, setErrors] = useState<Record<string, string>>({});

  if (q.isPending) return <Card title={t('customFields.section')} className={className}><Loading /></Card>;
  if (q.isError) return <Card title={t('customFields.section')} className={className}><ErrorState error={q.error} onRetry={() => void q.refetch()} /></Card>;
  const data = q.data;
  if (data.fields.length === 0) return null;
  const editing = drafts !== null;

  const startEdit = () => {
    setErrors({});
    setDrafts(Object.fromEntries(data.fields.map((f) => [f.code, toDraft(f, true)])));
  };
  const submit = () => {
    if (!drafts) return;
    const local = validateDraft(data.fields, drafts);
    if (Object.keys(local).length > 0) {
      setErrors(Object.fromEntries(Object.entries(local).map(([k, e]) => [k, t(e.key, e.args ?? {})])));
      return;
    }
    const values = changedValues(data.fields, drafts);
    if (Object.keys(values).length === 0) { setDrafts(null); return; }
    save.mutate(values, {
      onSuccess: () => { setDrafts(null); setErrors({}); },
      onError: (e) => {
        if (isHttpError(e) && e.details) setErrors(Object.fromEntries(Object.entries(e.details).map(([k, m]) => [k.toUpperCase(), m.join('; ')])));
      },
    });
  };

  return (
    <Card
      title={t('customFields.section')}
      className={className}
      actions={
        data.canEdit && !editing ? (
          <Button onClick={startEdit}>
            <Pencil className="h-4 w-4" aria-hidden />
            {t('customFields.edit')}
          </Button>
        ) : undefined
      }
    >
      {editing ? (
        <form
          className="flex flex-col gap-4"
          onSubmit={(e) => {
            e.preventDefault();
            submit();
          }}
        >
          {groupFields(data.fields).map((g) => (
            <fieldset key={g.group ?? ''} className="grid gap-3 sm:grid-cols-2">
              {g.group && <legend className="mb-1 text-xs font-semibold uppercase text-ink-muted">{g.group}</legend>}
              {g.fields.map((f) => (
                <FieldInput key={f.code} f={f} value={drafts[f.code] ?? ''} error={errors[f.code]}
                  onChange={(v) => setDrafts((d) => ({ ...(d ?? {}), [f.code]: v }))} />
              ))}
            </fieldset>
          ))}
          {save.isError && !(isHttpError(save.error) && save.error.code === 'VALIDATION_ERROR') && <ErrorState error={save.error} />}
          <div className="flex justify-end gap-2">
            <Button type="button" variant="ghost" onClick={() => { setDrafts(null); setErrors({}); save.reset(); }}>
              {t('app.cancel')}
            </Button>
            <Button type="submit" variant="primary" loading={save.isPending}>
              {t('customFields.save')}
            </Button>
          </div>
        </form>
      ) : (
        <div className="flex flex-col gap-3">
          {groupFields(data.fields).map((g) => (
            <div key={g.group ?? ''}>
              {g.group && <h3 className="mb-1 text-xs font-semibold uppercase text-ink-muted">{g.group}</h3>}
              <dl className="grid grid-cols-2 gap-x-3 gap-y-2 text-sm">
                {g.fields.map((f) => (
                  <div key={f.code} className="contents">
                    <dt className="flex items-center gap-1 text-ink-muted">
                      {f.label}
                      {f.isSensitive && <Lock className="h-3 w-3" aria-label={t('customFields.sensitive')} />}
                    </dt>
                    <dd>{display(f)}</dd>
                  </div>
                ))}
              </dl>
            </div>
          ))}
        </div>
      )}
    </Card>
  );
}

function display(f: CustomFieldItem): string {
  if (f.value === null || f.value === undefined) return '—';
  if (f.dataType === 'MONEY' && typeof f.value === 'number') return formatVnd(f.value);
  if (f.dataType === 'NUMBER' && typeof f.value === 'number') return formatNumber(f.value);
  return f.displayValue ?? String(f.value);
}

function FieldInput({ f, value, error, onChange }: { f: CustomFieldItem; value: DraftValue; error?: string; onChange: (v: DraftValue) => void }) {
  const { t } = useTranslation();
  const id = useId();
  const text = Array.isArray(value) ? value.join(',') : value;
  const common = { id, 'aria-invalid': error ? true : undefined, 'aria-describedby': error || f.helpText ? `${id}-hint` : undefined };
  const activeOrHeld = (code: string, isActive: boolean) => isActive || (Array.isArray(f.value) ? f.value.includes(code) : f.value === code);
  let input;
  switch (f.dataType) {
    case 'LONG_TEXT':
      input = <textarea {...common} className={inputCls} rows={3} maxLength={f.maxLength ?? undefined} value={text} onChange={(e) => onChange(e.target.value)} />;
      break;
    case 'NUMBER':
    case 'MONEY':
      input = <input {...common} className={inputCls} inputMode="decimal" value={text} onChange={(e) => onChange(e.target.value)} />;
      break;
    case 'DATE':
      input = <DateInput {...common} className={inputCls} value={text} onChange={(e) => onChange(e.target.value)} />;
      break;
    case 'BOOLEAN':
      input = (
        <select {...common} className={inputCls} value={text} onChange={(e) => onChange(e.target.value)}>
          <option value="">—</option>
          <option value="true">{t('customFields.yes')}</option>
          <option value="false">{t('customFields.no')}</option>
        </select>
      );
      break;
    case 'SELECT':
      input = (
        <select {...common} className={inputCls} value={text} onChange={(e) => onChange(e.target.value)}>
          <option value="">—</option>
          {f.options.filter((o) => activeOrHeld(o.code, o.isActive)).map((o) => (
            <option key={o.code} value={o.code}>{o.label}{o.isActive ? '' : ` (${t('customFields.inactive')})`}</option>
          ))}
        </select>
      );
      break;
    case 'MULTI_SELECT': {
      const selected = Array.isArray(value) ? value : [];
      input = (
        <div id={id} role="group" aria-labelledby={`${id}-label`} className="flex flex-wrap gap-x-3 gap-y-1">
          {f.options.filter((o) => activeOrHeld(o.code, o.isActive)).map((o) => (
            <label key={o.code} className="flex items-center gap-1 text-sm">
              <input type="checkbox" checked={selected.includes(o.code)}
                onChange={(e) => onChange(e.target.checked ? [...selected, o.code] : selected.filter((c) => c !== o.code))} />
              {o.label}
            </label>
          ))}
        </div>
      );
      break;
    }
    case 'USER':
      input = (
        <UserPicker id={id} className={inputCls} label={f.label} value={text && Number.isInteger(Number(text)) ? Number(text) : null}
          currentName={String(f.value ?? '') === text ? f.displayValue : null} onChange={(u) => onChange(u === null ? '' : String(u))} />
      );
      break;
    default:
      input = <input {...common} className={inputCls} maxLength={f.maxLength ?? undefined} value={text} onChange={(e) => onChange(e.target.value)} />;
  }
  return (
    <div className={f.dataType === 'LONG_TEXT' || f.dataType === 'MULTI_SELECT' ? 'flex flex-col gap-1 sm:col-span-2' : 'flex flex-col gap-1'}>
      <label id={`${id}-label`} htmlFor={id} className="text-sm font-medium">
        {f.label}
        {f.isRequired && <span className="text-danger-fg"> *</span>}
      </label>
      {input}
      {(error || f.helpText) && (
        <span id={`${id}-hint`} className={error ? 'text-xs text-danger-fg' : 'text-xs text-ink-muted'}>
          {error ?? f.helpText}
        </span>
      )}
    </div>
  );
}
