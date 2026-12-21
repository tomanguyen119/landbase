import { useTranslation } from 'react-i18next';
import { formatDate, formatNumber, formatVnd, humanizeCode } from '../../../platform/format';

/**
 * A sales policy's condition and calculation (the declarative JSON of 03 §5) read as sentences: "Hướng nhà thuộc Đông Nam, Nam · Diện tích ≥ 80
 * m²" and "Giảm giá 3 % trên giá niêm yết chưa VAT". Facts, operators and enum values get Vietnamese labels; anything the view does not know
 * keeps its own name, never hidden. The exact JSON stays one click away for the people who maintain policies.
 */
type Json = null | boolean | number | string | Json[] | { [k: string]: Json };
type Obj = { [k: string]: Json };
const isObj = (v: Json | undefined): v is Obj => !!v && typeof v === 'object' && !Array.isArray(v);

function useWords() {
  const { t } = useTranslation();
  const fact = (f: string) => t(`policyDsl.fact.${f.replace(/\./g, '_')}`, { defaultValue: f });
  const code = (c: string) => t(`policyDsl.code.${c}`, { defaultValue: t(`property.directions.${c}`, { defaultValue: humanizeCode(c) }) });
  const value = (f: string, v: Json): string => {
    if (v === null) return '—';
    if (Array.isArray(v)) return v.map((x) => value(f, x)).join(', ');
    if (typeof v === 'boolean') return v ? t('policyDsl.yes') : t('policyDsl.no');
    if (typeof v === 'number') return /Price|Amount/i.test(f) ? formatVnd(v) : /areaM2$/i.test(f) ? `${formatNumber(v)} m²` : formatNumber(v);
    if (typeof v !== 'string') return JSON.stringify(v);
    if (/^date\./.test(f) && /^\d{4}-\d{2}-\d{2}/.test(v)) return formatDate(v);
    return /^[A-Z][A-Z0-9_]*$/.test(v) ? code(v) : v;
  };
  return { t, fact, code, value };
}

function Leaf({ c }: { c: Obj }) {
  const { t, fact, value } = useWords();
  const f = String(c.fact ?? ''), op = String(c.op ?? '');
  const v = c.value;
  const shown = op === 'between' && Array.isArray(v) ? t('policyDsl.range', { from: value(f, v[0] ?? null), to: value(f, v[1] ?? null) })
    : op === 'exists' ? '' : value(f, v ?? null);
  return (
    <span>
      <span className="font-medium text-ink">{fact(f)}</span>
      {typeof c.days === 'number' && <span className="text-ink-muted"> ({t('policyDsl.withinDays', { days: c.days })})</span>}
      {' '}<span className="text-ink-muted">{t(`policyDsl.op.${op}`, { defaultValue: op })}</span>{shown && <> <span className="text-ink">{shown}</span></>}
    </span>
  );
}

function Condition({ c }: { c: Json }) {
  const { t } = useTranslation();
  if (!isObj(c)) return <span className="text-ink-muted">{t('policyDsl.always')}</span>;
  const group = Array.isArray(c.all) ? 'all' : Array.isArray(c.any) ? 'any' : null;
  if (group) {
    const items = c[group] as Json[];
    if (items.length === 0) return <span className="text-ink-muted">{t('policyDsl.always')}</span>;
    return (
      <div>
        {items.length > 1 && <div className="mb-1 text-xs text-ink-muted">{t(`policyDsl.${group}`)}</div>}
        <ul className="flex flex-col gap-1">{items.map((x, i) => <li key={i} className="flex gap-2"><span aria-hidden className="text-ink-subtle">•</span><Condition c={x} /></li>)}</ul>
      </div>
    );
  }
  if ('not' in c) return <span>{t('policyDsl.not')} <Condition c={c.not ?? null} /></span>;
  if ('fact' in c) return <Leaf c={c} />;
  return <span className="text-ink-muted">{t('policyDsl.always')}</span>;
}

const pctText = (v: Json | undefined) => (typeof v === 'number' ? `${formatNumber(v)} %` : '—');
const bound = (b: Json | undefined) => (isObj(b) ? (typeof b.pct === 'number' ? pctText(b.pct) : typeof b.amount === 'number' ? formatVnd(b.amount) : '—') : '—');

function Calculation({ c }: { c: Json }) {
  const { t, fact, code } = useWords();
  if (!isObj(c)) return <span className="text-ink-muted">—</span>;
  const rows: [string, string][] = [];
  const type = String(c.type ?? '');
  const base = typeof c.base === 'string' ? ` ${t('policyDsl.onBase', { base: code(c.base) })}` : '';
  const head = type === 'PCT_OF_BASE' ? `${pctText(c.pct)}${base}`
    : type === 'FIXED_AMOUNT' ? (typeof c.amount === 'number' ? formatVnd(c.amount) : '—')
      : type === 'PER_M2' ? `${typeof c.amountPerM2 === 'number' ? formatVnd(c.amountPerM2) : '—'} / m²${typeof c.areaFact === 'string' ? ` × ${fact(c.areaFact)}` : ''}`
        : type === 'MANUAL_BOUNDED' ? t('policyDsl.manual', { min: bound(c.min), max: bound(c.max) })
          : type === 'PCT_OF_INSTALLMENT' ? t('policyDsl.ofInstallment', { pct: pctText(c.pct), seq: c.seqNo ?? '—' })
            : type === 'TIERED' ? t('policyDsl.tiered', { fact: typeof c.tierFact === 'string' ? fact(c.tierFact) : '' })
              : type ? code(type) : '';
  if (isObj(c.cap)) rows.push([t('policyDsl.cap'), bound(c.cap)]);
  if (isObj(c.benefit)) {
    const b = c.benefit;
    rows.push([t('policyDsl.benefit'), [typeof b.kind === 'string' ? code(b.kind) : null, typeof b.months === 'number' ? t('policyDsl.months', { n: b.months }) : null,
      typeof b.maxRatePct === 'number' ? t('policyDsl.maxRate', { pct: pctText(b.maxRatePct) }) : null, typeof b.maxAmount === 'number' ? formatVnd(b.maxAmount) : null,
      typeof b.description === 'string' ? b.description : null].filter(Boolean).join(' · ')]);
  }
  if (isObj(c.quota)) {
    const q = c.quota;
    rows.push([t('policyDsl.quota'), [typeof q.maxUnits === 'number' ? t('policyDsl.maxUnits', { n: q.maxUnits }) : null,
      typeof q.maxAmount === 'number' ? formatVnd(q.maxAmount) : null, typeof q.perCustomerMaxUnits === 'number' ? t('policyDsl.perCustomerUnits', { n: q.perCustomerMaxUnits }) : null,
      typeof q.perCustomerMaxAmount === 'number' ? t('policyDsl.perCustomerAmount', { amount: formatVnd(q.perCustomerMaxAmount) }) : null].filter(Boolean).join(' · ')]);
  }
  if (c.conditional === true) rows.push([t('policyDsl.conditional'), typeof c.conditionNote === 'string' ? c.conditionNote : t('policyDsl.yes')]);
  if (typeof c.description === 'string' && c.description) rows.push([t('policyDsl.description'), c.description]);
  return (
    <div className="flex flex-col gap-2">
      <p><span className="font-medium text-ink">{typeof c.effect === 'string' ? code(c.effect) : ''}</span>{head && <span className="text-ink"> · {head}</span>}</p>
      {type === 'TIERED' && Array.isArray(c.tiers) && (
        <ul className="flex flex-col gap-0.5 text-xs">{c.tiers.filter(isObj).map((x, i) => (
          <li key={i} className="tabular-nums">{t('policyDsl.tier', { from: x.from ?? '—', to: x.to ?? '…' })}: <span className="font-medium">
            {typeof x.pct === 'number' ? pctText(x.pct) : typeof x.amount === 'number' ? formatVnd(x.amount) : typeof x.amountPerM2 === 'number' ? `${formatVnd(x.amountPerM2)} / m²` : '—'}</span></li>))}
        </ul>
      )}
      {rows.length > 0 && (
        <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-xs">
          {rows.map(([k, v]) => <div key={k} className="contents"><dt className="text-ink-muted">{k}</dt><dd>{v}</dd></div>)}
        </dl>
      )}
    </div>
  );
}

export function PolicyDslView({ kind, value }: { kind: 'condition' | 'calculation'; value: unknown }) {
  const { t } = useTranslation();
  const v = (value ?? null) as Json;
  return (
    <div className="rounded-lg border border-line bg-surface-2/40 p-3 text-sm">
      {kind === 'condition' ? <Condition c={v} /> : <Calculation c={v} />}
      <details className="mt-2 text-xs">
        <summary className="cursor-pointer text-ink-subtle hover:text-ink">{t('policyDsl.showJson')}</summary>
        <pre className="mt-1 overflow-x-auto rounded-md bg-surface-2 p-2">{JSON.stringify(value, null, 2)}</pre>
      </details>
    </div>
  );
}
