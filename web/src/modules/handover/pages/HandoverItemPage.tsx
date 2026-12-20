import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, Dialog, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { GeneratedDocumentsCard } from '../../../domain-ui/GeneratedDocuments';
import { useAuthStore } from '../../../platform/auth/authStore';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { UserPicker } from '../../../platform/pickers';
import {
  type EligibilityCheck, type HandoverItem, type ItemStep, type ManualInput, NOTICE_CHANNELS, OPEN_DEFECT, useConfirmCheck, useItem, useItemStep, usePrepareCheck,
  useRequirements, useVoidMinutes,
} from '../api';
import { type ItemAction, groupResults, itemActions } from '../logic';
import { DefectsCard } from './DefectsCard';
import { InspectionCard } from './InspectionCard';
import { HdoStatus, businessToday, inputCls } from './shared';
import { useUserLabel } from '../../../domain-ui/UserPicker';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { DateField } from '../../../design-system/DateInput';

type DialogKind = 'prepare' | 'schedule' | 'notify' | 'finishInspection' | 'minutes' | 'refuse' | 'postpone' | 'cancelAppointment' | null;

/**
 * One handover attempt of a unit (M21, ADR-022): the eligibility check (four eyes, financial conditions from the approved rule – never "100 %"
 * by default), appointment, notice, inspection, signed minutes and the separate completion command. AI never confirms or completes.
 */
export function HandoverItemPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useItem(id);
  const me = useAuthStore((s) => s.me);
  const perms = {
    prepare: useCan('hdo.eligibility.prepare'), confirm: useCan('hdo.eligibility.confirm'), appointment: useCan('hdo.appointment.manage'),
    inspection: useCan('hdo.inspection.perform'), minutes: useCan('hdo.minutes.sign'), complete: useCan('hdo.handover.complete'),
  };
  const step = useItemStep();
  const confirm = useConfirmCheck();
  const voidMinutes = useVoidMinutes();
  const [dialog, setDialog] = useState<DialogKind>(null);
  const who = useUserLabel([q.data?.completedBy, ...(q.data?.minutes ?? []).flatMap((m) => [m.developerSignerUserId, m.createdBy]),
    ...(q.data?.checks ?? []).flatMap((c) => [c.createdBy, c.confirmedBy])]);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const i = q.data;
  const actions = itemActions(i, me?.userId ?? null, perms);
  const run = (s: ItemStep) => step.mutate({ id: i.id, rowVersion: i.rowVersion, step: s });
  const simple = (a: ItemAction, kind: 'invite' | 'start-inspection' | 'recheck' | 'complete', ask?: string) =>
    actions.includes(a) && (
      <Button key={a} variant={a === 'complete' ? 'primary' : undefined} loading={step.isPending}
        onClick={() => { if (!ask || window.confirm(ask)) run({ kind, body: {} }); }}>{t(`hdo.action.${a}`)}</Button>
    );
  const open = (a: Exclude<DialogKind, null>) => actions.includes(a) && <Button key={a} onClick={() => setDialog(a)}>{t(`hdo.action.${a}`)}</Button>;
  return (
    <>
      <PageHeader title={`${t('hdo.item.title')} ${i.propertyCode ?? `#${i.propertyId}`}`}
        actions={
          <span className="flex flex-wrap gap-2">
            {open('prepare')}
            {actions.includes('confirm') && i.latestCheck && (
              <Button variant="primary" loading={confirm.isPending}
                onClick={() => { if (window.confirm(t('hdo.check.confirmAsk'))) confirm.mutate(i.latestCheck!.id); }}>{t('hdo.action.confirm')}</Button>
            )}
            {simple('invite', 'invite')}
            {open('schedule')}
            {open('notify')}
            {simple('startInspection', 'start-inspection')}
            {open('finishInspection')}
            {open('minutes')}
            {simple('complete', 'complete', t('hdo.complete.ask'))}
            {open('postpone')}
            {open('cancelAppointment')}
            {open('refuse')}
            {simple('recheck', 'recheck')}
          </span>
        }>
        <span className="flex flex-wrap items-center gap-2 text-sm">
          <HdoStatus status={i.status} t={t} />
          {t('hdo.item.plan')} <Link className="text-primary underline-offset-2 hover:underline" to={`/app/handover-plans/${i.planId}`}>{i.planNo}</Link>
          · {t('hdo.item.transaction')} <Link className="text-primary underline-offset-2 hover:underline" to={`/app/transactions/${i.transactionId}`}>{i.transactionNo}</Link>
          · {t('hdo.item.contract')} <Link className="text-primary underline-offset-2 hover:underline" to={`/app/contracts/${i.contractId}`}>{i.contractNo ?? `#${i.contractId}`}</Link>
          {i.attemptNo > 1 && <> · {t('hdo.item.attempt', { n: i.attemptNo })}</>}
        </span>
      </PageHeader>
      <AiContextActions entity={{ type: 'hdo.HandoverItem', id, label: i.propertyCode ?? `#${i.propertyId}` }} />
      {[step, confirm, voidMinutes].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {i.status === 'MINUTES_DRAFTING' && <p className="mb-3 text-sm text-ink-muted">{t('hdo.complete.hint')}</p>}
      <div className="grid gap-4 lg:grid-cols-2">
        <Card title={t('hdo.check.title')}>
          {i.latestCheck ? <CheckView c={i.latestCheck} /> : <p className="text-sm text-ink-muted">{t('hdo.check.none')}</p>}
        </Card>
        <Card title={t('hdo.item.progress')}>
          <dl className="grid grid-cols-2 gap-x-3 gap-y-1 text-sm">
            {i.plannedDate && <><dt className="text-ink-muted">{t('hdo.item.plannedDate')}</dt><dd>{formatDate(i.plannedDate)}</dd></>}
            {i.appointmentAt && <><dt className="text-ink-muted">{t('hdo.item.appointment')}</dt><dd>{formatDateTime(i.appointmentAt)} · {i.appointmentLocation}</dd></>}
            {i.noticeSentAt && <><dt className="text-ink-muted">{t('hdo.item.notice')}</dt>
              <dd>{t(`hdo.channel.${i.noticeChannel}`, { defaultValue: i.noticeChannel ?? '' })} · {formatDateTime(i.noticeSentAt)} · #{i.noticeDocumentId}</dd></>}
            {i.inspectionStartedAt && <><dt className="text-ink-muted">{t('hdo.item.inspection')}</dt><dd>{formatDateTime(i.inspectionStartedAt)}</dd></>}
            {i.inspectionNote && <><dt className="text-ink-muted">{t('hdo.item.inspectionNote')}</dt><dd>{i.inspectionNote}</dd></>}
            {i.actualHandoverAt && <><dt className="font-medium">{t('hdo.item.handedOverAt')}</dt><dd className="font-medium">{formatDateTime(i.actualHandoverAt)} · {who(i.completedBy)}</dd></>}
            {i.reason && <><dt className="text-ink-muted">{t('hdo.reason')}</dt><dd>{i.reason}{i.postponedUntil && ` (${t('hdo.item.until', { date: formatDate(i.postponedUntil) })})`}</dd></>}
          </dl>
        </Card>
      </div>
      <InspectionCard item={i} />
      <DefectsCard item={i} />
      <div className="mt-4 grid gap-4 lg:grid-cols-2">
        <GeneratedDocumentsCard documentType="HANDOVER_NOTICE" recordId={i.id} />
        <GeneratedDocumentsCard documentType="HANDOVER_MINUTES" recordId={i.id} />
      </div>
      <Card className="mt-4" title={t('hdo.minutes.title')}>
        {i.minutes.length === 0 ? <p className="text-sm text-ink-muted">{t('hdo.minutes.none')}</p> : (
          <ul className="text-sm">
            {i.minutes.map((m) => (
              <li key={m.id} className="flex flex-wrap items-center gap-2 border-t border-line py-1 first:border-t-0">
                <span className="font-mono">{m.minutesNo}</span> <HdoStatus status={m.status} t={t} />
                {formatDate(m.handoverDate)} · {t('hdo.minutes.signer')} {who(m.developerSignerUserId)} · {t('hdo.minutes.file')} #{m.signedDocumentId}
                · {t('hdo.minutes.recordedBy')} {who(m.createdBy)}
                {m.voidReason && <span className="text-ink-muted">· {m.voidReason}</span>}
                {m.status === 'SIGNED' && i.status === 'MINUTES_DRAFTING' && perms.minutes && (
                  <Button loading={voidMinutes.isPending} onClick={() => {
                    const reason = window.prompt(t('hdo.minutes.voidAsk'));
                    if (reason && reason.trim().length >= 5) voidMinutes.mutate({ minutesId: m.id, reason: reason.trim() });
                  }}>{t('hdo.minutes.void')}</Button>
                )}
              </li>
            ))}
          </ul>
        )}
      </Card>
      <div className="mt-4 grid gap-4 lg:grid-cols-2">
        <Card title={t('hdo.check.history')}>
          <ul className="text-sm">
            {i.checks.map((c) => (
              <li key={c.id} className="flex flex-wrap items-center gap-2 border-t border-line py-1 first:border-t-0">
                #{c.checkNo} <HdoStatus status={c.outcome} t={t} /> <HdoStatus status={c.status} t={t} /> {formatDate(c.asOfDate)}
                {c.shortfallAmount > 0 && <span>· {t('hdo.check.shortfall')} {formatVnd(c.shortfallAmount)}</span>}
                · {who(c.createdBy)}{c.confirmedBy && ` → ${who(c.confirmedBy)}`}
              </li>
            ))}
          </ul>
        </Card>
        <Card title={t('hdo.item.history')}>
          <ul className="text-sm">
            {i.history.map((h, n) => (
              <li key={n} className="border-t border-line py-1 first:border-t-0">
                {formatDateTime(h.createdAt)} · {t(`hdo.status.${h.fromStatus}`, { defaultValue: h.fromStatus })} → {t(`hdo.status.${h.toStatus}`)}
                {h.reason && <span className="text-ink-muted"> · {h.reason}</span>}
              </li>
            ))}
          </ul>
        </Card>
      </div>
      {dialog === 'prepare' && <PrepareDialog item={i} onClose={() => setDialog(null)} />}
      {dialog === 'schedule' && <ScheduleDialog item={i} onClose={() => setDialog(null)} />}
      {dialog === 'notify' && <NotifyDialog item={i} onClose={() => setDialog(null)} />}
      {dialog === 'finishInspection' && <NoteDialog item={i} kind="finishInspection" onClose={() => setDialog(null)} />}
      {(dialog === 'refuse' || dialog === 'postpone' || dialog === 'cancelAppointment') && <NoteDialog item={i} kind={dialog} onClose={() => setDialog(null)} />}
      {dialog === 'minutes' && <MinutesDialog item={i} onClose={() => setDialog(null)} />}
    </>
  );
}

function CheckView({ c }: { c: EligibilityCheck }) {
  const { t } = useTranslation();
  return (
    <>
      <p className="mb-2 flex flex-wrap items-center gap-2 text-sm">
        #{c.checkNo} <HdoStatus status={c.outcome} t={t} /> <HdoStatus status={c.status} t={t} /> {t('hdo.check.asOf', { date: formatDate(c.asOfDate) })}
        {c.shortfallAmount > 0 && <span className="font-medium text-danger">{t('hdo.check.shortfall')} {formatVnd(c.shortfallAmount)}</span>}
      </p>
      {groupResults(c.results).map(([group, rows]) => (
        <div key={group} className="mb-2">
          <div className="text-xs font-semibold uppercase text-ink-muted">{t(`hdo.group.${group}`)}</div>
          <table className="w-full text-sm">
            <tbody>
              {rows.map((r) => (
                <tr key={r.requirementCode} className="border-t border-line align-top">
                  <td className="px-2 py-1">{t(`hdo.req.${r.requirementCode}`, { defaultValue: r.requirementCode })}
                    <span className="ml-1 text-xs text-ink-muted">({t(`hdo.mode.${r.evaluationMode}`)})</span></td>
                  <td className="px-2 py-1"><HdoStatus status={r.result} t={t} /></td>
                  <td className="px-2 py-1 text-ink-muted">{r.message ?? r.note}{r.evidenceDocumentId && ` · #${r.evidenceDocumentId}`}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      {c.status === 'DRAFT' && <p className="text-xs text-ink-muted">{t('hdo.check.draftHint')}</p>}
    </>
  );
}

function useStep(item: HandoverItem, onClose: () => void) {
  const m = useItemStep();
  return { m, send: (s: ItemStep) => m.mutate({ id: item.id, rowVersion: item.rowVersion, step: s }, { onSuccess: onClose }) };
}

function Actions({ onClose, pending, disabled, label }: { onClose: () => void; pending: boolean; disabled?: boolean; label: string }) {
  const { t } = useTranslation();
  return (
    <div className="flex justify-end gap-2">
      <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
      <Button type="submit" variant="primary" loading={pending} disabled={disabled}>{label}</Button>
    </div>
  );
}

function PrepareDialog({ item, onClose }: { item: HandoverItem; onClose: () => void }) {
  const { t } = useTranslation();
  const reqs = useRequirements();
  const m = usePrepareCheck();
  const manual = (reqs.data ?? []).filter((r) => r.mode === 'MANUAL');
  const [values, setValues] = useState<Record<string, { result: string; note: string; file: File | null }>>({});
  const [uploadError, setUploadError] = useState<unknown>(null);
  const set = (code: string, patch: Partial<{ result: string; note: string; file: File | null }>) =>
    setValues((v) => ({ ...v, [code]: { result: 'NOT_CHECKED', note: '', file: null, ...v[code], ...patch } }));
  return (
    <Dialog open title={t('hdo.action.prepare')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        setUploadError(null);
        const input: ManualInput[] = [];
        try {
          for (const r of manual) {
            const v = values[r.code];
            if (!v || v.result === 'NOT_CHECKED') continue;
            const evidence = v.file ? (await uploadDocument(v.file, { title: `${item.propertyCode ?? item.propertyId} – ${r.name}`, category: 'HANDOVER',
              confidentiality: 'INTERNAL' })).id : undefined;
            input.push({ requirementCode: r.code, result: v.result, note: v.note.trim() || undefined, evidenceDocumentId: evidence });
          }
        } catch (err) {
          setUploadError(err);
          return;
        }
        m.mutate({ itemId: item.id, manual: input }, { onSuccess: onClose });
      }}>
        <p className="text-xs text-ink-muted">{t('hdo.check.prepareHint')}</p>
        {manual.map((r) => (
          <fieldset key={r.code} className="flex flex-col gap-2 rounded-md border border-line p-2">
            <legend className="px-1 text-sm font-medium">{r.name}</legend>
            <select aria-label={r.name} className={inputCls} value={values[r.code]?.result ?? 'NOT_CHECKED'} onChange={(e) => set(r.code, { result: e.target.value })}>
              {['NOT_CHECKED', 'PASS', 'FAIL', 'NOT_APPLICABLE'].map((x) => <option key={x} value={x}>{t(`hdo.status.${x}`)}</option>)}
            </select>
            <Field label={t('hdo.check.note')} value={values[r.code]?.note ?? ''} onChange={(e) => set(r.code, { note: e.target.value })} maxLength={1000} />
            <input type="file" aria-label={t('hdo.check.evidence')} accept=".pdf,.png,.jpg,.jpeg" className="text-sm"
              onChange={(e) => set(r.code, { file: e.target.files?.[0] ?? null })} />
          </fieldset>
        ))}
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <Actions onClose={onClose} pending={m.isPending} label={t('hdo.action.prepare')} />
      </form>
    </Dialog>
  );
}

function ScheduleDialog({ item, onClose }: { item: HandoverItem; onClose: () => void }) {
  const { t } = useTranslation();
  const { m, send } = useStep(item, onClose);
  const [at, setAt] = useState('');
  const [location, setLocation] = useState('');
  return (
    <Dialog open title={t('hdo.action.schedule')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        send({ kind: 'schedule', body: { appointmentAt: new Date(at).toISOString(), location: location.trim() } });
      }}>
        <Field label={t('hdo.item.appointment')} type="datetime-local" value={at} onChange={(e) => setAt(e.target.value)} required />
        <Field label={t('hdo.item.location')} value={location} onChange={(e) => setLocation(e.target.value)} maxLength={255} required />
        {m.isError && <ErrorState error={m.error} />}
        <Actions onClose={onClose} pending={m.isPending} disabled={!at || !location.trim()} label={t('hdo.action.schedule')} />
      </form>
    </Dialog>
  );
}

function NotifyDialog({ item, onClose }: { item: HandoverItem; onClose: () => void }) {
  const { t } = useTranslation();
  const { m, send } = useStep(item, onClose);
  const [channel, setChannel] = useState<string>('PAPER');
  const [sentAt, setSentAt] = useState('');
  const [file, setFile] = useState<File | null>(null);
  const [uploadError, setUploadError] = useState<unknown>(null);
  return (
    <Dialog open title={t('hdo.action.notify')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        if (!file) return;
        setUploadError(null);
        try {
          const doc = await uploadDocument(file, { title: `${t('hdo.item.notice')} ${item.propertyCode ?? item.propertyId}`, category: 'HANDOVER',
            confidentiality: 'INTERNAL' });
          send({ kind: 'notify', body: { channel, sentAt: new Date(sentAt).toISOString(), noticeDocumentId: doc.id } });
        } catch (err) {
          setUploadError(err);
        }
      }}>
        <select aria-label={t('hdo.item.channel')} className={inputCls} value={channel} onChange={(e) => setChannel(e.target.value)}>
          {NOTICE_CHANNELS.map((c) => <option key={c} value={c}>{t(`hdo.channel.${c}`)}</option>)}
        </select>
        <Field label={t('hdo.item.sentAt')} type="datetime-local" value={sentAt} onChange={(e) => setSentAt(e.target.value)} required />
        <label className="flex flex-col gap-1 text-sm">
          <span className="font-medium">{t('hdo.item.noticeCopy')}</span>
          <input type="file" accept=".pdf,.png,.jpg,.jpeg" className="text-sm" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        </label>
        <p className="text-xs text-ink-muted">{t('hdo.item.noticeHint')}</p>
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <Actions onClose={onClose} pending={m.isPending} disabled={!file || !sentAt} label={t('hdo.action.notify')} />
      </form>
    </Dialog>
  );
}

function NoteDialog({ item, kind, onClose }: { item: HandoverItem; kind: 'finishInspection' | 'refuse' | 'postpone' | 'cancelAppointment'; onClose: () => void }) {
  const { t } = useTranslation();
  const { m, send } = useStep(item, onClose);
  const [text, setText] = useState('');
  const [until, setUntil] = useState('');
  const needReason = kind !== 'finishInspection';
  return (
    <Dialog open title={t(`hdo.action.${kind}`)} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        const v = text.trim();
        if (kind === 'finishInspection') send({ kind: 'finish-inspection', body: { note: v || undefined } });
        else if (kind === 'postpone') send({ kind: 'postpone', body: { reason: v, postponedUntil: until || undefined } });
        else send({ kind: kind === 'refuse' ? 'refuse' : 'cancel-appointment', body: { reason: v } });
      }}>
        <Field label={needReason ? t('hdo.reason') : t('hdo.item.inspectionNote')} value={text} onChange={(e) => setText(e.target.value)} maxLength={1000}
          required={needReason} />
        {kind === 'postpone' && <DateField label={t('hdo.item.postponedUntil')} min={businessToday()} value={until} onChange={(e) => setUntil(e.target.value)} />}
        {m.isError && <ErrorState error={m.error} />}
        <Actions onClose={onClose} pending={m.isPending} disabled={needReason && text.trim().length < 5} label={t(`hdo.action.${kind}`)} />
      </form>
    </Dialog>
  );
}

function MinutesDialog({ item, onClose }: { item: HandoverItem; onClose: () => void }) {
  const { t } = useTranslation();
  const { m, send } = useStep(item, onClose);
  const [date, setDate] = useState(businessToday());
  const [signer, setSigner] = useState('');
  const [area, setArea] = useState('');
  const [electric, setElectric] = useState('');
  const [water, setWater] = useState('');
  const [keys, setKeys] = useState('');
  const [cards, setCards] = useState('');
  const [opinion, setOpinion] = useState('');
  const [remediation, setRemediation] = useState('');
  const openDefects = item.defects.filter((d) => OPEN_DEFECT.includes(d.status)).length;
  const [file, setFile] = useState<File | null>(null);
  const [uploadError, setUploadError] = useState<unknown>(null);
  const num = (s: string) => (s.trim() === '' ? undefined : Number(s));
  return (
    <Dialog open title={t('hdo.action.minutes')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        if (!file) return;
        setUploadError(null);
        try {
          const doc = await uploadDocument(file, { title: `${t('hdo.minutes.title')} ${item.propertyCode ?? item.propertyId}`, category: 'HANDOVER',
            confidentiality: 'INTERNAL' });
          send({ kind: 'minutes', body: { handoverDate: date, developerSignerUserId: Number(signer), signedDocumentId: doc.id, handoverAreaM2: num(area),
            electricMeterReading: num(electric), waterMeterReading: num(water), keysCount: num(keys), accessCardsCount: num(cards),
            customerOpinion: opinion.trim() || undefined, remediationCommitment: remediation.trim() || undefined } });
        } catch (err) {
          setUploadError(err);
        }
      }}>
        <div className="grid grid-cols-2 gap-3">
          <DateField label={t('hdo.minutes.date')} max={businessToday()} value={date} onChange={(e) => setDate(e.target.value)} required />
          <UserPicker label={t('pickers.label.developerSigner')} value={signer ? Number(signer) : null} onChange={(v) => setSigner(v === null ? '' : String(v))} required />
          <Field label={t('hdo.minutes.area')} type="number" step="0.01" min={0} value={area} onChange={(e) => setArea(e.target.value)} />
          <Field label={t('hdo.minutes.keys')} type="number" min={0} value={keys} onChange={(e) => setKeys(e.target.value)} />
          <Field label={t('hdo.minutes.electric')} type="number" step="0.01" min={0} value={electric} onChange={(e) => setElectric(e.target.value)} />
          <Field label={t('hdo.minutes.water')} type="number" step="0.01" min={0} value={water} onChange={(e) => setWater(e.target.value)} />
          <Field label={t('hdo.minutes.cards')} type="number" min={0} value={cards} onChange={(e) => setCards(e.target.value)} />
        </div>
        <Field label={t('hdo.minutes.customerOpinion')} value={opinion} onChange={(e) => setOpinion(e.target.value)} maxLength={4000} />
        {openDefects > 0 && (
          <Field label={t('hdo.minutes.remediation', { n: openDefects })} value={remediation} onChange={(e) => setRemediation(e.target.value)}
            maxLength={4000} required />
        )}
        <label className="flex flex-col gap-1 text-sm">
          <span className="font-medium">{t('hdo.minutes.file')}</span>
          <input type="file" accept=".pdf,.png,.jpg,.jpeg" className="text-sm" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        </label>
        <p className="text-xs text-ink-muted">{t('hdo.minutes.hint')}</p>
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <Actions onClose={onClose} pending={m.isPending} disabled={!file || !signer || (openDefects > 0 && !remediation.trim())} label={t('hdo.action.minutes')} />
      </form>
    </Dialog>
  );
}
