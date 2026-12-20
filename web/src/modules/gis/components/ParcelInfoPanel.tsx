import { ExternalLink, FileText, Sparkles } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { cx, ErrorState, Loading } from '../../../design-system';
import { AiAskButtons } from '../../../domain-ui/AiContextActions';
import { useAiContext } from '../../../platform/ai-context/aiContextStore';
import { formatDate, formatDateTime, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  openGisDocument, PARCEL_ENTITY, useGisDocument, useGisParcel, useGisProject, useParcelCases, useParcelHistory, useProjectLegalDocuments, type GisParcel,
} from '../data/parcelApi';
import { formatAreaM2 } from '../geo/measure';

/** The twelve sections of the parcel information panel, in display order (labels gis.parcel.sections.<key>). */
export const PARCEL_SECTIONS = ['info', 'area', 'location', 'landUse', 'owner', 'legal', 'planning', 'projects', 'transactions', 'history', 'documents',
  'ai'] as const;

const tone: Record<string, string> = { UNVERIFIED: 'bg-warning-soft text-warning-fg', VERIFIED: 'bg-success-soft text-success-fg', DISPUTED: 'bg-danger-soft text-danger-fg' };

/**
 * Parcel information panel (ADR-110). Every section is filled from an existing read endpoint when one exists and the user may read it;
 * otherwise it says "chưa có dữ liệu" with the reason (no API, no permission, nothing recorded). Opened from the map or from a parcel search –
 * it works without geometry.
 */
export function ParcelInfoPanel({ parcelId, hasGeometry = false }: { parcelId: number; hasGeometry?: boolean }) {
  const { t } = useTranslation();
  const q = useGisParcel(parcelId);
  const canView = useCan('land.parcel.view');
  useAiContext(q.data ? { type: PARCEL_ENTITY, id: q.data.id, label: q.data.parcelCode } : null);
  if (!canView) return <p className="p-4 text-sm text-ink-muted">{t('gis.parcel.noPermission')}</p>;
  if (q.isPending) return <Loading />;
  if (q.isError) return <div className="p-3"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>;
  const p = q.data;
  return (
    <article aria-label={t('gis.parcel.title', { code: p.parcelCode })} className="flex flex-col text-sm">
      <header className="border-b border-line px-4 py-3">
        <p className="font-mono text-xs text-ink-muted">{p.parcelCode}</p>
        <h3 className="text-base font-semibold">{p.parcelName}</h3>
        <span className={cx('mt-1 inline-block rounded px-1.5 py-0.5 text-xs font-medium', tone[p.legalStatus] ?? 'bg-surface-2')}>{t(`land.status.${p.legalStatus}`, { defaultValue: p.legalStatus })}</span>
        <Link className="ml-2 text-xs text-primary underline" to="/app/land/parcels">{t('gis.parcel.openRegister')}</Link>
      </header>
      <Section id="info"><InfoSection p={p} /></Section>
      <Section id="area"><AreaSection p={p} hasGeometry={hasGeometry} /></Section>
      <Section id="location"><LocationSection p={p} hasGeometry={hasGeometry} /></Section>
      <Section id="landUse">
        <Rows rows={[[t('gis.parcel.landUsePurpose'), <span className="font-mono">{p.landUsePurpose}</span>], [t('gis.parcel.useTerm'), p.useTerm]]} />
        <Source>{t('gis.parcel.sourceRegister')}</Source>
      </Section>
      <Section id="owner"><NoData reason={t('gis.parcel.reasons.owner')} /></Section>
      <Section id="legal"><LegalSection p={p} /></Section>
      <Section id="planning"><NoData reason={t('gis.parcel.reasons.planning')} /></Section>
      <Section id="projects"><ProjectsSection p={p} /></Section>
      <Section id="transactions"><NoData reason={t('gis.parcel.reasons.transactions')} /></Section>
      <Section id="history"><HistorySection p={p} /></Section>
      <Section id="documents"><DocumentsSection p={p} /></Section>
      <Section id="ai">
        <p className="mb-2 flex items-start gap-1.5 rounded-md bg-ai-soft p-2 text-xs text-ink">
          <Sparkles className="mt-0.5 h-3.5 w-3.5 shrink-0 text-ai" aria-hidden />{t('gis.parcel.aiNote')}
        </p>
        <AiAskButtons compact entity={{ type: PARCEL_ENTITY, id: p.id, label: p.parcelCode }} />
        <AiUnavailable />
      </Section>
    </article>
  );
}

function AiUnavailable() {
  const { t } = useTranslation();
  const can = useCan('ai.assistant.use');
  return can ? null : <NoData reason={t('gis.parcel.reasons.aiPermission')} />;
}

function Section({ id, children }: { id: (typeof PARCEL_SECTIONS)[number]; children: ReactNode }) {
  const { t } = useTranslation();
  return (
    <section aria-labelledby={`gis-parcel-${id}`} className="border-b border-line px-4 py-3" data-section={id}>
      <h4 id={`gis-parcel-${id}`} className="mb-1.5 text-xs font-semibold uppercase tracking-wide text-ink-muted">{t(`gis.parcel.sections.${id}`)}</h4>
      {children}
    </section>
  );
}

function Rows({ rows }: { rows: [string, ReactNode][] }) {
  return (
    <dl className="grid grid-cols-[minmax(7rem,auto)_1fr] gap-x-3 gap-y-1">
      {rows.map(([k, v]) => (
        <div key={k} className="contents">
          <dt className="text-ink-muted">{k}</dt>
          <dd className="min-w-0 break-words">{v === null || v === undefined || v === '' ? '—' : v}</dd>
        </div>
      ))}
    </dl>
  );
}

/** Where the values come from (source data, never inferred). */
const Source = ({ children }: { children: ReactNode }) => <p className="mt-1.5 text-xs text-ink-subtle">{children}</p>;

export function NoData({ reason }: { reason: string }) {
  const { t } = useTranslation();
  return <p className="text-ink-muted" data-nodata><span className="font-medium">{t('gis.parcel.noData')}</span> – {reason}</p>;
}

function InfoSection({ p }: { p: GisParcel }) {
  const { t } = useTranslation();
  return (
    <>
      <Rows rows={[
        [t('gis.parcel.code'), <span className="font-mono">{p.parcelCode}</span>], [t('gis.parcel.name'), p.parcelName],
        [t('gis.parcel.certificateNo'), p.certificateNo], [t('gis.parcel.legalStatus'), t(`land.status.${p.legalStatus}`, { defaultValue: p.legalStatus })],
        [t('gis.parcel.verifiedAt'), p.verifiedAt ? formatDateTime(p.verifiedAt) : null], [t('gis.parcel.statusReason'), p.statusReason], [t('gis.parcel.note'), p.note],
      ]} />
      <Source>{t('gis.parcel.sourceRegister')}</Source>
    </>
  );
}

function AreaSection({ p, hasGeometry }: { p: GisParcel; hasGeometry: boolean }) {
  const { t } = useTranslation();
  return (
    <>
      <Rows rows={[
        [t('gis.parcel.recordedArea'), <span className="tabular-nums">{formatNumber(p.areaM2)} m² ({formatAreaM2(p.areaM2)})</span>],
        [t('gis.parcel.geometricArea'), hasGeometry ? t('gis.parcel.geometricAreaHint') : t('gis.parcel.reasons.noGeometryShort')],
      ]} />
      <Source>{t('gis.parcel.areaSource')}</Source>
    </>
  );
}

function LocationSection({ p, hasGeometry }: { p: GisParcel; hasGeometry: boolean }) {
  const { t } = useTranslation();
  return (
    <>
      <Rows rows={[
        [t('gis.parcel.mapSheet'), p.mapSheetNo], [t('gis.parcel.parcelNo'), p.parcelNo], [t('gis.parcel.address'), p.address], [t('gis.parcel.ward'), p.ward],
        ...(p.district ? [[t('gis.parcel.oldDistrict'), p.district] as [string, ReactNode]] : []), [t('gis.parcel.province'), p.province],
      ]} />
      {!hasGeometry && <div className="mt-2"><NoData reason={t('gis.parcel.reasons.noGeometry')} /></div>}
    </>
  );
}

function LegalSection({ p }: { p: GisParcel }) {
  const { t } = useTranslation();
  const { can, query } = useProjectLegalDocuments(p.projectId);
  if (p.projectId === null) return <NoData reason={t('gis.parcel.reasons.noProject')} />;
  if (!can) return <NoData reason={t('gis.parcel.reasons.permission', { perm: 'lgl.document.view' })} />;
  if (query.isPending) return <Loading />;
  if (query.isError) return <ErrorState error={query.error} />;
  if (query.data.items.length === 0) return <NoData reason={t('gis.parcel.reasons.noLegalDocs')} />;
  return (
    <>
      <ul className="flex flex-col gap-1">
        {query.data.items.map((d) => (
          <li key={d.id} className="flex flex-wrap items-baseline justify-between gap-x-2">
            <span>{d.typeName} <span className="font-mono">{d.masked ? '•••' : d.documentNo}</span></span>
            <span className="text-xs text-ink-muted">{formatDate(d.issuedDate)}{d.isExpired ? ` · ${t('gis.parcel.expired')}` : ''}</span>
          </li>
        ))}
      </ul>
      {query.data.total > query.data.items.length && <p className="text-xs text-ink-muted">{t('gis.parcel.more', { count: query.data.total - query.data.items.length })}</p>}
      <Source>{t('gis.parcel.legalSource')} <Link className="text-primary underline" to="/app/legal-documents">{t('gis.parcel.openLegal')}</Link></Source>
    </>
  );
}

function ProjectsSection({ p }: { p: GisParcel }) {
  const { t } = useTranslation();
  const { can, query } = useGisProject(p.projectId);
  const cases = useParcelCases(p.id);
  return (
    <div className="flex flex-col gap-2">
      {p.projectId === null ? <NoData reason={t('gis.parcel.reasons.noProject')} />
        : !can ? <NoData reason={t('gis.parcel.reasons.permission', { perm: 'prj.project.view' })} />
          : query.isPending ? <Loading /> : query.isError ? <ErrorState error={query.error} /> : (
            <Link className="text-primary underline" to={`/app/projects/${query.data.id}`}>
              <span className="font-mono">{query.data.projectCode}</span> – {query.data.projectName}
            </Link>
          )}
      <div>
        <p className="text-xs font-medium text-ink-muted">{t('gis.parcel.cases')}</p>
        {!cases.can ? <NoData reason={t('gis.parcel.reasons.permission', { perm: 'ivm.case.view' })} />
          : cases.query.isPending ? <Loading /> : cases.query.isError ? <ErrorState error={cases.query.error} />
            : cases.query.data.length === 0 ? <NoData reason={t('gis.parcel.reasons.noCases')} /> : (
              <ul>{cases.query.data.map((c) => (
                <li key={c.id}><Link className="text-primary underline" to={`/app/ivm/cases/${c.id}/analytics`}>{c.caseNo}</Link> {c.title}
                  <span className="ml-1 text-xs text-ink-muted">({t(`ivm.status.${c.status}`, { defaultValue: c.status })})</span></li>
              ))}</ul>
            )}
      </div>
    </div>
  );
}

function HistorySection({ p }: { p: GisParcel }) {
  const { t } = useTranslation();
  const { can, query } = useParcelHistory(p.id);
  if (!can) return <NoData reason={t('gis.parcel.reasons.permission', { perm: 'core.audit.view' })} />;
  if (query.isPending) return <Loading />;
  if (query.isError) return <ErrorState error={query.error} />;
  if (query.data.items.length === 0) return <NoData reason={t('gis.parcel.reasons.noHistory')} />;
  return (
    <>
      <ol className="flex flex-col gap-1">
        {query.data.items.map((h) => (
          <li key={h.id} className="flex justify-between gap-2">
            <span>{t(`gis.parcel.actions.${h.action}`, { defaultValue: h.action })} · {h.userFullName ?? h.userName ?? '—'}</span>
            <span className="text-xs tabular-nums text-ink-muted">{formatDateTime(h.createdAt)}</span>
          </li>
        ))}
      </ol>
      <Source>{t('gis.parcel.historySource')}</Source>
    </>
  );
}

function DocumentsSection({ p }: { p: GisParcel }) {
  const { t } = useTranslation();
  const { can, query } = useGisDocument(p.certificateDocumentId);
  const [error, setError] = useState<unknown>(null);
  if (p.certificateDocumentId === null) return <NoData reason={t('gis.parcel.reasons.noDocument')} />;
  if (!can) return <NoData reason={t('gis.parcel.reasons.permission', { perm: 'doc.document.view' })} />;
  if (query.isPending) return <Loading />;
  if (query.isError) return <ErrorState error={query.error} />;
  return (
    <>
      <button type="button" className="inline-flex items-center gap-1.5 text-left text-primary underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
        onClick={() => { setError(null); openGisDocument(query.data.id).catch(setError); }}>
        <FileText className="h-4 w-4" aria-hidden />{query.data.title}<ExternalLink className="h-3 w-3" aria-hidden />
      </button>
      <Source>{t('gis.parcel.documentSource')}</Source>
      {error !== null && <ErrorState error={error} />}
    </>
  );
}
