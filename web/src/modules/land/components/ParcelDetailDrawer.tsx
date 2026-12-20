import { ExternalLink, FileText, MapPinned, Sparkles } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, cx, Drawer, ErrorState, focusRing, Loading } from '../../../design-system';
import { AiAskButtons } from '../../../domain-ui/AiContextActions';
import { formatDateTime, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import type { Parcel } from '../api';
import { mapLinkFor, openDocument, PARCEL_ENTITY, useCaseLinks, useCertificateDocument, useParcelHistory, type ProjectRef } from '../detailApi';
import { toHectares } from '../landBank';
import { ParcelStatusBadge } from './badges';
import { DetailRows, DetailSection, NoData, SourceNote } from './DetailSection';

/** Sections of the parcel quick view, in display order – the same order as the GIS parcel information panel where data exists. */
export const DETAIL_SECTIONS = ['info', 'area', 'location', 'landUse', 'legal', 'projects', 'history', 'documents', 'ai'] as const;

/**
 * Quick view of one parcel beside the register (Drawer): stored data from the list row, its history from the activity log, its certificate document
 * and investment cases – each only when the user may read it, otherwise the reason. Actions: open on the map, edit, verify / dispute (unchanged rules).
 */
export function ParcelDetailDrawer({ parcel: p, project, canManage, actions, busy, onAction, onEdit, onClose }: {
  parcel: Parcel; project: ProjectRef | undefined; canManage: boolean;
  actions: ('verify' | 'dispute')[]; busy: boolean; onAction: (a: 'verify' | 'dispute') => void; onEdit: () => void; onClose: () => void;
}) {
  const { t } = useTranslation();
  const S = (id: (typeof DETAIL_SECTIONS)[number]) => t(`land.detail.sections.${id}`);
  return (
    <Drawer open size="lg" title={t('land.detail.title', { code: p.parcelCode })} description={p.parcelName} onClose={onClose}
      footer={(
        <>
          <Link to={mapLinkFor(p.parcelCode)} className={cx('mr-auto inline-flex items-center gap-1.5 rounded-md px-2 py-1.5 text-sm font-medium text-primary hover:bg-primary-soft', focusRing)}>
            <MapPinned className="h-4 w-4" aria-hidden />{t('land.detail.viewOnMap')}
          </Link>
          {canManage && <Button onClick={onEdit}>{t('bizGaps.edit')}</Button>}
          {actions.map((a) => (
            <Button key={a} variant={a === 'verify' ? 'primary' : 'secondary'} loading={busy} onClick={() => onAction(a)}>{t(`land.act.${a}`)}</Button>
          ))}
        </>
      )}>
      <div className="flex flex-wrap items-center gap-2 pb-2">
        <span className="num font-mono text-caption text-ink-muted">{p.parcelCode}</span>
        <ParcelStatusBadge status={p.legalStatus} />
      </div>
      <DetailSection id="info" title={S('info')}>
        <DetailRows rows={[
          [t('land.parcelCode'), <span className="font-mono">{p.parcelCode}</span>], [t('land.parcelName'), p.parcelName],
          [t('land.certificateNo'), p.certificateNo], [t('bizGaps.parcel.note'), p.note],
        ]} />
        <SourceNote>{t('land.detail.sourceRegister')}</SourceNote>
      </DetailSection>
      <DetailSection id="area" title={S('area')}>
        <DetailRows rows={[[t('land.detail.recordedArea'),
          <span className="num">{formatNumber(p.areaM2)} m² <span className="text-ink-muted">({t('land.bank.hectares', { n: formatNumber(toHectares(p.areaM2)) })})</span></span>]]} />
        <SourceNote>{t('land.detail.areaSource')}</SourceNote>
      </DetailSection>
      <DetailSection id="location" title={S('location')}>
        <DetailRows rows={[
          [t('land.mapSheetNo'), p.mapSheetNo && <span className="num">{p.mapSheetNo}</span>], [t('land.parcelNo'), p.parcelNo && <span className="num">{p.parcelNo}</span>],
          [t('bizGaps.parcel.address'), p.address], [t('land.detail.ward'), p.ward],
          ...(p.district ? [[t('land.detail.oldDistrict'), p.district] as [string, string]] : []), [t('land.detail.province'), p.province],
        ]} />
        {p.addressCodeStatus === 'INVALID' && <p className="mt-1 text-caption text-danger-fg">{t(`adminUnit.problems.${p.addressCodeProblem ?? 'PROVINCE_UNKNOWN'}`)}</p>}
        <SourceNote>{t('land.detail.noGeometry')}</SourceNote>
      </DetailSection>
      <DetailSection id="landUse" title={S('landUse')}>
        <DetailRows rows={[[t('land.landUsePurpose'), <span className="font-mono">{p.landUsePurpose}</span>], [t('land.useTerm'), p.useTerm]]} />
      </DetailSection>
      <DetailSection id="legal" title={S('legal')}>
        <DetailRows rows={[
          [t('land.legalStatus'), <ParcelStatusBadge status={p.legalStatus} />],
          [t('land.detail.verifiedAt'), p.verifiedAt ? <span className="num">{formatDateTime(p.verifiedAt)}</span> : null],
          [t('land.detail.statusReason'), p.statusReason],
        ]} />
        <SourceNote>{t('land.note')}</SourceNote>
      </DetailSection>
      <DetailSection id="projects" title={S('projects')}><ProjectsPart p={p} project={project} /></DetailSection>
      <DetailSection id="history" title={S('history')}><HistoryPart id={p.id} /></DetailSection>
      <DetailSection id="documents" title={S('documents')}><DocumentPart id={p.certificateDocumentId} /></DetailSection>
      <DetailSection id="ai" title={S('ai')}>
        <p className="mb-2 flex items-start gap-1.5 rounded-md bg-ai-soft p-2 text-caption text-ink">
          <Sparkles className="mt-0.5 h-3.5 w-3.5 shrink-0 text-ai" aria-hidden />{t('land.detail.aiNote')}
        </p>
        <AiAskButtons compact entity={{ type: PARCEL_ENTITY, id: p.id, label: p.parcelCode }} />
      </DetailSection>
    </Drawer>
  );
}

function ProjectsPart({ p, project }: { p: Parcel; project: ProjectRef | undefined }) {
  const { t } = useTranslation();
  const canProject = useCan('prj.project.view');
  const { can, query } = useCaseLinks();
  const cases = (query.data ?? []).filter((c) => c.parcels.some((x) => x.parcelId === p.id));
  return (
    <div className="flex flex-col gap-2 text-sm">
      {p.projectId === null ? <NoData reason={t('land.detail.reasons.noProject')} />
        : project ? <Link className="text-primary underline" to={`/app/projects/${project.id}`}><span className="font-mono">{project.projectCode}</span> – {project.projectName}</Link>
          : <p>{t('land.detail.projectId', { id: p.projectId })}{!canProject && <span className="text-ink-muted"> · {t('land.detail.reasons.permission', { perm: 'prj.project.view' })}</span>}</p>}
      <div>
        <p className="text-caption font-medium text-ink-muted">{t('land.detail.cases')}</p>
        {!can ? <NoData reason={t('land.detail.reasons.permission', { perm: 'ivm.case.view' })} />
          : query.isPending ? <Loading /> : query.isError ? <ErrorState error={query.error} />
            : cases.length === 0 ? <NoData reason={t('land.detail.reasons.noCases')} /> : (
              <ul className="flex flex-col gap-0.5">{cases.map((c) => (
                <li key={c.id}><Link className="font-mono text-primary underline" to={`/app/ivm/cases/${c.id}/analytics`}>{c.caseNo}</Link> {c.title}
                  <span className="ml-1 text-caption text-ink-muted">({t(`ivm.status.${c.status}`, { defaultValue: c.status })})</span></li>
              ))}</ul>
            )}
      </div>
    </div>
  );
}

function HistoryPart({ id }: { id: number }) {
  const { t } = useTranslation();
  const { can, query } = useParcelHistory(id);
  if (!can) return <NoData reason={t('land.detail.reasons.permission', { perm: 'core.audit.view' })} />;
  if (query.isPending) return <Loading />;
  if (query.isError) return <ErrorState error={query.error} />;
  if (query.data.items.length === 0) return <NoData reason={t('land.detail.reasons.noHistory')} />;
  return (
    <>
      <ol className="flex flex-col gap-1 text-sm">
        {query.data.items.map((h) => (
          <li key={h.id} className="flex justify-between gap-2">
            <span>{t(`land.detail.actions.${h.action}`, { defaultValue: h.action })} · {h.userFullName ?? h.userName ?? '—'}</span>
            <span className="num shrink-0 text-caption text-ink-muted">{formatDateTime(h.createdAt)}</span>
          </li>
        ))}
      </ol>
      <SourceNote>{t('land.detail.historySource')}</SourceNote>
    </>
  );
}

function DocumentPart({ id }: { id: number | null }) {
  const { t } = useTranslation();
  const { can, query } = useCertificateDocument(id);
  const [error, setError] = useState<unknown>(null);
  if (id === null) return <NoData reason={t('land.detail.reasons.noDocument')} />;
  if (!can) return <NoData reason={t('land.detail.reasons.permission', { perm: 'doc.document.view' })} />;
  if (query.isPending) return <Loading />;
  if (query.isError) return <ErrorState error={query.error} />;
  return (
    <>
      <button type="button" className={cx('inline-flex items-center gap-1.5 rounded-sm text-left text-sm text-primary underline', focusRing)}
        onClick={() => { setError(null); openDocument(query.data.id).catch(setError); }}>
        <FileText className="h-4 w-4" aria-hidden />{query.data.title}<ExternalLink className="h-3 w-3" aria-hidden />
      </button>
      <SourceNote>{t('land.detail.documentSource')}</SourceNote>
      {error !== null && <ErrorState error={error} />}
    </>
  );
}

/** Verified date for the list column ("—" while unverified). */
export const verifiedOn = (p: Parcel) => (p.legalStatus === 'VERIFIED' && p.verifiedAt ? formatDateTime(p.verifiedAt).slice(0, 10) : null);
