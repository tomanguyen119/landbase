#!/usr/bin/env python3
"""Sinh docs/landcore-audit/10_PERMISSION_MATRIX.md từ danh mục quyền khai báo trong code (A09, ADR-120).

Đầu vào: permission-catalogue.json – xuất bằng LandBaseModules.Build() (xem permdump/Program.cs trong cùng thư mục):
  dotnet run --project docs/landcore-audit/tools/permdump -- docs/landcore-audit/tools/permission-catalogue.json
Chạy:  python3 docs/landcore-audit/tools/gen_permission_matrix.py
"""
import json, os, collections

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, '..', '10_PERMISSION_MATRIX.md')
data = json.load(open(os.path.join(HERE, 'permission-catalogue.json'), encoding='utf-8'))
perms, doc_types = data['permissions'], data['docTypes']

MODULES = collections.OrderedDict([
    ('PL', 'Nền tảng (core/wf/doc/ai/sec)'), ('M01', 'Báo cáo – bảng điều hành'), ('M02', 'Tổ chức – nhân sự'), ('M03', 'Đất đai & đầu tư'),
    ('M04', 'Dự án'), ('M05', 'Pháp lý'), ('M06', 'Sản phẩm & bảng giá'), ('M07', 'Marketing'), ('M08', 'CRM'), ('M09', 'Bán hàng'),
    ('M10', 'Đại lý & hoa hồng'), ('M11', 'Hợp đồng'), ('M12', 'Thu tiền'), ('M13', 'Chăm sóc khách hàng'), ('M14', 'Thi công'),
    ('M15', 'Mua sắm – NCC'), ('M16', 'Tài sản'), ('M17', 'Kế toán – tài chính'), ('M18', 'Ngân sách'), ('M19', 'Báo cáo Studio – mục tiêu'),
    ('M21', 'Bàn giao & vận hành'),
])
VIEW = {'view', 'group_view', 'export', 'report'}
CHANGE = {'create', 'manage', 'update', 'upload', 'import', 'prepare', 'record', 'request', 'submit', 'assign', 'hold', 'extend', 'issue',
          'generate', 'send', 'share', 'convert', 'merge', 'resolve', 'simulate', 'use', 'perform', 'check', 'change', 'allocate', 'complete',
          'execute', 'lock', 'markpaid', 'reopen', 'review', 'legalreview', 'sign', 'accept', 'activate', 'admin', 'release', 'rerelease'}
APPROVE = {'approve', 'confirm', 'verify', 'post', 'reverse'}

workflow_of = collections.defaultdict(list)
for d in doc_types:
    workflow_of[d['ApprovePermission']].append(d['Code'])


def flags(p):
    f = []
    if p['Risk'] == 'Critical': f.append('C')
    elif p['Risk'] == 'Sensitive': f.append('S')
    if p['RequiresStepUp']: f.append('↑')
    if p['HumanOnly']: f.append('H')
    if p['Code'] in workflow_of: f.append('4E')
    return f


def resource(code):
    parts = code.split('.')
    return '.'.join(parts[:-1]), parts[-1]


lines = []
w = lines.append
w('# 10 – MA TRẬN PHÂN QUYỀN (Agent 09)')
w('')
w('> Sinh tự động bởi `docs/landcore-audit/tools/gen_permission_matrix.py` từ danh mục quyền khai báo trong code '
  '(`IModuleRegistry.Permissions`, đồng bộ vào `core.Permission` khi API khởi động). Không sửa tay – chạy lại script.')
w('')
w('## 1. Nguyên tắc phân quyền đang chạy (đã kiểm chứng trong code)')
w('')
w('- **Vai trò do tenant tự định nghĩa** (`core.Role` + `core.RolePermission`); hệ thống không cài sẵn vai trò nghiệp vụ. '
  'Cột "vai trò" của ma trận vì vậy là **quyền** (permission) – vai trò thực tế = tập quyền mà doanh nghiệp gom lại (xem mục 4 gợi ý theo mô hình).')
w('- Quyết định: `Perm(u,p) ⇔ Active(u) ∧ Gate(UserType,p) ∧ có RoleAssignment ACTIVE còn hiệu lực chứa p` '
  '(`src/Platform/LandBase.Platform.Authorization/PermissionChecker.cs`). Quyền không có trong danh mục ⇒ từ chối (fail-closed).')
w('- Phạm vi dữ liệu (L5) theo `RoleAssignment.ScopeJson` (pháp nhân / dự án), RLS (L6) theo tenant + pháp nhân ở CSDL.')
w('- **C** = Critical: gán vai trò chứa quyền này phải được quản trị thứ hai duyệt (workflow ROLE_ASSIGNMENT). '
  '**↑** = cần xác thực lại (step-up) trong cửa sổ ngắn. **H** = chỉ người thật (tài khoản SYSTEM/khóa API và AI không dùng được). '
  '**4E** = quyền duyệt của một loại chứng từ workflow – người duyệt phải giữ quyền này cho pháp nhân của chứng từ và không được là người trình '
  '(four-eyes, `WorkflowDocumentType.ApprovePermission`). **S** = Sensitive (ghi audit, thường che dữ liệu).')
w('- Quy tắc tự kiểm (ModuleRegistry): mọi quyền có hành động `approve/confirm/verify` bắt buộc HumanOnly; quyền duyệt của loại chứng từ workflow '
  'bắt buộc Critical + HumanOnly – vi phạm thì API không khởi động.')
w('')
cnt = collections.Counter(p['Risk'] for p in perms)
w('## 2. Tổng hợp')
w('')
w(f'- Tổng số quyền: **{len(perms)}** (Critical {cnt["Critical"]}, Sensitive {cnt["Sensitive"]}, Normal {cnt["Normal"]}); '
  f'cần step-up: **{sum(p["RequiresStepUp"] for p in perms)}**; chỉ người thật: **{sum(p["HumanOnly"] for p in perms)}**; '
  f'loại chứng từ có luồng duyệt 4 mắt: **{len(doc_types)}**.')
w('')
w('| Mã | Phân hệ | Số quyền | Critical | Step-up | Human-only | Luồng duyệt (4E) |')
w('|---|---|---:|---:|---:|---:|---:|')
for m, name in MODULES.items():
    ps = [p for p in perms if p['ModuleCode'] == m]
    if not ps: continue
    w(f'| {m} | {name} | {len(ps)} | {sum(p["Risk"]=="Critical" for p in ps)} | {sum(p["RequiresStepUp"] for p in ps)} | '
      f'{sum(p["HumanOnly"] for p in ps)} | {sum(1 for d in doc_types if d["ModuleCode"]==m)} |')
other = sorted({p['ModuleCode'] for p in perms} - set(MODULES))
for m in other:
    ps = [p for p in perms if p['ModuleCode'] == m]
    w(f'| {m} | (khác) | {len(ps)} | {sum(p["Risk"]=="Critical" for p in ps)} | {sum(p["RequiresStepUp"] for p in ps)} | {sum(p["HumanOnly"] for p in ps)} | 0 |')
w('')
w('## 3. Ma trận Quyền × Phân hệ × Hành động')
w('')
w('Mỗi ô liệt kê hành động có trong code, kèm cờ rủi ro. Cột "Xem" gồm view/export/report; "Lập / thao tác" gồm create/manage/submit/…; '
  '"Duyệt / xác nhận / ghi sổ" gồm approve/confirm/verify/post/reverse.')
for m, name in list(MODULES.items()) + [(o, '(khác)') for o in other]:
    ps = [p for p in perms if p['ModuleCode'] == m]
    if not ps: continue
    w('')
    w(f'### {m} – {name}')
    w('')
    w('| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |')
    w('|---|---|---|---|')
    byres = collections.OrderedDict()
    for p in sorted(ps, key=lambda x: x['Code']):
        r, a = resource(p['Code'])
        byres.setdefault(r, []).append((a, p))
    for r, items in byres.items():
        cols = {'v': [], 'c': [], 'a': []}
        for a, p in items:
            f = flags(p)
            cell = a + (f' ({",".join(f)})' if f else '')
            cols['v' if a in VIEW else 'a' if a in APPROVE else 'c'].append(cell)
        w(f'| `{r}` | {"; ".join(cols["v"]) or "–"} | {"; ".join(cols["c"]) or "–"} | {"; ".join(cols["a"]) or "–"} |')
w('')
w('## 4. Quyền trọng yếu (Critical) – bắt buộc kiểm soát')
w('')
w('| Quyền | Phân hệ | Mô tả | Step-up | Human-only | Luồng duyệt 4 mắt |')
w('|---|---|---|:-:|:-:|---|')
for p in sorted([p for p in perms if p['Risk'] == 'Critical'], key=lambda x: (x['ModuleCode'], x['Code'])):
    w(f'| `{p["Code"]}` | {p["ModuleCode"]} | {p["Description"].replace("|", "/")} | {"có" if p["RequiresStepUp"] else "–"} | '
      f'{"có" if p["HumanOnly"] else "–"} | {", ".join(workflow_of.get(p["Code"], [])) or "–"} |')
w('')
w('## 5. Loại chứng từ có luồng duyệt (four-eyes)')
w('')
w('| Loại chứng từ | Tên | Phân hệ | Quyền duyệt | Biến thể |')
w('|---|---|---|---|---|')
for d in doc_types:
    w(f'| `{d["Code"]}` | {d["Name"]} | {d["ModuleCode"]} | `{d["ApprovePermission"]}` | {", ".join(d["Variants"]) or "–"} |')
w('')
w('## 6. Phát hiện & khuyến nghị (A09)')
w('')
crit_no_stepup = [p['Code'] for p in perms if p['Risk'] == 'Critical' and not p['RequiresStepUp']]
approve_not_crit = [p['Code'] for p in perms if p['Code'].split('.')[-1] in ('approve', 'confirm', 'verify') and p['Risk'] != 'Critical']
w(f'- Quyền Critical **không** đòi step-up: {len(crit_no_stepup)} – ' + (', '.join(f'`{c}`' for c in crit_no_stepup) or 'không có') + '. '
  'Đề nghị chủ phân hệ xác nhận đây là chủ ý (ví dụ thao tác hàng loạt của hệ thống) hay cần bổ sung step-up.')
w(f'- Quyền duyệt/xác nhận không ở mức Critical: {len(approve_not_crit)} – ' + (', '.join(f'`{c}`' for c in approve_not_crit) or 'không có') + '.')
w('- Không có vai trò mẫu theo mô hình doanh nghiệp (chủ đầu tư / sàn / môi giới / vận hành). Đề xuất A01 cung cấp "gói vai trò gợi ý" theo '
  'cấu hình mô hình kinh doanh (ADR-112) – chỉ là mẫu, tenant vẫn tự duyệt khi gán (không tự cấp quyền).')
w('- Kiểm thử thực tế quyền/tenant/pháp nhân: `tests/LandBase.IntegrationTests/AuditPlatformTests.cs` (T-A09-02, T-A09-03) – kết quả ở 05_DATABASE_AUDIT.md §8.')
w('')
open(OUT, 'w', encoding='utf-8').write('\n'.join(lines))
print('written', OUT, len(lines), 'lines')
