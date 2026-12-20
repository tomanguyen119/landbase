import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Badge, Button, Card, Checkbox, DataTable, DatePicker, ErrorState, Field, PageHeader, SearchInput, Select, Tabs, controlCls, cx, focusRing, type DataColumn,
} from '../../../design-system';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { Link } from 'react-router';
import {
  departmentTree, descendantsOf, useColleagues, useDepartments, useEmployees, usePositions, useSaveDepartment, useSaveEmployee, useSavePosition,
  type Department, type DepartmentForm, type Employee, type EmployeeForm, type Position, type TreeRow,
} from '../api';

/** Picks an internal colleague by name (at least two letters); shows the current choice. */
function UserPicker({ label, value, valueName, onChange }: { label: string; value: number | null; valueName?: string | null;
  onChange: (id: number | null, name: string | null) => void }) {
  const { t } = useTranslation();
  const [q, setQ] = useState('');
  const people = useColleagues(q);
  return (
    <label className="grid gap-1 text-sm font-medium text-ink">{label}
      <div className="flex items-center gap-2 font-normal">
        <span className="min-w-24 text-caption text-ink-muted">{value ? (valueName ?? `#${value}`) : t('hr.none')}</span>
        {value != null && <Button type="button" size="sm" variant="ghost" onClick={() => onChange(null, null)}>{t('hr.clear')}</Button>}
      </div>
      <input className={controlCls} placeholder={t('hr.searchUser')} aria-label={`${label} – ${t('hr.searchUser')}`} value={q} onChange={(e) => setQ(e.target.value)} />
      {people.data && people.data.length > 0 && (
        <select className={controlCls} aria-label={label} value="" onChange={(e) => {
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
  const deptColumns: DataColumn<TreeRow>[] = [
    { key: 'name', header: t('hr.department'), cell: (d) => (
      <span style={{ paddingLeft: `${d.depth * 1.25}rem` }} className="inline-block">
        {d.depth > 0 && <span className="text-ink-subtle" aria-hidden>└ </span>}<span className="font-mono text-caption text-ink-muted">{d.departmentCode}</span> {d.departmentName}
      </span>
    ) },
    { key: 'head', header: t('hr.head'), cell: (d) => d.headName ?? <span className="text-ink-muted">{t('hr.none')}</span> },
    { key: 'count', header: t('hr.employeeCount'), numeric: true, value: (d) => d.employeeCount },
    { key: 'state', header: <span className="sr-only">{t('hr.active')}</span>, cell: (d) => !d.isActive && <Badge size="sm">{t('hr.inactive')}</Badge> },
    { key: 'edit', header: <span className="sr-only">{t('hr.edit')}</span>, align: 'right', cell: (d) => manage && <Button size="sm" variant="ghost" onClick={() => open(d)}>{t('hr.edit')}</Button> },
  ];
  return (
    <Card title={t('hr.departments')} padding="sm" actions={manage && <Button onClick={() => open(null)}>{t('hr.newDepartment')}</Button>}>
      <DataTable caption={t('hr.departments')} columns={deptColumns} rows={tree} rowKey={(d) => d.id} loading={list.isPending}
        error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('hr.noDepartments')}
        onRowClick={manage ? (d) => open(d) : undefined} rowLabel={(d) => `${d.departmentCode} ${d.departmentName}`} selectedKey={edit?.id} />
      {manage && (
        <form className="mt-3 grid gap-2 border-t border-line pt-3 md:grid-cols-3" onSubmit={(e) => {
          e.preventDefault();
          save.mutate({ ...f, id: edit?.id, rowVersion: edit?.rowVersion }, { onSuccess: () => open(null) });
        }}>
          <div className="text-sm font-medium md:col-span-3">{edit ? `${t('hr.editDepartment')} ${edit.departmentCode}` : t('hr.newDepartment')}</div>
          <Field label={t('hr.code')} required disabled={!!edit} value={f.departmentCode} onChange={(e) => setF({ ...f, departmentCode: e.target.value })} />
          <Field label={t('hr.name')} required value={f.departmentName} onChange={(e) => setF({ ...f, departmentName: e.target.value })} />
          <Select label={t('hr.parent')} value={String(f.parentDepartmentId ?? '')} onChange={(e) => setF({ ...f, parentDepartmentId: Number(e.target.value) || null })}
            options={[{ value: '', label: t('hr.rootDepartment') }, ...tree.filter((d) => !blocked.has(d.id) && d.isActive).map((d) => (
              { value: String(d.id), label: `${'— '.repeat(d.depth)}${d.departmentCode} ${d.departmentName}` }))]} />
          <UserPicker label={t('hr.head')} value={f.headUserId} valueName={headName} onChange={(id, n) => { setF({ ...f, headUserId: id }); setHeadName(n); }} />
          <Field label={t('hr.sortOrder')} type="number" value={f.sortOrder} onChange={(e) => setF({ ...f, sortOrder: Number(e.target.value) || 0 })} />
          {edit && <div className="flex items-end"><Checkbox label={t('hr.active')} checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} /></div>}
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
  const empColumns: DataColumn<Employee>[] = [
    { key: 'code', header: t('hr.employeeCode'), sortable: true, value: (e) => e.employeeCode, cell: (e) => <span className="font-mono text-caption">{e.employeeCode}</span> },
    { key: 'name', header: t('hr.fullName'), sortable: true, value: (e) => e.fullName ?? '' },
    { key: 'dept', header: t('hr.department'), value: (e) => e.departmentName ?? '' },
    { key: 'pos', header: t('hr.position'), value: (e) => e.positionName ?? '' },
    { key: 'mgr', header: t('hr.manager'), value: (e) => e.managerName ?? '' },
    { key: 'start', header: t('hr.startDate'), cell: (e) => <span className="num">{formatDate(e.startDate)}</span> },
    { key: 'status', header: t('hr.statusLabel'), cell: (e) => <Badge size="sm" tone={e.status === 'ACTIVE' ? 'success' : 'neutral'}>{t(`hr.status.${e.status}`)}</Badge> },
    { key: 'edit', header: <span className="sr-only">{t('hr.edit')}</span>, align: 'right', cell: (e) => manage && <Button size="sm" variant="ghost" onClick={() => open(e)}>{t('hr.edit')}</Button> },
  ];
  return (
    <Card title={t('hr.employees')} padding="sm" actions={manage && <Button onClick={() => open(null)}>{t('hr.newEmployee')}</Button>}>
      <div className="mb-3 flex flex-wrap items-end gap-2">
        <Select label={t('hr.department')} hideLabel className="w-full sm:w-60" value={dept} onChange={(e) => setDept(e.target.value)}
          options={[{ value: '', label: t('hr.allDepartments') }, ...tree.map((d) => ({ value: String(d.id), label: `${'— '.repeat(d.depth)}${d.departmentName}` }))]} />
        <Select label={t('hr.statusLabel')} hideLabel className="w-full sm:w-44" value={status} onChange={(e) => setStatus(e.target.value)}
          options={[{ value: '', label: t('hr.allStatuses') }, { value: 'ACTIVE', label: t('hr.status.ACTIVE') }, { value: 'LEFT', label: t('hr.status.LEFT') }]} />
        <SearchInput value={q} onChange={setQ} label={t('hr.searchCode')} placeholder={t('hr.searchCode')} className="w-full sm:w-64" />
      </div>
      <DataTable caption={t('hr.employees')} columns={empColumns} rows={list.data?.items ?? []} rowKey={(e) => e.id} loading={list.isPending}
        error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('hr.noEmployees')}
        onRowClick={manage ? (e) => open(e) : undefined} rowLabel={(e) => `${e.employeeCode} ${e.fullName ?? ''}`} selectedKey={edit?.id} />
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
          <Select label={t('hr.department')} required placeholder="" value={String(f.departmentId ?? '')} onChange={(e) => setF({ ...f, departmentId: Number(e.target.value) || null })}
            options={tree.filter((d) => d.isActive || d.id === f.departmentId).map((d) => (
              { value: String(d.id), label: `${'— '.repeat(d.depth)}${d.departmentCode} ${d.departmentName}` }))} />
          <Select label={t('hr.position')} value={String(f.positionId ?? '')} onChange={(e) => setF({ ...f, positionId: Number(e.target.value) || null })}
            options={[{ value: '', label: t('hr.none') }, ...(positions.data ?? []).filter((p) => p.isActive || p.id === f.positionId).map((p) => ({ value: String(p.id), label: p.positionName }))]} />
          <UserPicker label={t('hr.manager')} value={f.managerUserId} valueName={names.manager}
            onChange={(id, n) => { setF({ ...f, managerUserId: id }); setNames({ ...names, manager: n }); }} />
          <DatePicker label={t('hr.startDate')} hint="" required value={f.startDate} onChange={(v) => setF({ ...f, startDate: v })} />
          {edit && (
            <Select label={t('hr.statusLabel')} value={f.status} onChange={(e) => setF({ ...f, status: e.target.value as EmployeeForm['status'] })}
              options={[{ value: 'ACTIVE', label: t('hr.status.ACTIVE') }, { value: 'LEFT', label: t('hr.status.LEFT') }]} />
          )}
          {edit && f.status === 'LEFT' && (
            <DatePicker label={t('hr.leftDate')} hint="" required value={f.leftDate ?? ''} onChange={(v) => setF({ ...f, leftDate: v || null })} />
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
  const posColumns: DataColumn<Position>[] = [
    { key: 'code', header: t('hr.code'), sortable: true, value: (p) => p.positionCode, cell: (p) => <span className="font-mono text-caption">{p.positionCode}</span> },
    { key: 'name', header: t('hr.name'), sortable: true, value: (p) => p.positionName, cell: (p) => (
      <span className={p.isActive ? undefined : 'text-ink-muted'}>{p.positionName}{p.description && <span className="block text-caption text-ink-muted">{p.description}</span>}</span>
    ) },
    { key: 'count', header: t('hr.employeeCount'), numeric: true, value: (p) => p.employeeCount },
    { key: 'toggle', header: <span className="sr-only">{t('hr.activate')}</span>, align: 'right', cell: (p) => manage && (
      <Button size="sm" variant="ghost" loading={save.isPending && save.variables?.id === p.id} onClick={() => save.mutate({ id: p.id, rowVersion: p.rowVersion, positionCode: p.positionCode,
        positionName: p.positionName, description: p.description, isActive: !p.isActive })}>
        {p.isActive ? t('hr.deactivate') : t('hr.activate')}
      </Button>
    ) },
  ];
  return (
    <Card title={t('hr.positions')} padding="sm">
      <DataTable caption={t('hr.positions')} columns={posColumns} rows={list.data ?? []} rowKey={(p) => p.id} loading={list.isPending}
        error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('hr.noPositions')} />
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
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<Link to="/app/admin" className={cx('rounded-sm text-caption font-medium text-primary hover:underline', focusRing)}>{t('admin.home.title')}</Link>} title={t('hr.title')} description={t('hr.subtitle')} />
      <Tabs label={t('hr.title')} value={tab} onChange={setTab}
        items={(['departments', 'employees', 'positions'] as const).map((k) => ({ id: k, label: t(`hr.${k}`) }))}>
        {tab === 'departments' && <DepartmentsCard manage={manage} />}
        {tab === 'employees' && <EmployeesCard manage={manage} />}
        {tab === 'positions' && <PositionsCard manage={manage} />}
      </Tabs>
    </div>
  );
}
