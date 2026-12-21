import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import {
  Button, Card, DataTable, DatePicker, Dialog, EmptyState, ErrorState, FilterBar, Input, Loading, MobileCardList, PageHeader, Pagination, Select, Tabs, cx,
  focusRing, useConfirm, useToast, type DataColumn,
} from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { formatDate, formatVnd } from '../../../platform/format';
import { CmStatus, LineTable, unitLabel, type UnitTotal } from '../../../domain-ui/CommissionLines';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useCan } from '../../../platform/permissions/useCan';
import { businessToday } from './shared';
import { usePartners } from '../api';
import {
  LINE_STATUSES, LINE_TYPES, POLICY_STATUSES, STATEMENT_STATUSES, type Line, type Policy, type Statement, sumByStatus, useAdjust, useGenerateStatement,
  useLines, useNewVersion, usePolicies, usePolicyAction, useRecalculate, useRemoveAdjustment, useStatement, useStatementAction,
  useStatements,
} from '../commission/api';
import { PolicyEditor } from './PolicyEditor';
import { ReportsTab, StatementTaxBlock, TaxParamBanner } from './CommissionTax';
import type { StatementWithTax } from '../commission/tax';

const TABS = ['policies', 'lines', 'statements', 'reports'] as const;
type Tab = (typeof TABS)[number];

/** Agency commission (ADR-076): versioned policies approved four-eyes, commission lines with evidence, statements per partner and period. */
export function CommissionPage() {
  const { t } = useTranslation();
  const [sp, setSp] = useSearchParams();
  const tab: Tab = (TABS as readonly string[]).includes(sp.get('tab') ?? '') ? (sp.get('tab') as Tab) : 'policies';
  return (
    <>
      <PageHeader title={t('commission.title')} description={t('commission.hint')} />
      <TaxParamBanner />
      <Tabs label={t('commission.title')} items={TABS.map((x) => ({ id: x, label: t(`commission.tab.${x}`) }))} value={tab} onChange={(x) => setSp({ tab: x })}>
        {tab === 'policies' && <PoliciesTab />}
        {tab === 'lines' && <LinesTab />}
        {tab === 'statements' && <StatementsTab />}
        {tab === 'reports' && <ReportsTab />}
      </Tabs>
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
  const { prompt } = useConfirm();
  const toast = useToast();
  const [open, setOpen] = useState<Policy | null | 'new'>(null);
  // phones: one card per policy (name, code · version · validity, status, its actions) instead of a cut-off table (ui-polish 2026-12)
  const narrow = useMediaQuery('(max-width: 767px)');
  const hasActions = (p: Policy) => (manage && (p.status === 'DRAFT' || p.status === 'ACTIVE' || p.status === 'RETIRED')) || (approve && p.status === 'ACTIVE');
  const effective = (p: Policy) => (p.effectiveTo
    ? `${formatDate(p.effectiveFrom)} – ${formatDate(p.effectiveTo)}` : t('commission.policy.openEnded', { from: formatDate(p.effectiveFrom) }));
  const actions = (p: Policy, start = false) => (
    <span className={cx('flex flex-wrap gap-1', start ? 'justify-start' : 'justify-end')}>
      {manage && p.status === 'DRAFT' && <Button size="sm" onClick={() => act.mutate({ id: p.id, action: 'submit', rowVersion: p.rowVersion },
        { onSuccess: () => toast.show({ tone: 'success', title: t('commission.submitted') }) })}>{t('commission.submit')}</Button>}
      {manage && (p.status === 'ACTIVE' || p.status === 'RETIRED') && <Button size="sm" onClick={() => version.mutate({ id: p.id },
        { onSuccess: () => toast.show({ tone: 'success', title: t('commission.policy.versionCreated') }) })}>{t('commission.policy.newVersion')}</Button>}
      {approve && p.status === 'ACTIVE' && <Button size="sm" variant="danger" onClick={async () => {
        const reason = (await prompt({ title: `${t('commission.policy.retire')} · ${p.policyCode} v${p.versionNo}`, label: t('commission.reasonAsk'),
          confirmLabel: t('commission.policy.retire'), tone: 'danger' }))?.trim();
        if (reason) act.mutate({ id: p.id, action: 'retire', rowVersion: p.rowVersion, reason });
      }}>{t('commission.policy.retire')}</Button>}
    </span>
  );
  const columns: DataColumn<Policy>[] = [
    { key: 'code', header: t('commission.policy.code'), cell: (p) => (
      <button type="button" className={cx('num rounded-sm text-link hover:underline', focusRing)} onClick={() => setOpen(p)}>{p.policyCode}</button>
    ) },
    { key: 'name', header: t('commission.policy.name'), cell: (p) => <span className="text-ink">{p.policyName}</span> },
    { key: 'version', header: t('commission.policy.version'), numeric: true, cell: (p) => `v${p.versionNo}` },
    { key: 'effective', header: t('commission.policy.effective'), numeric: true, cell: effective },
    { key: 'priority', header: t('commission.policy.priority'), numeric: true, value: (p) => p.priority },
    { key: 'status', header: t('commission.statusLabel'), cell: (p) => <CmStatus status={p.status} t={t} /> },
    { key: 'actions', header: <span className="sr-only">{t('commission.actions')}</span>, align: 'right', cell: (p) => actions(p) },
  ];
  return (
    <Card title={t('commission.policy.list')} padding="none" actions={(
      <span className="flex flex-wrap items-center gap-2">
        <Select label={t('commission.statusLabel')} hideLabel className="w-40" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('commission.all')}
          options={POLICY_STATUSES.map((s) => ({ value: s, label: t(`commission.status.${s}`) }))} />
        {manage && <Button variant="primary" onClick={() => setOpen('new')}>{t('commission.policy.create')}</Button>}
      </span>
    )}>
      {(act.isError || version.isError) && <div className="p-4 pb-0"><ErrorState error={act.error ?? version.error} /></div>}
      {q.isError ? <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div> : narrow ? (
        q.isPending ? <Loading /> : q.data.length === 0 ? <EmptyState size="sm">{t('commission.policy.empty')}</EmptyState> : (
          <MobileCardList items={q.data.map((p) => ({
            key: p.id,
            title: <button type="button" className={cx('rounded-sm text-left text-link hover:underline', focusRing)} onClick={() => setOpen(p)}>{p.policyName}</button>,
            subtitle: `${p.policyCode} · v${p.versionNo} · ${effective(p)}`,
            trailing: <CmStatus status={p.status} t={t} />,
            detail: hasActions(p) ? actions(p, true) : undefined,
          }))} />
        )
      ) : (
        <DataTable caption={t('commission.policy.list')} columns={columns} rows={q.data ?? []} rowKey={(p) => p.id} loading={q.isPending}
          onRowClick={setOpen} rowLabel={(p) => `${p.policyCode} v${p.versionNo}`} empty={t('commission.policy.empty')} />
      )}
      <p className="border-t border-line px-4 py-2.5 text-caption text-ink-muted">{t('commission.policy.approveHint')}</p>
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
  const set = (k: keyof typeof f, resetPage = true) => (v: string) => { setF({ ...f, [k]: v }); if (resetPage) setPage(1); };
  return (
    <Card title={t('commission.lines.title')} padding="none" actions={manage && (
      <Button loading={recalc.isPending} onClick={() => recalc.mutate({ partnerId: Number(f.partnerId) || undefined })}>{t('commission.recalc')}</Button>)}>
      <div className="flex flex-col gap-3 p-4">
        <FilterBar resultCount={q.data?.total ?? null}>
          <Select label={t('commission.partner')} hideLabel className="w-full sm:w-56" value={f.partnerId} onChange={(e) => set('partnerId')(e.target.value)}
            placeholder={t('commission.allPartners')} options={(partners.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.partnerCode} – ${p.partnerName}` }))} />
          <Select label={t('commission.statusLabel')} hideLabel className="w-full sm:w-40" value={f.status} onChange={(e) => set('status')(e.target.value)}
            placeholder={t('commission.all')} options={LINE_STATUSES.map((s) => ({ value: s, label: t(`commission.status.${s}`) }))} />
          <Select label={t('commission.lines.type')} hideLabel className="w-full sm:w-40" value={f.lineType} onChange={(e) => set('lineType')(e.target.value)}
            placeholder={t('commission.all')} options={LINE_TYPES.map((s) => ({ value: s, label: t(`commission.lineType.${s}`) }))} />
          <DatePicker label={t('commission.lines.from')} hideLabel hint="" className="w-full sm:w-40" value={f.from} onChange={set('from', false)} />
          <DatePicker label={t('commission.lines.to')} hideLabel hint="" className="w-full sm:w-40" value={f.to} onChange={set('to', false)} />
        </FilterBar>
        {recalc.data && (
          <div role="status" className="rounded-md bg-surface-2 px-3 py-2 text-sm">
            {t('commission.recalcDone', { created: recalc.data.created, updated: recalc.data.updated, reversed: recalc.data.reversed })}
            {recalc.data.issues.map((i) => <span key={i.transactionId} className="ml-2 text-warning">{i.transactionNo}: {i.message}</span>)}
          </div>
        )}
        {recalc.isError && <ErrorState error={recalc.error} />}
        {q.data && q.data.items.length > 0 && (
          <ul className="flex flex-wrap gap-2" aria-label={t('commission.total')}>
            {Object.entries(totals).map(([k, x]) => (
              <li key={k} className="flex items-center gap-2 rounded-md border border-line bg-surface-2 px-2.5 py-1 text-sm">
                <CmStatus status={k} t={t} /><span className="num font-medium text-ink">{formatVnd(x)}</span>
              </li>
            ))}
          </ul>
        )}
      </div>
      {q.isError ? <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div> : q.isPending ? <Loading /> : (
        q.data.items.length === 0 ? <EmptyState size="sm">{t('commission.lines.empty')}</EmptyState> : (
          <>
            <LineTable lines={q.data.items} onEvidence={setEvidence} />
            <div className="border-t border-line px-3 py-2">
              <Pagination page={page} pageSize={q.data.pageSize || 100} total={q.data.total} onPageChange={setPage} />
            </div>
          </>
        )
      )}
      {evidence && <Dialog open size="lg" title={t('commission.lines.evidence')} onClose={() => setEvidence(null)}>
        <pre className="num max-h-[60vh] overflow-auto whitespace-pre-wrap rounded-md bg-surface-2 p-3 text-caption">{pretty(evidence.evidenceJson)}</pre>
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
  const narrow = useMediaQuery('(max-width: 767px)');
  const columns: DataColumn<Statement>[] = [
    { key: 'no', header: t('commission.statement.no'), cell: (s) => (
      <button type="button" className={cx('num rounded-sm text-link hover:underline', focusRing)} onClick={() => setOpen(s.id)}>{s.statementNo}</button>
    ) },
    { key: 'partner', header: t('commission.partner'), cell: (s) => s.partnerName },
    { key: 'period', header: t('commission.statement.period'), numeric: true, cell: (s) => `${formatDate(s.periodFrom)} – ${formatDate(s.periodTo)}` },
    { key: 'total', header: t('commission.total'), numeric: true, cell: (s) => formatVnd(s.totalAmount) },
    { key: 'status', header: t('commission.statusLabel'), cell: (s) => <CmStatus status={s.status} t={t} /> },
    { key: 'agency', header: t('commission.statement.agency'), cell: (s) => (s.agencyResponse ? t(`commission.response.${s.agencyResponse}`) : '–') },
  ];
  return (
    <Card title={t('commission.statement.list')} padding="none" actions={(
      <span className="flex flex-wrap items-center gap-2">
        <Select label={t('commission.statusLabel')} hideLabel className="w-40" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}
          placeholder={t('commission.all')} options={STATEMENT_STATUSES.map((s) => ({ value: s, label: t(`commission.status.${s}`) }))} />
        {manage && <Button variant="primary" onClick={() => setGen(true)}>{t('commission.statement.generate')}</Button>}
      </span>
    )}>
      {q.isError ? <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div> : narrow ? (
        q.isPending ? <Loading /> : q.data.items.length === 0 ? <EmptyState size="sm">{t('commission.statement.empty')}</EmptyState> : (
          <MobileCardList items={q.data.items.map((s) => ({
            key: s.id, onClick: () => setOpen(s.id), selected: open === s.id,
            title: s.partnerName,
            subtitle: `${s.statementNo} · ${formatDate(s.periodFrom)} – ${formatDate(s.periodTo)}`,
            trailing: <span className="flex flex-col items-end gap-1"><span className="num font-medium text-ink">{formatVnd(s.totalAmount)}</span><CmStatus status={s.status} t={t} /></span>,
            detail: s.agencyResponse ? `${t('commission.statement.agency')}: ${t(`commission.response.${s.agencyResponse}`)}` : undefined,
          }))} />
        )
      ) : (
        <DataTable caption={t('commission.statement.list')} columns={columns} rows={q.data?.items ?? []} rowKey={(s) => s.id} loading={q.isPending}
          onRowClick={(s) => setOpen(s.id)} rowLabel={(s) => `${s.statementNo} · ${s.partnerName}`} empty={t('commission.statement.empty')} />
      )}
      {q.data && q.data.total > q.data.pageSize && (
        <div className="border-t border-line px-3 py-2">
          <Pagination page={page} pageSize={q.data.pageSize} total={q.data.total} onPageChange={setPage} />
        </div>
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
        <Select label={t('commission.partner')} required value={v.partnerId} onChange={(e) => setV({ ...v, partnerId: e.target.value })} placeholder=""
          options={partners.map((p) => ({ value: String(p.id), label: `${p.partnerCode} – ${p.partnerName}` }))} />
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <DatePicker label={t('commission.lines.from')} required value={v.periodFrom} onChange={(periodFrom) => setV({ ...v, periodFrom })} />
          <DatePicker label={t('commission.lines.to')} required value={v.periodTo} onChange={(periodTo) => setV({ ...v, periodTo })} />
        </div>
        <p className="text-caption text-ink-muted">{t('commission.statement.generateHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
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
  const { prompt } = useConfirm();
  const toast = useToast();
  const [adj, setAdj] = useState({ amount: '', reason: '', transactionId: '' });
  const s: Statement | undefined = q.data;
  const err = act.error ?? adjust.error ?? remove.error;
  return (
    <Dialog open size="wide" title={s ? `${s.statementNo} – ${s.partnerName}` : t('commission.statement.title')} onClose={onClose}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : s && (
        <div className="flex max-h-[75vh] flex-col gap-3 overflow-y-auto pr-1">
          <div className="flex flex-wrap items-center gap-x-4 gap-y-2 rounded-lg bg-surface-2 px-3 py-2 text-sm">
            <span className="num">{formatDate(s.periodFrom)} – {formatDate(s.periodTo)}</span><CmStatus status={s.status} t={t} />
            <span className="num text-headline text-ink">{formatVnd(s.totalAmount)}</span><span className="text-ink-muted">{t('commission.exVat')}</span>
            {s.agencyResponse && <span>{t(`commission.response.${s.agencyResponse}`)}{s.agencyResponseNote ? `: ${s.agencyResponseNote}` : ''}</span>}
            {s.paymentReference && <span>{t('commission.statement.paidRef')}: {s.paymentReference} ({formatDate(s.paidDate)})</span>}
          </div>
          <LineTable lines={s.lines} showPartner={false} onRemove={manage && s.status === 'DRAFT' ? async (l) => {
            const reason = (await prompt({ title: t('commission.remove'), label: t('commission.reasonAsk'), confirmLabel: t('commission.remove'), tone: 'danger' }))?.trim();
            if (reason) remove.mutate({ id: s.id, lineId: l.id, rowVersion: s.rowVersion, reason });
          } : undefined} />
          <div>
            <h3 className="mb-1 text-sm font-semibold text-ink">{t('commission.statement.units')}</h3>
            <DataTable caption={t('commission.statement.units')} density="compact" rows={s.units} rowKey={(_, i) => i} columns={[
              { key: 'deal', header: t('commission.lines.deal'), cell: (u) => <span className="num">{u.transactionNo ?? t('commission.statement.noUnit')}</span> },
              { key: 'unit', header: t('commission.statement.unit'), cell: (u) => <span className="num whitespace-nowrap">{unitLabel(u)}</span> },
              { key: 'lines', header: t('commission.statement.lineCount'), numeric: true, value: (u) => u.lines },
              { key: 'amount', header: t('commission.amount'), numeric: true, cell: (u) => formatVnd(u.amount) },
            ] satisfies DataColumn<UnitTotal>[]} />
          </div>
          {manage && s.status === 'DRAFT' && (
            <form className="grid grid-cols-1 items-end gap-3 rounded-lg border border-line p-3 sm:grid-cols-4" onSubmit={(e) => {
              e.preventDefault();
              adjust.mutate({ id: s.id, amount: Number(adj.amount), reason: adj.reason, transactionId: Number(adj.transactionId) || undefined, rowVersion: s.rowVersion },
                { onSuccess: () => setAdj({ amount: '', reason: '', transactionId: '' }) });
            }}>
              <Input label={t('commission.statement.adjAmount')} type="number" required numeric value={adj.amount} onChange={(e) => setAdj({ ...adj, amount: e.target.value })} />
              <Input label={t('commission.statement.adjReason')} required minLength={5} value={adj.reason} onChange={(e) => setAdj({ ...adj, reason: e.target.value })} />
              <Select label={t('commission.lines.deal')} value={adj.transactionId} onChange={(e) => setAdj({ ...adj, transactionId: e.target.value })} placeholder="–"
                options={[...new Map(s.lines.filter((l) => l.transactionId).map((l) => [l.transactionId, l.transactionNo])).entries()]
                  .map(([k, x]) => ({ value: String(k), label: x ?? String(k) }))} />
              <Button type="submit" loading={adjust.isPending}>{t('commission.statement.adjust')}</Button>
            </form>
          )}
          <StatementTaxBlock key={s.rowVersion} s={s as StatementWithTax} />
          {err && <ErrorState error={err} />}
          <div className="flex flex-wrap justify-end gap-2">
            {manage && s.status === 'DRAFT' && <Button variant="primary" loading={act.isPending}
              onClick={() => act.mutate({ id: s.id, action: 'submit', rowVersion: s.rowVersion },
                { onSuccess: () => toast.show({ tone: 'success', title: t('commission.submitted') }) })}>{t('commission.submit')}</Button>}
            {manage && (s.status === 'DRAFT' || s.status === 'SUBMITTED') && <Button variant="danger" onClick={async () => {
              const reason = (await prompt({ title: `${t('commission.statement.cancel')} · ${s.statementNo}`, label: t('commission.reasonAsk'),
                confirmLabel: t('commission.statement.cancel'), tone: 'danger' }))?.trim();
              if (reason) act.mutate({ id: s.id, action: 'cancel', rowVersion: s.rowVersion, reason });
            }}>{t('commission.statement.cancel')}</Button>}
            <Button onClick={onClose}>{t('app.close')}</Button>
          </div>
          {s.status === 'SUBMITTED' && <p className="text-caption text-ink-muted">{t('commission.statement.approveHint')}</p>}
        </div>
      )}
    </Dialog>
  );
}
