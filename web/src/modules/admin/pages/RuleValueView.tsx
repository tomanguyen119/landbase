import { useTranslation } from 'react-i18next';
import { formatNumber, formatVnd } from '../../../platform/format';

/**
 * Reads a business-rule value (validated JSON from the registry) as a key/value list instead of raw JSON. Known keys and enum codes get Vietnamese
 * labels; unknown ones fall back to the code itself, so a new rule still shows every field it holds. Invalid JSON is shown as it came.
 */
export function RuleValueView({ json }: { json: string }) {
  let value: unknown;
  try { value = JSON.parse(json); } catch { return <code className="break-all text-xs">{json}</code>; }
  return <div className="text-xs"><Value k="" v={value} /></div>;
}

function useLabel() {
  const { t } = useTranslation();
  return {
    key: (k: string) => t(`admin.ruleKeys.${k}`, { defaultValue: k }),
    code: (c: string) => t(`admin.ruleValues.${c}`, { defaultValue: c }),
  };
}

const isCode = (s: string) => /^[A-Z][A-Z0-9_]*$/.test(s);

function Scalar({ k, v }: { k: string; v: string | number | boolean | null }) {
  const { t } = useTranslation();
  const l = useLabel();
  if (v === null) return <span className="text-ink-muted">—</span>;
  if (typeof v === 'boolean') return <span className={v ? 'text-success-fg' : 'text-ink-muted'}>{v ? t('admin.ruleYes') : t('admin.ruleNo')}</span>;
  if (typeof v === 'number') {
    if (/Pct$|^pct|Pct[A-Z]/.test(k)) return <span className="tabular-nums">{formatNumber(v)}%</span>;
    if (/Vnd$|Amount$/.test(k)) return <span className="tabular-nums">{formatVnd(v)}</span>;
    const unit = /Hours$/.test(k) ? 'h' : /Days$|^daysTo/.test(k) ? 'd' : /Minutes$/.test(k) ? 'm' : null;
    return <span className="tabular-nums">{formatNumber(v)}{unit && `\u00a0${t(`admin.ruleUnits.${unit}`)}`}</span>;
  }
  if (isCode(v)) return <span className="rounded bg-surface-2 px-1.5 py-0.5" title={v}>{l.code(v)}</span>;
  return <span>{v}</span>;
}

function Value({ k, v }: { k: string; v: unknown }) {
  const l = useLabel();
  if (Array.isArray(v)) {
    if (v.every((x) => x === null || typeof x !== 'object')) {
      return <span className="inline-flex flex-wrap gap-1">{v.map((x, i) => <Scalar key={i} k={k} v={x as string} />)}</span>;
    }
    return (
      <ol className="grid gap-1">
        {v.map((x, i) => <li key={i} className="rounded border border-line px-2 py-1"><Value k={k} v={x} /></li>)}
      </ol>
    );
  }
  if (v !== null && typeof v === 'object') {
    return (
      <dl className="grid grid-cols-[minmax(0,auto)_minmax(0,1fr)] gap-x-3 gap-y-1">
        {Object.entries(v as Record<string, unknown>).map(([ck, cv]) => (
          <div key={ck} className="contents">
            <dt className="text-ink-muted" title={ck}>{l.key(ck)}</dt>
            <dd className="min-w-0 break-words"><Value k={ck} v={cv} /></dd>
          </div>
        ))}
      </dl>
    );
  }
  return <Scalar k={k} v={v as string | number | boolean | null} />;
}
