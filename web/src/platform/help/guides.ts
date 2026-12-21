/**
 * In-app help (ADR-098): the user guides live in docs/user-guide/*.md (one source, Vietnamese) and are served as static files under
 * /help/ (vite.config.ts copies them at build time and serves them in development). This file maps a screen to its guide.
 */
export type Guide = { slug: string; title: string };

/** Every guide, in reading order. The slug is the file name without ".md". */
export const GUIDES: Guide[] = [
  { slug: 'index', title: 'Mục lục hướng dẫn sử dụng' },
  { slug: '00-thiet-lap-ban-dau', title: 'Thiết lập ban đầu cho doanh nghiệp mới (quản trị)' },
  { slug: '01-chuc-nang-chung', title: 'Chức năng dùng chung: đăng nhập, hộp duyệt, ủy quyền, tài liệu, thông báo' },
  { slug: '02-bang-dieu-hanh', title: 'Bảng điều hành' },
  { slug: '03-to-chuc-nhan-su', title: 'Doanh nghiệp, pháp nhân và cơ cấu tổ chức' },
  { slug: '04-dat-dai-dau-tu', title: 'Đất đai và phương án đầu tư' },
  { slug: '05-du-an', title: 'Dự án' },
  { slug: '06-phap-ly', title: 'Pháp lý dự án và cổng bán hàng' },
  { slug: '07-san-pham-bang-gia', title: 'Sản phẩm, bảng hàng, bảng giá, chính sách và phương thức thanh toán' },
  { slug: '08-marketing', title: 'Marketing' },
  { slug: '09-crm', title: 'CRM: lead và khách hàng' },
  { slug: '10-ban-hang', title: 'Bán hàng: giữ chỗ, báo giá, đặt cọc, hủy, đổi căn' },
  { slug: '11-dai-ly-hoa-hong', title: 'Đại lý và hoa hồng' },
  { slug: '12-hop-dong', title: 'Hợp đồng mua bán' },
  { slug: '13-thu-tien', title: 'Thu tiền: phiếu thu, phân bổ, công nợ, nhắc hạn, phạt chậm thanh toán' },
  { slug: '14-cham-soc-khach-hang', title: 'Chăm sóc khách hàng' },
  { slug: '15-thi-cong', title: 'Thi công: mốc tiến độ' },
  { slug: '16-ban-giao', title: 'Bàn giao' },
  { slug: '17-mua-sam-nha-cung-cap', title: 'Mua sắm và cổng nhà cung cấp' },
  { slug: '18-tai-san', title: 'Tài sản và khấu hao' },
  { slug: '19-ke-toan', title: 'Kế toán' },
  { slug: '20-ngan-sach-dong-tien', title: 'Ngân sách dự án và dòng tiền' },
  { slug: '21-bao-cao-bi', title: 'Báo cáo tự thiết kế và dashboard động' },
  { slug: '22-cong-thuc', title: 'Công thức tính' },
  { slug: '23-tu-dong-hoa', title: 'Tự động hoá' },
  { slug: '24-danh-muc-truong-tuy-chinh', title: 'Danh mục và trường dữ liệu tuỳ chỉnh' },
  { slug: '25-quan-tri-he-thong', title: 'Quản trị hệ thống' },
  { slug: '26-tro-ly-ai', title: 'Trợ lý AI và quản trị AI' },
  { slug: '27-cong-khach-hang', title: 'Cổng khách hàng' },
  { slug: '28-cong-dai-ly', title: 'Cổng đại lý' },
  { slug: '29-cong-no-phai-tra-quy-ngan-hang', title: 'Công nợ phải trả, thanh toán, quỹ & ngân hàng, hoàn tiền' },
  { slug: '30-ban-do', title: 'Bản đồ (GIS): lớp dữ liệu, tra cứu thửa, tọa độ, đo đạc' },
  { slug: '31-quy-trinh-nghiep-vu', title: 'Trung tâm quy trình nghiệp vụ và sơ đồ nghiệp vụ' },
];

/**
 * Route prefix → guide. The longest matching prefix wins; a prefix matches the path itself or the path followed by "/".
 * Detail pages (e.g. /app/contracts/12) use the guide of their list page.
 */
export const ROUTE_GUIDES: ReadonlyArray<readonly [string, string]> = [
  ['/app', '02-bang-dieu-hanh'],
  ['/app/security', '01-chuc-nang-chung'],
  ['/app/notifications', '01-chuc-nang-chung'],
  ['/app/approvals', '01-chuc-nang-chung'],
  ['/app/delegations', '01-chuc-nang-chung'],
  ['/app/documents', '01-chuc-nang-chung'],
  ['/app/report-studio', '21-bao-cao-bi'],
  ['/app/dashboards', '21-bao-cao-bi'],
  ['/app/map', '30-ban-do'],
  ['/app/processes', '31-quy-trinh-nghiep-vu'],
  ['/app/projects', '05-du-an'],
  ['/app/land', '04-dat-dai-dau-tu'],
  ['/app/ivm', '04-dat-dai-dau-tu'],
  ['/app/legal-documents', '06-phap-ly'],
  ['/app/legal-document-types', '06-phap-ly'],
  ['/app/legal-risk', '06-phap-ly'],
  ['/app/sales-gate', '06-phap-ly'],
  ['/app/inventory', '07-san-pham-bang-gia'],
  ['/app/properties', '07-san-pham-bang-gia'],
  ['/app/property-types', '07-san-pham-bang-gia'],
  ['/app/price-lists', '07-san-pham-bang-gia'],
  ['/app/price-list-versions', '07-san-pham-bang-gia'],
  ['/app/sales-policies', '07-san-pham-bang-gia'],
  ['/app/promotions', '07-san-pham-bang-gia'],
  ['/app/payment-plans', '07-san-pham-bang-gia'],
  ['/app/campaigns', '08-marketing'],
  ['/app/leads', '09-crm'],
  ['/app/customers', '09-crm'],
  ['/app/crm-duplicates', '09-crm'],
  ['/app/holds', '10-ban-hang'],
  ['/app/transactions', '10-ban-hang'],
  ['/app/sales-funnel', '10-ban-hang'],
  ['/app/agency', '11-dai-ly-hoa-hong'],
  ['/app/agency-contracts', '11-dai-ly-hoa-hong'],
  ['/app/agency-commission', '11-dai-ly-hoa-hong'],
  ['/app/contracts', '12-hop-dong'],
  ['/app/contract-templates', '12-hop-dong'],
  ['/app/signing-authorities', '12-hop-dong'],
  ['/app/receipts', '13-thu-tien'],
  ['/app/receivables', '13-thu-tien'],
  ['/app/reminders', '13-thu-tien'],
  ['/app/late-penalties', '13-thu-tien'],
  ['/app/tickets', '14-cham-soc-khach-hang'],
  ['/app/ops', '15-thi-cong'],
  ['/app/handover-plans', '16-ban-giao'],
  ['/app/handover-items', '16-ban-giao'],
  ['/app/checklist-templates', '16-ban-giao'],
  ['/app/pur', '17-mua-sam-nha-cung-cap'],
  ['/app/ast', '18-tai-san'],
  ['/app/gl', '19-ke-toan'],
  ['/app/fin', '29-cong-no-phai-tra-quy-ngan-hang'],
  ['/app/bud', '20-ngan-sach-dong-tien'],
  ['/app/cash-flow', '20-ngan-sach-dong-tien'],
  ['/app/admin/formulas', '22-cong-thuc'],
  ['/app/admin/automation-rules', '23-tu-dong-hoa'],
  ['/app/admin/automations', '23-tu-dong-hoa'],
  ['/app/admin/catalogues', '24-danh-muc-truong-tuy-chinh'],
  ['/app/admin/custom-fields', '24-danh-muc-truong-tuy-chinh'],
  ['/app/admin/legal-entities', '03-to-chuc-nhan-su'],
  ['/app/hr', '03-to-chuc-nhan-su'],
  ['/app/admin', '25-quan-tri-he-thong'],
  ['/app/admin/ai', '26-tro-ly-ai'],
  ['/app/help', 'index'],
  ['/portal', '27-cong-khach-hang'],
  ['/agency', '28-cong-dai-ly'],
  ['/vendor', '17-mua-sam-nha-cung-cap'],
];

const matches = (path: string, prefix: string) => path === prefix || path.startsWith(`${prefix}/`);

/** The guide of a screen (pathname without query); the index when no prefix matches. */
export function guideFor(pathname: string): string {
  const path = pathname.length > 1 ? pathname.replace(/\/+$/, '') : pathname;
  let best: readonly [string, string] | undefined;
  for (const entry of ROUTE_GUIDES) if (matches(path, entry[0]) && (!best || entry[0].length > best[0].length)) best = entry;
  return best ? best[1] : 'index';
}

/** The help route of the user's own shell (internal app, customer / agency / vendor portal). */
export function helpBase(pathname: string): string {
  const shell = ['/portal', '/agency', '/vendor'].find((p) => matches(pathname, p));
  return `${shell ?? '/app'}/help`;
}

export const isGuide = (slug: string) => GUIDES.some((g) => g.slug === slug);
