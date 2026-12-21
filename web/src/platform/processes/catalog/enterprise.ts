import type { ProcessDefinition } from '../types';
import { chain, edge, end, start, sub } from './build';

/**
 * Level 1 (enterprise) and level 2 (department) workflows (ADR-119). The enterprise flow is the developer model (chủ đầu tư) as implemented;
 * other business models reuse a subset of the same modules – described in notes as assumptions until the business-model configuration
 * (ADR-112, Agent 01) decides which steps each model switches on.
 */
const D3 = 'docs/design/03-BUSINESS-PROCESSES.md';

export const enterpriseDeveloper: ProcessDefinition = {
  id: 'enterprise.developer',
  level: 'enterprise',
  title: 'Chuỗi giá trị chủ đầu tư bất động sản (toàn doanh nghiệp)',
  summary: 'Từ quỹ đất đến chăm sóc sau bàn giao: quỹ đất → phương án đầu tư → dự án → pháp lý & cổng mở bán / ngân sách → mua sắm & thi công → '
    + 'sản phẩm & giá → marketing → CRM → bán hàng (trực tiếp / đại lý) → hợp đồng → thu tiền → tài chính – kế toán → bàn giao → CSKH. '
    + 'Phê duyệt và tài liệu là lớp nền dùng chung.',
  users: ['Ban điều hành', 'Mọi phòng ban'],
  inputs: ['Cơ hội đất đai / dự án', 'Vốn', 'Pháp nhân chủ đầu tư'],
  outputs: ['Sản phẩm đã bán, đã thu tiền, đã bàn giao', 'Sổ sách kế toán', 'Báo cáo điều hành'],
  modules: ['land', 'investment', 'project', 'legal', 'budget', 'procurement', 'construction', 'property', 'pricing', 'marketing', 'crm', 'sales',
    'agency', 'contract', 'collection', 'finance', 'accounting', 'handover', 'customer-service', 'documents', 'workflow', 'reporting'],
  routes: ['/app'],
  enterpriseTypes: ['DEVELOPER', 'PROJECT_DEVELOPMENT', 'CONGLOMERATE'],
  steps: [
    start('start', 'Cơ hội đầu tư'),
    sub('land', 'Phát triển quỹ đất', 'module.land', {
      lane: 'Đầu tư – Quỹ đất', module: 'land', route: '/app/land/parcels',
      purpose: 'Tìm kiếm, ghi nhận và xác minh pháp lý thửa đất.', owner: 'Phát triển quỹ đất', nextModules: ['investment'], source: [D3],
    }),
    sub('investment', 'Thẩm định & quyết định đầu tư', 'module.investment', {
      lane: 'Đầu tư – Quỹ đất', module: 'investment', route: '/app/ivm/cases',
      purpose: 'Phương án đầu tư, dòng tiền, chỉ số; duyệt.', owner: 'Hội đồng đầu tư', nextModules: ['project'],
    }),
    sub('project', 'Lập dự án', 'module.project', {
      lane: 'Dự án – Thi công', module: 'project', route: '/app/projects',
      purpose: 'Dự án, giai đoạn, phân khu, thành viên – gốc dữ liệu của mọi phân hệ.', owner: 'Phát triển dự án',
      nextModules: ['legal', 'budget', 'property', 'construction'],
    }),
    sub('legal', 'Pháp lý dự án & cổng mở bán', 'module.legal', {
      lane: 'Pháp lý', module: 'legal', route: '/app/sales-gate',
      purpose: 'Văn bản pháp lý, điều kiện và quyết định mở bán theo phân khu.', owner: 'Pháp lý', nextModules: ['sales', 'property'],
    }),
    sub('budget', 'Ngân sách dự án', 'module.budget', {
      lane: 'Tài chính – Kế toán', module: 'budget', route: '/app/bud/budgets',
      purpose: 'Ngân sách theo mã chi phí, duyệt.', owner: 'Ban QLDA / Kế toán quản trị', nextModules: ['procurement', 'finance'],
    }),
    sub('procurement', 'Mua sắm', 'module.procurement', {
      lane: 'Mua sắm', module: 'procurement', route: '/app/pur/requests',
      purpose: 'Đề nghị mua, đơn mua, nhận hàng, hóa đơn NCC.', owner: 'Mua sắm', nextModules: ['finance', 'budget'],
    }),
    sub('construction', 'Thi công theo mốc', 'module.construction', {
      lane: 'Dự án – Thi công', module: 'construction', route: '/app/ops/milestones',
      purpose: 'Mốc tiến độ – căn cứ đến hạn các đợt thu theo tiến độ.', owner: 'Ban QLDA', nextModules: ['collection'],
    }),
    sub('product', 'Sản phẩm & bảng hàng', 'module.property', {
      lane: 'Kinh doanh', module: 'property', route: '/app/inventory',
      purpose: 'Quỹ căn, 7 chiều trạng thái, mở bán.', owner: 'Quản lý sản phẩm', nextModules: ['pricing', 'sales'],
    }),
    sub('pricing', 'Giá & chính sách bán hàng', 'module.pricing', {
      lane: 'Kinh doanh', module: 'pricing', route: '/app/price-lists',
      purpose: 'Bảng giá, chính sách, khuyến mãi, phương thức thanh toán có duyệt.', owner: 'Giám đốc kinh doanh', nextModules: ['sales'],
    }),
    sub('marketing', 'Marketing', 'module.marketing', {
      lane: 'Marketing', module: 'marketing', route: '/app/campaigns', necessity: 'optional',
      purpose: 'Chiến dịch tạo lead.', owner: 'Marketing', nextModules: ['crm'],
    }),
    sub('crm', 'Khách hàng & cơ hội', 'module.crm', {
      lane: 'Kinh doanh', module: 'crm', route: '/app/leads',
      purpose: 'Lead → khách hàng → cơ hội.', owner: 'Kinh doanh', nextModules: ['sales'],
    }),
    sub('agency', 'Kênh đại lý', 'module.agency', {
      lane: 'Đại lý', module: 'agency', route: '/app/agency', necessity: 'optional',
      purpose: 'Bán qua đại lý được phân giỏ; hoa hồng.', owner: 'Quản lý kênh', nextModules: ['sales', 'accounting'],
    }),
    sub('sales', 'Bán hàng', 'module.sales', {
      lane: 'Kinh doanh', module: 'sales', route: '/app/transactions',
      purpose: 'Giữ chỗ, báo giá, đặt cọc.', owner: 'Kinh doanh', nextModules: ['contract', 'collection'],
    }),
    sub('contract', 'Hợp đồng', 'module.contract', {
      lane: 'Pháp lý', module: 'contract', route: '/app/contracts',
      purpose: 'Hợp đồng mua bán: soạn, rà soát, duyệt, ký.', owner: 'Sale Admin / Pháp chế', nextModules: ['collection'],
    }),
    sub('collection', 'Thu tiền', 'module.collection', {
      lane: 'Tài chính – Kế toán', module: 'collection', route: '/app/receivables',
      purpose: 'Lịch thanh toán, phiếu thu, phân bổ, nhắc hạn, phạt.', owner: 'Kế toán thu', nextModules: ['accounting', 'handover'],
    }),
    sub('finance', 'Tài chính – chi tiền', 'module.finance', {
      lane: 'Tài chính – Kế toán', module: 'finance', route: '/app/fin/payment-requests',
      purpose: 'Công nợ phải trả, đề nghị thanh toán, hoàn tiền, quỹ.', owner: 'Kế toán công nợ', nextModules: ['accounting'],
    }),
    sub('accounting', 'Kế toán', 'module.accounting', {
      lane: 'Tài chính – Kế toán', module: 'accounting', route: '/app/gl/entries',
      purpose: 'Bút toán nháp từ chứng từ, ghi sổ hai người, khóa kỳ.', owner: 'Kế toán tổng hợp', nextModules: ['reporting'],
    }),
    sub('handover', 'Bàn giao', 'module.handover', {
      lane: 'CSKH – Bàn giao', module: 'handover', route: '/app/handover-plans',
      purpose: 'Kế hoạch, điều kiện, biên bản, hoàn tất.', owner: 'Ban bàn giao', nextModules: ['customer-service'],
    }),
    sub('care', 'Chăm sóc sau bán', 'module.customer-service', {
      lane: 'CSKH – Bàn giao', module: 'customer-service', route: '/app/tickets',
      purpose: 'Yêu cầu, khiếu nại, cổng khách hàng.', owner: 'CSKH', nextModules: ['crm'],
    }),
    sub('platform', 'Phê duyệt, tài liệu, tự động hoá', 'module.documents', {
      lane: 'Toàn doanh nghiệp', module: 'workflow', route: '/app/approvals',
      purpose: 'Lớp nền: mọi chứng từ quan trọng duyệt qua workflow; tài liệu có phiên bản.', owner: 'Mọi phòng ban',
    }),
    end('end', 'Vòng đời dự án khép lại'),
  ],
  edges: [
    ...chain(['start', 'land', 'investment', 'project']),
    edge('project', 'legal', 'Song song', 'parallel'), edge('project', 'budget', 'Song song', 'parallel'), edge('project', 'product', 'Song song', 'parallel'),
    edge('budget', 'procurement'), edge('procurement', 'construction'),
    edge('product', 'pricing'), edge('legal', 'sales', 'Cổng mở bán', 'data'), edge('pricing', 'sales'),
    edge('marketing', 'crm'), edge('crm', 'sales'), edge('agency', 'sales', 'Bán qua đại lý', 'optional'),
    edge('start', 'marketing', 'Khi dự án chuẩn bị mở bán', 'optional'), edge('project', 'agency', undefined, 'optional'),
    edge('sales', 'contract'), edge('contract', 'collection'), edge('construction', 'collection', 'Mốc → đợt thu', 'data'),
    edge('collection', 'accounting', 'Phiếu thu → bút toán', 'data'), edge('procurement', 'finance', 'Hóa đơn → chi', 'data'),
    edge('finance', 'accounting', 'Phiếu chi → bút toán', 'data'),
    edge('collection', 'handover', 'Đủ điều kiện tài chính'), edge('construction', 'handover', 'Nghiệm thu', 'data'),
    edge('handover', 'care'), edge('care', 'end'), edge('accounting', 'end'),
    edge('start', 'platform', 'Dùng chung', 'parallel'), edge('platform', 'end', undefined, 'parallel'),
  ],
  children: ['department.sales', 'department.legal', 'department.finance', 'department.project', 'department.procurement',
    'department.customer-care', 'department.marketing', 'department.agency'],
  notes: [
    { kind: 'assumption', text: 'Mô hình môi giới / sàn giao dịch / phân phối: không có quỹ đất, đầu tư, thi công, bàn giao; dùng CRM → bán hàng (kênh '
      + 'AGENCY trên dự án của chủ đầu tư) → hoa hồng. LandCore hiện chỉ ghi nhận phía chủ đầu tư; sổ hàng của sàn chưa có – chờ cấu hình mô hình (ADR-112).' },
    { kind: 'assumption', text: 'Mô hình cho thuê / quản lý khai thác: cần hợp đồng thuê, kỳ thu tiền thuê, vận hành tòa nhà – CHƯA CÓ (chiều OCCUPANCY '
      + 'LEASED có trong CSDL nhưng không có quy trình).' },
    { kind: 'assumption', text: 'Mô hình đầu tư mua bán: dùng Quỹ đất + Phương án đầu tư + Tài sản; chưa có giao dịch mua tài sản (HĐ chiều PURCHASE).' },
    { kind: 'assumption', text: 'Tập đoàn đa pháp nhân: mọi chứng từ thuộc một pháp nhân; hợp nhất (core.LegalEntityOwnership) chưa được dùng.' },
    { kind: 'gap', text: 'Chưa có: bảo hành, cấp GCN, chuyển nhượng hợp đồng, thanh lý hợp đồng, ghi nhận doanh thu khi bàn giao.' },
  ],
};

type Dept = { id: string; title: string; lane: string; summary: string; users: string[]; routes: string[]; parts: [string, string, string][];
  notes?: ProcessDefinition['notes'] };

/** A department flow: its module processes in order (each a subprocess step); the modules list follows from them. */
function department(d: Dept): ProcessDefinition {
  const ids = d.parts.map(([sid]) => sid);
  return {
    id: d.id,
    level: 'department',
    title: d.title,
    summary: d.summary,
    users: d.users,
    inputs: [],
    outputs: [],
    modules: d.parts.map(([, process]) => process.replace(/^module\./, '') as ProcessDefinition['modules'][number]),
    routes: d.routes,
    steps: [
      start(),
      ...d.parts.map(([sid, process, label]) => sub(sid, label, process, { lane: d.lane, purpose: `${label}: xem quy trình chi tiết của phân hệ (${process}).`, owner: d.lane })),
      end(),
    ],
    edges: chain(['start', ...ids, 'end']),
    children: d.parts.map(([, process]) => process),
    ...(d.notes ? { notes: d.notes } : {}),
  };
}

export const DEPARTMENT_PROCESSES: ProcessDefinition[] = [
  department({
    id: 'department.sales', title: 'Phòng Kinh doanh', lane: 'Kinh doanh', routes: [],
    summary: 'Sản phẩm và giá → lead / khách hàng → giữ chỗ, báo giá, cọc → bàn giao hồ sơ cho Sale Admin lập hợp đồng.',
    users: ['Giám đốc kinh doanh', 'Nhân viên kinh doanh', 'Sale Admin'],
    parts: [['product', 'module.property', 'Bảng hàng'], ['pricing', 'module.pricing', 'Giá & chính sách'], ['crm', 'module.crm', 'Khách hàng & cơ hội'],
      ['sales', 'module.sales', 'Giao dịch'], ['contract', 'module.contract', 'Hợp đồng']],
  }),
  department({
    id: 'department.legal', title: 'Phòng Pháp lý', lane: 'Pháp lý', routes: [],
    summary: 'Pháp lý quỹ đất → văn bản dự án → cổng mở bán → mẫu và rà soát hợp đồng.',
    users: ['Pháp chế trưởng', 'Chuyên viên pháp lý'],
    parts: [['land', 'module.land', 'Xác minh pháp lý thửa đất'], ['legal', 'module.legal', 'Văn bản & cổng mở bán'],
      ['contract', 'module.contract', 'Mẫu, rà soát, thẩm quyền ký']],
    notes: [{ kind: 'gap', text: 'Hồ sơ cấp GCN cho khách chưa có trong hệ thống.' }],
  }),
  department({
    id: 'department.finance', title: 'Phòng Tài chính – Kế toán', lane: 'Tài chính – Kế toán', routes: [],
    summary: 'Ngân sách → thu tiền khách → chi tiền NCC / hoàn tiền → hạch toán, khóa kỳ.',
    users: ['Giám đốc tài chính', 'Kế toán trưởng', 'Kế toán thu / công nợ', 'Thủ quỹ'],
    parts: [['budget', 'module.budget', 'Ngân sách'], ['collection', 'module.collection', 'Thu tiền'], ['finance', 'module.finance', 'Chi tiền & quỹ'],
      ['accounting', 'module.accounting', 'Kế toán']],
  }),
  department({
    id: 'department.project', title: 'Phòng Dự án – Thi công', lane: 'Dự án – Thi công', routes: [],
    summary: 'Phương án đầu tư → dự án → mốc thi công (căn cứ thu tiền theo tiến độ và bàn giao).',
    users: ['Giám đốc dự án', 'Ban QLDA', 'Công trường'],
    parts: [['investment', 'module.investment', 'Phương án đầu tư'], ['project', 'module.project', 'Dự án'],
      ['construction', 'module.construction', 'Mốc thi công']],
  }),
  department({
    id: 'department.procurement', title: 'Phòng Mua sắm', lane: 'Mua sắm', routes: [],
    summary: 'Nhà cung cấp → đề nghị mua → đơn mua → nhận hàng → hóa đơn chuyển Tài chính.',
    users: ['Trưởng mua sắm', 'Nhân viên mua sắm'],
    parts: [['procurement', 'module.procurement', 'Mua sắm'], ['finance', 'module.finance', 'Công nợ phải trả & chi tiền']],
  }),
  department({
    id: 'department.customer-care', title: 'Phòng CSKH – Bàn giao', lane: 'CSKH – Bàn giao', routes: [],
    summary: 'Kế hoạch bàn giao → bàn giao từng căn → xử lý tồn tại → yêu cầu / khiếu nại sau bán.',
    users: ['Trưởng ban bàn giao', 'CSKH', 'Kỹ thuật'],
    parts: [['handover', 'module.handover', 'Bàn giao'], ['care', 'module.customer-service', 'Chăm sóc khách hàng']],
  }),
  department({
    id: 'department.marketing', title: 'Phòng Marketing', lane: 'Marketing', routes: [],
    summary: 'Chiến dịch → chi phí → lead chuyển cho Kinh doanh.',
    users: ['Trưởng marketing'],
    parts: [['marketing', 'module.marketing', 'Chiến dịch'], ['crm', 'module.crm', 'Lead']],
  }),
  department({
    id: 'department.agency', title: 'Kênh Đại lý', lane: 'Đại lý', routes: [],
    summary: 'Đối tác → hợp đồng phân phối, phân giỏ → bán qua đại lý → hoa hồng.',
    users: ['Quản lý kênh phân phối', 'Kế toán hoa hồng', 'Đại lý'],
    parts: [['agency', 'module.agency', 'Đại lý & hoa hồng'], ['sales', 'module.sales', 'Giao dịch kênh đại lý']],
  }),
];
