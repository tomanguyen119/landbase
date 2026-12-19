import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { Combobox, type ComboOption, type ComboboxProps } from '../../design-system/Combobox';
import { formatVnd } from '../format';
import { http } from '../http/client';
import { useLegalEntityStore } from '../legal-entity/legalEntityStore';

/**
 * Typed pickers (ADR-105): one generic combobox, a thin wrapper per entity. Each searches an existing list endpoint of the owning module (its
 * permission, project scope, legal entity and RLS apply) and returns only id + code + display name (+ a short hint already shown on that list
 * screen, e.g. a masked phone). The value handed to the form is still the id (the cost code for CostCodePicker), so no payload changes.
 */
type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
type Base<V extends string | number = number, D = unknown> = Omit<ComboboxProps<V, D>, 'load' | 'queryKey' | 'resolve'>;
const PAGE = 20;
const opt = (q: string) => q || undefined;
const useLe = () => useLegalEntityStore((s) => s.current);
const statusHint = (t: TFunction, s: string | null | undefined) => (s ? t(`pickers.status.${s}`, { defaultValue: s }) : null);
const join = (...parts: Array<string | null | undefined | false>) => parts.filter(Boolean).join(' · ') || null;

// ------------------------------------------------------------------------------------------------ project

type ProjectRow = { id: number; projectCode: string; projectName: string; status: string };
const projectOption = (t: TFunction) => (p: ProjectRow): ComboOption => ({ value: p.id, code: p.projectCode, label: p.projectName, hint: statusHint(t, p.status) });
export function ProjectPicker(props: Base) {
  const { t } = useTranslation();
  const le = useLe();
  return <Combobox {...props} queryKey={['pick', 'project', le]}
    load={(q, signal) => http.get<Paged<ProjectRow>>('/prj/projects', { search: opt(q), pageSize: PAGE }, signal)
      .then((r) => ({ items: r.items.map(projectOption(t)), total: r.total }))}
    resolve={(id, signal) => http.get<ProjectRow>(`/prj/projects/${id}`, undefined, signal).then(projectOption(t))} />;
}

// ------------------------------------------------------------------------------------------------ supplier

export type SupplierRow = { id: number; supplierCode: string; supplierName: string; status: string; bankName?: string | null; bankAccountNoMasked?: string | null };
export function SupplierPicker({ status, ...props }: Base<number, SupplierRow> & { status?: string }) {
  const { t } = useTranslation();
  const le = useLe();
  return <Combobox {...props} queryKey={['pick', 'supplier', le, status]}
    load={(q, signal) => http.get<SupplierRow[]>('/pur/suppliers', { q: opt(q), status }, signal).then((rows) => ({
      items: rows.slice(0, 50).map((s) => ({ value: s.id, code: s.supplierCode, label: s.supplierName, hint: s.status === 'ACTIVE' ? null : statusHint(t, s.status),
        data: s })), total: rows.length }))} />;
}

// ------------------------------------------------------------------------------------------------ customer (masked phone only, as on the customer list)

type CustomerRow = { id: number; customerCode: string; fullName: string; phoneMasked: string | null };
// No resolve by id: opening a customer record is a PII read of its own; a saved value without its name shows as "#id".
export function CustomerPicker(props: Base) {
  const { t } = useTranslation();
  const le = useLe();
  return <Combobox placeholder={t('pickers.ph.customer')} {...props} queryKey={['pick', 'customer', le]} minChars={props.minChars ?? 2}
    load={(q, signal) => http.get<Paged<CustomerRow>>('/crm/customers', { search: opt(q), pageSize: PAGE }, signal)
      .then((r) => ({ items: r.items.map((c) => ({ value: c.id, code: c.customerCode, label: c.fullName, hint: c.phoneMasked })), total: r.total }))} />;
}

// ------------------------------------------------------------------------------------------------ sales transaction (deal)

export type TransactionRow = { id: number; transactionNo: string; projectId: number; propertyCode: string | null; primaryCustomerId: number;
  customerName: string | null; status: string };
export function SalesTransactionPicker({ customerId, projectId, ...props }: Base<number, TransactionRow> & { customerId?: number | null; projectId?: number | null }) {
  const { t } = useTranslation();
  const le = useLe();
  return <Combobox placeholder={t('pickers.ph.transaction')} {...props} queryKey={['pick', 'transaction', le, customerId ?? null, projectId ?? null]}
    load={(q, signal) => http.get<Paged<TransactionRow>>('/sal/transactions', { search: opt(q), customerId: customerId ?? undefined,
      projectId: projectId ?? undefined, pageSize: PAGE }, signal)
      .then((r) => ({ items: r.items.map((x) => ({ value: x.id, code: x.transactionNo, label: join(x.customerName, x.propertyCode) ?? '',
        hint: statusHint(t, x.status), data: x })), total: r.total }))} />;
}

// ------------------------------------------------------------------------------------------------ sale contract

export type ContractRow = { id: number; contractNo: string; transactionId: number; transactionNo: string | null; status: string };
export function ContractPicker({ transactionId, ...props }: Base<number, ContractRow> & { transactionId?: number | null }) {
  const { t } = useTranslation();
  const le = useLe();
  return <Combobox placeholder={t('pickers.ph.contract')} {...props} queryKey={['pick', 'contract', le, transactionId ?? null]}
    load={(q, signal) => http.get<Paged<ContractRow>>('/ctr/contracts', { q: opt(q), transactionId: transactionId ?? undefined, pageSize: PAGE }, signal)
      .then((r) => ({ items: r.items.map((c) => ({ value: c.id, code: c.contractNo,
        label: c.transactionNo ? t('pickers.ofDeal', { no: c.transactionNo }) : '', hint: statusHint(t, c.status), data: c })), total: r.total }))} />;
}

// ------------------------------------------------------------------------------------------------ purchase order

type OrderRow = { id: number; orderNo: string; supplierName: string; projectId: number; totalAmount: number; status: string };
export function PurchaseOrderPicker({ projectId, ...props }: Base & { projectId?: number | null }) {
  const { t } = useTranslation();
  const le = useLe();
  return <Combobox placeholder={t('pickers.ph.order')} {...props} queryKey={['pick', 'order', le, projectId ?? null]}
    load={(q, signal) => http.get<Paged<OrderRow>>('/pur/orders', { q: opt(q), projectId: projectId ?? undefined, pageSize: PAGE }, signal)
      .then((r) => ({ items: r.items.map((o) => ({ value: o.id, code: o.orderNo, label: o.supplierName,
        hint: join(statusHint(t, o.status), formatVnd(o.totalAmount)) })), total: r.total }))} />;
}

// ------------------------------------------------------------------------------------------------ internal user (name and login only)

type UserRow = { id: number; userName: string; fullName: string };
export function UserPicker(props: Base) {
  const { t } = useTranslation();
  return <Combobox placeholder={t('pickers.ph.user')} {...props} queryKey={['pick', 'user']} minChars={props.minChars ?? 2}
    load={(q, signal) => http.get<UserRow[]>('/core/user-directory', { q }, signal)
      .then((rows) => ({ items: rows.map((u) => ({ value: u.id, code: u.userName, label: u.fullName })) }))}
    resolve={(id, signal) => http.get<UserRow[]>('/core/user-directory', { ids: String(id) }, signal)
      .then((rows) => rows[0] ? { value: rows[0].id, code: rows[0].userName, label: rows[0].fullName } : null)} />;
}

// ------------------------------------------------------------------------------------------------ cost code (value = the code; free text still allowed)

type CostCodeRow = { costCode: string; description: string; inApprovedBudget: boolean };
export function CostCodePicker({ projectId, ...props }: Base<string> & { projectId?: number | null }) {
  const { t } = useTranslation();
  const le = useLe();
  return <Combobox<string> {...props} queryKey={['pick', 'cost-code', le, projectId ?? null]} fallback={props.fallback ?? 'text'}
    allowCustom={props.allowCustom ?? ((q) => q.trim().slice(0, 50) || null)}
    load={(q, signal) => http.get<CostCodeRow[]>('/bud/cost-codes', { q: opt(q), projectId: projectId ?? undefined }, signal)
      .then((rows) => ({ items: rows.map((c) => ({ value: c.costCode, code: c.costCode, label: c.description,
        hint: c.inApprovedBudget ? t('pickers.inApprovedBudget') : null })) }))} />;
}

// ------------------------------------------------------------------------------------------------ property (unit)

type PropertyRow = { id: number; propertyCode: string; propertyTypeCode: string; floorNo: string | null; projectId: number };
export function PropertyPicker({ projectId, ...props }: Base & { projectId?: number | null }) {
  const { t } = useTranslation();
  const le = useLe();
  const show = (p: PropertyRow): ComboOption => ({ value: p.id, code: p.propertyCode, label: p.propertyTypeCode,
    hint: p.floorNo ? t('pickers.floor', { floor: p.floorNo }) : null });
  return <Combobox {...props} queryKey={['pick', 'property', le, projectId ?? null]}
    load={(q, signal) => http.get<Paged<PropertyRow>>('/prop/properties', { search: opt(q), projectId: projectId ?? undefined, pageSize: PAGE }, signal)
      .then((r) => ({ items: r.items.map(show), total: r.total }))}
    resolve={(id, signal) => http.get<PropertyRow>(`/prop/properties/${id}`, undefined, signal).then(show)} />;
}

// ------------------------------------------------------------------------------------------------ legal entity (the caller's own; filtered here)

type MyLegalEntity = { id: number; legalEntityCode: string; legalName: string; shortName: string | null };
export function LegalEntityPicker(props: Base) {
  const fold = (s: string) => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/gi, 'd').toLowerCase();
  const show = (l: MyLegalEntity): ComboOption => ({ value: l.id, code: l.legalEntityCode, label: l.shortName ?? l.legalName });
  return <Combobox {...props} queryKey={['pick', 'legal-entity']}
    load={(q, signal) => http.get<MyLegalEntity[]>('/core/me/legal-entities', undefined, signal)
      .then((rows) => ({ items: rows.filter((l) => !q || fold(`${l.legalEntityCode} ${l.legalName} ${l.shortName ?? ''}`).includes(fold(q))).map(show) }))}
    resolve={(id, signal) => http.get<MyLegalEntity[]>('/core/me/legal-entities', undefined, signal)
      .then((rows) => { const l = rows.find((x) => x.id === id); return l ? show(l) : null; })} />;
}

// ------------------------------------------------------------------------------------------------ subdivision of a project (block / zone; filtered here)

type SubdivisionRow = { id: number; subdivisionCode: string; subdivisionName: string };
export function SubdivisionPicker({ projectId, ...props }: Base & { projectId: number }) {
  const le = useLe();
  const fold = (s: string) => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/gi, 'd').toLowerCase();
  return <Combobox {...props} queryKey={['pick', 'subdivision', le, projectId]}
    load={(q, signal) => http.get<SubdivisionRow[]>(`/prj/projects/${projectId}/subdivisions`, undefined, signal)
      .then((rows) => ({ items: rows.filter((s) => !q || fold(`${s.subdivisionCode} ${s.subdivisionName}`).includes(fold(q)))
        .map((s) => ({ value: s.id, code: s.subdivisionCode, label: s.subdivisionName })) }))} />;
}

// ------------------------------------------------------------------------------------------------ document (title only; confidentiality filtered by the server)

type DocumentRow = { id: number; title: string; category: string; createdAt: string };
export function DocumentPicker({ category, ...props }: Base & { category?: string }) {
  const le = useLe();
  const show = (d: DocumentRow): ComboOption => ({ value: d.id, label: d.title, hint: d.createdAt.slice(0, 10) });
  return <Combobox {...props} queryKey={['pick', 'document', le, category ?? null]}
    load={(q, signal) => http.get<Paged<DocumentRow>>('/doc/documents', { search: opt(q), category, pageSize: PAGE }, signal)
      .then((r) => ({ items: r.items.map(show), total: r.total }))}
    resolve={(id, signal) => http.get<DocumentRow>(`/doc/documents/${id}`, undefined, signal).then(show)} />;
}
