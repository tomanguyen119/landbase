import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, DataTable, Dialog, ErrorState, Input, Select, type DataColumn } from '../../../design-system';
import {
  CONSTRUCTION_TARGETS, MAP_SCOPES, parseIds, useCreateMilestoneMap, useMilestoneMaps, useUpdateMilestoneMap, type MilestoneMap, type MilestoneMapInput,
} from '../api';

/**
 * LD-026: which units a confirmed milestone moves, and to which construction status. One row per mapping: milestone code → target status in a scope
 * (whole project, block / subdivision, floor range, list of units). The scope never changes once saved – turn the mapping off and add another.
 */
export function MilestoneMapsCard({ projectId, canManage }: { projectId: number; canManage: boolean }) {
  const { t } = useTranslation();
  const maps = useMilestoneMaps(projectId);
  const create = useCreateMilestoneMap();
  const update = useUpdateMilestoneMap();
  const [adding, setAdding] = useState(false);

  const scope = (m: MilestoneMap) => {
    switch (m.scopeType) {
      case 'SUBDIVISION': return t('ld026.scopeShown.SUBDIVISION', { id: m.subdivisionId });
      case 'FLOOR_RANGE': return t('ld026.scopeShown.FLOOR_RANGE', { from: m.floorFrom, to: m.floorTo });
      case 'UNITS': return t('ld026.scopeShown.UNITS', { count: m.propertyIds.length });
      default: return t('ld026.scope.PROJECT');
    }
  };
  const columns: DataColumn<MilestoneMap>[] = [
    { key: 'code', header: t('ops.code'), sortable: true, value: (m) => m.milestoneCode, cell: (m) => <span className="font-mono">{m.milestoneCode}</span> },
    { key: 'target', header: t('ld026.target'), value: (m) => m.constructionStatus,
      cell: (m) => t(`ld026.targets.${m.constructionStatus}`, { defaultValue: m.constructionStatus }) },
    { key: 'scope', header: t('ld026.scopeCol'), value: (m) => m.scopeType, cell: scope },
    { key: 'active', header: t('ld026.activeCol'), value: (m) => (m.isActive ? 1 : 0),
      cell: (m) => <Badge dot tone={m.isActive ? 'success' : 'neutral'}>{m.isActive ? t('ld026.on') : t('ld026.off')}</Badge> },
    { key: 'actions', header: <span className="sr-only">{t('ops.actions')}</span>, headerLabel: t('ops.actions'),
      cell: (m) => canManage && (
        <Button size="sm" variant="secondary" loading={update.isPending}
          onClick={() => update.mutate({ id: m.id, isActive: !m.isActive, constructionStatus: m.constructionStatus, note: m.note, rowVersion: m.rowVersion })}>
          {m.isActive ? t('ld026.turnOff') : t('ld026.turnOn')}
        </Button>
      ) },
  ];

  return (
    <Card padding="none" title={t('ld026.title')} description={t('ld026.hint')}
      actions={canManage && <Button size="sm" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setAdding(true)}>{t('ld026.add')}</Button>}>
      {[create, update].map((m, n) => m.isError && <div key={n} className="px-4 pb-2"><ErrorState error={m.error} /></div>)}
      <DataTable caption={t('ld026.title')} columns={columns} rows={maps.data ?? []} rowKey={(m) => m.id} loading={maps.isPending}
        error={maps.isError ? maps.error : undefined} onRetry={() => void maps.refetch()} empty={t('ld026.none')} />
      {adding && (
        <NewMapDialog busy={create.isPending} onClose={() => setAdding(false)}
          onSubmit={(v) => create.mutate({ ...v, projectId }, { onSuccess: () => setAdding(false) })} />
      )}
    </Card>
  );
}

type Form = { milestoneCode: string; constructionStatus: string; scopeType: string; subdivisionId: string; floorFrom: string; floorTo: string; units: string };

function NewMapDialog({ busy, onClose, onSubmit }: { busy: boolean; onClose: () => void; onSubmit: (v: Omit<MilestoneMapInput, 'projectId'>) => void }) {
  const { t } = useTranslation();
  const [f, setF] = useState<Form>({ milestoneCode: '', constructionStatus: 'FOUNDATION', scopeType: 'PROJECT', subdivisionId: '', floorFrom: '', floorTo: '', units: '' });
  const num = (x: string) => (x.trim() === '' ? null : Number(x));
  const submit = () => onSubmit({
    milestoneCode: f.milestoneCode, constructionStatus: f.constructionStatus, scopeType: f.scopeType,
    subdivisionId: f.scopeType === 'SUBDIVISION' || f.scopeType === 'FLOOR_RANGE' ? num(f.subdivisionId) : null,
    floorFrom: f.scopeType === 'FLOOR_RANGE' ? num(f.floorFrom) : null, floorTo: f.scopeType === 'FLOOR_RANGE' ? num(f.floorTo) : null,
    propertyIds: f.scopeType === 'UNITS' ? parseIds(f.units) : undefined,
  });
  return (
    <Dialog open title={t('ld026.add')} description={t('ld026.hint')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <Input label={t('ops.code')} className="[&_input]:font-mono" value={f.milestoneCode} required onChange={(e) => setF({ ...f, milestoneCode: e.target.value })} />
        <Select label={t('ld026.target')} value={f.constructionStatus} onChange={(e) => setF({ ...f, constructionStatus: e.target.value })}
          options={CONSTRUCTION_TARGETS.map((x) => ({ value: x, label: t(`ld026.targets.${x}`) }))} />
        <Select label={t('ld026.scopeCol')} value={f.scopeType} onChange={(e) => setF({ ...f, scopeType: e.target.value })}
          options={MAP_SCOPES.map((x) => ({ value: x, label: t(`ld026.scope.${x}`) }))} />
        {(f.scopeType === 'SUBDIVISION' || f.scopeType === 'FLOOR_RANGE') && (
          <Input label={t('ld026.subdivisionId')} inputMode="numeric" value={f.subdivisionId} required={f.scopeType === 'SUBDIVISION'}
            onChange={(e) => setF({ ...f, subdivisionId: e.target.value })} />
        )}
        {f.scopeType === 'FLOOR_RANGE' && (
          <div className="grid grid-cols-2 gap-3">
            <Input label={t('ld026.floorFrom')} inputMode="numeric" value={f.floorFrom} required onChange={(e) => setF({ ...f, floorFrom: e.target.value })} />
            <Input label={t('ld026.floorTo')} inputMode="numeric" value={f.floorTo} required onChange={(e) => setF({ ...f, floorTo: e.target.value })} />
          </div>
        )}
        {f.scopeType === 'UNITS' && (
          <Input label={t('ld026.units')} value={f.units} required onChange={(e) => setF({ ...f, units: e.target.value })} />
        )}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" type="submit" loading={busy}>{t('ops.add')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
