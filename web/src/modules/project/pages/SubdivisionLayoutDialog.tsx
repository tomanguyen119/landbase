import { Plus, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState, IconButton, Input, useToast } from '../../../design-system';
import { compareUnit } from '../../../domain-ui/InventoryGrid';
import { useSaveSubdivisionLayout, type FloorLayoutInput, type Subdivision } from '../api';

type WingRow = { code: string; name: string; fromUnit: string; toUnit: string; note: string };
const blank = (i: number): WingRow => ({ code: String.fromCharCode(65 + i), name: `Dãy ${String.fromCharCode(65 + i)}`, fromUnit: '', toUnit: '', note: '' });

/** Client-side check before saving (the server validates again): returns the i18n key of the first problem, or null. */
export function layoutProblem(wings: WingRow[]): string | null {
  if (wings.length === 0 || wings.length > 8) return 'project.layout.errCount';
  const seen = new Set<string>();
  for (const w of wings) {
    const code = w.code.trim().toUpperCase();
    if (!/^[A-Z0-9_]{1,10}$/.test(code)) return 'project.layout.errCode';
    if (seen.has(code)) return 'project.layout.errDuplicate';
    seen.add(code);
    if (!w.name.trim() || !w.fromUnit.trim() || !w.toUnit.trim()) return 'project.layout.errRequired';
    if (compareUnit(w.fromUnit.trim(), w.toUnit.trim()) > 0) return 'project.layout.errRange';
  }
  for (let i = 0; i < wings.length; i++)
    for (let j = i + 1; j < wings.length; j++) {
      const a = wings[i]!, b = wings[j]!;
      if (compareUnit(a.fromUnit.trim(), b.toUnit.trim()) <= 0 && compareUnit(b.fromUnit.trim(), a.toUnit.trim()) <= 0) return 'project.layout.errOverlap';
    }
  return null;
}

/**
 * V180 – "Bố trí dãy" of a building: the wings on each side of the corridor (unit number ranges, e.g. Dãy A 01–10 view sông, Dãy B 11–20 view
 * nội khu). Display configuration of the inventory grid only; no status, price or sales rule depends on it. Clearing it brings back the plain grid.
 */
export function SubdivisionLayoutDialog({ projectId, subdivision, onClose }: { projectId: number; subdivision: Subdivision; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useSaveSubdivisionLayout(projectId);
  const current = subdivision.layout;
  const [corridor, setCorridor] = useState(current?.corridorLabel ?? t('project.layout.corridorDefault'));
  const [wings, setWings] = useState<WingRow[]>(
    current?.wings.map((w) => ({ code: w.code, name: w.name, fromUnit: w.fromUnit, toUnit: w.toUnit, note: w.note ?? '' })) ?? [blank(0), blank(1)],
  );
  const problem = layoutProblem(wings);
  const setWing = (i: number, k: keyof WingRow) => (e: { target: { value: string } }) =>
    setWings((ws) => ws.map((w, j) => (j === i ? { ...w, [k]: e.target.value } : w)));
  const save = (layout: FloorLayoutInput | null) =>
    m.mutate({ id: subdivision.id, layout, rowVersion: subdivision.rowVersion }, {
      onSuccess: () => { toast.show({ title: layout ? t('project.layout.saved') : t('project.layout.cleared'), tone: 'success' }); onClose(); },
    });

  return (
    <Dialog open size="lg" title={`${t('project.layout.title')} – ${subdivision.subdivisionCode}`} description={t('project.layout.hint')} onClose={onClose}>
      <form className="flex flex-col gap-4" onSubmit={(e) => {
        e.preventDefault();
        if (problem) return;
        save({
          corridorLabel: corridor.trim(),
          wings: wings.map((w) => ({ code: w.code.trim().toUpperCase(), name: w.name.trim(), fromUnit: w.fromUnit.trim(), toUnit: w.toUnit.trim(), note: w.note.trim() || null })),
        });
      }}>
        <Input label={t('project.layout.corridor')} maxLength={50} value={corridor} onChange={(e) => setCorridor(e.target.value)} className="sm:w-64" />
        <ol className="flex flex-col gap-3" aria-label={t('project.layout.wings')}>
          {wings.map((w, i) => (
            <li key={i} className="grid grid-cols-2 items-end gap-2 rounded-md border border-line p-2.5 sm:grid-cols-[5rem_1fr_5.5rem_5.5rem_1.4fr_auto]">
              <Input label={t('project.layout.code')} maxLength={10} value={w.code} onChange={setWing(i, 'code')} required />
              <Input label={t('project.layout.name')} maxLength={100} value={w.name} onChange={setWing(i, 'name')} required />
              <Input label={t('project.layout.fromUnit')} maxLength={20} value={w.fromUnit} onChange={setWing(i, 'fromUnit')} required placeholder="01" />
              <Input label={t('project.layout.toUnit')} maxLength={20} value={w.toUnit} onChange={setWing(i, 'toUnit')} required placeholder="10" />
              <Input label={t('project.layout.note')} maxLength={200} value={w.note} onChange={setWing(i, 'note')} placeholder={t('project.layout.notePlaceholder')} />
              <IconButton variant="ghost" label={t('project.layout.removeWing', { name: w.name || w.code })} icon={<Trash2 />}
                disabled={wings.length <= 1} onClick={() => setWings((ws) => ws.filter((_, j) => j !== i))} />
            </li>
          ))}
        </ol>
        <div className="flex flex-wrap items-center gap-2">
          <Button type="button" size="sm" icon={<Plus className="h-4 w-4" aria-hidden />} disabled={wings.length >= 8}
            onClick={() => setWings((ws) => [...ws, blank(ws.length)])}>{t('project.layout.addWing')}</Button>
          {problem && <span role="alert" className="text-caption text-danger-fg">{t(problem)}</span>}
        </div>
        <p className="text-caption text-ink-muted">{t('project.layout.otherHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-between gap-2 border-t border-line pt-3">
          <span>
            {current && <Button type="button" variant="ghost" onClick={() => save(null)} disabled={m.isPending}>{t('project.layout.clear')}</Button>}
          </span>
          <span className="flex gap-2">
            <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
            <Button type="submit" variant="primary" loading={m.isPending} disabled={!!problem}>{t('app.save')}</Button>
          </span>
        </div>
      </form>
    </Dialog>
  );
}
