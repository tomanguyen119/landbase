/**
 * Business Process Center – data contract (ADR-119). The catalogue (platform/processes/catalog/*) describes the real processes
 * implemented in LandCore, at four levels (enterprise → department → module → transaction). Every step states where it comes from in
 * the code (`source`) or is marked as an assumption awaiting confirmation; nothing here is a business rule by itself – the server enforces
 * rules. The viewer (modules/processes, design-system/FlowDiagram) renders these definitions and, for transaction flows, overlays the live
 * state of one record.
 */

export type ProcessLevel = 'enterprise' | 'department' | 'module' | 'transaction';

/** Shape of a node: task (one action), approval (four-eyes / workflow), decision (branch), parallel (fork/join), event (start/end/timer),
 * exception (cancel, refund, dispute…), subprocess (links to another ProcessDefinition). */
export type StepKind = 'start' | 'end' | 'task' | 'approval' | 'decision' | 'parallel' | 'event' | 'exception' | 'subprocess';

/** Whether a step must happen, may be skipped (tenant configuration / business model) or only happens on an exception path. */
export type StepNecessity = 'required' | 'optional' | 'exception';

export interface CommonError {
  problem: string;
  fix: string;
}

export interface ProcessStep {
  id: string;
  label: string;
  kind: StepKind;
  necessity?: StepNecessity; // default 'required'
  /** Swim lane: department or role responsible (e.g. "Kinh doanh", "Kế toán", "Pháp lý"). */
  lane?: string;
  /** Module key that owns the step (same keys as `ModuleKey` below). */
  module?: ModuleKey;
  /** In-app screen where the step is done (an existing route, never invented). */
  route?: string;
  /** For subprocess steps: id of the linked ProcessDefinition. */
  subprocess?: string;
  purpose: string;
  owner: string;
  inputs: string[];
  actions: string[];
  /** Data created / updated (entity names as users know them, with the table in brackets when useful). */
  creates: string[];
  updates: string[];
  /** Modules that receive data from this step. */
  nextModules: ModuleKey[];
  /** Conditions to move on (server-enforced rules first; "Cấu hình" for tenant rules). */
  exitCriteria: string[];
  documents?: string[];
  permissions?: string[];
  commonErrors?: CommonError[];
  /**
   * Live mapping: the step is "done/current/pending" according to this entity status. `reached` = statuses at which the step counts as
   * done; `current` = statuses at which the record is waiting at this step; `failed` = statuses that mean this step failed / was cancelled.
   */
  status?: { entity: string; field: string; reached?: string[]; current?: string[]; failed?: string[] };
  /** Where the description comes from: file paths / ADR numbers, or 'assumption' (then listed in the audit's business questions). */
  source: string[];
}

export type EdgeKind = 'normal' | 'optional' | 'exception' | 'parallel' | 'data';

export interface ProcessEdge {
  from: string;
  to: string;
  label?: string;
  kind?: EdgeKind; // default 'normal'
}

export type EnterpriseType =
  | 'DEVELOPER' // Chủ đầu tư
  | 'PROJECT_DEVELOPMENT' // Phát triển dự án
  | 'DISTRIBUTOR' // Phân phối
  | 'EXCHANGE' // Sàn giao dịch
  | 'BROKERAGE' // Môi giới
  | 'ASSET_MANAGEMENT' // Quản lý / khai thác tài sản
  | 'LEASING' // Cho thuê
  | 'INVESTMENT' // Đầu tư, mua bán BĐS
  | 'URBAN_INDUSTRIAL_PARK' // Phát triển khu đô thị, khu công nghiệp
  | 'CONGLOMERATE'; // Tập đoàn đa ngành / đa công ty

export type ModuleKey =
  | 'land' | 'investment' | 'legal' | 'project' | 'property' | 'pricing' | 'marketing' | 'crm' | 'sales' | 'agency' | 'contract'
  | 'collection' | 'finance' | 'accounting' | 'budget' | 'procurement' | 'construction' | 'handover' | 'customer-service' | 'asset'
  | 'hr' | 'documents' | 'workflow' | 'reporting' | 'ai' | 'admin' | 'gis' | 'portals';

export interface ProcessDefinition {
  id: string;
  level: ProcessLevel;
  title: string;
  summary: string;
  /** Who uses it. */
  users: string[];
  inputs: string[];
  outputs: string[];
  modules: ModuleKey[];
  steps: ProcessStep[];
  edges: ProcessEdge[];
  /** Routes (prefix match) whose "Sơ đồ nghiệp vụ" button opens this process. */
  routes?: string[];
  /** Business models the process applies to; empty/undefined = all. */
  enterpriseTypes?: EnterpriseType[];
  /** Child processes (drill-down: enterprise → department → module → transaction). */
  children?: string[];
  /** Known gaps / assumptions shown to the user as "Chưa có trong hệ thống" or "Giả định – chờ xác nhận". */
  notes?: { kind: 'gap' | 'assumption' | 'rule'; text: string }[];
}

/** Live state of one step for a given record (transaction workflow overlay). */
export type StepState = 'done' | 'current' | 'pending' | 'blocked' | 'error' | 'skipped';
