import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, Input, controlCls } from '../../../design-system';
import { CatalogueSelect } from '../../../domain-ui/CatalogueSelect';
import { UserPicker } from '../../../domain-ui/UserPicker';
import { CATALOGUES } from '../../../platform/catalogue/catalogue';
import { http } from '../../../platform/http/client';
import { LEAD_NEXT, type Lead, type LeadListItem } from '../api';

/**
 * Bulk actions of the lead list (lead workspace 2026-12). There is no bulk endpoint: each lead goes through the same single-lead command the
 * detail page uses (fresh GET for the row version, then the POST), one after the other, so the server checks every rule per lead – permission,
 * scope, allowed transition, required reason – and a lead changed by someone else meanwhile fails on its own instead of being overwritten.
 * Leads that cannot take the action are listed as skipped before anything runs; the result shows what succeeded and what failed and why.
 */
export type BulkKind = 'assign' | 'status' | 'task';
export type BulkResult = { ok: number; failed: { code: string; message: string }[]; skipped: string[] };

/** Targets a bulk status change may ask for; each needs the transition to be allowed from the lead's current status (LEAD_NEXT). */
export const BULK_STATUS_TARGETS = ['QUALIFIED', 'UNQUALIFIED', 'LOST'] as const;
export type BulkStatusTarget = (typeof BULK_STATUS_TARGETS)[number];

/** Which of the chosen leads can take the action, which are skipped (closed lead, transition not allowed). */
export function bulkEligible(kind: BulkKind, rows: LeadListItem[], target?: BulkStatusTarget) {
  const closed = (r: LeadListItem) => r.status === 'CONVERTED' || r.status === 'DUPLICATE';
  const ok = rows.filter((r) => {
    if (kind === 'status') return !!target && (LEAD_NEXT[r.status] ?? []).includes(target);
    return !closed(r);
  });
  return { ok, skipped: rows.filter((r) => !ok.includes(r)) };
}

async function runEach(rows: LeadListItem[], fn: (lead: Lead) => Promise<unknown>): Promise<Omit<BulkResult, 'skipped'>> {
  const failed: BulkResult['failed'] = [];
  let ok = 0;
  for (const r of rows) {
    try {
      const lead = await http.get<Lead>(`/crm/leads/${r.id}`);
      await fn(lead);
      ok += 1;
    } catch (e) {
      failed.push({ code: r.leadCode, message: e instanceof Error ? e.message : String(e) });
    }
  }
  return { ok, failed };
}

export function BulkDialog({ kind, rows, onClose }: { kind: BulkKind; rows: LeadListItem[]; onClose: () => void }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const [userId, setUserId] = useState<number | null>(null);
  const [target, setTarget] = useState<BulkStatusTarget>('QUALIFIED');
  const [reasonCode, setReasonCode] = useState('');
  const [note, setNote] = useState('');
  const [type, setType] = useState('CALL');
  const [subject, setSubject] = useState('');
  const [dueAt, setDueAt] = useState('');
  const [running, setRunning] = useState(false);
  const [result, setResult] = useState<BulkResult | null>(null);
  const { ok, skipped } = bulkEligible(kind, rows, target);
  const needsCode = kind === 'status' && target !== 'QUALIFIED';
  const ready = ok.length > 0 && (kind === 'assign' ? userId !== null : kind === 'task' ? !!subject.trim() : !needsCode || !!reasonCode);

  const run = async () => {
    setRunning(true);
    const res = await runEach(ok, (lead) => {
      if (kind === 'assign') return http.post(`/crm/leads/${lead.id}/assign`, { assignedUserId: userId, rowVersion: lead.rowVersion });
      if (kind === 'task') {
        return http.post('/crm/activities', {
          leadId: lead.id, activityType: type, subject: subject.trim(), content: note.trim() || null, done: false,
          dueAt: dueAt ? new Date(dueAt).toISOString() : null,
        });
      }
      if (target === 'LOST') return http.post(`/crm/leads/${lead.id}/close-lost`, { lostReasonCode: reasonCode, note: note.trim() || null, rowVersion: lead.rowVersion });
      return http.post(`/crm/leads/${lead.id}/status`, {
        status: target, reason: note.trim() || null, unqualifiedReasonCode: target === 'UNQUALIFIED' ? reasonCode : null, rowVersion: lead.rowVersion,
      });
    });
    await qc.invalidateQueries({ queryKey: ['crm'] });
    setResult({ ...res, skipped: skipped.map((r) => r.leadCode) });
    setRunning(false);
  };

  return (
    <Dialog open title={t(`crm.leadWs.bulk.${kind}`)} onClose={onClose}>
      {result ? (
        <div className="flex flex-col gap-3 text-sm" data-testid="bulk-result">
          <p>{t('crm.leadWs.bulk.resultOk', { n: result.ok })}</p>
          {result.skipped.length > 0 && <p className="text-ink-muted">{t('crm.leadWs.bulk.resultSkipped', { n: result.skipped.length, codes: result.skipped.join(', ') })}</p>}
          {result.failed.length > 0 && (
            <div>
              <p className="font-medium text-danger-fg">{t('crm.leadWs.bulk.resultFailed', { n: result.failed.length })}</p>
              <ul className="mt-1 list-disc pl-5">
                {result.failed.map((f) => <li key={f.code}><span className="num">{f.code}</span>: {f.message}</li>)}
              </ul>
            </div>
          )}
          <div className="flex justify-end"><Button variant="primary" onClick={onClose}>{t('app.close')}</Button></div>
        </div>
      ) : (
        <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); if (ready && !running) void run(); }}>
          {kind === 'assign' && (
            <UserPicker value={userId} onChange={setUserId} className={controlCls} label={t('crm.lead.assigned')} />
          )}
          {kind === 'status' && (
            <>
              <label className="flex flex-col gap-1 text-sm font-medium text-ink">
                {t('crm.leadWs.bulk.target')}
                <select className={controlCls} value={target} onChange={(e) => { setTarget(e.target.value as BulkStatusTarget); setReasonCode(''); }}>
                  {BULK_STATUS_TARGETS.map((s) => <option key={s} value={s}>{t(`crm.lead.to.${s}`)}</option>)}
                </select>
              </label>
              {target === 'UNQUALIFIED' && <CatalogueSelect typeCode={CATALOGUES.unqualifiedReason} label={t('crm.lead.unqualifiedReason')} value={reasonCode}
                onChange={setReasonCode} allowEmpty={t('crm.lead.unqualifiedReasonPick')} required />}
              {target === 'LOST' && <CatalogueSelect typeCode={CATALOGUES.lostReason} label={t('crm.lost.reason')} value={reasonCode}
                onChange={setReasonCode} allowEmpty="—" required />}
              <Input label={t('crm.lost.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} />
            </>
          )}
          {kind === 'task' && (
            <>
              <CatalogueSelect typeCode={CATALOGUES.activityType} label={t('crm.activity.type')} value={type} onChange={setType} required />
              <Input label={t('crm.activity.subject')} value={subject} onChange={(e) => setSubject(e.target.value)} required maxLength={255} />
              <Input label={t('crm.leadWs.bulk.dueAt')} type="datetime-local" value={dueAt} onChange={(e) => setDueAt(e.target.value)} />
              <Input label={t('crm.lead.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={2000} />
            </>
          )}
          <p className="text-caption text-ink-muted" data-testid="bulk-eligible">
            {t('crm.leadWs.bulk.eligible', { n: ok.length, total: rows.length })}
            {skipped.length > 0 && ` ${t('crm.leadWs.bulk.skippedHint', { codes: skipped.map((r) => r.leadCode).join(', ') })}`}
          </p>
          <p className="text-caption text-ink-subtle">{t('crm.leadWs.bulk.oneByOne')}</p>
          <div className="flex flex-wrap justify-end gap-2">
            <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
            <Button type="submit" variant="primary" loading={running} disabled={!ready}>{t('crm.leadWs.bulk.run', { n: ok.length })}</Button>
          </div>
        </form>
      )}
    </Dialog>
  );
}
