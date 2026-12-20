import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
import { filterUnits, useCommunes, useProvinces } from '../../../platform/admin-units/adminUnits';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { type AdminUnitImport, type CountCheck, exportUnits, useImport, useImportAction, useImportRows, useImports, usePreviewImport, useReleases } from '../adminUnitsApi';
import { inputCls, th } from './shared';
import { DateField } from '../../../design-system/DateInput';

/**
 * "Đơn vị hành chính" (ADR-093): the national list in force (34 tỉnh / thành phố, xã / phường / đặc khu – two tiers since 01/7/2025), where each
 * release came from, and the import of a new official file: validation and preview of every change before it is committed as new versions from
 * its effective date (nothing is deleted; old records keep their codes).
 */
export function AdminUnitsPage() {
  const { t } = useTranslation();
  const canImport = useCan('core.adminunit.import');
  const provinces = useProvinces();
  const releases = useReleases();
  const imports = useImports(canImport);
  const [province, setProvince] = useState('');
  const [q, setQ] = useState('');
  const communes = useCommunes(province);
  const [uploading, setUploading] = useState(false);
  const [openId, setOpenId] = useState<number | null>(null);
  const [exportError, setExportError] = useState<unknown>(null);
  const empty = provinces.data?.length === 0;
  return (
    <>
      <PageHeader title={t('adminUnit.title')} actions={
        <div className="flex gap-2">
          <Button onClick={() => { setExportError(null); exportUnits().catch(setExportError); }} disabled={empty}>{t('adminUnit.export')}</Button>
          {canImport && <Button variant="primary" onClick={() => setUploading(true)}>{t('adminUnit.import')}</Button>}
        </div>
      } />
      <p className="mb-3 text-sm text-ink-muted">{t('adminUnit.hint')}</p>
      {exportError !== null && <div className="mb-3"><ErrorState error={exportError} /></div>}
      {provinces.isPending ? <Loading /> : provinces.isError ? <ErrorState error={provinces.error} onRetry={() => void provinces.refetch()} /> : empty ? (
        <EmptyState>{canImport ? t('adminUnit.emptyCanImport') : t('adminUnit.noData')}</EmptyState>
      ) : (
        <div className="grid gap-4 lg:grid-cols-[22rem_1fr]">
          <Card title={t('adminUnit.provinces', { count: provinces.data.length })}>
            <ul className="flex max-h-[32rem] flex-col gap-1 overflow-y-auto text-sm">
              {provinces.data.map((p) => (
                <li key={p.code}>
                  <button type="button" onClick={() => { setProvince(p.code); setQ(''); }}
                    className={cx('w-full rounded-md px-2 py-1.5 text-left hover:bg-surface-2', province === p.code && 'bg-surface-2 font-medium')}>
                    <span className="mr-2 font-mono text-xs text-ink-muted">{p.code}</span>{p.fullName}
                  </button>
                </li>
              ))}
            </ul>
          </Card>
          <Card title={province ? provinces.data.find((p) => p.code === province)?.fullName : t('adminUnit.communes')}>
            {!province ? <EmptyState>{t('adminUnit.pickProvince')}</EmptyState> : communes.isPending ? <Loading /> : communes.isError ? (
              <ErrorState error={communes.error} />
            ) : (
              <>
                <input className={cx(inputCls, 'mb-3 w-full')} type="search" value={q} placeholder={t('adminUnit.searchCommune')}
                  aria-label={t('adminUnit.searchCommune')} onChange={(e) => setQ(e.target.value)} />
                <p className="mb-2 text-xs text-ink-muted">{t('adminUnit.communeCount', { count: communes.data.length })}</p>
                <table className="w-full text-sm">
                  <thead><tr className={th}><th>{t('adminUnit.code')}</th><th>{t('adminUnit.name')}</th><th>{t('adminUnit.type')}</th><th>{t('adminUnit.since')}</th></tr></thead>
                  <tbody>{filterUnits(communes.data, q).map((c) => (
                    <tr key={c.code} className="border-t border-line">
                      <td className="font-mono">{c.code}</td><td>{c.fullName}</td><td>{t(`adminUnit.types.${c.unitType}`)}</td><td>{formatDate(c.effectiveFrom)}</td>
                    </tr>
                  ))}</tbody>
                </table>
              </>
            )}
          </Card>
        </div>
      )}

      <Card title={t('adminUnit.releases')} className="mt-4">
        {releases.isPending ? <Loading /> : releases.isError ? <ErrorState error={releases.error} /> : releases.data.length === 0 ? (
          <EmptyState>{t('adminUnit.noReleases')}</EmptyState>
        ) : (
          <table className="w-full text-sm">
            <thead><tr className={th}><th>{t('adminUnit.effectiveFrom')}</th><th>{t('adminUnit.sourceDocument')}</th><th className="text-right">{t('adminUnit.counts')}</th>
              <th>{t('adminUnit.loadedVia')}</th><th>{t('adminUnit.provenance')}</th></tr></thead>
            <tbody>{releases.data.map((r) => (
              <tr key={r.id} className="border-t border-line align-top">
                <td>{formatDate(r.effectiveFrom)}</td>
                <td>{r.sourceDocument}{r.note && <div className="text-xs text-ink-muted">{r.note}</div>}</td>
                <td className="text-right tabular-nums">{r.provinceCount} / {r.communeCount}<div className="text-xs text-ink-muted">{t('adminUnit.changed', { count: r.changedUnitCount })}</div>
                  {r.countCheck && <div className={r.countCheck.passed ? 'text-xs text-success' : 'text-xs text-danger'}>{t(r.countCheck.passed ? 'adminUnit.countCheck.passed' : 'adminUnit.countCheck.failed')}</div>}</td>
                <td>{t(`adminUnit.via.${r.loadedVia}`)}</td>
                <td className="break-all text-xs text-ink-muted">{r.sourceUrl}{r.sourceCommit && <div className="font-mono">{r.sourceCommit}</div>}</td>
              </tr>
            ))}</tbody>
          </table>
        )}
      </Card>

      {canImport && (
        <Card title={t('adminUnit.imports')} className="mt-4">
          {imports.isPending ? <Loading /> : imports.isError ? <ErrorState error={imports.error} /> : imports.data.length === 0 ? (
            <EmptyState>{t('adminUnit.noImports')}</EmptyState>
          ) : (
            <table className="w-full text-sm">
              <thead><tr className={th}><th>{t('adminUnit.file')}</th><th>{t('adminUnit.effectiveFrom')}</th><th>{t('adminUnit.sourceDocument')}</th>
                <th>{t('adminUnit.status')}</th><th className="text-right">{t('adminUnit.summary')}</th><th /></tr></thead>
              <tbody>{imports.data.map((i) => (
                <tr key={i.id} className="border-t border-line">
                  <td>{i.fileName}</td><td>{formatDate(i.effectiveFrom)}</td><td>{i.sourceDocument}</td><td>{t(`adminUnit.importStatus.${i.status}`)}</td>
                  <td className="text-right text-xs"><Summary i={i} /></td>
                  <td className="text-right"><Button onClick={() => setOpenId(i.id)}>{t('adminUnit.open')}</Button></td>
                </tr>
              ))}</tbody>
            </table>
          )}
        </Card>
      )}
      {uploading && <UploadDialog onClose={() => setUploading(false)} onPreviewed={(id) => { setUploading(false); setOpenId(id); }} />}
      {openId !== null && <ImportDialog id={openId} onClose={() => setOpenId(null)} />}
    </>
  );
}

function Summary({ i }: { i: AdminUnitImport }) {
  const { t } = useTranslation();
  return i.errorCount > 0 ? <span className="text-danger">{t('adminUnit.errorCount', { count: i.errorCount })}</span>
    : <>{t('adminUnit.diff', { added: i.addedCount, changed: i.changedCount, closed: i.closedCount, unchanged: i.unchangedCount })}</>;
}

function UploadDialog({ onClose, onPreviewed }: { onClose: () => void; onPreviewed: (id: number) => void }) {
  const { t } = useTranslation();
  const m = usePreviewImport();
  const [file, setFile] = useState<File | null>(null);
  const [f, setF] = useState({ sourceDocument: '', effectiveFrom: '', expectedProvinceCount: '34', expectedCommuneCount: '', note: '' });
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  const invalid = !file || !f.sourceDocument.trim() || !f.effectiveFrom || !f.expectedProvinceCount.trim();
  return (
    <Dialog open title={t('adminUnit.import')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        if (!file || invalid) return;
        m.mutate({ file, ...f }, { onSuccess: (r) => onPreviewed(r.id) });
      }}>
        <p className="text-sm text-ink-muted">{t('adminUnit.importHint')}</p>
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('adminUnit.file')}
          <input type="file" accept=".csv,.xlsx" required onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        </label>
        <Field label={t('adminUnit.sourceDocument')} required maxLength={200} placeholder="19/2025/QĐ-TTg" value={f.sourceDocument} onChange={set('sourceDocument')} />
        <div className="grid gap-3 sm:grid-cols-3">
          <DateField label={t('adminUnit.effectiveFrom')} required value={f.effectiveFrom} onChange={set('effectiveFrom')} />
          <Field label={t('adminUnit.expectedProvinces')} type="number" min="1" required value={f.expectedProvinceCount} onChange={set('expectedProvinceCount')} />
          <Field label={t('adminUnit.expectedCommunes')} type="number" min="1" value={f.expectedCommuneCount} onChange={set('expectedCommuneCount')} />
        </div>
        <Field label={t('adminUnit.note')} maxLength={2000} value={f.note} onChange={set('note')} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={invalid}>{t('adminUnit.preview')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

const KINDS = ['', 'ADDED', 'CHANGED', 'CLOSED', 'UNCHANGED'] as const;

/** ADR-094 (BQ-204): the count checks of the file – totals against the decision, by type against the list in force. */
function CountChecks({ c }: { c: CountCheck }) {
  const { t } = useTranslation();
  const ok = (v: boolean | null) => v === null ? '—' : v ? '✓' : '✗';
  return (
    <div className="text-xs">
      <p className={c.passed ? 'font-medium text-success' : 'font-medium text-danger'}>{t(c.passed ? 'adminUnit.countCheck.passed' : 'adminUnit.countCheck.failed')}</p>
      <p>{t('adminUnit.countCheck.provinces', { count: c.provinceCount, expected: c.expectedProvinceCount, current: c.currentProvinceCount })} {ok(c.provinceCountOk)}</p>
      <p>{t('adminUnit.countCheck.communes', { count: c.communeCount, expected: c.expectedCommuneCount ?? '—', current: c.currentCommuneCount })} {ok(c.communeCountOk)}</p>
      <table className="mt-1">
        <thead><tr className="text-left text-ink-muted"><th className="pr-3">{t('adminUnit.countCheck.type')}</th><th className="pr-3 text-right">{t('adminUnit.countCheck.inFile')}</th>
          <th className="text-right">{t('adminUnit.countCheck.inForce')}</th></tr></thead>
        <tbody>{c.byType.map((x) => (
          <tr key={x.unitType}><td className="pr-3">{x.unitType}</td><td className="pr-3 text-right tabular-nums">{x.count}</td>
            <td className="text-right tabular-nums">{x.currentCount}</td></tr>
        ))}</tbody>
      </table>
    </div>
  );
}

function ImportDialog({ id, onClose }: { id: number; onClose: () => void }) {
  const { t } = useTranslation();
  const imp = useImport(id);
  const [kind, setKind] = useState<string>('');
  const [page, setPage] = useState(1);
  const rows = useImportRows(id, kind, page);
  const act = useImportAction();
  const i = imp.data;
  return (
    <Dialog open size="wide" title={t('adminUnit.previewTitle')} onClose={onClose}>
      {imp.isPending ? <Loading /> : imp.isError ? <ErrorState error={imp.error} /> : i && (
        <div className="flex flex-col gap-3 text-sm">
          <dl className="grid grid-cols-2 gap-x-3 gap-y-1 sm:grid-cols-4">
            <dt className="text-ink-muted">{t('adminUnit.file')}</dt><dd className="break-all">{i.fileName}</dd>
            <dt className="text-ink-muted">{t('adminUnit.status')}</dt><dd>{t(`adminUnit.importStatus.${i.status}`)}</dd>
            <dt className="text-ink-muted">{t('adminUnit.sourceDocument')}</dt><dd>{i.sourceDocument}</dd>
            <dt className="text-ink-muted">{t('adminUnit.effectiveFrom')}</dt><dd>{formatDate(i.effectiveFrom)}</dd>
            <dt className="text-ink-muted">{t('adminUnit.counts')}</dt>
            <dd>{i.provinceCount} / {i.communeCount} ({t('adminUnit.expected', { provinces: i.expectedProvinceCount, communes: i.expectedCommuneCount ?? '—' })})</dd>
            <dt className="text-ink-muted">{t('adminUnit.summary')}</dt><dd><Summary i={i} /></dd>
            <dt className="text-ink-muted">SHA-256</dt><dd className="col-span-3 break-all font-mono text-xs">{i.fileSha256}</dd>
          </dl>
          {i.countCheck && <CountChecks c={i.countCheck} />}
          {i.errorCount > 0 ? (
            <div>
              <p className="mb-2 font-medium text-danger">{t('adminUnit.errorsTitle', { count: i.errorCount })}</p>
              <ul className="max-h-72 overflow-y-auto text-xs">
                {i.errors?.map((e, n) => <li key={n}>{e.line > 0 ? t('adminUnit.line', { line: e.line }) : t('adminUnit.wholeFile')}: {e.message} <span className="font-mono text-ink-muted">{e.code}</span></li>)}
              </ul>
            </div>
          ) : (
            <div>
              <div className="mb-2 flex gap-2">
                <select className={inputCls} aria-label={t('adminUnit.changeKind')} value={kind} onChange={(e) => { setKind(e.target.value); setPage(1); }}>
                  {KINDS.map((k) => <option key={k} value={k}>{t(`adminUnit.kinds.${k || 'ALL_CHANGES'}`)}</option>)}
                </select>
                {rows.data && rows.data.total > rows.data.pageSize && (
                  <>
                    <Button disabled={page === 1} onClick={() => setPage(page - 1)}>‹</Button>
                    <span className="self-center text-xs">{t('adminUnit.page', { page, pages: Math.ceil(rows.data.total / rows.data.pageSize) })}</span>
                    <Button disabled={page * rows.data.pageSize >= rows.data.total} onClick={() => setPage(page + 1)}>›</Button>
                  </>
                )}
              </div>
              {rows.isPending ? <Loading /> : rows.isError ? <ErrorState error={rows.error} /> : rows.data.items.length === 0 ? <EmptyState>{t('adminUnit.noChanges')}</EmptyState> : (
                <table className="w-full text-xs">
                  <thead><tr className={th}><th>{t('adminUnit.kind')}</th><th>{t('adminUnit.code')}</th><th>{t('adminUnit.name')}</th><th>{t('adminUnit.type')}</th>
                    <th>{t('adminUnit.parent')}</th><th>{t('adminUnit.before')}</th></tr></thead>
                  <tbody>{rows.data.items.map((r) => (
                    <tr key={`${r.unitLevel}-${r.unitCode}`} className="border-t border-line">
                      <td>{t(`adminUnit.kinds.${r.changeKind}`)}</td><td className="font-mono">{r.unitCode}</td><td>{r.fullName}</td>
                      <td>{t(`adminUnit.types.${r.unitType}`)}</td><td className="font-mono">{r.parentCode ?? '—'}</td>
                      <td className="text-ink-muted">{[r.previousFullName, r.previousUnitType && t(`adminUnit.types.${r.previousUnitType}`), r.previousParentCode].filter(Boolean).join(' · ')}</td>
                    </tr>
                  ))}</tbody>
                </table>
              )}
            </div>
          )}
          {act.isError && <ErrorState error={act.error} />}
          {i.status === 'PREVIEWED' && (
            <div className="flex justify-end gap-2">
              <Button loading={act.isPending} onClick={() => act.mutate({ id, action: 'discard' })}>{t('adminUnit.discard')}</Button>
              {i.errorCount === 0 && (
                <Button variant="primary" loading={act.isPending} onClick={() => {
                  if (window.confirm(t('adminUnit.commitAsk', { date: formatDate(i.effectiveFrom) }))) act.mutate({ id, action: 'commit' });
                }}>{t('adminUnit.commit')}</Button>
              )}
            </div>
          )}
        </div>
      )}
    </Dialog>
  );
}
