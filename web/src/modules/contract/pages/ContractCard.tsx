import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Button, Card, DataTable, DatePicker, Dialog, EmptyState, ErrorState, Loading, MobileCardList, Select, useToast, type DataColumn } from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { UserPicker } from '../../../platform/pickers';
import { type Contract, useContracts, useCreateContract, useSigningAuthorities, useTemplates } from '../api';
import { canDraftContract } from '../logic';
import { CtrStatus, FileInput, businessToday } from './shared';

/** Sale contracts of a transaction (slot under the deal page, ADR-020); drafting starts here once the deposit is paid. */
export function ContractCard({ transactionId, isActive, status }: { transactionId: number; isActive: boolean; status?: string }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canView = useCan('ctr.contract.view');
  const canCreate = useCan('ctr.contract.create');
  const contracts = useContracts({ transactionId }, canView);
  const [dialog, setDialog] = useState(false);
  const narrow = useMediaQuery('(max-width: 767px)');
  if (!canView) return null;
  const columns: DataColumn<Contract>[] = [
    { key: 'no', header: t('ctr.contract.no'), cell: (c) => (
      <Link className="num font-medium text-link underline-offset-2 hover:underline" to={`/app/contracts/${c.id}`}>{c.contractNo}</Link>
    ) },
    { key: 'status', header: t('ctr.statusLabel'), cell: (c) => <CtrStatus status={c.status} t={t} /> },
    { key: 'value', header: t('ctr.contract.valueIncVat'), numeric: true, cell: (c) => formatVnd(c.contractValueIncVat) },
    { key: 'date', header: t('ctr.contract.dateColumn'), numeric: true, cell: (c) => (c.signedDate
      ? `${t('ctr.contract.signedDate')} ${formatDate(c.signedDate)}` : `${t('ctr.contract.expectedSignDate')} ${formatDate(c.expectedSignDate)}`) },
  ];
  return (
    <Card className="mt-4" padding="none" title={t('ctr.contract.list')}
      actions={canCreate && canDraftContract(status, isActive) && <Button size="sm" variant="primary" onClick={() => setDialog(true)}>{t('ctr.contract.create')}</Button>}>
      {narrow ? (
        contracts.isPending ? <Loading /> : contracts.isError ? <div className="p-4"><ErrorState error={contracts.error} /></div>
          : (contracts.data.items.length === 0 ? <EmptyState size="sm">{t('ctr.contract.emptyForDeal')}</EmptyState> : (
            // phones (ui-polish): one card per contract – number and status, then value and date – instead of a cut-off table
            <MobileCardList items={contracts.data.items.map((c) => ({
              key: c.id, to: `/app/contracts/${c.id}`,
              title: <span className="num">{c.contractNo}</span>,
              subtitle: c.signedDate ? `${t('ctr.contract.signedDate')} ${formatDate(c.signedDate)}` : `${t('ctr.contract.expectedSignDate')} ${formatDate(c.expectedSignDate)}`,
              trailing: <span className="flex flex-col items-end gap-1"><span className="num font-medium text-ink">{formatVnd(c.contractValueIncVat)}</span><CtrStatus status={c.status} t={t} /></span>,
            }))} />
          ))
      ) : <DataTable caption={t('ctr.contract.list')} columns={columns} rows={contracts.data?.items ?? []} rowKey={(c) => c.id} loading={contracts.isPending}
        error={contracts.isError ? contracts.error : undefined} empty={t('ctr.contract.emptyForDeal')}
        onRowClick={(c) => navigate(`/app/contracts/${c.id}`)} rowLabel={(c) => c.contractNo} />}
      {dialog && <DraftDialog transactionId={transactionId} onClose={() => setDialog(false)} />}
    </Card>
  );
}

function DraftDialog({ transactionId, onClose }: { transactionId: number; onClose: () => void }) {
  const { t } = useTranslation();
  const templates = useTemplates({ status: 'APPROVED' });
  const canSeeAuthorities = useCan('core.signingauthority.view');
  const authorities = useSigningAuthorities({ status: 'ACTIVE' }, canSeeAuthorities);
  const toast = useToast();
  const m = useCreateContract();
  const [templateId, setTemplateId] = useState('');
  const [signer, setSigner] = useState('');
  const [date, setDate] = useState(businessToday());
  const [file, setFile] = useState<File | null>(null);
  const [busy, setBusy] = useState(false);
  const [uploadError, setUploadError] = useState<unknown>(null);
  const invalid = !templateId || !signer || !date || !file;
  return (
    <Dialog open title={t('ctr.contract.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        if (invalid) return;
        setBusy(true);
        setUploadError(null);
        try {
          const doc = await uploadDocument(file, { title: t('ctr.contract.fileTitle', { tx: transactionId }), category: 'CONTRACT', confidentiality: 'INTERNAL' });
          m.mutate({ transactionId, templateId: Number(templateId), documentId: doc.id, signerUserId: Number(signer), expectedSignDate: date },
            { onSuccess: (c) => { toast.show({ tone: 'success', title: t('ctr.contract.created', { no: c.contractNo }) }); onClose(); } });
        } catch (err) {
          setUploadError(err);
        } finally {
          setBusy(false);
        }
      }}>
        <Select label={t('ctr.template.title')} value={templateId} onChange={(e) => setTemplateId(e.target.value)} required placeholder={t('ctr.template.choose')}
          options={(templates.data?.items ?? []).filter((x) => x.documentType === null && ['SALE_APARTMENT', 'SALE_HOUSE', 'LAND_USE_TRANSFER'].includes(x.contractKind ?? ''))
            .map((x) => ({ value: String(x.id), label: `${x.templateCode} v${x.versionNo} – ${x.templateName}` }))} />
        {canSeeAuthorities && authorities.data ? (
          <Select label={t('ctr.contract.signer')} value={signer} onChange={(e) => setSigner(e.target.value)} required placeholder={t('ctr.contract.chooseSigner')}
            options={[...new Map(authorities.data.filter((a) => a.documentScope === 'SALE_CONTRACT' || a.documentScope === 'ALL').map((a) => [a.userId, a])).values()]
              .map((a) => ({ value: String(a.userId), label: `${a.userName ?? `#${a.userId}`} (${a.authorizationDocNo})` }))} />
        ) : (
          <UserPicker label={t('pickers.label.contractSigner')} value={signer ? Number(signer) : null} onChange={(v) => setSigner(v === null ? '' : String(v))} required />
        )}
        <DatePicker label={t('ctr.contract.expectedSignDate')} min={businessToday()} value={date} onChange={setDate} required />
        <FileInput label={t('ctr.contract.file')} onChange={setFile} />
        <p className="text-caption text-ink-muted">{t('ctr.contract.draftHint')}</p>
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={busy || m.isPending} disabled={invalid}>{t('ctr.contract.createSave')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
