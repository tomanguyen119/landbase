import { Bell, Download, Layers, Map, Plus, Ruler, Sparkles } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { Sparkline } from './charts/KpiCard';
import * as LcIcons from './icons';
import { Avatar, Badge, type Tone } from './Badge';
import { Button, IconButton } from './Button';
import { Card } from './Card';
import { ChartCard } from './ChartCard';
import { ContactCard } from './ContactCard';
import { DataTable, type DataColumn } from './DataTable';
import { DetailRows, DetailSection, SourceNote } from './DetailSection';
import { Dialog, Drawer, Sheet } from './Dialog';
import { EmptyState, Skeleton } from './Feedback';
import { Checkbox, DatePicker, Input, SearchInput, Select, Switch, Textarea } from './Field';
import { FilterBar } from './FilterBar';
import { LedgerTable } from './LedgerTable';
import { PageHeader } from './PageHeader';
import { PhotoPicker } from './PhotoPicker';
import { Pagination } from './Pagination';
import { Popover } from './Popover';
import { SegmentedControl } from './SegmentedControl';
import { Tabs } from './Tabs';
import { Timeline } from './Timeline';
import { ToggleGroup } from './ToggleGroup';
import { ThemeMenu } from './ThemeMenu';
import { ToastProvider, useToast } from './Toast';
import { Toolbar, ToolbarSeparator } from './Toolbar';
import { Tooltip } from './Tooltip';
import { DashboardWidget, NotificationItem, Stat } from './Widgets';
import { semantic } from './tokens';
import { formatArea, formatVnd } from '../platform/format';

/**
 * Living style guide (ADR-108): every design-system component, side by side in light and dark. Not routed – the integrator decides where it
 * lives (e.g. /app/admin/design-system). The values below are STYLE-GUIDE SAMPLES that show formatting, never business data.
 */
type SampleRow = { code: string; area: number; price: number | null; status: Tone; statusLabel: string };
const SAMPLE_ROWS: SampleRow[] = [
  { code: 'MẪU-01', area: 120.5, price: 4_250_000_000, status: 'success', statusLabel: 'Sẵn sàng' },
  { code: 'MẪU-02', area: 98, price: null, status: 'warning', statusLabel: 'Đang giữ chỗ' },
  { code: 'MẪU-03', area: 245.75, price: 9_800_000_000, status: 'danger', statusLabel: 'Tranh chấp' },
];
const COLUMNS: DataColumn<SampleRow>[] = [
  { key: 'code', header: 'Mã (mẫu)', value: (r) => r.code, sortable: true },
  { key: 'area', header: 'Diện tích', value: (r) => r.area, cell: (r) => formatArea(r.area), numeric: true, sortable: true },
  { key: 'price', header: 'Giá', value: (r) => r.price, cell: (r) => formatVnd(r.price), numeric: true, sortable: true },
  { key: 'status', header: 'Trạng thái', cell: (r) => <Badge tone={r.status} dot>{r.statusLabel}</Badge> },
];
/** Every LandCore icon (design-system/icons), in gallery order. */
const LC_ICONS = Object.entries(LcIcons).filter(([k]) => /^Lc[A-Z]/.test(k)) as [string, LcIcons.LcIcon][];
const LC_HERO = [LcIcons.LcOverview, LcIcons.LcLandBank, LcIcons.LcProject, LcIcons.LcMap, LcIcons.LcAi, LcIcons.LcAsset];

const TONES: Tone[] = ['neutral', 'primary', 'success', 'warning', 'danger', 'info', 'ai', 'map'];

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="flex flex-col gap-3">
      <h3 className="text-headline text-ink">{title}</h3>
      {children}
    </section>
  );
}

function ToastDemo() {
  const toast = useToast();
  return <Button onClick={() => toast.show({ title: 'Đã lưu (mẫu)', description: 'Thông báo mẫu của thư viện giao diện.', tone: 'success' })}>Hiện thông báo</Button>;
}

function Showcase({ mode }: { mode: 'light' | 'dark' }) {
  const [tab, setTab] = useState('overview');
  const [seg, setSeg] = useState<'map' | 'list'>('map');
  const [q, setQ] = useState('');
  const [date, setDate] = useState('');
  const [on, setOn] = useState(true);
  const [page, setPage] = useState(1);
  const [dialog, setDialog] = useState(false);
  const [drawer, setDrawer] = useState(false);
  const [sheet, setSheet] = useState(false);
  const [toggle, setToggle] = useState('PASS');
  const [files, setFiles] = useState<File[]>([]);
  return (
    <div className={mode === 'dark' ? 'dark' : 'light'} data-testid={`gallery-${mode}`}>
      <div className="flex flex-col gap-8 bg-canvas p-6 text-ink">
        <PageHeader title={mode === 'dark' ? 'Giao diện tối' : 'Giao diện sáng'} eyebrow="LandCore Design System"
          description="Thư viện thành phần dùng chung – mọi màu qua design token." breadcrumb="Quản trị / Thư viện giao diện"
          actions={<><Button icon={<Download className="h-4 w-4" />}>Xuất</Button><Button variant="primary" icon={<Plus className="h-4 w-4" />}>Tạo mới</Button></>}
          toolbar={<SegmentedControl label="Chế độ xem" value={seg} onChange={setSeg} options={[{ value: 'map', label: 'Bản đồ', icon: <Map /> }, { value: 'list', label: 'Danh sách' }]} />} />

        <Section title="Màu (token)">
          <div className="grid grid-cols-2 gap-2 sm:grid-cols-4 lg:grid-cols-6">
            {Object.keys(semantic).map((k) => (
              <div key={k} className="flex items-center gap-2 text-caption">
                <span className="h-6 w-6 shrink-0 rounded-sm border border-line" style={{ background: `rgb(var(--${k}))` }} aria-hidden />
                <span className="truncate">{k}</span>
              </div>
            ))}
          </div>
        </Section>

        <Section title="Biểu tượng LandCore">
          <p className="text-callout text-ink-muted">Lưới 24 px · nét 1,75 · đầu nét tròn · currentColor. tone="brand" tô chi tiết nhấn bằng vàng thương hiệu (empty state, hero).</p>
          <ul aria-label="Bộ biểu tượng LandCore" className="grid grid-cols-4 gap-1 sm:grid-cols-8 lg:grid-cols-12">
            {LC_ICONS.map(([name, Icon]) => (
              <li key={name} className="flex flex-col items-center gap-1.5 rounded-lg px-1 py-2 text-ink hover:bg-surface-2" title={name}>
                <Icon className="h-6 w-6" />
                <span className="max-w-full truncate text-[10px] text-ink-subtle">{Icon.iconName}</span>
              </li>
            ))}
          </ul>
          <div className="flex flex-wrap items-center gap-3 rounded-xl bg-navy p-4 text-on-navy">
            {LC_ICONS.slice(0, 16).map(([name, Icon]) => <Icon key={name} className="h-[1.125rem] w-[1.125rem] opacity-80" />)}
          </div>
          <div className="flex flex-wrap items-center gap-4">
            {LC_HERO.map((Icon) => <Icon key={Icon.iconName} tone="brand" className="h-10 w-10 text-navy dark:text-on-navy" strokeWidth={1.5} />)}
          </div>
        </Section>

        <Section title="Chữ">
          <p className="text-display">Quỹ đất Ấp Đồng Tiễn</p>
          <p className="text-title">Tiêu đề trang</p>
          <p className="text-headline">Tiêu đề nhóm</p>
          <p className="text-body">Nội dung: hồ sơ pháp lý, thửa đất, quy hoạch.</p>
          <p className="text-callout text-ink-muted">Chú thích phụ</p>
          <p className="text-caption text-ink-muted">Nhãn nhỏ</p>
          <p className="text-footnote text-ink-subtle">Ghi chú cuối</p>
          <p className="num">1.234.567.890 ₫ · 12.345,67 m² · 10.762622, 106.660172</p>
        </Section>

        <Section title="Nút">
          <div className="flex flex-wrap items-center gap-2">
            <Button variant="primary">Chính</Button><Button>Phụ</Button><Button variant="soft">Nhạt</Button><Button variant="ghost">Ẩn</Button>
            <Button variant="danger">Xóa</Button><Button loading>Đang lưu</Button><Button size="sm">Nhỏ</Button><Button size="lg" variant="primary">Lớn</Button>
            <IconButton label="Lớp bản đồ" icon={<Layers />} /><IconButton label="Đo khoảng cách" icon={<Ruler />} pressed />
            <Tooltip content="Thông báo mới"><IconButton label="Thông báo" icon={<Bell />} variant="secondary" /></Tooltip>
            <ThemeMenu />
          </div>
        </Section>

        <Section title="Biểu mẫu">
          <div className="grid gap-4 sm:grid-cols-2">
            <Input label="Tên dự án" placeholder="Nhập tên" hint="Tên hiển thị trên báo cáo" />
            <Input label="Diện tích" numeric suffix="m²" defaultValue="1.250,5" />
            <Select label="Loại đất" placeholder="— Chọn —" options={[{ value: 'ODT', label: 'Đất ở đô thị' }, { value: 'TMD', label: 'Đất thương mại dịch vụ' }]} />
            <DatePicker label="Ngày cấp" value={date} onChange={setDate} />
            <Input label="Mã thửa" error="Mã thửa không hợp lệ" defaultValue="??" />
            <Textarea label="Ghi chú" />
            <SearchInput value={q} onChange={setQ} shortcut="⌘K" />
            <div className="flex flex-col gap-2">
              <Checkbox label="Chỉ thửa có hồ sơ" description="Ẩn thửa chưa số hóa" />
              <Switch checked={on} onChange={setOn} label="Hiện ranh giới" />
            </div>
          </div>
        </Section>

        <Section title="Nhãn & ảnh đại diện">
          <div className="flex flex-wrap items-center gap-2">
            {TONES.map((t) => <Badge key={t} tone={t} dot>{t}</Badge>)}
            <Avatar name="Nguyễn Văn An" /><Avatar name="Trần Thị Ánh" size="sm" /><Avatar name="Lê Ê" size="lg" />
          </div>
        </Section>

        <Section title="Thẻ, tab, thanh công cụ">
          <Tabs label="Hồ sơ" value={tab} onChange={setTab} items={[{ id: 'overview', label: 'Tổng quan' }, { id: 'legal', label: 'Pháp lý', badge: 3 }, { id: 'map', label: 'Bản đồ' }]}>
            <Card title="Thẻ" description="Mô tả ngắn" actions={<Button size="sm">Sửa</Button>} footer={<Button size="sm" variant="primary">Lưu</Button>}>
              <Skeleton lines={3} />
            </Card>
          </Tabs>
          <Toolbar label="Công cụ bản đồ" variant="floating">
            <IconButton label="Lớp" icon={<Layers />} /><IconButton label="Đo" icon={<Ruler />} /><ToolbarSeparator /><IconButton label="AI" icon={<Sparkles />} />
          </Toolbar>
          <Popover label="Bộ lọc nhanh" trigger={<Button>Mở popover</Button>}>Nội dung popover</Popover>
        </Section>

        <Section title="Bảng dữ liệu">
          <FilterBar search={q} onSearch={setQ} resultCount={SAMPLE_ROWS.length} active={[{ key: 's', label: 'Trạng thái: Sẵn sàng', onRemove: () => {} }]} onClearAll={() => {}} />
          <Card padding="none"><DataTable caption="Bảng mẫu" columns={COLUMNS} rows={SAMPLE_ROWS} rowKey={(r) => r.code} onRowClick={() => {}} /></Card>
          <Pagination page={page} pageSize={20} total={245} onPageChange={setPage} />
          <Card padding="none"><DataTable caption="Bảng trống" columns={COLUMNS} rows={[]} rowKey={(r) => r.code} /></Card>
        </Section>

        <Section title="Sổ, dòng thời gian, thẻ liên hệ">
          <Card padding="none">
            <LedgerTable<SampleRow> caption="Sổ mẫu" rows={SAMPLE_ROWS} rowKey={(r) => r.code}
              groups={[{ key: 'a', label: '', span: 1 }, { key: 'v', label: 'Giá trị (mẫu)', span: 2 }]}
              columns={[
                { key: 'code', header: 'Mã (mẫu)', cell: (r) => r.code },
                { key: 'area', header: 'Diện tích', numeric: true, cell: (r) => formatArea(r.area) },
                { key: 'price', header: 'Giá', numeric: true, cell: (r) => formatVnd(r.price) },
              ]}
              totals={[{ key: 't', cells: { code: 'Cộng (mẫu)', area: formatArea(464.25) } }]} />
          </Card>
          <div className="grid gap-4 sm:grid-cols-2">
            <Card title="Dòng thời gian">
              <Timeline label="Lịch sử (mẫu)" items={[
                { key: 1, title: 'Tạo hồ sơ (mẫu)', meta: <span className="num">01/12/2026 09:00</span> },
                { key: 2, title: 'Đã duyệt (mẫu)', tone: 'success', meta: <span className="num">02/12/2026 14:30</span>, body: 'Ghi chú mẫu' },
              ]} />
              <Timeline className="mt-4" variant="icon" label="Mốc (mẫu)" items={[
                { key: 1, title: 'Ban hành (mẫu)', icon: <Bell />, meta: <span className="num">10/01/2025</span> },
                { key: 2, title: 'Hết hiệu lực (mẫu)', icon: <Layers />, tone: 'warning', meta: 'Chưa có ngày' },
              ]} />
            </Card>
            <Card title="Xem nhanh">
              <DetailSection id="sample" title="Thông tin (mẫu)">
                <DetailRows rows={[['Mã', 'MẪU-01'], ['Diện tích', formatArea(120.5)], ['Ghi chú', null]]} />
                <SourceNote>Nguồn: dữ liệu mẫu</SourceNote>
              </DetailSection>
            </Card>
          </div>
          <ContactCard name="Nguyễn Văn An" subtitle="Khách hàng cá nhân (mẫu)" badges={<Badge tone="success" dot>Đang hoạt động</Badge>}
            lines={[{ key: 'p', label: 'Điện thoại', value: '09xx xxx 123' }, { key: 'e', label: 'Email', value: 'an***@mẫu.vn' }]} />
          <ChartCard title="Biểu đồ (mẫu)" subtitle="Dữ liệu mẫu" bodyClassName="h-24" table={<p className="text-caption">Bảng số liệu mẫu</p>}>
            <Skeleton lines={2} />
          </ChartCard>
          <div className="grid gap-4 sm:grid-cols-2">
            <ToggleGroup label="Kết quả kiểm tra (mẫu)" value={toggle} onChange={setToggle}
              options={[{ value: 'PASS', label: 'Đạt', tone: 'success' }, { value: 'FAIL', label: 'Không đạt', tone: 'danger' }, { value: 'NA', label: 'Không áp dụng' }]} />
            <PhotoPicker label="Ảnh hiện trường (mẫu)" accept="image/*" files={files} onChange={setFiles} />
          </div>
        </Section>

        <Section title="Bảng điều khiển & thông báo">
          <div className="grid gap-4 sm:grid-cols-3">
            <DashboardWidget title="Widget (mẫu)" subtitle="Dữ liệu mẫu" value="12,5 tỷ" delta={{ pct: 0.084, label: 'so với kỳ trước' }}
              sparkline={<Sparkline values={[3, 4, 3.5, 5, 6]} />} />
            <Stat label="KPI (mẫu)" value={12_500_000_000} previous={11_000_000_000} unit="VND" />
            <DashboardWidget title="Chưa có dữ liệu" empty />
          </div>
          <Card padding="sm">
            <NotificationItem title="Hồ sơ cần duyệt (mẫu)" body="Nội dung thông báo mẫu" at="2026-12-20T02:00:00Z" unread actor="Nguyễn Văn An" onClick={() => {}} />
            <NotificationItem title="Đã đồng bộ bản đồ (mẫu)" icon={<Map />} />
          </Card>
          <EmptyState title="Chưa có dữ liệu" description="Cần nâng cấp máy chủ để hiển thị mục này." action={<Button size="sm">Tìm hiểu</Button>} />
          <div className="flex flex-wrap gap-2"><ToastDemo /><Button onClick={() => setDialog(true)}>Hộp thoại</Button>
            <Button onClick={() => setDrawer(true)}>Ngăn kéo</Button><Button onClick={() => setSheet(true)}>Sheet</Button></div>
          <Dialog open={dialog} title="Hộp thoại" description="Quyết định ngắn" onClose={() => setDialog(false)}
            footer={<><Button onClick={() => setDialog(false)}>Hủy</Button><Button variant="primary" onClick={() => setDialog(false)}>Xác nhận</Button></>}>
            <Input label="Lý do" />
          </Dialog>
          <Drawer open={drawer} title="Chi tiết thửa (mẫu)" onClose={() => setDrawer(false)}><Skeleton lines={6} /></Drawer>
          <Sheet open={sheet} title="Bộ lọc" onClose={() => setSheet(false)}><Skeleton lines={3} /></Sheet>
        </Section>
      </div>
    </div>
  );
}

export function DesignSystemGallery() {
  return (
    <ToastProvider>
      <div className="grid gap-0 xl:grid-cols-2">
        <Showcase mode="light" />
        <Showcase mode="dark" />
      </div>
    </ToastProvider>
  );
}
