<#
.SYNOPSIS
  LandCore – nạp bộ dữ liệu DEMO "New Star Bình Dương" qua API thật (không ghi thẳng CSDL) để chạy thử toàn bộ quy trình bán hàng.

.DESCRIPTION
  Mọi thao tác đi qua HTTP API của LandCore với đúng quy tắc nghiệp vụ, quy trình duyệt và nguyên tắc 4 mắt như khi vận hành thật:
   1. Hai quản trị viên DEMO (qtv2.demo, qtv3.demo) – thêm bằng LandBase.Migrator --add-admin (bootstrap-tenant.ps1 -AddAdmin).
      Mật khẩu ngẫu nhiên, chỉ lưu trong tệp trạng thái (mã hóa DPAPI) và tệp đăng nhập trên Desktop (chỉ Administrators đọc được).
   2. Vai trò FULL_ACCESS "Toàn quyền (demo)" gồm mọi quyền trong danh mục, gán cho admin qua quy trình gán vai trò:
      qtv2.demo lập phân công, qtv3.demo duyệt (không ai tự gán / tự duyệt cho mình). admin VẪN KHÔNG tự duyệt được chứng từ do chính mình lập.
   3. Pháp nhân CĐT, dự án New Star (5 block × 29 tầng, 1.742 sản phẩm), loại sản phẩm, quy tắc nghiệp vụ, hồ sơ pháp lý giả lập + cổng bán hàng,
      bảng giá, chính sách bán hàng, phương thức thanh toán, mẫu HĐMB (deploy\demo\mau-hdmb-can-ho-chung-cu.docx), khách hàng / lead giả lập.
   4. Chạy thử nhiều căn qua quy trình đầy đủ: lead → khách hàng → giữ chỗ → báo giá → đặt cọc + phiếu thu (2 người) → HĐMB (soạn → kiểm tra →
      rà soát pháp lý → duyệt → ghi nhận ký → xác nhận) → thu đợt 1; một số giao dịch hủy; in HĐMB (.docx) ra thư mục -OutputDir.
  Chạy lại an toàn: mỗi bước tra theo mã (dự án, block, mã căn, mã quy tắc, số điện thoại khách giả lập...) và chỉ làm phần còn thiếu.
  Dữ kiện dự án lấy từ canhonewstar.com (truy cập 21/12/2026, CHƯA XÁC MINH); mọi dữ liệu khác là GIẢ LẬP và được gắn nhãn rõ ràng.

.PARAMETER BaseUrl
  Địa chỉ API. Mặc định: http://127.0.0.1:<Site.LocalHealthPort> lấy từ landcore.settings.psd1 (binding nội bộ của site).
.PARAMETER MigratorCommand
  Chỉ để chạy thử ngoài máy chủ: lệnh chạy LandBase.Migrator (đọc Bootstrap__* từ biến môi trường) thay cho bootstrap-tenant.ps1.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\nap-du-lieu-demo.ps1
  powershell -ExecutionPolicy Bypass -File .\nap-du-lieu-demo.ps1 -BaseUrl https://demo.landcore.vn -OutputDir D:\demo-hdmb
#>
[CmdletBinding()]
param(
    [string] $SettingsFile,
    [string] $BaseUrl,
    [ValidatePattern('^[A-Za-z0-9_-]{2,30}$')] [string] $TenantCode = 'LANDCORE',
    [ValidatePattern('^[A-Za-z0-9._-]{3,64}$')] [string] $AdminUserName = 'admin',
    [securestring] $AdminPassword,
    [securestring] $AdminNewPassword,
    [ValidatePattern('^[A-Za-z0-9._-]{3,64}$')] [string] $Checker1UserName = 'qtv2.demo',
    [ValidatePattern('^[A-Za-z0-9._-]{3,64}$')] [string] $Checker2UserName = 'qtv3.demo',
    [string] $StateFile,
    [string] $OutputDir,
    [string] $AccountsFile,
    [string] $MigratorCommand,
    [switch] $SkipDeals
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
if (-not (Test-Path (Join-Path $here 'LandCore.Iis.psm1'))) {
    # run from the one-command bundle (next to cai-dat.ps1): hand over to the copy in the installed kit, which has the module and demo\
    $kitScript = Get-ChildItem 'C:\LandCore\kit' -Directory -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending |
        ForEach-Object { Join-Path $_.FullName 'deploy\nap-du-lieu-demo.ps1' } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $kitScript) { throw 'Không thấy bộ cài trong C:\LandCore\kit – chạy cai-dat.ps1 trước.' }
    & $kitScript @PSBoundParameters
    return
}
Import-Module (Join-Path $here 'LandCore.Iis.psm1') -Force
Add-Type -AssemblyName System.Net.Http
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
# Windows PowerShell 5.1: without this, ConvertTo-Json may write an array as {"value":[…],"Count":n} (ETS Count on System.Array)
if ($PSVersionTable.PSVersion.Major -lt 6) { Remove-TypeData -TypeName System.Array -ErrorAction SilentlyContinue }
$onWindows = [Environment]::OSVersion.Platform -eq 'Win32NT'

# ================================================================================================ constants (labels, source)
$Source = 'canhonewstar.com, truy cập 21/12/2026, CHƯA XÁC MINH'
$SimNote = "Dữ liệu giả lập để chạy thử – nguồn dữ kiện dự án: $Source"
$Sim = '[GIẢ LẬP]'
$LegalRef = 'Thiết lập DEMO để chạy thử – chưa phải quyết định của CĐT; pháp chế / KTT phải duyệt lại (xem BQ-284…BQ-292)'
$Blocks = 'A', 'B', 'C', 'D', 'E'
$PenthouseCount = @{ A = 3; B = 2; C = 2; D = 2; E = 3 }
$OpenToContract = 'A', 'B'          # cổng bán mở tới ký HĐMB
$OpenToHold = 'C'                   # chỉ mở giữ chỗ
$ProjectCode = 'NEWSTAR'
$LeCode = 'THUANVIET'

# ================================================================================================ settings, state
if (-not $SettingsFile) {
    foreach ($c in @((Join-Path $here 'landcore.settings.psd1'), 'C:\ProgramData\LandCore\config\landcore.settings.psd1')) {
        if (Test-Path $c) { $SettingsFile = $c; break }
    }
}
$settings = $null
if ($SettingsFile -and (Test-Path $SettingsFile)) { $settings = Read-LcSettings $SettingsFile }
if (-not $BaseUrl) {
    if (-not $settings) { throw 'Không thấy landcore.settings.psd1 – chỉ rõ -SettingsFile hoặc -BaseUrl.' }
    $BaseUrl = "http://127.0.0.1:$($settings.Site.LocalHealthPort)"
}
$BaseUrl = $BaseUrl.TrimEnd('/')
$configDir = if ($settings) { $settings.Paths.ConfigDir } else { Join-Path ([IO.Path]::GetTempPath()) 'landcore-demo' }
if (-not $StateFile) { $StateFile = Join-Path $configDir 'demo-newstar.state.json' }
$desktop = [Environment]::GetFolderPath('Desktop')
if (-not $desktop) { $desktop = [IO.Path]::GetTempPath() }
if (-not $OutputDir) { $OutputDir = Join-Path $desktop 'landcore-demo-hdmb' }
if (-not $AccountsFile) { $AccountsFile = Join-Path $desktop 'landcore-demo-quan-tri.txt' }
New-Item -ItemType Directory -Path (Split-Path -Parent $StateFile) -Force | Out-Null

$state = @{}
if (Test-Path $StateFile) {
    $raw = Get-Content $StateFile -Raw | ConvertFrom-Json
    foreach ($p in $raw.PSObject.Properties) { $state[$p.Name] = $p.Value }
}
function Save-DemoState {
    $json = $state | ConvertTo-Json -Depth 6
    [IO.File]::WriteAllText($StateFile, $json, (New-Object Text.UTF8Encoding($false)))
    if ($onWindows) { Set-LcRestrictedAcl -Path $StateFile }
}

function ConvertTo-DemoSecure([string] $Plain) {
    $ss = New-Object Security.SecureString
    foreach ($ch in $Plain.ToCharArray()) { $ss.AppendChar($ch) }
    $ss.MakeReadOnly(); $ss
}
function New-DemoSecret {
    $chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789'.ToCharArray()
    $b = New-Object byte[] 20
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($b) } finally { $rng.Dispose() }
    ConvertTo-DemoSecure ('Demo_' + (-join ($b | ForEach-Object { $chars[$_ % $chars.Length] })) + '7x')
}

# ================================================================================================ HTTP
$handler = New-Object System.Net.Http.HttpClientHandler
$handler.UseCookies = $false
$handler.AllowAutoRedirect = $false
$http = New-Object System.Net.Http.HttpClient($handler)
$http.Timeout = [TimeSpan]::FromMinutes(10)

function Send-DemoHttp {
    param([string] $Method, [string] $Path, $Body, [hashtable] $Headers, [System.Net.Http.HttpContent] $Content)
    $req = New-Object System.Net.Http.HttpRequestMessage((New-Object System.Net.Http.HttpMethod($Method)), "$BaseUrl$Path")
    if ($Headers) { foreach ($k in $Headers.Keys) { [void]$req.Headers.TryAddWithoutValidation($k, [string]$Headers[$k]) } }
    if ($Content) { $req.Content = $Content }
    elseif ($null -ne $Body) {
        $json = $Body | ConvertTo-Json -Depth 20 -Compress
        $req.Content = New-Object System.Net.Http.StringContent($json, [Text.Encoding]::UTF8, 'application/json')
    } elseif ($Method -ne 'GET') {
        $req.Content = New-Object System.Net.Http.StringContent('{}', [Text.Encoding]::UTF8, 'application/json')
    }
    $resp = $http.SendAsync($req).GetAwaiter().GetResult()
    $text = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    $cookies = @()
    $vals = $null
    if ($resp.Headers.TryGetValues('Set-Cookie', [ref]$vals)) { $cookies = @($vals) }
    $parsed = $null
    if ($text -and $text.TrimStart().StartsWith('{')) { $parsed = $text | ConvertFrom-Json }
    [pscustomobject]@{ Status = [int]$resp.StatusCode; Json = $parsed; Text = $text; Cookies = $cookies; Response = $resp }
}

function Get-DemoErrorCode($r) {
    if ($r.Json -and $r.Json.error) { return [string]$r.Json.error.code }
    return ''
}

$sessions = @{}
function Connect-DemoUser {
    param([string] $UserName, [securestring] $Secret, [securestring] $NewSecret, [string] $Label)
    $s = @{ Name = $UserName; Label = $Label; Secret = $Secret; Token = $null; Expires = [DateTime]::MinValue; Refresh = $null; Le = $null; Id = $null }
    Enter-DemoSession $s -NewSecret $NewSecret
    $me = Invoke-DemoApi $s GET '/api/v1/auth/me'
    $s.Id = [long]$me.userId
    $sessions[$UserName] = $s
    $s
}

function Enter-DemoSession {
    param([hashtable] $S, [securestring] $NewSecret)
    $otp = $null
    for ($attempt = 1; $attempt -le 6; $attempt++) {
        $plain = ConvertFrom-LcSecureString $S.Secret
        $body = @{ tenantCode = $TenantCode; userName = $S.Name; password = $plain }
        if ($otp) { $body.otpCode = $otp }
        $r = Send-DemoHttp POST '/api/v1/auth/login' $body
        $plain = $null; $body.password = $null
        $code = Get-DemoErrorCode $r
        if ($r.Status -eq 429) { Write-Host '    (giới hạn đăng nhập – chờ 65 giây)'; Start-Sleep -Seconds 65; continue }
        if ($code -eq 'AUTH_MFA_REQUIRED' -or $code -eq 'AUTH_MFA_FAILED') { $otp = Read-Host "Mã xác thực 6 số của $($S.Name)"; continue }
        if ($r.Status -ne 200) { throw "Đăng nhập $($S.Name) thất bại ($($r.Status) $code): $($r.Json.error.message)" }
        Set-DemoToken $S $r
        if ($r.Json.data.mustChangePassword) {
            if (-not $NewSecret) {
                $a = Read-Host -AsSecureString "Tài khoản $($S.Name) phải đổi mật khẩu – nhập mật khẩu mới (≥ 12 ký tự)"
                $b = Read-Host -AsSecureString 'Nhập lại'
                if ((ConvertFrom-LcSecureString $a) -cne (ConvertFrom-LcSecureString $b)) { throw 'Hai lần nhập không khớp.' }
                $NewSecret = $a
            }
            $cur = ConvertFrom-LcSecureString $S.Secret; $nxt = ConvertFrom-LcSecureString $NewSecret
            $c = Send-DemoHttp POST '/api/v1/auth/change-password' @{ currentPassword = $cur; newPassword = $nxt } @{ Authorization = "Bearer $($S.Token)" }
            $cur = $null; $nxt = $null
            if ($c.Status -ne 200) { throw "Đổi mật khẩu $($S.Name) thất bại: $(Get-DemoErrorCode $c) $($c.Json.error.message)" }
            $S.Secret = $NewSecret
            Set-DemoToken $S $c
        }
        return
    }
    throw "Không đăng nhập được $($S.Name)."
}

function Set-DemoToken([hashtable] $S, $r) {
    $S.Token = [string]$r.Json.data.accessToken
    $S.Expires = (Get-Date).AddMinutes(13)
    foreach ($ck in $r.Cookies) { if ($ck -match '^lb_rt=([^;]+)') { $S.Refresh = $Matches[1] } }
}

function Update-DemoToken([hashtable] $S) {
    if ($S.Refresh) {
        $r = Send-DemoHttp POST '/api/v1/auth/refresh' $null @{ Cookie = "lb_rt=$($S.Refresh)" }
        if ($r.Status -eq 200) { Set-DemoToken $S $r; return }
        if ($r.Status -eq 429) { Start-Sleep -Seconds 65; Update-DemoToken $S; return }
    }
    Enter-DemoSession $S
}

function Invoke-DemoStepUp([hashtable] $S) {
    for ($i = 0; $i -lt 5; $i++) {
        $plain = ConvertFrom-LcSecureString $S.Secret
        $r = Send-DemoHttp POST '/api/v1/security/step-up' @{ password = $plain } @{ Authorization = "Bearer $($S.Token)" }
        $plain = $null
        if ($r.Status -eq 200) { return }
        if ($r.Status -eq 429) { Write-Host '    (giới hạn xác thực lại – chờ 65 giây)'; Start-Sleep -Seconds 65; continue }
        throw "Xác thực lại (step-up) $($S.Name) thất bại: $(Get-DemoErrorCode $r)"
    }
}

# Calls the API as one user; returns data, or the whole answer with -Raw. Step-up, token refresh and rate limits are handled here.
function Invoke-DemoApi {
    param([hashtable] $S, [string] $Method, [string] $Path, $Body, [switch] $Raw, [System.Net.Http.HttpContent] $Content, [string] $Le)
    for ($attempt = 1; $attempt -le 8; $attempt++) {
        if ((Get-Date) -gt $S.Expires) { Update-DemoToken $S }
        $h = @{ Authorization = "Bearer $($S.Token)" }
        $leId = if ($Le) { $Le } else { $S.Le }
        if ($leId) { $h['X-Legal-Entity-Id'] = [string]$leId }
        if ($Method -ne 'GET') { $h['Idempotency-Key'] = [guid]::NewGuid().ToString('N') }
        $r = Send-DemoHttp $Method $Path $Body $h $Content
        $code = Get-DemoErrorCode $r
        if ($r.Status -eq 401) { Update-DemoToken $S; continue }
        if ($code -eq 'STEP_UP_REQUIRED') { Invoke-DemoStepUp $S; continue }
        if ($r.Status -eq 429) { Write-Host '    (giới hạn tần suất – chờ 65 giây)'; Start-Sleep -Seconds 65; continue }
        if ($Raw) { return $r }
        if ($r.Status -ge 400 -or ($r.Json -and $r.Json.success -eq $false)) {
            $detail = if ($r.Json -and $r.Json.error) { "$code – $($r.Json.error.message) $(($r.Json.error.details | ConvertTo-Json -Depth 6 -Compress))" } else { $r.Text }
            throw "$($S.Name) $Method $Path → $($r.Status) $detail"
        }
        if ($r.Json) { return $r.Json.data }
        return $null
    }
    throw "$($S.Name) $Method ${Path}: thử lại quá nhiều lần."
}

function Get-DemoItems($data) {
    if ($null -eq $data) { return @() }
    if ($data.PSObject.Properties.Name -contains 'items') { return @($data.items) }
    return @($data)
}

function New-DemoMultipart([hashtable] $Fields, [string] $FileName, [byte[]] $Bytes, [string] $ContentType) {
    $mp = New-Object System.Net.Http.MultipartFormDataContent
    foreach ($k in $Fields.Keys) { $mp.Add((New-Object System.Net.Http.StringContent([string]$Fields[$k], [Text.Encoding]::UTF8)), $k) }
    $fc = New-Object System.Net.Http.ByteArrayContent(, $Bytes)
    $fc.Headers.ContentType = [System.Net.Http.Headers.MediaTypeHeaderValue]::Parse($ContentType)
    $mp.Add($fc, 'file', $FileName)
    , $mp   # unary comma: the content is enumerable and would be unrolled
}

# A small one-page PDF that says what it is (stands in for a scanned legal paper or a signed copy).
function New-DemoPdf([string[]] $Lines) {
    $sb = New-Object Text.StringBuilder
    [void]$sb.Append("BT /F1 13 Tf 60 780 Td 18 TL`n")
    foreach ($l in $Lines) { [void]$sb.Append('(' + ($l -replace '([\\()])', '\$1') + ") Tj T*`n") }
    [void]$sb.Append('ET')
    $stream = $sb.ToString()
    $objs = @('<< /Type /Catalog /Pages 2 0 R >>', '<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
        '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>',
        '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>', "<< /Length $($stream.Length) >>`nstream`n$stream`nendstream")
    $pdf = New-Object Text.StringBuilder
    [void]$pdf.Append("%PDF-1.4`n")
    $offsets = @()
    for ($i = 0; $i -lt $objs.Count; $i++) { $offsets += $pdf.Length; [void]$pdf.Append("$($i + 1) 0 obj`n$($objs[$i])`nendobj`n") }
    $xref = $pdf.Length
    [void]$pdf.Append("xref`n0 $($objs.Count + 1)`n0000000000 65535 f `n")
    foreach ($o in $offsets) { [void]$pdf.Append(('{0:D10} 00000 n ' -f $o) + "`n") }
    [void]$pdf.Append("trailer`n<< /Size $($objs.Count + 1) /Root 1 0 R >>`nstartxref`n$xref`n%%EOF`n")
    [Text.Encoding]::ASCII.GetBytes($pdf.ToString())
}

function Send-DemoDocument([hashtable] $S, [string] $Title, [string] $Category, [string[]] $Lines, [string] $FileName) {
    $bytes = New-DemoPdf $Lines
    $mp = New-DemoMultipart @{ title = $Title; category = $Category; confidentiality = 'INTERNAL'; description = $SimNote } $FileName $bytes 'application/pdf'
    (Invoke-DemoApi $S POST '/api/v1/doc/documents' -Content $mp).id
}

# Approves the pending workflow task of a document with the first of the given users who has it (the engine already excludes the maker).
function Confirm-DemoTask {
    param([string] $DocumentType, [long] $DocumentId, [hashtable[]] $Approvers, [string] $Comment = 'Đồng ý (duyệt dữ liệu demo)')
    $done = 0
    for ($round = 0; $round -lt 4; $round++) {
        $acted = $false
        foreach ($a in $Approvers) {
            $inbox = Get-DemoItems (Invoke-DemoApi $a GET "/api/v1/wf/tasks?box=inbox&documentType=$DocumentType&pageSize=200")
            $task = $inbox | Where-Object { [long]$_.documentId -eq $DocumentId } | Select-Object -First 1
            if ($task) {
                [void](Invoke-DemoApi $a POST "/api/v1/wf/tasks/$($task.taskId)/act" @{ action = 'APPROVE'; comment = $Comment })
                $done++; $acted = $true; break
            }
        }
        if (-not $acted) { break }
    }
    if ($done -eq 0) { throw "Không tìm thấy nhiệm vụ duyệt $DocumentType #$DocumentId cho $(($Approvers | ForEach-Object { $_.Name }) -join ', ')." }
}

function Step([string] $t) { Write-LcStep $t }
function Ok([string] $t) { Write-LcOk $t }
function Warn([string] $t) { Write-LcWarn $t }
$Today = [DateTime]::UtcNow.AddHours(7).ToString('yyyy-MM-dd')
function Get-DemoDay([int] $Offset) { [DateTime]::UtcNow.AddHours(7).AddDays($Offset).ToString('yyyy-MM-dd') }

# ================================================================================================ 1. administrators
Step "Kết nối $BaseUrl (doanh nghiệp $TenantCode)"
try { $h = Send-DemoHttp GET '/health/ready' } catch { throw "Không gọi được $BaseUrl/health/ready: $($_.Exception.Message)" }
if ($h.Status -ne 200) { throw "API chưa sẵn sàng: /health/ready → $($h.Status)" }
Ok '/health/ready'
if (-not $AdminPassword) { $AdminPassword = Read-Host -AsSecureString "Mật khẩu hiện tại của $AdminUserName" }
$A = Connect-DemoUser -UserName $AdminUserName -Secret $AdminPassword -NewSecret $AdminNewPassword -Label 'Người lập (maker)'
Ok "Đăng nhập $AdminUserName (#$($A.Id))"

$users = @(Invoke-DemoApi $A GET '/api/v1/core/users')
$acctLines = @()
function Initialize-DemoChecker([string] $UserName, [string] $FullName) {
    $u = $users | Where-Object { $_.userName -eq $UserName } | Select-Object -First 1
    $key = "secret_$($UserName -replace '[^A-Za-z0-9]', '_')"
    $secret = $null
    if ($state[$key]) {
        try { $secret = [string]$state[$key] | ConvertTo-SecureString } catch { $secret = $null }
    }
    if (-not $u) {
        $email = "$UserName@example.test"
        $tmp = New-DemoSecret
        $env:Bootstrap__TenantCode = $TenantCode; $env:Bootstrap__AdminUserName = $UserName; $env:Bootstrap__AdminEmail = $email
        $env:Bootstrap__AdminFullName = $FullName
        try {
            if ($MigratorCommand) {
                $env:Bootstrap__AdminPassword = ConvertFrom-LcSecureString $tmp
                & $MigratorCommand '--add-admin' | Out-Host
                if ($LASTEXITCODE -ne 0) { throw "Migrator --add-admin thất bại (mã $LASTEXITCODE)." }
            } else {
                & (Join-Path $here 'bootstrap-tenant.ps1') -AddAdmin -TenantCode $TenantCode -AdminUserName $UserName -AdminEmail $email `
                    -AdminFullName $FullName -AdminPassword $tmp -SettingsFile $SettingsFile
            }
        } finally {
            foreach ($n in 'TenantCode', 'AdminUserName', 'AdminEmail', 'AdminFullName', 'AdminPassword') { Remove-Item "env:Bootstrap__$n" -ErrorAction SilentlyContinue }
        }
        $secret = New-DemoSecret
        $s = Connect-DemoUser -UserName $UserName -Secret $tmp -NewSecret $secret -Label $FullName
        $script:credLines += "$UserName / $(ConvertFrom-LcSecureString $secret)"
    } elseif (-not $secret) {
        if ($u.email -notlike '*@example.test') { throw "Đã có người dùng $UserName (không phải tài khoản demo) – chọn tên khác bằng -Checker1UserName / -Checker2UserName." }
        Warn "Không có mật khẩu đã lưu của $UserName – $AdminUserName đặt mật khẩu tạm mới (người dùng demo)"
        $tmp = New-DemoSecret
        [void](Invoke-DemoApi $A POST "/api/v1/core/users/$($u.id)/password-reset" @{ temporaryPassword = (ConvertFrom-LcSecureString $tmp) })
        $secret = New-DemoSecret
        $s = Connect-DemoUser -UserName $UserName -Secret $tmp -NewSecret $secret -Label $FullName
        $script:credLines += "$UserName / $(ConvertFrom-LcSecureString $secret)"
    } else {
        $s = Connect-DemoUser -UserName $UserName -Secret $secret -Label $FullName
    }
    $state[$key] = ConvertFrom-SecureString $s.Secret
    Save-DemoState
    $s
}
$C1 = Initialize-DemoChecker $Checker1UserName 'Demo – Quản trị viên duyệt 1 (người duyệt thứ hai)'
$C2 = Initialize-DemoChecker $Checker2UserName 'Demo – Quản trị viên duyệt 2 (người duyệt thứ ba)'
Ok "Người duyệt: $($C1.Name) (#$($C1.Id)), $($C2.Name) (#$($C2.Id))"
if ($acctLines.Count -gt 0) {
    if (-not (Test-Path $AccountsFile)) { New-Item -ItemType File -Path $AccountsFile -Force | Out-Null }
    if ($onWindows) { Set-LcRestrictedAcl -Path $AccountsFile }
    Add-Content -Path $AccountsFile -Encoding UTF8 -Value (@("LandCore demo – $(Get-Date -Format s) – $BaseUrl – doanh nghiệp $TenantCode",
        'Tài khoản quản trị DEMO dùng để duyệt (nguyên tắc 4 mắt). Cất vào két rồi XÓA tệp này.') + $acctLines + '')
    Warn "Mật khẩu tài khoản duyệt demo: $AccountsFile (chỉ Administrators đọc được) – cất vào két rồi xóa tệp."
}
$acctLines = $null

# ================================================================================================ 2. legal entity + memberships
Step 'Pháp nhân chủ đầu tư (dữ kiện công khai, chưa xác minh)'
$le = @(Invoke-DemoApi $A GET '/api/v1/core/legal-entities') | Where-Object { $_.legalEntityCode -eq $LeCode } | Select-Object -First 1
if (-not $le) {
    $leId = (Invoke-DemoApi $A POST '/api/v1/core/legal-entities' @{ code = $LeCode; legalName = 'Công ty Xây Dựng Thương Mại Thuận Việt'
        shortName = 'Thuận Việt [DEMO]'; entityType = 'PROJECT_COMPANY'; isDeveloper = $true }).id
} else { $leId = [long]$le.id }
$led = Invoke-DemoApi $A GET "/api/v1/core/legal-entities/$leId"
if (-not $led.legalRepName) {
    [void](Invoke-DemoApi $A PUT "/api/v1/core/legal-entities/$leId" @{ legalName = $led.legalName; shortName = 'Thuận Việt [DEMO]'; taxCode = $null
        enterpriseRegNo = "$Sim chưa có số ĐKKD"; registeredAddress = "$Sim Địa chỉ trụ sở chưa xác minh – cập nhật theo ĐKKD"
        legalRepName = "$Sim Người đại diện CĐT"; legalRepTitle = 'Tổng Giám đốc (giả lập)'; entityType = 'PROJECT_COMPANY'; isDeveloper = $true
        hasForeignInvestment = $false; rowVersion = $led.rowVersion })
}
Ok "Pháp nhân $LeCode (#$leId) – tên theo $Source; MST / ĐKKD / người đại diện: giả lập"

function Add-DemoMembership([hashtable] $By, [hashtable] $Target) {
    $cur = @(Invoke-DemoApi $By GET "/api/v1/core/users/$($Target.Id)/legal-entities")
    $ids = @($cur | ForEach-Object { [long]$_.legalEntityId })
    if ($ids -contains $leId) { return }
    $def = ($cur | Where-Object { $_.isDefault } | Select-Object -First 1)
    $defId = if ($def) { [long]$def.legalEntityId } else { $leId }
    [void](Invoke-DemoApi $By PUT "/api/v1/core/users/$($Target.Id)/legal-entities" @{ legalEntityIds = @($ids + $leId); defaultLegalEntityId = $defId })
}
Add-DemoMembership $C1 $A
Add-DemoMembership $A $C1
Add-DemoMembership $A $C2
foreach ($s in $A, $C1, $C2) { $s.Le = $leId }
Ok "Ba tài khoản làm việc trong pháp nhân $LeCode (người khác cấp, không tự cấp)"

# ================================================================================================ 3. FULL_ACCESS role through the role-assignment workflow
Step 'Vai trò FULL_ACCESS "Toàn quyền (demo)" – gán qua quy trình duyệt của người thứ hai'
$defs = @(Invoke-DemoApi $A GET '/api/v1/wf/definitions?includeInactive=false')
function Add-DemoWorkflow([string] $Code, [string] $DocumentType, [string] $Variant, [string] $Name, [hashtable] $Step) {
    $exists = $script:defs | Where-Object { $_.documentType -eq $DocumentType -and ("$($_.variant)" -eq "$Variant") -and $_.isActive -ne $false } | Select-Object -First 1
    if ($exists) { return }
    $body = @{ workflowCode = $Code; workflowName = $Name; documentType = $DocumentType; priority = 0; steps = @($Step) }
    if ($Variant) { $body.variant = $Variant }
    [void](Invoke-DemoApi $A POST '/api/v1/wf/definitions' $body)
    $script:defs = @(Invoke-DemoApi $A GET '/api/v1/wf/definitions?includeInactive=false')
}
Add-DemoWorkflow 'ROLE_GRANT' 'ROLE_ASSIGNMENT' $null 'Duyệt gán vai trò trọng yếu' @{ stepNo = 1; stepName = 'Quản trị viên khác duyệt'; approvalMode = 'ANY'; approverType = 'TENANT_ADMIN' }

$catalogue = @(Invoke-DemoApi $A GET '/api/v1/core/permissions') | Where-Object { ($_.allowedUserTypes -split ',') -contains 'INTERNAL' }
$allPerms = @($catalogue | ForEach-Object { $_.permissionCode } | Sort-Object -Unique)
$role = @(Invoke-DemoApi $A GET '/api/v1/core/roles') | Where-Object { $_.roleCode -eq 'FULL_ACCESS' } | Select-Object -First 1
if (-not $role) {
    $roleId = (Invoke-DemoApi $A POST '/api/v1/core/roles' @{ code = 'FULL_ACCESS'; name = 'Toàn quyền (demo)'; permissions = $allPerms
        description = 'Mọi quyền trong danh mục – CHỈ dùng cho môi trường demo/chạy thử. Không bỏ qua nguyên tắc 4 mắt: người lập không tự duyệt.' }).id
    Ok "Tạo vai trò FULL_ACCESS ($($allPerms.Count) quyền)"
} else {
    $roleId = [long]$role.id
    $missing = @($allPerms | Where-Object { @($role.permissions) -notcontains $_ })
    if ($missing.Count -gt 0) { Warn "FULL_ACCESS thiếu $($missing.Count) quyền mới của danh mục (thêm quyền trọng yếu cho vai trò đang có người giữ cần tạo vai trò mới) – giữ nguyên." }
    else { Ok "Vai trò FULL_ACCESS có đủ $($allPerms.Count) quyền" }
}
function Grant-DemoFullAccess([hashtable] $Maker, [hashtable] $Target, [hashtable] $Approver) {
    $asg = @(Invoke-DemoApi $Maker GET "/api/v1/core/users/$($Target.Id)/role-assignments") | Where-Object { [long]$_.roleId -eq $roleId }
    if ($asg | Where-Object { $_.status -eq 'ACTIVE' }) { return 'đã có' }
    $pending = $asg | Where-Object { $_.status -eq 'PENDING_APPROVAL' } | Select-Object -First 1
    if (-not $pending) {
        $r = Invoke-DemoApi $Maker POST "/api/v1/core/users/$($Target.Id)/role-assignments" @{ roleId = $roleId; scope = @{ v = 1; all = $true } }
        $pending = [pscustomobject]@{ id = $r.id; status = $r.status }
        if ($r.status -eq 'ACTIVE') { return 'đã gán' }
    }
    Confirm-DemoTask 'ROLE_ASSIGNMENT' ([long]$pending.id) @($Approver) "Duyệt cấp FULL_ACCESS (demo) cho $($Target.Name)"
    'đã gán và duyệt'
}
Ok "admin ← FULL_ACCESS: $(Grant-DemoFullAccess $C1 $A $C2) (lập: $($C1.Name), duyệt: $($C2.Name))"
Ok "$($C1.Name) ← FULL_ACCESS: $(Grant-DemoFullAccess $A $C1 $C2) (lập: admin, duyệt: $($C2.Name))"
Ok "$($C2.Name) ← FULL_ACCESS: $(Grant-DemoFullAccess $A $C2 $C1) (lập: admin, duyệt: $($C1.Name))"
foreach ($s in $A, $C1, $C2) { $s.Expires = [DateTime]::MinValue }   # new permissions in a fresh token
Warn 'admin có toàn quyền nhưng KHÔNG tự duyệt được chứng từ do chính mình lập (người duyệt luôn là người khác).'

# business approval workflows: any other holder of FULL_ACCESS approves
$roleStep = @{ stepNo = 1; stepName = 'Người duyệt khác (FULL_ACCESS demo)'; approvalMode = 'ANY'; approverType = 'ROLE'; approverRoleId = $roleId }
foreach ($v in 'LEGAL', 'TAX', 'ACCOUNTING', 'SALES', 'COLLECTION', 'CRM', 'PROPERTY', 'HANDOVER') {
    Add-DemoWorkflow "DEMO_RULE_$v" 'BUSINESS_RULE' $v "Duyệt quy tắc $v (demo)" $roleStep
}
foreach ($w in @(@('DEMO_PRICE', 'PRICE_LIST', $null), @('DEMO_POLICY', 'SALES_POLICY', $null), @('DEMO_PLAN', 'PAYMENT_PLAN_TEMPLATE', $null),
        @('DEMO_GATE_OPEN', 'SALES_GATE', 'OPEN'), @('DEMO_GATE_CLOSE', 'SALES_GATE', 'CLOSE'), @('DEMO_DOCTPL', 'DOC_TEMPLATE', 'STANDARD'),
        @('DEMO_CTRTPL', 'CONTRACT_TEMPLATE', 'STANDARD'), @('DEMO_HDMB', 'SALE_CONTRACT', 'STANDARD'), @('DEMO_TXCANCEL', 'TRANSACTION_CANCEL', 'STANDARD'),
        @('DEMO_SAL_HOLD', 'SAL_HOLD', $null))) {
    Add-DemoWorkflow $w[0] $w[1] $w[2] "Duyệt $($w[1]) (demo)" $roleStep
}
Ok 'Quy trình duyệt nghiệp vụ: người duyệt = người giữ FULL_ACCESS khác người lập'

# ================================================================================================ 4. business rules (maker admin, checker qtv2)
Step 'Quy tắc nghiệp vụ (thiết lập DEMO – cần pháp chế / KTT xác nhận)'
function Set-DemoRule([string] $RuleCode, $Value, [string] $Reference = $LegalRef) {
    $vs = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/core/rules/versions?ruleCode=$RuleCode&scopeLegalEntityId=$leId")
    $vs = @($vs | Where-Object { -not $_.scopeProjectId })
    if ($vs | Where-Object { $_.status -eq 'APPROVED' }) { return }
    $v = $vs | Where-Object { $_.status -in 'DRAFT', 'PENDING_APPROVAL' } | Select-Object -First 1
    if (-not $v) {
        $id = (Invoke-DemoApi $A POST '/api/v1/core/rules/versions' @{ ruleCode = $RuleCode; scopeLegalEntityId = $leId; value = $Value
            legalReference = $Reference; effectiveFrom = $Today; changeNote = $SimNote }).id
        $v = [pscustomobject]@{ id = $id; status = 'DRAFT' }
    }
    if ($v.status -eq 'DRAFT') { [void](Invoke-DemoApi $A POST "/api/v1/core/rules/versions/$($v.id)/submit") }
    [void](Invoke-DemoApi $C1 POST "/api/v1/core/rules/versions/$($v.id)/approve")
    Ok "$RuleCode"
}
Set-DemoRule 'TAX_VAT' @{ ratePct = 10; landDeductionMethod = 'PER_LINE_INPUT'; invoiceTiming = 'ON_COLLECTION' }
Set-DemoRule 'MAINTENANCE_FUND' @{ pctOfPriceExVat = 2; collectedAtInstallment = 'HANDOVER' }
Set-DemoRule 'PRICE_ROUNDING' @{ currency = 'VND'; decimals = 0; mode = 'AWAY_FROM_ZERO'; level = 'LINE' }
Set-DemoRule 'COL_PAYMENT_CAPS' @{ firstPaymentMaxPct = 30; beforeHandoverMaxPct = 70; beforeCertificateMaxPct = 95; depositCountsInFirst = $true
    maintenanceFeeExcluded = $true; basis = 'PRICE_EX_VAT'; depositMaxPct = 5
    legalReference = 'Luật KDBĐS 2023 Điều 23, 25 (tỷ lệ tham khảo cho DEMO – pháp chế xác nhận)' }
Set-DemoRule 'COL_ALLOCATION_ORDER' @{ order = 'DUE_DATE_THEN_SEQ'; components = @('PRINCIPAL'); allowPrepayment = $false; note = $SimNote }
Set-DemoRule 'CRM_CONSENT_PURPOSES' @{ policyVersion = 'DEMO-2026'; purposes = @(
        @{ code = 'CONTRACT'; name = 'Giao kết và thực hiện hợp đồng'; requiredFor = @('CUSTOMER_CREATE', 'LEAD_CONVERT', 'TRANSACTION_CREATE') },
        @{ code = 'MARKETING'; name = 'Tiếp thị sản phẩm (demo)' }) }
Set-DemoRule 'CRM_LEAD_ASSIGNMENT' @{ firstContactSlaMinutes = 60 }
Set-DemoRule 'SAL_HOLD_POLICY' @{ durationHours = 72; maxActivePerSale = 200; allowMoney = $false; queueEnabled = $false; extensionHours = 24; maxExtensions = 1 }
Set-DemoRule 'SAL_QUOTATION_POLICY' @{ validityHours = 168 }
Set-DemoRule 'SAL_DISCOUNT_APPROVAL' @{ tiers = @(@{ maxPct = 2; approverRole = 'NONE' }, @{ maxPct = 10; approverRole = 'SALES_DIRECTOR' }) }
Set-DemoRule 'SAL_DEPOSIT_POLICY' @{ basis = 'NET_PRICE_EX_VAT'; maxPctOfPrice = 5; daysToPay = 7; daysToSignContract = 30; requireVerifiedIdentity = $false
    minAmount = 50000000; forfeitRule = "$Sim Quy định mất cọc chưa có – pháp chế bổ sung" }
Set-DemoRule 'SAL_DEPOSIT_OFFSET' @{ offsetInto = 'PRINCIPAL_IN_SEQUENCE'; note = $SimNote }
Set-DemoRule 'SAL_GATE_REQUIREMENTS' @{
    HOLD     = @(@{ code = 'CHU_TRUONG_DT'; name = 'Quyết định chấp thuận chủ trương đầu tư / chấp thuận nhà đầu tư'; kind = 'LEGAL_MANDATORY' },
                 @{ code = 'QH_1_500'; name = 'Quy hoạch chi tiết 1/500 được phê duyệt'; kind = 'LEGAL_MANDATORY' })
    DEPOSIT  = @(@{ code = 'GCN_QSDD'; name = 'Giấy chứng nhận quyền sử dụng đất của dự án'; kind = 'LEGAL_MANDATORY' },
                 @{ code = 'GPXD'; name = 'Giấy phép xây dựng'; kind = 'LEGAL_MANDATORY' },
                 @{ code = 'NGHIEM_THU_MONG'; name = 'Biên bản nghiệm thu hoàn thành xây dựng phần móng'; kind = 'LEGAL_MANDATORY' },
                 @{ code = 'DU_DK_BAN'; name = 'Văn bản của Sở Xây dựng: nhà ở hình thành trong tương lai đủ điều kiện bán'; kind = 'LEGAL_MANDATORY' })
    CONTRACT = @(@{ code = 'BAO_LANH_NH'; name = 'Hợp đồng bảo lãnh của ngân hàng cho nhà ở hình thành trong tương lai'; kind = 'LEGAL_MANDATORY' })
} 'Danh mục tham khảo Luật KDBĐS 2023 Điều 24–26 cho DEMO – pháp chế CĐT xác nhận (BQ-288)'

# ================================================================================================ 5. project, blocks, product types, units
Step 'Dự án New Star, 5 block, loại sản phẩm, 1.742 sản phẩm (bố trí căn GIẢ LẬP theo tổng số công bố)'
$prj = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/prj/projects?search=$ProjectCode&pageSize=50") | Where-Object { $_.projectCode -eq $ProjectCode } | Select-Object -First 1
if (-not $prj) {
    $prjId = (Invoke-DemoApi $A POST '/api/v1/prj/projects' @{ projectCode = $ProjectCode; projectName = 'New Star Bình Dương'
        shortName = 'New Star [DEMO]'; projectType = 'RESIDENTIAL_APARTMENT'; provinceCode = '79'
        address = 'Lô C1, KĐT mới Bình Nguyên, phường Bình An (trang khác ghi Bình Thắng), TP Dĩ An, Bình Dương cũ – nay thuộc TP.HCM'
        landAreaM2 = 20878; grossFloorAreaM2 = 191037.45; plannedUnits = 1742; startDate = '2025-07-01'; expectedHandoverDate = '2028-12-31'
        description = ("Khu chung cư tại Lô C1, KĐT mới Bình Nguyên. Dữ kiện công bố ($Source): 5 block, 1 hầm + 29 tầng nổi, 1.670 căn hộ " +
            '(trang mặt bằng ghi 1.659), 12 penthouse, 60 shophouse, mật độ 35,12%, khởi công Q3/2025, hoàn thành dự kiến Q4/2028, giá từ 50 tr/m² (dự kiến). ' +
            'Mã căn, diện tích từng căn, hướng, giá, khách hàng, giao dịch trong hệ thống demo là GIẢ LẬP.') }).id
} else { $prjId = [long]$prj.id }
$phases = @(Invoke-DemoApi $A GET "/api/v1/prj/projects/$prjId/phases")
if (-not ($phases | Where-Object { $_.phaseCode -eq 'GD1' })) {
    [void](Invoke-DemoApi $A POST "/api/v1/prj/projects/$prjId/phases" @{ phaseCode = 'GD1'; phaseName = 'Giai đoạn 1 – 5 block (demo)' })
}
$subs = @(Invoke-DemoApi $A GET "/api/v1/prj/projects/$prjId/subdivisions")
$subId = @{}
$i = 0
foreach ($b in $Blocks) {
    $i++
    $sd = $subs | Where-Object { $_.subdivisionCode -eq $b } | Select-Object -First 1
    if (-not $sd) {
        $sd = Invoke-DemoApi $A POST "/api/v1/prj/projects/$prjId/subdivisions" @{ subdivisionCode = $b; subdivisionName = "Block $b"
            subdivisionType = 'TOWER'; floorsAbove = 29; floorsBelow = 1; sortOrder = $i }
    }
    $subId[$b] = [long]$sd.id
    if (-not $sd.layout) {
        $fresh = @(Invoke-DemoApi $A GET "/api/v1/prj/projects/$prjId/subdivisions") | Where-Object { [long]$_.id -eq $subId[$b] }
        if (-not $fresh.layout) {
            [void](Invoke-DemoApi $A PUT "/api/v1/prj/projects/$prjId/subdivisions/$($subId[$b])/layout" @{ rowVersion = $fresh.rowVersion; layout = @{
                    corridorLabel = 'Hành lang giữa'; wings = @(
                        @{ code = 'HO'; name = 'Dãy hướng hồ'; fromUnit = '01'; toUnit = '06'; note = 'Giả lập: view hồ Bình An, hướng Đông Nam' },
                        @{ code = 'NK'; name = 'Dãy nội khu'; fromUnit = '07'; toUnit = '13'; note = 'Giả lập: view nội khu, hướng Tây Bắc' }) } })
        }
    }
}
Ok "Dự án $ProjectCode (#$prjId), block $($Blocks -join ', ')"

$typeDefs = @(
    @{ c = 'NS-1PN'; n = 'Căn hộ 1 phòng ngủ'; k = 'APARTMENT' }, @{ c = 'NS-2PN'; n = 'Căn hộ 2 phòng ngủ'; k = 'APARTMENT' },
    @{ c = 'NS-3PN'; n = 'Căn hộ 3 phòng ngủ'; k = 'APARTMENT' }, @{ c = 'NS-PH'; n = 'Penthouse 4 phòng ngủ'; k = 'APARTMENT' },
    @{ c = 'NS-SH'; n = 'Shophouse khối đế'; k = 'SHOPHOUSE' })
$types = @(Invoke-DemoApi $A GET '/api/v1/prop/property-types')
foreach ($t in $typeDefs) {
    if (-not ($types | Where-Object { $_.typeCode -eq $t.c })) {
        [void](Invoke-DemoApi $A POST '/api/v1/prop/property-types' @{ typeCode = $t.c; typeName = $t.n; category = $t.k; isResidential = ($t.k -eq 'APARTMENT'); defaultAreaBasis = 'NET' })
    }
}

# Deterministic unit plan (documented in HUONG-DAN, section demo): floor 1 = 12 shophouses per block; floors 2–28 = 12 apartments; floor 29 =
# 10 apartments + penthouses (A, E: 3; B, C, D: 2). Types follow the published totals: 125 × 1PN at the core positions 06/07 of the lowest
# floors, 299 × 3PN at the corners (+ next-to-corner on the top floors), the rest 2PN.
function Get-DemoUnitPlan {
    $slots = New-Object System.Collections.ArrayList
    for ($bi = 0; $bi -lt $Blocks.Count; $bi++) {
        for ($f = 2; $f -le 29; $f++) {
            $last = if ($f -eq 29) { 10 } else { 12 }
            for ($pos = 1; $pos -le $last; $pos++) {
                $mirror = if ($f -eq 29) { @{ 1 = 1; 2 = 2; 3 = 3; 4 = 4; 5 = 6; 6 = 7; 7 = 9; 8 = 10; 9 = 11; 10 = 12 }[$pos] } else { $pos }
                $score = switch ($mirror) { { $_ -in 1, 12 } { 3 } { $_ -in 2, 11 } { 2 } { $_ -in 6, 7 } { 0 } default { 1 } }
                [void]$slots.Add([pscustomobject]@{ bi = $bi; b = $Blocks[$bi]; f = $f; pos = $pos; m = $mirror; score = $score; t = 'NS-2PN' })
            }
        }
    }
    $big = $slots | Sort-Object @{ e = { $_.score }; Descending = $true }, @{ e = { $_.f }; Descending = $true }, bi, pos | Select-Object -First 299
    foreach ($s in $big) { $s.t = 'NS-3PN' }
    $small = $slots | Where-Object { $_.t -eq 'NS-2PN' } | Sort-Object score, f, bi, pos | Select-Object -First 125
    foreach ($s in $small) { $s.t = 'NS-1PN' }
    $units = New-Object System.Collections.ArrayList
    foreach ($s in $slots) {
        $area = switch ($s.t) {
            'NS-1PN' { if ($s.m -eq 6) { 53.4 + 0.6 * $s.bi } else { 56.8 + 0.6 * $s.bi } }
            'NS-3PN' { switch ($s.m) { 1 { 104.7 } 12 { 98.3 } default { 95.6 } } }
            default { switch ($s.m) { { $_ -in 2, 11 } { 84.6 } { $_ -in 3, 10 } { 76.2 } { $_ -in 4, 9 } { 70.4 } { $_ -in 5, 8 } { 65.8 } default { 68.9 } } }
        }
        $lake = $s.m -le 6
        $ppm = 50.0 + 0.15 * ($s.f - 2) + $(if ($lake) { 1.5 } else { 0 }) + $(if ($s.t -eq 'NS-3PN' -and $s.m -in 1, 12) { 1.0 } else { 0 }) + $(if ($s.t -eq 'NS-1PN') { 0.5 } else { 0 })
        $bed = @{ 'NS-1PN' = 1; 'NS-2PN' = 2; 'NS-3PN' = 3 }[$s.t]
        [void]$units.Add([pscustomobject]@{ code = ('{0}-{1:D2}.{2:D2}' -f $s.b, $s.f, $s.pos); b = $s.b; floor = ('{0:D2}' -f $s.f); unit = ('{0:D2}' -f $s.pos); type = $s.t
                net = [math]::Round($area, 1); gross = [math]::Round($area * 1.08, 1); dir = $(if ($lake) { 'SE' } else { 'NW' })
                view = $(if ($lake) { 'Hồ Bình An (giả lập)' } else { 'Nội khu (giả lập)' }); bed = $bed; bath = $(if ($bed -eq 1) { 1 } else { 2 })
                ppm = [math]::Round($ppm * 1000000 / 10000) * 10000 })
    }
    foreach ($b in $Blocks) {
        for ($k = 1; $k -le $PenthouseCount[$b]; $k++) {
            $area = @{ 1 = 146.2; 2 = 128.5; 3 = 115.4 }[$k]
            [void]$units.Add([pscustomobject]@{ code = ('{0}-29.{1:D2}' -f $b, (10 + $k)); b = $b; floor = '29'; unit = ('{0:D2}' -f (10 + $k)); type = 'NS-PH'; net = $area
                    gross = [math]::Round($area * 1.08, 1); dir = 'SE'; view = 'Penthouse – hồ Bình An (giả lập)'; bed = 4; bath = 3; ppm = 58000000 })
        }
        for ($pos = 1; $pos -le 12; $pos++) {
            $area = if ($pos -in 1, 12) { 148.5 } else { 96.0 + 12 * ($pos % 3) }
            [void]$units.Add([pscustomobject]@{ code = ('{0}-01.{1:D2}' -f $b, $pos); b = $b; floor = '01'; unit = ('{0:D2}' -f $pos); type = 'NS-SH'; net = $area
                    gross = [math]::Round($area * 1.05, 1); dir = $(if ($pos -le 6) { 'S' } else { 'N' })
                    view = $(if ($pos -le 6) { 'Mặt đường Thống Nhất (giả lập)' } else { 'Mặt đường N2 (giả lập)' }); bed = $null; bath = $null; ppm = 75000000 })
        }
    }
    $units
}
$plan = @(Get-DemoUnitPlan)
$byType = $plan | Group-Object type | ForEach-Object { "$($_.Name)=$($_.Count)" }
Write-Host "    Kế hoạch căn (giả lập): $($plan.Count) sản phẩm – $($byType -join ', ')"

function Get-DemoProjectUnits {
    $all = @()
    for ($page = 1; $page -le 50; $page++) {
        $d = Invoke-DemoApi $A GET "/api/v1/prop/properties?projectId=$prjId&pageSize=200&page=$page"
        $items = Get-DemoItems $d
        $all += $items
        if ($items.Count -lt 200) { break }
    }
    $all
}
$existing = @{}
foreach ($u in (Get-DemoProjectUnits)) { $existing[[string]$u.propertyCode] = $u }
$csvHeader = '"Mã sản phẩm","Mã phân khu","Mã loại sản phẩm","Tầng","Số căn","Hướng","View","Phòng ngủ","Phòng tắm","Diện tích thông thủy","Diện tích tim tường","Cơ sở tính giá","Thời hạn sử dụng đất"'
$inv = [Globalization.CultureInfo]::InvariantCulture
foreach ($b in $Blocks) {
    $todo = @($plan | Where-Object { $_.b -eq $b -and -not $existing.ContainsKey($_.code) })
    if ($todo.Count -eq 0) { continue }
    $lines = @($csvHeader)
    foreach ($u in $todo) {
        $lines += ('{0},{1},{2},{3},{4},{5},"{6}",{7},{8},{9},{10},NET,LONG_TERM' -f $u.code, $u.b, $u.type, $u.floor, $u.unit, $u.dir, $u.view,
            $u.bed, $u.bath, $u.net.ToString($inv), $u.gross.ToString($inv))
    }
    $bytes = [byte[]](@(0xEF, 0xBB, 0xBF) + [Text.Encoding]::UTF8.GetBytes(($lines -join "`r`n") + "`r`n"))
    $preview = Invoke-DemoApi $A POST '/api/v1/prop/properties/imports/preview' -Content (New-DemoMultipart @{ projectId = $prjId } "newstar-block-$b.csv" $bytes 'text/csv')
    if ([int]$preview.errorRows -gt 0 -or @($preview.fileErrors).Count -gt 0) {
        $bad = @($preview.rows | Where-Object { @($_.errors).Count -gt 0 } | Select-Object -First 5 | ForEach-Object { "$($_.propertyCode): $(@($_.errors) -join '; ')" })
        throw "Tệp nhập block $b có lỗi: $(@($preview.fileErrors) -join '; ') $($bad -join ' | ')"
    }
    $r = Invoke-DemoApi $A POST '/api/v1/prop/properties/imports/commit' -Content (New-DemoMultipart @{ projectId = $prjId } "newstar-block-$b.csv" $bytes 'text/csv')
    Ok "Block $b – nhập $(@($r.createdIds).Count) sản phẩm (preview → commit, tất cả hoặc không)"
}
$existing = @{}
foreach ($u in (Get-DemoProjectUnits)) { $existing[[string]$u.propertyCode] = $u }
Ok "Dự án có $($existing.Count) sản phẩm"

# ================================================================================================ 6. legal dossier (simulated) + sales gate
Step 'Hồ sơ pháp lý GIẢ LẬP + cổng bán hàng (người lập: admin, xác minh / xác nhận / duyệt: người khác)'
$docTypes = @(Invoke-DemoApi $A GET '/api/v1/lgl/document-types')
$legalSpec = @(
    @{ req = 'CHU_TRUONG_DT'; type = 'NS-CHU-TRUONG'; tname = 'Chấp thuận chủ trương đầu tư'; cat = 'INVESTMENT' },
    @{ req = 'QH_1_500'; type = 'NS-QH-1-500'; tname = 'Quy hoạch chi tiết 1/500'; cat = 'PLANNING' },
    @{ req = 'GCN_QSDD'; type = 'NS-GCN-QSDD'; tname = 'Giấy chứng nhận quyền sử dụng đất dự án'; cat = 'LAND' },
    @{ req = 'GPXD'; type = 'NS-GPXD'; tname = 'Giấy phép xây dựng'; cat = 'CONSTRUCTION' },
    @{ req = 'NGHIEM_THU_MONG'; type = 'NS-NT-MONG'; tname = 'Biên bản nghiệm thu hoàn thành phần móng'; cat = 'CONSTRUCTION' },
    @{ req = 'DU_DK_BAN'; type = 'NS-DU-DK-BAN'; tname = 'Văn bản đủ điều kiện bán nhà ở hình thành trong tương lai'; cat = 'SALES_ELIGIBILITY' },
    @{ req = 'BAO_LANH_NH'; type = 'NS-BAO-LANH'; tname = 'Hợp đồng bảo lãnh ngân hàng NOHTTTL'; cat = 'GUARANTEE' })
$legalDocs = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/lgl/legal-documents?projectId=$prjId&pageSize=200")
$docByReq = @{}
$n = 0
foreach ($ls in $legalSpec) {
    $n++
    $dt = $docTypes | Where-Object { $_.typeCode -eq $ls.type } | Select-Object -First 1
    if (-not $dt) { $dt = Invoke-DemoApi $A POST '/api/v1/lgl/document-types' @{ typeCode = $ls.type; typeName = $ls.tname; category = $ls.cat; hasExpiry = $false } }
    $no = "GIA-LAP-$('{0:D2}' -f $n)/2026"
    $ld = $legalDocs | Where-Object { $_.documentNo -eq $no -and $_.status -in 'DRAFT', 'VERIFIED' } | Select-Object -First 1
    if (-not $ld) {
        $file = Send-DemoDocument $A "$Sim $($ls.tname) – New Star" 'LEGAL' @('TAI LIEU GIA LAP - KHONG CO GIA TRI PHAP LY', "Du an New Star (demo) - $($ls.type)",
            "So hieu gia lap: $no", 'Chi dung de chay thu he thong LandCore.') "gia-lap-$($ls.type.ToLower()).pdf"
        $ld = Invoke-DemoApi $A POST '/api/v1/lgl/legal-documents' @{ projectId = $prjId; typeId = $dt.id; documentNo = $no; issuedBy = "$Sim Cơ quan cấp (chưa xác minh)"
            issuedDate = '2025-06-30'; effectiveFrom = '2025-06-30'; summary = "$SimNote. Bản thật do CĐT cung cấp, pháp chế xác minh."; documentId = $file }
    }
    if ($ld.status -eq 'DRAFT') { $ld = Invoke-DemoApi $C1 POST "/api/v1/lgl/legal-documents/$($ld.id)/verify" @{ rowVersion = $ld.rowVersion } }
    $docByReq[$ls.req] = [long]$ld.id
}
Ok "$($docByReq.Count) giấy tờ pháp lý giả lập (đã xác minh bởi $($C1.Name))"

function Open-DemoGate([string] $Block, [string] $Level) {
    $sid = $subId[$Block]
    $gate = Invoke-DemoApi $A GET "/api/v1/lgl/subdivisions/$sid/sales-gate"
    $order = @{ CLOSED = 0; HOLD = 1; DEPOSIT = 2; CONTRACT = 3 }
    if ($order[[string]$gate.currentLevel] -ge $order[$Level]) { return "đã ở $($gate.currentLevel)" }
    $gate = Invoke-DemoApi $A POST "/api/v1/lgl/subdivisions/$sid/sales-gate/sync"
    foreach ($c in @($gate.checks)) {
        if ($order[[string]$c.gateLevel] -gt $order[$Level]) { continue }
        $chk = $c
        if (-not $chk.legalDocumentId -or $chk.status -ne 'SATISFIED') {
            $chk = Invoke-DemoApi $A POST "/api/v1/lgl/sales-gate-checks/$($c.id)/prepare" @{ status = 'SATISFIED'; legalDocumentId = $docByReq[[string]$c.requirementCode]
                note = "$Sim giấy tờ giả lập đã xác minh"; rowVersion = $c.rowVersion }
        }
        if ($chk.problem -eq 'NOT_CONFIRMED') { [void](Invoke-DemoApi $C1 POST "/api/v1/lgl/sales-gate-checks/$($chk.id)/confirm" @{ rowVersion = $chk.rowVersion }) }
    }
    $pending = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/lgl/sales-gate-decisions?projectId=$prjId&status=PENDING_APPROVAL") |
        Where-Object { [long]$_.subdivisionId -eq $sid } | Select-Object -First 1
    if (-not $pending) { $pending = Invoke-DemoApi $A POST '/api/v1/lgl/sales-gate-decisions' @{ subdivisionId = $sid; toLevel = $Level; reason = "Mở bán DEMO tới mức $Level – $SimNote" } }
    Confirm-DemoTask 'SALES_GATE' ([long]$pending.id) @($C2, $C1) "Duyệt mở cổng bán $Level (demo)"
    "mở tới $Level"
}
foreach ($b in $OpenToContract) { Ok "Block $b – cổng bán: $(Open-DemoGate $b 'CONTRACT')" }
foreach ($b in $OpenToHold) { Ok "Block $b – cổng bán: $(Open-DemoGate $b 'HOLD')" }

# ================================================================================================ 7. price list (simulated prices)
Step 'Bảng giá GIẢ LẬP (50–58 tr/m² thông thủy chưa VAT theo tầng / view; shophouse 75 tr/m²)'
$pls = @(Invoke-DemoApi $A GET "/api/v1/prop/price-lists?projectId=$prjId")
$pl = $pls | Where-Object { $_.priceListCode -eq 'BG-NS-01' } | Select-Object -First 1
if (-not $pl) { $pl = Invoke-DemoApi $A POST '/api/v1/prop/price-lists' @{ projectId = $prjId; priceListCode = 'BG-NS-01'; priceListName = "$Sim Bảng giá New Star đợt 1" } }
$pl = Invoke-DemoApi $A GET "/api/v1/prop/price-lists/$($pl.id)"
if (-not $pl.activeVersionId) {
    $versions = @($pl.versions)
    $v = $versions | Where-Object { $_.status -in 'DRAFT', 'PENDING_APPROVAL', 'APPROVED' } | Select-Object -First 1
    if (-not $v) {
        $v = Invoke-DemoApi $A POST "/api/v1/prop/price-lists/$($pl.id)/versions" @{ effectiveFrom = [DateTime]::UtcNow.AddMinutes(-1).ToString('o')
            pricingNote = "$SimNote. Đơn giá giả lập: 50 tr/m² tầng 2, +0,15 tr/tầng, +1,5 tr view hồ, +1 tr căn góc 3PN, +0,5 tr căn 1PN; PH 58 tr; SH 75 tr. Giá trị QSDĐ trừ thuế: 6 tr/m² (giả lập)." }
    }
    $vid = [long]$v.id
    if ($v.status -eq 'DRAFT') {
        $planByCode = @{}
        foreach ($u in $plan) { $planByCode[$u.code] = $u }
        $have = @{}
        foreach ($l in @(Invoke-DemoApi $A GET "/api/v1/prop/price-list-versions/$vid/lines")) { $have[[long]$l.propertyId] = $true }
        $todo = @($existing.Values | Where-Object { -not $have.ContainsKey([long]$_.id) -and $planByCode.ContainsKey([string]$_.propertyCode) })
        $last = $null
        for ($k = 0; $k -lt $todo.Count; $k += 200) {
            $chunk = $todo[$k..([math]::Min($k + 199, $todo.Count - 1))]
            $lines = @($chunk | ForEach-Object {
                    $pu = $planByCode[[string]$_.propertyCode]
                    @{ propertyId = [long]$_.id; unitPriceExVat = $pu.ppm; landValueDeductible = [math]::Round($pu.net * 6000000); note = 'Giá giả lập (demo)' } })
            $last = Invoke-DemoApi $A POST "/api/v1/prop/price-list-versions/$vid/lines" @{ lines = $lines }
        }
        $cur = Invoke-DemoApi $A GET "/api/v1/prop/price-list-versions/$vid"
        Ok "Phiên bản bảng giá #$vid – $($cur.lineCount) dòng"
        [void](Invoke-DemoApi $A POST "/api/v1/prop/price-list-versions/$vid/submit" @{ rowVersion = $cur.rowVersion })
        $v = [pscustomobject]@{ status = 'PENDING_APPROVAL' }
    }
    if ($v.status -eq 'PENDING_APPROVAL') { Confirm-DemoTask 'PRICE_LIST' $vid @($C1, $C2) 'Duyệt bảng giá giả lập (demo)' }
}
$pl = Invoke-DemoApi $A GET "/api/v1/prop/price-lists/$($pl.id)"
Ok "Bảng giá BG-NS-01 – phiên bản hiệu lực #$($pl.activeVersionId)"

# ================================================================================================ 8. release for sale
Step "Mở bán sản phẩm block $(($OpenToContract + $OpenToHold) -join ', ') (block còn lại: chưa mở cổng bán)"
$existing = @{}
foreach ($u in (Get-DemoProjectUnits)) { $existing[[string]$u.propertyCode] = $u }
$toRelease = @($existing.Values | Where-Object { ($OpenToContract + $OpenToHold) -contains ([string]$_.propertyCode).Substring(0, 1) -and
        $_.statuses.sales -eq 'READY_FOR_SALE' } | ForEach-Object { [long]$_.id })
for ($k = 0; $k -lt $toRelease.Count; $k += 100) {
    $chunk = $toRelease[$k..([math]::Min($k + 99, $toRelease.Count - 1))]
    [void](Invoke-DemoApi $A POST '/api/v1/prop/properties/release' @{ propertyIds = @($chunk); reason = "Mở bán đợt 1 (demo) – $SimNote" })
}
Ok "Mở bán $($toRelease.Count) sản phẩm trong lần chạy này"

# ================================================================================================ 9. sales policies + payment method
Step 'Chính sách bán hàng và phương thức thanh toán GIẢ LẬP'
function Set-DemoApproved([string] $Kind, [string] $ListPath, [string] $CodeField, [string] $Code, [hashtable] $Body, [string] $WfType) {
    $items = Get-DemoItems (Invoke-DemoApi $A GET "$ListPath`?projectId=$prjId")
    $x = $items | Where-Object { $_.$CodeField -eq $Code -and $_.status -in 'DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'ACTIVE' } |
        Sort-Object { [long]$_.id } -Descending | Select-Object -First 1
    if (-not $x) { $x = Invoke-DemoApi $A POST $ListPath $Body }
    if ($x.status -eq 'DRAFT') { $x = Invoke-DemoApi $A POST "$ListPath/$($x.id)/submit" @{ rowVersion = $x.rowVersion } }
    if ($x.status -eq 'PENDING_APPROVAL') { Confirm-DemoTask $WfType ([long]$x.id) @($C1, $C2) "Duyệt $Kind giả lập (demo)" }
    Ok "$Kind $Code"
    [long]$x.id
}
[void](Set-DemoApproved 'chính sách' '/api/v1/prop/sales-policies' 'policyCode' 'NS-CK-MOBAN' @{ projectId = $prjId; policyCode = 'NS-CK-MOBAN'
        policyName = "$Sim Chiết khấu mở bán 1%"; policyType = 'DISCOUNT'; effectiveFrom = $Today; priority = 10; stackable = $true; condition = @{ v = 1 }
        calculation = @{ v = 1; effect = 'PRICE_REDUCTION'; type = 'PCT_OF_BASE'; base = 'LIST_PRICE_EX_VAT'; pct = 1 }; description = $SimNote } 'SALES_POLICY')
[void](Set-DemoApproved 'chính sách' '/api/v1/prop/sales-policies' 'policyCode' 'NS-QUA-TANG' @{ projectId = $prjId; policyCode = 'NS-QUA-TANG'
        policyName = "$Sim Tặng gói nội thất 50 triệu"; policyType = 'GIFT'; effectiveFrom = $Today; priority = 20; stackable = $true; condition = @{ v = 1 }
        calculation = @{ v = 1; effect = 'NON_PRICE_BENEFIT'; type = 'FIXED_AMOUNT'; amount = 50000000; benefit = @{ kind = 'GIFT'; description = "$Sim Gói nội thất" } }
        description = $SimNote } 'SALES_POLICY')
function New-DemoPlanLine([int] $Seq, [string] $Name, [string] $Trigger, [string] $Basis, $Pct, $Days, [string] $Component = 'PRINCIPAL') {
    $l = @{ seqNo = $Seq; lineName = $Name; triggerType = $Trigger; basisType = $Basis; component = $Component }
    if ($null -ne $Pct) { $l.pct = $Pct }
    if ($null -ne $Days) { $l.daysOffset = $Days }
    $l
}
$planId = Set-DemoApproved 'phương thức thanh toán' '/api/v1/prop/payment-plan-templates' 'planCode' 'NS-TIEU-CHUAN' @{ projectId = $prjId; planCode = 'NS-TIEU-CHUAN'
    planName = "$Sim Thanh toán theo tiến độ (7 đợt)"; planType = 'STANDARD'; effectiveFrom = $Today; description = $SimNote; lines = @(
        (New-DemoPlanLine 1 'Đợt 1 – ký HĐMB (trừ tiền cọc)' 'ON_SIGNING' 'PCT_OF_PRICE_EX_VAT' 25 $null),
        (New-DemoPlanLine 2 'Đợt 2 – 90 ngày sau ký' 'DAYS_AFTER_SIGNING' 'PCT_OF_PRICE_EX_VAT' 10 90),
        (New-DemoPlanLine 3 'Đợt 3 – 180 ngày sau ký' 'DAYS_AFTER_SIGNING' 'PCT_OF_PRICE_EX_VAT' 10 180),
        (New-DemoPlanLine 4 'Đợt 4 – 270 ngày sau ký' 'DAYS_AFTER_SIGNING' 'PCT_OF_PRICE_EX_VAT' 10 270),
        (New-DemoPlanLine 5 'Đợt 5 – 360 ngày sau ký' 'DAYS_AFTER_SIGNING' 'PCT_OF_PRICE_EX_VAT' 10 360),
        (New-DemoPlanLine 6 'Đợt 6 – bàn giao căn hộ' 'ON_HANDOVER' 'REMAINDER' $null $null),
        (New-DemoPlanLine 7 'Đợt 7 – nhận Giấy chứng nhận' 'ON_CERTIFICATE' 'PCT_OF_PRICE_EX_VAT' 5 $null),
        (New-DemoPlanLine 8 'Kinh phí bảo trì 2% – khi bàn giao' 'ON_HANDOVER' 'MAINTENANCE_FEE' $null $null 'MAINTENANCE_FEE')) } 'PAYMENT_PLAN_TEMPLATE'

# ================================================================================================ 10. signing authority + SPA merge template
Step 'Ủy quyền ký HĐMB và mẫu "Hợp đồng mua bán căn hộ chung cư" (mẫu tham khảo – cần pháp chế rà soát)'
$signer = $C1
$auths = @(Invoke-DemoApi $A GET "/api/v1/core/signing-authorities?userId=$($signer.Id)") | Where-Object { $_.status -in 'ACTIVE', 'PENDING_APPROVAL' -and $_.documentScope -eq 'SALE_CONTRACT' }
$auth = $auths | Select-Object -First 1
if (-not $auth) {
    $authDoc = Send-DemoDocument $A "$Sim Giấy ủy quyền ký HĐMB – New Star" 'LEGAL' @('GIAY UY QUYEN GIA LAP - KHONG CO GIA TRI PHAP LY',
        "Nguoi duoc uy quyen ky HDMB (demo): $($signer.Name)") 'gia-lap-uy-quyen-ky.pdf'
    $auth = Invoke-DemoApi $A POST '/api/v1/core/signing-authorities' @{ legalEntityId = $leId; userId = $signer.Id; documentScope = 'SALE_CONTRACT'
        maxAmount = 20000000000; authorizationDocNo = 'UQ-GIA-LAP-01/2026'; documentId = $authDoc; validFrom = $Today }
}
if ($auth.status -eq 'PENDING_APPROVAL') { [void](Invoke-DemoApi $C2 POST "/api/v1/core/signing-authorities/$($auth.id)/approve") }
Ok "Ủy quyền ký HĐMB: $($signer.Name) (lập: admin, duyệt: $($C2.Name))"

$tplCode = 'NS-HDMB-CH'
$tplFile = Join-Path $here 'demo\mau-hdmb-can-ho-chung-cu.docx'
if (-not (Test-Path $tplFile)) { throw "Thiếu mẫu $tplFile (có trong gói phát hành: deploy\demo\)." }
$tpls = Get-DemoItems (Invoke-DemoApi $A GET '/api/v1/ctr/templates?documentType=SALE_CONTRACT&pageSize=200')
$tpl = $tpls | Where-Object { $_.templateCode -eq $tplCode -and $_.status -in 'DRAFT', 'PENDING_APPROVAL', 'APPROVED' } | Sort-Object { [int]$_.versionNo } -Descending | Select-Object -First 1
if (-not $tpl) {
    $bytes = [IO.File]::ReadAllBytes($tplFile)
    $mp = New-DemoMultipart @{ legalEntityId = $leId; templateCode = $tplCode; templateName = 'Hợp đồng mua bán căn hộ chung cư (mẫu tham khảo – cần pháp chế rà soát)'
        documentType = 'SALE_CONTRACT'; contractKind = 'SALE_APARTMENT'; projectId = $prjId; effectiveFrom = $Today } 'mau-hdmb-can-ho-chung-cu.docx' $bytes `
        'application/vnd.openxmlformats-officedocument.wordprocessingml.document'
    $tpl = Invoke-DemoApi $A POST '/api/v1/ctr/templates/merge' -Content $mp
}
if ($tpl.status -eq 'DRAFT') { $tpl = Invoke-DemoApi $A POST "/api/v1/ctr/templates/$($tpl.id)/submit" @{ rowVersion = $tpl.rowVersion } }
if ($tpl.status -eq 'PENDING_APPROVAL') {
    $wfType = if ($tpl.documentType) { 'DOC_TEMPLATE' } else { 'CONTRACT_TEMPLATE' }
    Confirm-DemoTask $wfType ([long]$tpl.id) @($C1, $C2) 'Duyệt mẫu HĐMB tham khảo cho DEMO – pháp chế CĐT phải rà soát trước khi dùng thật'
}
$tpl = Invoke-DemoApi $A GET "/api/v1/ctr/templates/$($tpl.id)"
$tplId = [long]$tpl.id
Ok "Mẫu $tplCode v$($tpl.versionNo) – $($tpl.status) (người tải: admin, duyệt: người khác)"

if ($SkipDeals) { Warn 'Bỏ qua phần giao dịch (-SkipDeals).'; return }

# ================================================================================================ 11. simulated customers and leads
Step 'Lead và khách hàng GIẢ LẬP (tên "[GIẢ LẬP] …", e-mail @example.test, điện thoại 0900 000 xxx)'
$family = 'Nguyễn', 'Trần', 'Lê', 'Phạm', 'Hoàng', 'Huỳnh', 'Phan', 'Vũ', 'Võ', 'Đặng', 'Bùi', 'Đỗ', 'Hồ', 'Ngô', 'Dương', 'Lý'
$middle = 'Văn', 'Thị', 'Minh', 'Ngọc', 'Quốc', 'Thanh', 'Hoài', 'Gia', 'Đức', 'Thu'
$given = 'An', 'Bình', 'Châu', 'Dũng', 'Giang', 'Hà', 'Hải', 'Khánh', 'Lan', 'Long', 'Mai', 'Nam', 'Nhung', 'Phúc', 'Quân', 'Sơn', 'Thảo', 'Trang', 'Tuấn', 'Vy'
$sources = @(Invoke-DemoApi $A GET '/api/v1/core/catalogues/CRM_LEAD_SOURCE/items') | Where-Object { $_.isActive -ne $false } | ForEach-Object { $_.code }
if (-not $sources) { $sources = @('WEBSITE') }
$lost = @(Invoke-DemoApi $A GET '/api/v1/core/catalogues/CRM_LOST_REASON/items') | Where-Object { $_.isActive -ne $false } | ForEach-Object { $_.code }
$consent = @(@{ purposeCode = 'CONTRACT'; policyVersion = 'DEMO-2026'; granted = $true; channel = 'PAPER' },
    @{ purposeCode = 'MARKETING'; policyVersion = 'DEMO-2026'; granted = $true; channel = 'PAPER' })
function Get-DemoPerson([int] $k) {
    $name = "$Sim $($family[$k % $family.Count]) $($middle[($k * 3) % $middle.Count]) $($given[($k * 7) % $given.Count])"
    [pscustomobject]@{ k = $k; name = $name; phone = ('0900000{0:D3}' -f $k); email = ('demo.kh{0:D3}@example.test' -f $k)
        idNo = ('0799900{0:D5}' -f $k); dob = ('{0}-{1:D2}-{2:D2}' -f (1970 + ($k * 7) % 30), (1 + $k % 12), (1 + ($k * 5) % 28)); gender = $(if ($middle[($k * 3) % $middle.Count] -eq 'Thị') { 'F' } else { 'M' }) }
}
$leadTotal = 48
$customers = @{}
for ($k = 1; $k -le $leadTotal; $k++) {
    $p = Get-DemoPerson $k
    $lead = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/crm/leads?phone=$($p.phone)&pageSize=5") | Select-Object -First 1
    if (-not $lead) {
        $lead = Invoke-DemoApi $A POST '/api/v1/crm/leads' @{ projectId = $prjId; fullName = $p.name; phone = $p.phone; email = $p.email
            sourceChannel = $sources[$k % $sources.Count]; note = $SimNote; externalSource = 'DEMO_NEWSTAR'; externalRef = ('NS-L{0:D3}' -f $k)
            interest = @{ bedrooms = @(1, 2, 2, 3)[$k % 4] } }
    }
    $lead = Invoke-DemoApi $A GET "/api/v1/crm/leads/$($lead.id)"
    # 1–30 become customers (deals below), 31–38 qualified, 39–42 contacting, 43–44 lost, 45–48 new
    if ($k -le 42 -and $lead.status -eq 'NEW') {
        [void](Invoke-DemoApi $A POST '/api/v1/crm/activities' @{ leadId = $lead.id; activityType = 'CALL'; subject = "$Sim Gọi tư vấn lần đầu – quan tâm New Star"; done = $true })
        $lead = Invoke-DemoApi $A GET "/api/v1/crm/leads/$($lead.id)"
    }
    if ($k -ge 43 -and $k -le 44 -and $lead.status -notin 'LOST', 'CONVERTED' -and $lost) {
        if ($lead.status -eq 'NEW') {
            [void](Invoke-DemoApi $A POST '/api/v1/crm/activities' @{ leadId = $lead.id; activityType = 'CALL'; subject = "$Sim Gọi tư vấn – khách chưa có nhu cầu"; done = $true })
            $lead = Invoke-DemoApi $A GET "/api/v1/crm/leads/$($lead.id)"
        }
        [void](Invoke-DemoApi $A POST "/api/v1/crm/leads/$($lead.id)/close-lost" @{ lostReasonCode = $lost[0]; reason = $SimNote; rowVersion = $lead.rowVersion })
        continue
    }
    if ($k -le 38 -and $lead.status -eq 'CONTACTING') {
        $lead = Invoke-DemoApi $A POST "/api/v1/crm/leads/$($lead.id)/status" @{ status = 'QUALIFIED'; rowVersion = $lead.rowVersion }
    }
    if ($k -le 30) {
        if ($lead.status -ne 'CONVERTED') {
            $lead = Invoke-DemoApi $A GET "/api/v1/crm/leads/$($lead.id)"
            [void](Invoke-DemoApi $A POST "/api/v1/crm/leads/$($lead.id)/convert" @{ createOpportunity = $false; rowVersion = $lead.rowVersion; customer = @{
                    customerType = 'INDIVIDUAL'; fullName = $p.name; dateOfBirth = $p.dob; gender = $p.gender; nationalityCode = 'VN'; sourceChannel = $sources[$k % $sources.Count]
                    identities = @(@{ idType = 'CCCD'; idNumber = $p.idNo; issuedDate = '2021-07-01'; issuedPlace = "$Sim Cục CS QLHC về TTXH"; isPrimary = $true })
                    contactPoints = @(@{ channel = 'PHONE'; value = $p.phone; isPrimary = $true }, @{ channel = 'EMAIL'; value = $p.email },
                        @{ channel = 'ADDRESS'; value = "$Sim Số $k đường Demo, phường Dĩ An, TP. Hồ Chí Minh"; addressType = 'PERMANENT' })
                    consents = $consent; confirmNotDuplicate = $true } })
        }
        $cust = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/crm/customers?phone=$($p.phone)&pageSize=5") | Select-Object -First 1
        if (-not $cust) { throw "Không tìm thấy khách hàng vừa chuyển đổi từ lead $($p.phone)." }
        $customers[$k] = [long]$cust.id
    }
}
Ok "$leadTotal lead giả lập; $($customers.Count) khách hàng (chuyển đổi từ lead)"

# ================================================================================================ 12. deals through the real flow
Step 'Giao dịch chạy thử qua quy trình thật (giữ chỗ ≠ đặt cọc ≠ hợp đồng ≠ doanh thu)'
# target: HOLD | RELEASED | BOOKED | CANCELLED | DEPOSITED | CTR_DRAFT | CTR_APPROVED | SIGNED | SIGNED_PAID
$scenarios = @(
    @('A-12.03', 1, 'SIGNED_PAID'), @('A-15.01', 2, 'SIGNED_PAID'), @('A-20.07', 3, 'SIGNED_PAID'), @('B-08.06', 4, 'SIGNED_PAID'),
    @('B-18.10', 5, 'SIGNED'), @('A-29.11', 6, 'SIGNED'), @('B-25.12', 7, 'CTR_APPROVED'), @('A-09.04', 8, 'CTR_DRAFT'),
    @('A-05.02', 9, 'DEPOSITED'), @('B-11.05', 10, 'DEPOSITED'), @('B-27.01', 11, 'DEPOSITED'), @('A-22.09', 12, 'DEPOSITED'),
    @('A-07.08', 13, 'BOOKED'), @('B-14.03', 14, 'BOOKED'), @('A-01.02', 15, 'BOOKED'),
    @('A-16.11', 16, 'CANCELLED'), @('B-06.04', 17, 'CANCELLED'),
    @('A-10.05', 18, 'HOLD'), @('B-21.08', 19, 'HOLD'), @('C-12.02', 20, 'HOLD'), @('C-18.06', 21, 'HOLD'), @('C-03.07', 22, 'HOLD'),
    @('A-24.06', 23, 'RELEASED'), @('C-09.10', 24, 'RELEASED'))
$rank = @{ HOLD = 1; RELEASED = 1; BOOKED = 2; CANCELLED = 2; DEPOSITED = 3; CTR_DRAFT = 4; CTR_APPROVED = 5; SIGNED = 6; SIGNED_PAID = 7 }

function Get-DemoTx([long] $PropertyId) {
    Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/sal/transactions?propertyId=$PropertyId&pageSize=20") | Sort-Object { [long]$_.id } -Descending | Select-Object -First 1
}
function Get-DemoContract([long] $TxId) {
    Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/ctr/contracts?transactionId=$TxId&pageSize=20") | Where-Object { $_.status -ne 'CANCELLED' } |
        Sort-Object { [long]$_.id } -Descending | Select-Object -First 1
}
function Receive-DemoMoney([long] $TxId, [decimal] $Amount, [string] $Ref, [string] $Text) {
    $r = Invoke-DemoApi $A POST '/api/v1/pay/receipts' @{ transactionId = $TxId; receiptChannel = 'BANK_TRANSFER'; receivedDate = $Today; amount = $Amount
        bankReference = $Ref; description = "$Sim $Text" }
    [void](Invoke-DemoApi $C1 POST "/api/v1/pay/receipts/$($r.id)/confirm")
}
$generated = @()
$sn = 0
foreach ($sc in $scenarios) {
    $sn++
    $code = $sc[0]; $custId = $customers[[int]$sc[1]]; $target = $sc[2]
    $prop = $existing[$code]
    if (-not $prop) { Warn "Không có căn $code – bỏ qua"; continue }
    $pid_ = [long]$prop.id
    $tx = Get-DemoTx $pid_
    if ($tx -and -not $tx.isActive -and $target -in 'CANCELLED', 'RELEASED') { Write-Host "    $code → $target (đã có)"; continue }
    if ($tx -and -not $tx.isActive) { $tx = $null }
    if (-not $tx) {
        $h = Invoke-DemoApi $A POST '/api/v1/sal/holds' @{ propertyId = $pid_; customerId = $custId; salesChannel = 'DIRECT'; note = "$Sim Giữ chỗ demo" }
        $tx = Invoke-DemoApi $A GET "/api/v1/sal/transactions/$($h.transactionId)"
    }
    $txId = [long]$tx.id
    if ($target -eq 'RELEASED') {
        $tx = Invoke-DemoApi $A GET "/api/v1/sal/transactions/$txId"
        $hold = @($tx.holds) | Select-Object -Last 1
        $hd = Invoke-DemoApi $A GET "/api/v1/sal/holds/$($hold.id)"
        if ($hd.status -eq 'ACTIVE') { [void](Invoke-DemoApi $A POST "/api/v1/sal/holds/$($hold.id)/release" @{ rowVersion = $hd.rowVersion; reason = "$Sim Khách đổi ý, trả chỗ" }) }
        Write-Host "    $code → giữ chỗ rồi trả chỗ"; continue
    }
    if ($rank[$target] -ge 2 -and $tx.status -eq 'HOLD') {
        $q = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/sal/quotations?transactionId=$txId&pageSize=20") | Where-Object { $_.status -in 'DRAFT', 'ISSUED', 'ACCEPTED' } |
            Sort-Object { [long]$_.id } -Descending | Select-Object -First 1
        if (-not $q) { $q = Invoke-DemoApi $A POST '/api/v1/sal/quotations' @{ propertyId = $pid_; paymentPlanTemplateId = $planId; customerId = $custId; transactionId = $txId } }
        $q = Invoke-DemoApi $A GET "/api/v1/sal/quotations/$($q.id)"
        if ($q.status -eq 'DRAFT') { $q = Invoke-DemoApi $A POST "/api/v1/sal/quotations/$($q.id)/issue" @{ rowVersion = $q.rowVersion } }
        if ($q.status -eq 'ISSUED') { $q = Invoke-DemoApi $A POST "/api/v1/sal/quotations/$($q.id)/accept" @{ rowVersion = $q.rowVersion; acceptanceChannel = 'IN_PERSON' } }
        $deps = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/sal/deposits?transactionId=$txId")
        if (-not ($deps | Where-Object { $_.status -ne 'CANCELLED' })) {
            [void](Invoke-DemoApi $A POST '/api/v1/sal/deposits' @{ transactionId = $txId; amount = 100000000; dueDate = (Get-DemoDay 5); signContractBy = (Get-DemoDay 28)
                    note = "$Sim Tiền cọc 100 triệu (≤ 5% giá bán)" })
        }
        $tx = Invoke-DemoApi $A GET "/api/v1/sal/transactions/$txId"
    }
    if ($target -eq 'CANCELLED' -and $tx.isActive) {
        $cx = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/sal/cancellations?transactionId=$txId") | Where-Object { $_.status -in 'DRAFT', 'PENDING_APPROVAL' } | Select-Object -First 1
        if (-not $cx) { $cx = Invoke-DemoApi $A POST '/api/v1/sal/cancellations' @{ transactionId = $txId; cancelType = 'CUSTOMER_REQUEST'; reason = "$Sim Khách không thu xếp được tài chính, chưa nộp cọc" } }
        if ($cx.status -eq 'DRAFT') { $cx = Invoke-DemoApi $A POST "/api/v1/sal/cancellations/$($cx.id)/submit" @{ rowVersion = $cx.rowVersion } }
        if ($cx.status -eq 'PENDING_APPROVAL') { Confirm-DemoTask 'TRANSACTION_CANCEL' ([long]$cx.id) @($C1, $C2) 'Duyệt hủy giao dịch (demo)' }
        Write-Host "    $code → hủy giao dịch (đề nghị hủy được người khác duyệt)"; continue
    }
    if ($rank[$target] -ge 3 -and $tx.status -eq 'BOOKED') {
        $dep = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/sal/deposits?transactionId=$txId") | Where-Object { $_.status -eq 'PENDING_PAYMENT' } | Select-Object -First 1
        $pending = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/pay/receipts?transactionId=$txId") | Where-Object { $_.status -eq 'PENDING' }
        foreach ($pr in $pending) { [void](Invoke-DemoApi $C1 POST "/api/v1/pay/receipts/$($pr.id)/confirm") }
        if ($dep -and -not $pending) { Receive-DemoMoney $txId ([decimal]$dep.amount - [decimal]$dep.paidAmount) ('GL-COC-{0:D3}' -f $sn) "Nộp tiền cọc căn $code" }
        $tx = Invoke-DemoApi $A GET "/api/v1/sal/transactions/$txId"
    }
    if ($rank[$target] -ge 4 -and $tx.status -in 'DEPOSITED', 'CONTRACT_DRAFTING') {
        $c = Get-DemoContract $txId
        if (-not $c) {
            $c = Invoke-DemoApi $A POST '/api/v1/ctr/contracts' @{ transactionId = $txId; templateId = $tplId; documentId = [long]$tpl.documentId; signerUserId = $signer.Id
                expectedSignDate = $Today; changeNote = 'Khởi tạo từ mẫu NS-HDMB-CH – bản trộn dữ liệu là phiên bản 2' }
        }
        $c = Invoke-DemoApi $A GET "/api/v1/ctr/contracts/$($c.id)"
        if ($c.status -eq 'DRAFT' -and [int]$c.currentVersionNo -lt 2) {
            $g = Invoke-DemoApi $A POST '/api/v1/ctr/documents/generate' @{ documentType = 'SALE_CONTRACT'; recordId = $c.id; templateId = $tplId }
            $c = Invoke-DemoApi $A POST "/api/v1/ctr/contracts/$($c.id)/versions" @{ rowVersion = $c.rowVersion; documentId = $g.documentId
                changeNote = 'Dự thảo trộn dữ liệu từ mẫu (hệ thống sinh)' }
        }
        if ($rank[$target] -ge 5) {
            if ($c.status -eq 'DRAFT') { $c = Invoke-DemoApi $A POST "/api/v1/ctr/contracts/$($c.id)/checks/run" @{ rowVersion = $c.rowVersion; submitForReview = $true } }
            if ($c.status -eq 'LEGAL_REVIEW') {
                $c = Invoke-DemoApi $C1 POST "/api/v1/ctr/contracts/$($c.id)/legal-review" @{ rowVersion = $c.rowVersion; decision = 'APPROVE'
                    note = "$Sim Đã đối chiếu: giấy tờ tùy thân khách là dữ liệu giả lập, chưa xác minh bản gốc (cảnh báo PARTY_MATCH chấp nhận cho demo)." }
            }
            if ($c.status -eq 'PENDING_APPROVAL') {
                Confirm-DemoTask 'SALE_CONTRACT' ([long]$c.id) @($C2) 'Duyệt ký HĐMB (demo)'
                $c = Invoke-DemoApi $A GET "/api/v1/ctr/contracts/$($c.id)"
            }
        }
        if ($rank[$target] -ge 6) {
            if ($c.status -eq 'APPROVED' -and -not $c.signedDocumentId) {
                $scan = Send-DemoDocument $A "$Sim Bản scan HĐMB đã ký $($c.contractNo)" 'CONTRACT' @('BAN SCAN GIA LAP - HOP DONG DA KY (DEMO)',
                    "Hop dong: $($c.contractNo) - can $code", 'Khong co gia tri phap ly.') "gia-lap-hdmb-da-ky-$code.pdf"
                $c = Invoke-DemoApi $A POST "/api/v1/ctr/contracts/$($c.id)/record-signed" @{ rowVersion = $c.rowVersion; signedDate = $Today; signedDocumentId = $scan }
            }
            if ($c.status -eq 'APPROVED' -and $c.signedDocumentId) { $c = Invoke-DemoApi $C1 POST "/api/v1/ctr/contracts/$($c.id)/verify-signed" @{ rowVersion = $c.rowVersion } }
        }
        $tx = Invoke-DemoApi $A GET "/api/v1/sal/transactions/$txId"
    }
    if ($target -eq 'SIGNED_PAID' -and $tx.status -eq 'CONTRACT_SIGNED') {
        $sch = @(Invoke-DemoApi $A GET "/api/v1/col/schedules?transactionId=$txId") | Where-Object { $_.isCurrent } | Select-Object -First 1
        $due = @($sch.installments) | Where-Object { $_.triggerType -eq 'ON_SIGNING' -and $_.status -in 'DUE', 'PARTIALLY_PAID', 'PENDING', 'OVERDUE' } | Select-Object -First 1
        $pending = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/pay/receipts?transactionId=$txId") | Where-Object { $_.status -eq 'PENDING' }
        foreach ($pr in $pending) { [void](Invoke-DemoApi $C1 POST "/api/v1/pay/receipts/$($pr.id)/confirm") }
        if ($due -and -not $pending) { Receive-DemoMoney $txId ([decimal]$due.amountDue - [decimal]$due.amountPaid) ('GL-HD-{0:D3}' -f $sn) "Thanh toán đợt 1 HĐMB căn $code" }
    }
    $c = if ($rank[$target] -ge 4) { Get-DemoContract $txId } else { $null }
    $txNow = Invoke-DemoApi $A GET "/api/v1/sal/transactions/$txId"
    Write-Host ("    {0,-8} {1,-13} → giao dịch {2}{3}" -f $code, $target, $txNow.status, $(if ($c) { ", HĐ $($c.contractNo) $($c.status)" } else { '' }))
}

# ================================================================================================ 13. print the SPA of signed contracts
Step "In HĐMB từ mẫu (bản .docx) → $OutputDir"
New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
$signed = Get-DemoItems (Invoke-DemoApi $A GET '/api/v1/ctr/contracts?status=SIGNED&pageSize=50')
foreach ($c in ($signed | Sort-Object { [long]$_.id } | Select-Object -First 3)) {
    $file = Join-Path $OutputDir "HDMB_$($c.contractNo)_da-ky_demo.docx"
    if (Test-Path $file) { Write-Host "    $file (đã có)"; continue }
    $g = Invoke-DemoApi $A POST '/api/v1/ctr/documents/generate' @{ documentType = 'SALE_CONTRACT'; recordId = $c.id; templateId = $tplId }
    $link = Invoke-DemoApi $A GET "/api/v1/doc/documents/$($g.documentId)/download-url"
    $url = [string]$link.url
    if ($url -notmatch '^https?://') { $url = "$BaseUrl$url" }
    $resp = $http.GetAsync($url).GetAwaiter().GetResult()
    if (-not $resp.IsSuccessStatusCode) { throw "Tải $($g.fileName) thất bại: $([int]$resp.StatusCode)" }
    [IO.File]::WriteAllBytes($file, $resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult())
    $generated += $file
    Ok "$file"
}

# ================================================================================================ 14. summary
Step 'Tổng hợp (đọc lại qua API)'
$units = Get-DemoProjectUnits
Write-Host ("    Sản phẩm: {0} – theo loại: {1}" -f $units.Count, (($units | Group-Object propertyTypeCode | Sort-Object Name | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', '))
Write-Host ("    Theo block: {0}" -f (($units | Group-Object { ([string]$_.propertyCode).Substring(0, 1) } | Sort-Object Name | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', '))
Write-Host ("    Trạng thái bán: {0}" -f (($units | Group-Object { $_.statuses.sales } | Sort-Object Name | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', '))
$txs = Get-DemoItems (Invoke-DemoApi $A GET "/api/v1/sal/transactions?projectId=$prjId&pageSize=200")
Write-Host ("    Giao dịch: {0} – {1}" -f $txs.Count, (($txs | Group-Object status | Sort-Object Name | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', '))
$ctrs = Get-DemoItems (Invoke-DemoApi $A GET '/api/v1/ctr/contracts?pageSize=200')
Write-Host ("    Hợp đồng: {0} – {1}" -f $ctrs.Count, (($ctrs | Group-Object status | Sort-Object Name | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', '))
$rcs = Get-DemoItems (Invoke-DemoApi $A GET '/api/v1/pay/receipts?pageSize=200')
Write-Host ("    Phiếu thu: {0} – {1}" -f $rcs.Count, (($rcs | Group-Object status | Sort-Object Name | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', '))
Ok 'Xong. Dữ liệu demo gắn nhãn [GIẢ LẬP]; dữ kiện dự án: canhonewstar.com (chưa xác minh). Câu hỏi nghiệp vụ mở: BQ-284…BQ-292 (docs/architecture/BUSINESS_QUESTIONS.md).'
