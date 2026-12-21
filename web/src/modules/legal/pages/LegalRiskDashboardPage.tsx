import { ShieldAlert } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Badge, Card, DataTable, EmptyState, ErrorState, Loading, PageHeader, Select, type DataColumn } from '../../../design-system';
import { useLegalRiskDashboard, useProjectOptions, type LegalRiskItem, type ProjectLegalRisk } from '../api';

const TONE = { H: 'danger', M: 'warning', L: 'info', OK: 'success' } as const;
const WINDOWS = [30, 60, 90, 180] as const;

/**
 * ADR-115 Legal Risk Dashboard: computed by the server (LegalRiskService) – documents expiring/lapsed/revoked, sales gates open above what the
 * dossier supports today, pending gate decisions, unverified drafts. Read-only: it never closes a gate or changes a document.
 */
export function LegalRiskDashboardPage() {
  const { t } = useTranslation();
  const [projectId, setProjectId] = useState<number | null>(null);
  const [withinDays, setWithinDays] = useState<number>(30);
  const projects = useProjectOptions();
  const q = useLegalRiskDashboard(projectId, withinDays);

  const projectColumns: DataColumn<ProjectLegalRisk>[] = [
    { key: 'project', header: t('legal.risk.project'), cell: (p) => `${p.projectCode ?? p.projectId} · ${p.projectName ?? ''}` },
    { key: 'level', header: t('legal.risk.riskLevel'), cell: (p) => <Badge tone={TONE[p.riskLevel]}>{t(`legal.risk.levels.${p.riskLevel}`)}</Badge> },
    { key: 'verified', header: t('legal.risk.verified'), numeric: true, cell: (p) => p.verified },
    { key: 'draft', header: t('legal.risk.draft'), numeric: true, cell: (p) => p.draft },
    { key: 'expiring', header: t('legal.risk.expiringSoon'), numeric: true, cell: (p) => p.expiringSoon },
    { key: 'lapsed', header: t('legal.risk.lapsed'), numeric: true, cell: (p) => p.lapsed },
    { key: 'revoked', header: t('legal.risk.revoked'), numeric: true, cell: (p) => p.revoked },
    { key: 'open', header: t('legal.risk.gatesOpen'), numeric: true, cell: (p) => p.gatesOpen },
    { key: 'above', header: t('legal.risk.gatesAbove'), numeric: true, cell: (p) => p.gatesAboveDossier },
    { key: 'pending', header: t('legal.risk.pending'), numeric: true, cell: (p) => p.pendingDecisions },
  ];
  const itemColumns: DataColumn<LegalRiskItem>[] = [
    { key: 'severity', header: t('legal.risk.severity'), cell: (i) => <Badge tone={TONE[i.severity]}>{t(`legal.risk.levels.${i.severity}`)}</Badge> },
    { key: 'code', header: t('legal.risk.code'), cell: (i) => t(`legal.risk.codes.${i.code}`, { defaultValue: i.code }) },
    { key: 'message', header: t('legal.risk.message'), cell: (i) => (
      i.subdivisionId
        ? <Link className="text-primary underline-offset-2 hover:underline" to={`/app/sales-gate?projectId=${i.projectId}&subdivisionId=${i.subdivisionId}`}>{i.message}</Link>
        : i.message
    ) },
  ];

  return (
    <>
      <PageHeader title={t('legal.risk.title')} description={t('legal.risk.intro')}
        toolbar={(
          <>
            <Select label={t('legal.chooseProject')} hideLabel className="w-full sm:w-72" value={projectId === null ? '' : String(projectId)}
              onChange={(e) => setProjectId(e.target.value ? Number(e.target.value) : null)}
              options={[{ value: '', label: t('legal.chooseProject') },
                ...(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} · ${p.projectName}` }))]} />
            <Select label={t('legal.risk.withinDays')} className="w-full sm:w-48" value={String(withinDays)} onChange={(e) => setWithinDays(Number(e.target.value))}
              options={WINDOWS.map((d) => ({ value: String(d), label: t('legal.risk.days', { count: d }) }))} />
          </>
        )} />
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : (
        <div className="flex flex-col gap-4">
          <div className="grid gap-3 sm:grid-cols-3">
            {([['high', q.data.high, 'danger'], ['medium', q.data.medium, 'warning'], ['low', q.data.low, 'info']] as const).map(([k, v, tone]) => (
              <Card key={k}>
                <div className="flex items-center justify-between">
                  <span className="text-sm text-ink-muted">{t(`legal.risk.${k}`)}</span>
                  <Badge tone={tone}>{v}</Badge>
                </div>
              </Card>
            ))}
          </div>
          <Card title={t('legal.risk.items')} padding="none">
            {q.data.items.length === 0
              ? <EmptyState icon={<ShieldAlert className="h-6 w-6" aria-hidden />} title={t('legal.risk.noItems')} />
              : <DataTable<LegalRiskItem> caption={t('legal.risk.items')} columns={itemColumns} rows={q.data.items}
                  rowKey={(i) => `${i.code}-${i.projectId}-${i.subdivisionId ?? ''}-${i.legalDocumentId ?? ''}`} />}
          </Card>
          {q.data.projects.length > 0 && (
            <Card title={t('legal.risk.projects')} padding="none">
              <DataTable<ProjectLegalRisk> caption={t('legal.risk.projects')} columns={projectColumns} rows={q.data.projects} rowKey={(p) => p.projectId} />
            </Card>
          )}
        </div>
      )}
    </>
  );
}
