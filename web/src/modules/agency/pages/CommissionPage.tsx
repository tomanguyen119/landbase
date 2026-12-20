import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { Button, Card, cx, Dialog, EmptyState, ErrorState, Field, Loading, MobileCardList, PageHeader } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { CmStatus, LineTable, unitLabel } from '../../../domain-ui/CommissionLines';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useCan } from '../../../platform/permissions/useCan';
import { businessToday, inputCls } from './shared';
import { usePartners } from '../api';
import {
  LINE_STATUSES, LINE_TYPES, POLICY_STATUSES, STATEMENT_STATUSES, type Line, type Policy, type Statement, sumByStatus, useAdjust, useGenerateStatement,
  useLines, useNewVersion, usePolicies, usePolicyAction, useRecalculate, useRemoveAdjustment, useStatement, useStatementAction,
  useStatements,
} from '../commission/api';
import { PolicyEditor } from './PolicyEditor';
import { ReportsTab, StatementTaxBlock, TaxParamBanner } from './CommissionTax';
import type { StatementWithTax } from '../commission/tax';
import { DateField, DateInput } from '../../../design-system/DateInput';

const TABS = ['policies', 'lines', 'statements', 'reports'] as const;

/** Agency commission (ADR-076): versioned policies approved four-eyes, commission lines with evidence, statements per partner and period. */
export function CommissionPage() {
  const { t } = useTranslation();
  const [sp, setSp] = useSearchParams();
  const tab = (TABS as readonly string[]).includes(sp.get('tab') ?? '') ? sp.get('tab')! : 'policies';
  return (
    <>
      <PageHeader title={t('commission.title')} />
      <p className="mb-3 text-sm text-ink-muted">{t('commission.hint')}</p>
      <TaxParamBanner />
      <div role="tablist" className="mb-3 flex gap-1 overflow-x-auto border-b border-line">
        {TABS.map((x) => (
          <button key={x} type="button" role="tab" aria-selected={tab === x} onClick={() => setSp({ tab: x })}
            className={cx('shrink-0 px-3 py-1.5 text-sm', tab === x ? 'border-b-2 border-primary font-medium text-primary' : 'text-ink-muted')}>
            {t(`commission.tab.${x}`)}
          </button>
        ))}
      </div>
      {tab === 'policies' && <PoliciesTab />}
      {tab === 'lines' && <LinesTab />}
      {tab === 'statements' && <StatementsTab />}
      {tab === 'reports' && <ReportsTab />}
    </>
  );
}

function PoliciesTab() {
  const { t } = useTranslation();
  const manage = useCan('agy.commission.policy.manage');
  const approve = useCan('agy.commission.policy.approve');
  const [status, setStatus] = useState('');
  const q = usePolicies(status || undefined);
  const act = usePolicyAction();
  const version = useNewVersion();
  const [open, setOpen] = useState<Policy | null | 'new'>(null);
  return (
    <Card title={t('commission.policy.list')} actions={manage && <Button variant="primary" onClick={() => setOpen('new')}>{t('commission.policy.create')}</Button>}>
      <select aria-label={t('commission.statusLabel')} className={`${inputCls} mb-2`} value={status} onChange={(e) => setStatus(e.target.value)}>
        <option value="">{t('commission.all')}</option>
        {POLICY_STATUSES.map((s) => <option key={s} value={s}>{t(`commission.status.${s}`)}</option>)}
      </select>
      {(act.isError || version.isError) && <ErrorState error={act.error ?? version.error} />}
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : q.data.length === 0 ? <EmptyState>{t('commission.policy.empty')}</EmptyState> : (
        <>
        <MobileCardList className="-mx-5" items={q.data.map((p) => ({
          key: p.id,
          title: <button type="button" className="text-left text-primary hover:underline" onClick={() => setOpen(p)}>{p.policyName}</button>,
          subtitle: `${p.policyCode} · v${p.versionNo} · ${p.effectiveTo ? `${formatDate(p.effectiveFrom)} – ${formatDate(p.effectiveTo)}` : t('commission.policy.openEnded', { from: formatDate(p.effectiveFrom) })}`,
          trailing: <CmStatus status={p.status} t={t} />,
          detail: (manage && p.status === 'DRAFT') || (manage && (p.status === 'ACTIVE' || p.status === 'RETIRED')) || (approve && p.status === 'ACTIVE') ? (
            <span className="flex flex-wrap gap-2">
              {manage && p.status === 'DRAFT' && <Button onClick={() => act.mutate({ id: p.id, action: 'submit', rowVersion: p.rowVersion })}>{t('commission.submit')}</Button>}
              {manage && (p.status === 'ACTIVE' || p.status === 'RETIRED') && <Button onClick={() => version.mutate({ id: p.id })}>{t('commission.policy.newVersion')}</Button>}
              {approve && p.status === 'ACTIVE' && <Button onClick={() => {
                const reason = window.prompt(t('commission.reasonAsk'))?.trim();
                if (reason) act.mutate({ id: p.id, action: 'retire', rowVersion: p.rowVersion, reason });
              }}>{t('commission.policy.retire')}</Button>}
            </span>
          ) : undefined,
        }))} />
        <table className="hidden md:table w-full text-sm">
          <thead><tr className="text-left text-ink-muted">
            <th>{t('commission.policy.code')}</th><th>{t('commission.policy.name')}</th><th>{t('commission.policy.version')}</th>
            <th>{t('commission.policy.effective')}</th><th>{t('commission.policy.priority')}</th><th>{t('commission.statusLabel')}</th><th />
          </tr></thead>
          <tbody>
            {q.data.map((p) => (
              <tr key={p.id} className="border-t border-line">
                <td><button type="button" className="font-mono text-primary hover:underline" onClick={() => setOpen(p)}>{p.policyCode}</button></td>
                <td>{p.policyName}</td><td>v{p.versionNo}</td><td className="whitespace-nowrap">{p.effectiveTo ? `${formatDate(p.effectiveFrom)} – ${formatDate(p.effectiveTo)}`
                  : t('commission.policy.openEnded', { from: formatDate(p.effectiveFrom) })}</td>
                <td>{p.priority}</td><td><CmStatus status={p.status} t={t} /></td>
                <td className="flex gap-1 py-1">
                  {manage && p.status === 'DRAFT' && <Button onClick={() => act.mutate({ id: p.id, action: 'submit', rowVersion: p.rowVersion })}>{t('commission.submit')}</Button>}
                  {manage && (p.status === 'ACTIVE' || p.status === 'RETIRED') && <Button onClick={() => version.mutate({ id: p.id })}>{t('commission.policy.newVersion')}</Button>}
                  {approve && p.status === 'ACTIVE' && <Button onClick={() => {
                    const reason = window.prompt(t('commission.reasonAsk'))?.trim();
                    if (reason) act.mutate({ id: p.id, action: 'retire', rowVersion: p.rowVersion, reason });
                  }}>{t('commission.policy.retire')}</Button>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        </>
      )}
      <p className="mt-2 text-xs text-ink-muted">{t('commission.policy.approveHint')}</p>
      {open !== null && <PolicyEditor policy={open === 'new' ? null : open} onClose={() => setOpen(null)} />}
    </Card>
  );
}

function LinesTab() {
  const { t } = useTranslation();
  const manage = useCan('agy.commission.statement.manage');
  const partners = usePartners({});
  const [f, setF] = useState({ partnerId: '', status: '', lineType: '', from: '', to: '', transactionId: '' });
  const [page, setPage] = useState(1);
  const q = useLines({ partnerId: Number(f.partnerId) || undefined, status: f.status || undefined, lineType: f.lineType || undefined,
    from: f.from || undefined, to: f.to || undefined, transactionId: Number(f.transactionId) || undefined, page, pageSize: 100 });
  const recalc = useRecalculate();
  const [evidence, setEvidence] = useState<Line | null>(null);
  const totals = q.data ? sumByStatus(q.data.items) : {};
  return (
    <Card title={t('commission.lines.title')} actions={manage && (
      <Button loading={recalc.isPending} onClick={() => recalc.mutate({ partnerId: Number(f.partnerId) || undefined })}>{t('commission.recalc')}</Button>)}>
      <div className="mb-2 flex flex-wrap gap-2">
        <select aria-label={t('commission.partner')} className={inputCls} value={f.partnerId} onChange={(e) => { setF({ ...f, partnerId: e.target.value }); setPage(1); }}>
          <option value="">{t('commission.allPartners')}</option>
          {partners.data?.items.map((p) => <option key={p.id} value={p.id}>{p.partnerCode} – {p.partnerName}</option>)}
        </select>
        <select aria-label={t('commission.statusLabel')} className={inputCls} value={f.status} onChange={(e) => { setF({ ...f, status: e.target.value }); setPage(1); }}>
          <option value="">{t('commission.all')}</option>
          {LINE_STATUSES.map((s) => <option key={s} value={s}>{t(`commission.status.${s}`)}</option>)}
        </select>
        <select aria-label={t('commission.lines.type')} className={inputCls} value={f.lineType} onChange={(e) => { setF({ ...f, lineType: e.target.value }); setPage(1); }}>
          <option value="">{t('commission.all')}</option>
          {LINE_TYPES.map((s) => <option key={s} value={s}>{t(`commission.lineType.${s}`)}</option>)}
        </select>
        <DateInput aria-label={t('commission.lines.from')} className={inputCls} value={f.from} onChange={(e) => setF({ ...f, from: e.target.value })} />
        <DateInput aria-label={t('commission.lines.to')} className={inputCls} value={f.to} onChange={(e) => setF({ ...f, to: e.target.value })} />
      </div>
      {recalc.data && <p className="mb-2 text-sm">{t('commission.recalcDone', { created: recalc.data.created, updated: recalc.data.updated,
        reversed: recalc.data.reversed })}{recalc.data.issues.map((i) => <span key={i.transactionId} className="ml-2 text-warning">{i.transactionNo}: {i.message}</span>)}</p>}
      {recalc.isError && <ErrorState error={recalc.error} />}
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : q.data.items.length === 0 ? <EmptyState>{t('commission.lines.empty')}</EmptyState> : (
        <>
          <p className="mb-2 text-sm text-ink-muted">{Object.entries(totals).map(([k, x]) => `${t(`commission.status.${k}`)}: ${formatVnd(x)}`).join(' · ')}</p>
          <LineTable lines={q.data.items} onEvidence={setEvidence} />
          <div className="mt-2 flex items-center gap-2 text-sm">
            <Button disabled={page <= 1} onClick={() => setPage(page - 1)}>‹</Button>
            <span>{page} / {Math.max(1, Math.ceil(q.data.total / q.data.pageSize))}</span>
            <Button disabled={page * q.data.pageSize >= q.data.total} onClick={() => setPage(page + 1)}>›</Button>
          </div>
        </>
      )}
      {evidence && <Dialog open title={t('commission.lines.evidence')} onClose={() => setEvidence(null)}>
        <pre className="max-h-[60vh] overflow-auto whitespace-pre-wrap text-xs">{pretty(evidence.evidenceJson)}</pre>
      </Dialog>}
    </Card>
  );
}

const pretty = (s: string) => { try { return JSON.stringify(JSON.parse(s), null, 2); } catch { return s; } };

function StatementsTab() {
  const { t } = useTranslation();
  const manage = useCan('agy.commission.statement.manage');
  const partners = usePartners({});
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const q = useStatements({ status: status || undefined, page });
  const [gen, setGen] = useState(false);
  const [open, setOpen] = useState<number | null>(null);
  return (
    <Card title={t('commission.statement.list')} actions={manage && <Button variant="primary" onClick={() => setGen(true)}>{t('commission.statement.generate')}</Button>}>
      <select aria-label={t('commission.statusLabel')} className={`${inputCls} mb-2`} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
        <option value="">{t('commission.all')}</option>
        {STATEMENT_STATUSES.map((s) => <option key={s} value={s}>{t(`commission.status.${s}`)}</option>)}
      </select>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : q.data.items.length === 0 ? <EmptyState>{t('commission.statement.empty')}</EmptyState> : (
        <>
        <MobileCardList className="-mx-5" items={q.data.items.map((s) => ({
          key: s.id, onClick: () => setOpen(s.id),
          title: s.partnerName,
          subtitle: `${s.statementNo} · ${formatDate(s.periodFrom)} – ${formatDate(s.periodTo)}`,
          trailing: <span className="flex flex-col items-end gap-1"><span className="font-medium text-ink tabular-nums">{formatVnd(s.totalAmount)}</span><CmStatus status={s.status} t={t} /></span>,
          detail: s.agencyResponse ? `${t('commission.statement.agency')}: ${t(`commission.response.${s.agencyResponse}`)}` : undefined,
        }))} />
        <table className="hidden md:table w-full text-sm">
          <thead><tr className="text-left text-ink-muted">
            <th>{t('commission.statement.no')}</th><th>{t('commission.partner')}</th><th>{t('commission.statement.period')}</th>
            <th className="text-right">{t('commission.total')}</th><th>{t('commission.statusLabel')}</th><th>{t('commission.statement.agency')}</th>
          </tr></thead>
          <tbody>
            {q.data.items.map((s) => (
              <tr key={s.id} className="border-t border-line">
                <td><button type="button" className="font-mono text-primary hover:underline" onClick={() => setOpen(s.id)}>{s.statementNo}</button></td>
                <td>{s.partnerName}</td><td>{formatDate(s.periodFrom)} – {formatDate(s.periodTo)}</td><td className="text-right">{formatVnd(s.totalAmount)}</td>
                <td><CmStatus status={s.status} t={t} /></td>
                <td>{s.agencyResponse ? t(`commission.response.${s.agencyResponse}`) : '–'}</td>
              </tr>
            ))}
          </tbody>
        </table>
        </>
      )}
      {gen && <GenerateDialog partners={partners.data?.items ?? []} onClose={() => setGen(false)} onCreated={(id) => { setGen(false); setOpen(id); }} />}
      {open !== null && <StatementDialog id={open} onClose={() => setOpen(null)} />}
    </Card>
  );
}

function GenerateDialog({ partners, onClose, onCreated }: { partners: { id: number; partnerCode: string; partnerName: string }[]; onClose: () => void;
  onCreated: (id: number) => void }) {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  const m = useGenerateStatement();
  const today = businessToday();
  const first = `${today.slice(0, 8)}01`;
  const [v, setV] = useState({ partnerId: '', periodFrom: first, periodTo: today });
  return (
    <Dialog open title={t('commission.statement.generate')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ partnerId: Number(v.partnerId), legalEntityId: me?.workingLegalEntityIds?.[0] ?? 0, periodFrom: v.periodFrom, periodTo: v.periodTo },
          { onSuccess: (s) => onCreated(s.id) });
      }}>
        <label className="flex flex-col gap-1 text-sm"><span className="font-medium">{t('commission.partner')}</span>
          <select className={inputCls} required value={v.partnerId} onChange={(e) => setV({ ...v, partnerId: e.target.value })}>
            <option value="" />
            {partners.map((p) => <option key={p.id} value={p.id}>{p.partnerCode} – {p.partnerName}</option>)}
          </select>
        </label>
        <div className="grid grid-cols-2 gap-3">
          <DateField label={t('commission.lines.from')} required value={v.periodFrom} onChange={(e) => setV({ ...v, periodFrom: e.target.value })} />
          <DateField label={t('commission.lines.to')} required value={v.periodTo} onChange={(e) => setV({ ...v, periodTo: e.target.value })} />
        </div>
        <p className="text-xs text-ink-muted">{t('commission.statement.generateHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!v.partnerId}>{t('commission.statement.generate')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function StatementDialog({ id, onClose }: { id: number; onClose: () => void }) {
  const { t } = useTranslation();
  const manage = useCan('agy.commission.statement.manage');
  const q = useStatement(id);
  const act = useStatementAction();
  const adjust = useAdjust();
  const remove = useRemoveAdjustment();
  const [adj, setAdj] = useState({ amount: '', reason: '', transactionId: '' });
  const s: Statement | undefined = q.data;
  const err = act.error ?? adjust.error ?? remove.error;
  return (
    <Dialog open size="wide" title={s ? `${s.statementNo} – ${s.partnerName}` : t('commission.statement.title')} onClose={onClose}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : s && (
        <div className="flex max-h-[75vh] flex-col gap-3 overflow-y-auto pr-1">
          <div className="flex flex-wrap gap-4 text-sm">
            <span>{formatDate(s.periodFrom)} – {formatDate(s.periodTo)}</span><CmStatus status={s.status} t={t} />
            <span className="font-semibold">{formatVnd(s.totalAmount)}</span><span className="text-ink-muted">{t('commission.exVat')}</span>
            {s.agencyResponse && <span>{t(`commission.response.${s.agencyResponse}`)}{s.agencyResponseNote ? `: ${s.agencyResponseNote}` : ''}</span>}
            {s.paymentReference && <span>{t('commission.statement.paidRef')}: {s.paymentReference} ({formatDate(s.paidDate)})</span>}
          </div>
          <LineTable lines={s.lines} showPartner={false} onRemove={manage && s.status === 'DRAFT' ? (l) => {
            const reason = window.prompt(t('commission.reasonAsk'))?.trim();
            if (reason) remove.mutate({ id: s.id, lineId: l.id, rowVersion: s.rowVersion, reason });
          } : undefined} />
          <div>
            <h3 className="text-sm font-medium">{t('commission.statement.units')}</h3>
            <table className="w-full text-sm">
              <tbody>
                {s.units.map((u, i) => (
                  <tr key={i} className="border-t border-line">
                    <td className="font-mono">{u.transactionNo ?? t('commission.statement.noUnit')}</td><td className="whitespace-nowrap">{unitLabel(u)}</td>
                    <td>{u.lines}</td><td className="text-right">{formatVnd(u.amount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {manage && s.status === 'DRAFT' && (
            <form className="grid grid-cols-4 items-end gap-2 rounded border border-line p-2" onSubmit={(e) => {
              e.preventDefault();
              adjust.mutate({ id: s.id, amount: Number(adj.amount), reason: adj.reason, transactionId: Number(adj.transactionId) || undefined, rowVersion: s.rowVersion },
                { onSuccess: () => setAdj({ amount: '', reason: '', transactionId: '' }) });
            }}>
              <Field label={t('commission.statement.adjAmount')} type="number" required value={adj.amount} onChange={(e) => setAdj({ ...adj, amount: e.target.value })} />
              <Field label={t('commission.statement.adjReason')} required minLength={5} value={adj.reason} onChange={(e) => setAdj({ ...adj, reason: e.target.value })} />
              <label className="flex flex-col gap-1 text-sm"><span>{t('commission.lines.deal')}</span>
                <select className={inputCls} value={adj.transactionId} onChange={(e) => setAdj({ ...adj, transactionId: e.target.value })}>
                  <option value="">–</option>
                  {[...new Map(s.lines.filter((l) => l.transactionId).map((l) => [l.transactionId, l.transactionNo])).entries()]
                    .map(([k, x]) => <option key={k} value={k!}>{x}</option>)}
                </select>
              </label>
              <Button type="submit" loading={adjust.isPending}>{t('commission.statement.adjust')}</Button>
            </form>
          )}
          <StatementTaxBlock key={s.rowVersion} s={s as StatementWithTax} />
          {err && <ErrorState error={err} />}
          <div className="flex justify-end gap-2">
            {manage && s.status === 'DRAFT' && <Button variant="primary" loading={act.isPending}
              onClick={() => act.mutate({ id: s.id, action: 'submit', rowVersion: s.rowVersion })}>{t('commission.submit')}</Button>}
            {manage && (s.status === 'DRAFT' || s.status === 'SUBMITTED') && <Button onClick={() => {
              const reason = window.prompt(t('commission.reasonAsk'))?.trim();
              if (reason) act.mutate({ id: s.id, action: 'cancel', rowVersion: s.rowVersion, reason });
            }}>{t('commission.statement.cancel')}</Button>}
            <Button onClick={onClose}>{t('app.close')}</Button>
          </div>
          {s.status === 'SUBMITTED' && <p className="text-xs text-ink-muted">{t('commission.statement.approveHint')}</p>}
        </div>
      )}
    </Dialog>
  );
}
