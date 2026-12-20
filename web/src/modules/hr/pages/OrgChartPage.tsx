import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  departmentTree, descendantsOf, useColleagues, useDepartments, useEmployees, usePositions, useSaveDepartment, useSaveEmployee, useSavePosition,
  type Department, type DepartmentForm, type Employee, type EmployeeForm,
} from '../api';
import { DateField } from '../../../design-system/DateInput';

const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
const th = 'text-left text-ink-muted';

/** Picks an internal colleague by name (at least two letters); shows the current choice. */
function UserPicker({ label, value, valueName, onChange }: { label: string; value: number | null; valueName?: string | null;
  onChange: (id: number | null, name: string | null) => void }) {
  const { t } = useTranslation();
  const [q, setQ] = useState('');
  const people = useColleagues(q);
  return (
    <label className="grid gap-1 text-sm">{label}
      <div className="flex items-center gap-2">
        <span className="min-w-24 text-xs">{value ? (valueName ?? `#${value}`) : t('hr.none')}</span>
        {value != null && <Button type="button" onClick={() => onChange(null, null)}>{t('hr.clear')}</Button>}
      </div>
      <input className={inputCls} placeholder={t('hr.searchUser')} aria-label={`${label} – ${t('hr.searchUser')}`} value={q} onChange={(e) => setQ(e.target.value)} />
      {people.data && people.data.length > 0 && (
        <select className={inputCls} aria-label={label} value="" onChange={(e) => {
          const p = people.data.find((x) => x.id === Number(e.target.value));
          if (p) { onChange(p.id, p.fullName); setQ(''); }
        }}>
          <option value="">{t('hr.choose')}</option>
          {people.data.map((p) => <option key={p.id} value={p.id}>{p.fullName} ({p.userName})</option>)}
        </select>
      )}
    </label>
  );
}

const emptyDept: DepartmentForm = { parentDepartmentId: null, departmentCode: '', departmentName: '', headUserId: null, sortOrder: 0, isActive: true };

function DepartmentsCard({ manage }: { manage: boolean }) {
  const { t } = useTranslation();
  const list = useDepartments();
  const save = useSaveDepartment();
  const [edit, setEdit] = useState<Department | null>(null);
  const [f, setF] = useState<DepartmentForm>(emptyDept);
  const [headName, setHeadName] = useState<string | null>(null);
  const tree = useMemo(() => departmentTree(list.data ?? []), [list.data]);
  const blocked = useMemo(() => (edit ? descendantsOf(list.data ?? [], edit.id) : new Set<number>()), [edit, list.data]);
  const open = (d: Department | null) => {
    setEdit(d);
    setF(d ? { parentDepartmentId: d.parentDepartmentId, departmentCode: d.departmentCode, departmentName: d.departmentName, headUserId: d.headUserId,
      sortOrder: d.sortOrder, isActive: d.isActive } : emptyDept);
    setHeadName(d?.headName ?? null);
  };
  return (
    <Card title={t('hr.departments')} actions={manage && <Button onClick={() => open(null)}>{t('hr.newDepartment')}</Button>}>
      {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} onRetry={() => void list.refetch()} /> : tree.length === 0 ? (
        <EmptyState>{t('hr.noDepartments')}</EmptyState>
      ) : (
        <table className="w-full text-sm">
          <thead><tr className={th}><th>{t('hr.department')}</th><th>{t('hr.head')}</th><th className="text-right">{t('hr.employeeCount')}</th><th /><th /></tr></thead>
          <tbody>{tree.map((d) => (
            <tr key={d.id} className="border-t border-line">
              <td style={{ paddingLeft: `${d.depth * 1.25}rem` }}>
                {d.depth > 0 && <span className="text-ink-muted">└ </span>}<span className="font-mono text-xs">{d.departmentCode}</span> {d.departmentName}
              </td>
              <td>{d.headName ?? <span className="text-ink-muted">{t('hr.none')}</span>}</td>
              <td className="text-right tabular-nums">{d.employeeCount}</td>
              <td>{!d.isActive && <span className="text-xs text-ink-muted">{t('hr.inactive')}</span>}</td>
              <td>{manage && <Button onClick={() => open(d)}>{t('hr.edit')}</Button>}</td>
            </tr>))}</tbody>
        </table>
      )}
      {manage && (
        <form className="mt-3 grid gap-2 border-t border-line pt-3 md:grid-cols-3" onSubmit={(e) => {
          e.preventDefault();
          save.mutate({ ...f, id: edit?.id, rowVersion: edit?.rowVersion }, { onSuccess: () => open(null) });
        }}>
          <div className="text-sm font-medium md:col-span-3">{edit ? `${t('hr.editDepartment')} ${edit.departmentCode}` : t('hr.newDepartment')}</div>
          <Field label={t('hr.code')} required disabled={!!edit} value={f.departmentCode} onChange={(e) => setF({ ...f, departmentCode: e.target.value })} />
          <Field label={t('hr.name')} required value={f.departmentName} onChange={(e) => setF({ ...f, departmentName: e.target.value })} />
          <label className="grid gap-1 text-sm">{t('hr.parent')}
            <select className={inputCls} value={f.parentDepartmentId ?? ''} onChange={(e) => setF({ ...f, parentDepartmentId: Number(e.target.value) || null })}>
              <option value="">{t('hr.rootDepartment')}</option>
              {tree.filter((d) => !blocked.has(d.id) && d.isActive).map((d) => (
                <option key={d.id} value={d.id}>{'— '.repeat(d.depth)}{d.departmentCode} {d.departmentName}</option>))}
            </select>
          </label>
          <UserPicker label={t('hr.head')} value={f.headUserId} valueName={headName} onChange={(id, n) => { setF({ ...f, headUserId: id }); setHeadName(n); }} />
          <Field label={t('hr.sortOrder')} type="number" value={f.sortOrder} onChange={(e) => setF({ ...f, sortOrder: Number(e.target.value) || 0 })} />
          {edit && (
            <label className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} />{t('hr.active')}
            </label>
          )}
          {save.isError && <div className="md:col-span-3"><ErrorState error={save.error} /></div>}
          <div className="flex gap-2 md:col-span-3">
            <Button variant="primary" type="submit" loading={save.isPending}>{t('hr.save')}</Button>
            {edit && <Button type="button" onClick={() => open(null)}>{t('hr.cancel')}</Button>}
          </div>
        </form>
      )}
    </Card>
  );
}

const emptyEmp: EmployeeForm = { userId: null, employeeCode: '', departmentId: null, positionId: null, managerUserId: null, startDate: '', status: 'ACTIVE',
  leftDate: null };

function EmployeesCard({ manage }: { manage: boolean }) {
  const { t } = useTranslation();
  const [dept, setDept] = useState('');
  const [status, setStatus] = useState('ACTIVE');
  const [q, setQ] = useState('');
  const list = useEmployees({ departmentId: dept ? Number(dept) : undefined, status: status || undefined, q: q || undefined });
  const depts = useDepartments();
  const positions = usePositions();
  const save = useSaveEmployee();
  const tree = useMemo(() => departmentTree(depts.data ?? []), [depts.data]);
  const [edit, setEdit] = useState<Employee | null>(null);
  const [f, setF] = useState<EmployeeForm>(emptyEmp);
  const [names, setNames] = useState<{ user: string | null; manager: string | null }>({ user: null, manager: null });
  const open = (e: Employee | null) => {
    setEdit(e);
    setF(e ? { userId: e.userId, employeeCode: e.employeeCode, departmentId: e.departmentId, positionId: e.positionId, managerUserId: e.managerUserId,
      startDate: e.startDate, status: e.status, leftDate: e.leftDate } : emptyEmp);
    setNames({ user: e?.fullName ?? null, manager: e?.managerName ?? null });
  };
  return (
    <Card title={t('hr.employees')} actions={manage && <Button onClick={() => open(null)}>{t('hr.newEmployee')}</Button>}>
      <div className="mb-3 flex flex-wrap gap-2">
        <select className={inputCls} aria-label={t('hr.department')} value={dept} onChange={(e) => setDept(e.target.value)}>
          <option value="">{t('hr.allDepartments')}</option>
          {tree.map((d) => <option key={d.id} value={d.id}>{'— '.repeat(d.depth)}{d.departmentName}</option>)}
        </select>
        <select className={inputCls} aria-label={t('hr.statusLabel')} value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">{t('hr.allStatuses')}</option>
          <option value="ACTIVE">{t('hr.status.ACTIVE')}</option><option value="LEFT">{t('hr.status.LEFT')}</option>
        </select>
        <input className={inputCls} placeholder={t('hr.searchCode')} aria-label={t('hr.searchCode')} value={q} onChange={(e) => setQ(e.target.value)} />
      </div>
      {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} onRetry={() => void list.refetch()} /> : list.data.items.length === 0 ? (
        <EmptyState>{t('hr.noEmployees')}</EmptyState>
      ) : (
        <table className="w-full text-sm">
          <thead><tr className={th}><th>{t('hr.employeeCode')}</th><th>{t('hr.fullName')}</th><th>{t('hr.department')}</th><th>{t('hr.position')}</th>
            <th>{t('hr.manager')}</th><th>{t('hr.startDate')}</th><th>{t('hr.statusLabel')}</th><th /></tr></thead>
          <tbody>{list.data.items.map((e) => (
            <tr key={e.id} className="border-t border-line">
              <td className="font-mono text-xs">{e.employeeCode}</td><td>{e.fullName}</td><td>{e.departmentName}</td><td>{e.positionName}</td>
              <td>{e.managerName}</td><td>{formatDate(e.startDate)}</td><td>{t(`hr.status.${e.status}`)}</td>
              <td>{manage && <Button onClick={() => open(e)}>{t('hr.edit')}</Button>}</td>
            </tr>))}</tbody>
        </table>
      )}
      {manage && (
        <form className="mt-3 grid gap-2 border-t border-line pt-3 md:grid-cols-3" onSubmit={(e) => {
          e.preventDefault();
          save.mutate({ ...f, leftDate: f.status === 'LEFT' ? f.leftDate : null, id: edit?.id, rowVersion: edit?.rowVersion }, { onSuccess: () => open(null) });
        }}>
          <div className="text-sm font-medium md:col-span-3">{edit ? `${t('hr.editEmployee')} ${edit.employeeCode}` : t('hr.newEmployee')}</div>
          {edit ? <div className="text-sm">{t('hr.user')}: {names.user}</div> : (
            <UserPicker label={t('hr.user')} value={f.userId} valueName={names.user} onChange={(id, n) => { setF({ ...f, userId: id }); setNames({ ...names, user: n }); }} />
          )}
          <Field label={t('hr.employeeCode')} required value={f.employeeCode} onChange={(e) => setF({ ...f, employeeCode: e.target.value })} />
          <label className="grid gap-1 text-sm">{t('hr.department')}
            <select className={inputCls} required value={f.departmentId ?? ''} onChange={(e) => setF({ ...f, departmentId: Number(e.target.value) || null })}>
              <option value="" />
              {tree.filter((d) => d.isActive || d.id === f.departmentId).map((d) => (
                <option key={d.id} value={d.id}>{'— '.repeat(d.depth)}{d.departmentCode} {d.departmentName}</option>))}
            </select>
          </label>
          <label className="grid gap-1 text-sm">{t('hr.position')}
            <select className={inputCls} value={f.positionId ?? ''} onChange={(e) => setF({ ...f, positionId: Number(e.target.value) || null })}>
              <option value="">{t('hr.none')}</option>
              {positions.data?.filter((p) => p.isActive || p.id === f.positionId).map((p) => <option key={p.id} value={p.id}>{p.positionName}</option>)}
            </select>
          </label>
          <UserPicker label={t('hr.manager')} value={f.managerUserId} valueName={names.manager}
            onChange={(id, n) => { setF({ ...f, managerUserId: id }); setNames({ ...names, manager: n }); }} />
          <DateField label={t('hr.startDate')} required value={f.startDate} onChange={(e) => setF({ ...f, startDate: e.target.value })} />
          {edit && (
            <label className="grid gap-1 text-sm">{t('hr.statusLabel')}
              <select className={inputCls} value={f.status} onChange={(e) => setF({ ...f, status: e.target.value as EmployeeForm['status'] })}>
                <option value="ACTIVE">{t('hr.status.ACTIVE')}</option><option value="LEFT">{t('hr.status.LEFT')}</option>
              </select>
            </label>
          )}
          {edit && f.status === 'LEFT' && (
            <DateField label={t('hr.leftDate')} required value={f.leftDate ?? ''} onChange={(e) => setF({ ...f, leftDate: e.target.value || null })} />
          )}
          {save.isError && <div className="md:col-span-3"><ErrorState error={save.error} /></div>}
          <div className="flex gap-2 md:col-span-3">
            <Button variant="primary" type="submit" loading={save.isPending}>{t('hr.save')}</Button>
            {edit && <Button type="button" onClick={() => open(null)}>{t('hr.cancel')}</Button>}
          </div>
        </form>
      )}
    </Card>
  );
}

function PositionsCard({ manage }: { manage: boolean }) {
  const { t } = useTranslation();
  const list = usePositions();
  const save = useSavePosition();
  const [f, setF] = useState({ positionCode: '', positionName: '', description: '' });
  return (
    <Card title={t('hr.positions')}>
      {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} onRetry={() => void list.refetch()} /> : list.data.length === 0 ? (
        <EmptyState>{t('hr.noPositions')}</EmptyState>
      ) : (
        <table className="w-full text-sm">
          <thead><tr className={th}><th>{t('hr.code')}</th><th>{t('hr.name')}</th><th className="text-right">{t('hr.employeeCount')}</th><th /></tr></thead>
          <tbody>{list.data.map((p) => (
            <tr key={p.id} className="border-t border-line">
              <td className="font-mono text-xs">{p.positionCode}</td><td>{p.positionName}<div className="text-xs text-ink-muted">{p.description}</div></td>
              <td className="text-right tabular-nums">{p.employeeCount}</td>
              <td>{manage && (
                <Button loading={save.isPending} onClick={() => save.mutate({ id: p.id, rowVersion: p.rowVersion, positionCode: p.positionCode,
                  positionName: p.positionName, description: p.description, isActive: !p.isActive })}>
                  {p.isActive ? t('hr.deactivate') : t('hr.activate')}
                </Button>)}
              </td>
            </tr>))}</tbody>
        </table>
      )}
      {manage && (
        <form className="mt-3 grid gap-2 border-t border-line pt-3 md:grid-cols-4" onSubmit={(e) => {
          e.preventDefault();
          save.mutate({ ...f, description: f.description || null }, { onSuccess: () => setF({ positionCode: '', positionName: '', description: '' }) });
        }}>
          <Field label={t('hr.code')} required value={f.positionCode} onChange={(e) => setF({ ...f, positionCode: e.target.value })} />
          <Field label={t('hr.name')} required value={f.positionName} onChange={(e) => setF({ ...f, positionName: e.target.value })} />
          <Field label={t('hr.description')} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} />
          <div className="flex items-end"><Button variant="primary" type="submit" loading={save.isPending}>{t('hr.addPosition')}</Button></div>
          {save.isError && <div className="md:col-span-4"><ErrorState error={save.error} /></div>}
        </form>
      )}
    </Card>
  );
}

/** "Sơ đồ tổ chức" (ADR-074): department tree with heads, employee profiles, positions. Heads and managers feed the workflow approver types. */
export function OrgChartPage() {
  const { t } = useTranslation();
  const manage = useCan('hr.org.manage');
  const [tab, setTab] = useState<'departments' | 'employees' | 'positions'>('departments');
  return (
    <>
      <PageHeader title={t('hr.title')}>
        <p className="text-sm text-ink-muted">{t('hr.subtitle')}</p>
      </PageHeader>
      <div className="mb-3 flex gap-2" role="tablist">
        {(['departments', 'employees', 'positions'] as const).map((k) => (
          <Button key={k} role="tab" aria-selected={tab === k} variant={tab === k ? 'primary' : 'secondary'} onClick={() => setTab(k)}>{t(`hr.${k}`)}</Button>
        ))}
      </div>
      {tab === 'departments' && <DepartmentsCard manage={manage} />}
      {tab === 'employees' && <EmployeesCard manage={manage} />}
      {tab === 'positions' && <PositionsCard manage={manage} />}
    </>
  );
}
