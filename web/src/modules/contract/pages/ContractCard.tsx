import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Loading } from '../../../design-system';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { UserPicker } from '../../../platform/pickers';
import { useContracts, useCreateContract, useSigningAuthorities, useTemplates } from '../api';
import { canDraftContract } from '../logic';
import { CtrStatus, FileInput, businessToday, inputCls } from './shared';
import { DateField } from '../../../design-system/DateInput';

/** Sale contracts of a transaction (slot under the deal page, ADR-020); drafting starts here once the deposit is paid. */
export function ContractCard({ transactionId, isActive, status }: { transactionId: number; isActive: boolean; status?: string }) {
  const { t } = useTranslation();
  const canView = useCan('ctr.contract.view');
  const canCreate = useCan('ctr.contract.create');
  const contracts = useContracts({ transactionId }, canView);
  const [dialog, setDialog] = useState(false);
  if (!canView) return null;
  return (
    <Card className="mt-4" title={t('ctr.contract.list')}
      actions={canCreate && canDraftContract(status, isActive) && <Button variant="primary" onClick={() => setDialog(true)}>{t('ctr.contract.create')}</Button>}>
      {contracts.isPending ? <Loading /> : contracts.isError ? <ErrorState error={contracts.error} /> : contracts.data.items.length === 0 ? (
        <EmptyState>{t('ctr.contract.emptyForDeal')}</EmptyState>
      ) : (
        <ul className="text-sm">
          {contracts.data.items.map((c) => (
            <li key={c.id} className="flex flex-wrap items-center gap-2">
              <Link className="font-mono text-primary underline-offset-2 hover:underline" to={`/app/contracts/${c.id}`}>{c.contractNo}</Link>
              <CtrStatus status={c.status} t={t} /> {formatVnd(c.contractValueIncVat)}
              {c.signedDate ? ` · ${t('ctr.contract.signedDate')} ${formatDate(c.signedDate)}` : ` · ${t('ctr.contract.expectedSignDate')} ${formatDate(c.expectedSignDate)}`}
            </li>
          ))}
        </ul>
      )}
      {dialog && <DraftDialog transactionId={transactionId} onClose={() => setDialog(false)} />}
    </Card>
  );
}

function DraftDialog({ transactionId, onClose }: { transactionId: number; onClose: () => void }) {
  const { t } = useTranslation();
  const templates = useTemplates({ status: 'APPROVED' });
  const canSeeAuthorities = useCan('core.signingauthority.view');
  const authorities = useSigningAuthorities({ status: 'ACTIVE' }, canSeeAuthorities);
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
            { onSuccess: onClose });
        } catch (err) {
          setUploadError(err);
        } finally {
          setBusy(false);
        }
      }}>
        <select aria-label={t('ctr.template.title')} className={inputCls} value={templateId} onChange={(e) => setTemplateId(e.target.value)} required>
          <option value="">{t('ctr.template.choose')}</option>
          {templates.data?.items.filter((x) => x.documentType === null && ['SALE_APARTMENT', 'SALE_HOUSE', 'LAND_USE_TRANSFER'].includes(x.contractKind ?? '')).map((x) => (
            <option key={x.id} value={x.id}>{x.templateCode} v{x.versionNo} – {x.templateName}</option>
          ))}
        </select>
        {canSeeAuthorities && authorities.data ? (
          <select aria-label={t('ctr.contract.signer')} className={inputCls} value={signer} onChange={(e) => setSigner(e.target.value)} required>
            <option value="">{t('ctr.contract.chooseSigner')}</option>
            {[...new Map(authorities.data.filter((a) => a.documentScope === 'SALE_CONTRACT' || a.documentScope === 'ALL').map((a) => [a.userId, a])).values()]
              .map((a) => <option key={a.userId} value={a.userId}>{a.userName ?? `#${a.userId}`} ({a.authorizationDocNo})</option>)}
          </select>
        ) : (
          <UserPicker label={t('pickers.label.contractSigner')} value={signer ? Number(signer) : null} onChange={(v) => setSigner(v === null ? '' : String(v))} required />
        )}
        <DateField label={t('ctr.contract.expectedSignDate')} min={businessToday()} value={date} onChange={(e) => setDate(e.target.value)} required />
        <FileInput label={t('ctr.contract.file')} onChange={setFile} />
        <p className="text-xs text-ink-muted">{t('ctr.contract.draftHint')}</p>
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={busy || m.isPending} disabled={invalid}>{t('ctr.contract.createSave')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
