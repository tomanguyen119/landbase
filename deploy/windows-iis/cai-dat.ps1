<#
.SYNOPSIS
  LandCore – cài hoặc nâng cấp bằng MỘT lệnh trên Windows Server + IIS + SQL Server (bản đơn giản, ví dụ máy demo).
.DESCRIPTION
  Đặt cạnh landcore-<phiên bản>.zip (+ .zip.sha256) – gói landcore-iis-<phiên bản>.zip đã sắp sẵn như vậy. Chạy bằng Windows PowerShell 5.1,
  quyền Administrator:

      powershell -ExecutionPolicy Bypass -File .\cai-dat.ps1 -SqlInstance "."

  Lần đầu, script làm lần lượt các bước của HUONG-DAN-CAI-DAT-WS2016-SQL2014.md, dùng lại đúng các script của bộ cài (không có đường tắt):
   1. Kiểm tra gói (SHA-256), giải nén bộ cài vào C:\LandCore\kit\<phiên bản>.
   2. Vai trò IIS; tải và cài .NET 8 Hosting Bundle và IIS URL Rewrite 2.1 nếu thiếu (nguồn Microsoft); mở tường lửa 80/443.
   3. Tạo landcore.settings.psd1 (tên miền, ổ dữ liệu D:\ nếu có, nếu không thì C:\) – không chứa bí mật. Auth__DefaultTenantCode = -TenantCode:
      một tên miền = một công ty, màn hình đăng nhập không hỏi mã doanh nghiệp (ADR-128).
   4. install-iis.ps1: site, application pool, dịch vụ Worker, thư mục + ACL.
   5. SQL Server: bật Mixed Mode nếu đang tắt (khởi động lại dịch vụ SQL), tạo CSDL và 3 login riêng (database\security\create-logins.sql)
      với mật khẩu ngẫu nhiên. Mật khẩu chỉ ghi vào tệp bí mật có ACL (api.json / worker.json) và migration.secret (DPAPI), không in ra.
   6. set-secrets.ps1 -Generate: khóa ký JWT, khóa ký link tài liệu, khóa PII – bản sao lưu ra Desktop (cất vào két rồi xóa tệp).
   7. deploy.ps1: migration + chuyển site sang bản mới + kiểm tra sức khỏe (nâng cấp: sao lưu CSDL trước khi migrate).
   8. bootstrap-tenant.ps1: công ty + quản trị viên đầu tiên, mật khẩu tạm ngẫu nhiên (hiện MỘT lần, bắt buộc đổi khi đăng nhập).
   9. HTTPS: dùng chứng chỉ có sẵn cho tên miền, nếu không có thì xin chứng chỉ Let's Encrypt bằng win-acme (tự gia hạn).
  Chạy lại với gói mới = nâng cấp: giữ cấu hình, bí mật và dữ liệu; chỉ deploy bản mới (có sao lưu CSDL trước).
.PARAMETER SqlInstance
  Instance SQL Server: "." hoặc "localhost" (mặc định cùng máy), ".\SQLEXPRESS", hoặc "TENMAY\INSTANCE". Tài khoản Windows đang chạy
  script phải là sysadmin của SQL Server.
.PARAMETER Email
  E-mail của quản trị viên đầu tiên và để Let's Encrypt gửi nhắc hết hạn chứng chỉ. Bỏ trống: script hỏi khi cần.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\cai-dat.ps1 -SqlInstance "."
  powershell -ExecutionPolicy Bypass -File .\cai-dat.ps1 -SqlInstance "." -HostName demo.landcore.vn -Email it@landcore.vn
#>
[CmdletBinding()]
param(
    [string] $SqlInstance = '.',
    [ValidatePattern('^(?=.{1,253}$)([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}$')] [string] $HostName = 'demo.landcore.vn',
    [string] $Email,
    [string] $DataRoot,
    [ValidatePattern('^[A-Za-z0-9_-]{2,30}$')] [string] $TenantCode = 'LANDCORE',
    [string] $TenantName = 'LandCore Demo',
    [ValidatePattern('^[A-Za-z0-9._-]{3,64}$')] [string] $AdminUserName = 'admin',
    [string] $AdminFullName = 'Quản trị hệ thống',
    [string] $CertThumbprint,
    [switch] $SkipHttps,
    [switch] $NoDownload
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
$id = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if ($PSVersionTable.PSEdition -ne 'Desktop') { throw 'Chạy bằng Windows PowerShell 5.1 (powershell.exe), không phải PowerShell 7.' }
if (-not $id.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Mở PowerShell bằng "Run as Administrator" rồi chạy lại.' }
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
function Step([string] $t) { Write-Host ''; Write-Host "==> $t" -ForegroundColor Cyan }
function Ok([string] $t) { Write-Host "    OK  $t" -ForegroundColor Green }
function Warn([string] $t) { Write-Host "    !!  $t" -ForegroundColor Yellow }
function New-Password([int] $Length = 24) {
    # letters + digits only (safe in connection strings and sqlcmd), with every class SQL's CHECK_POLICY and LandCore's policy ask for
    $chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789'.ToCharArray()
    $b = New-Object byte[] $Length
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($b) } finally { $rng.Dispose() }
    'Lc_' + (-join ($b | ForEach-Object { $chars[$_ % $chars.Length] })) + '7x'
}
function ConvertTo-Secure([string] $Plain) {
    $ss = New-Object Security.SecureString
    foreach ($ch in $Plain.ToCharArray()) { $ss.AppendChar($ch) }
    $ss.MakeReadOnly(); $ss
}
function Get-Download([string] $Url, [string] $File) {
    if ($NoDownload) { throw "Thiếu thành phần và đang chạy với -NoDownload: tải $Url rồi cài thủ công." }
    Write-Host "    tải $Url"
    Invoke-WebRequest -Uri $Url -OutFile $File -UseBasicParsing
    $sig = Get-AuthenticodeSignature $File
    if ($File -like '*.exe' -or $File -like '*.msi') {
        if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') { throw "Chữ ký số của $File không phải của Microsoft – dừng." }
    }
}

# ------------------------------------------------------------------------------------------------ 1. package
Step 'Kiểm tra gói'
$zip = Get-ChildItem $here -Filter 'landcore-*.zip' -File | Where-Object { $_.Name -notlike 'landcore-iis-*' } | Sort-Object LastWriteTime | Select-Object -Last 1
if (-not $zip) { throw "Không thấy landcore-<phiên bản>.zip cạnh $($MyInvocation.MyCommand.Name)." }
Get-ChildItem $here -File | Unblock-File
$version = $zip.BaseName -replace '^landcore-', ''
$shaFile = "$($zip.FullName).sha256"
if (Test-Path $shaFile) {
    $expected = ((Get-Content $shaFile -Raw).Trim() -split '\s+')[0]
    if ((Get-FileHash $zip.FullName -Algorithm SHA256).Hash -ne $expected.ToUpperInvariant()) { throw "SHA-256 của $($zip.Name) không khớp – tải lại gói." }
    Ok "SHA-256 khớp ($($zip.Name))"
} else { Warn "Không có $($zip.Name).sha256 – bỏ qua kiểm tra toàn vẹn" }
$kit = "C:\LandCore\kit\$version"
if (-not (Test-Path (Join-Path $kit 'deploy\deploy.ps1'))) {
    if (Test-Path $kit) { Remove-Item $kit -Recurse -Force }
    New-Item -ItemType Directory -Path $kit -Force | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [IO.Compression.ZipFile]::OpenRead($zip.FullName)
    try {
        foreach ($e in $z.Entries) {
            $name = $e.FullName -replace '/', '\'
            if ($name -notmatch '^(deploy|database)\\' -or $name.EndsWith('\')) { continue }
            $dest = Join-Path $kit $name
            New-Item -ItemType Directory -Path (Split-Path -Parent $dest) -Force | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $dest, $true)
        }
    } finally { $z.Dispose() }
    Get-ChildItem $kit -Recurse -File | Unblock-File
}
$deployDir = Join-Path $kit 'deploy'
Import-Module (Join-Path $deployDir 'LandCore.Iis.psm1') -Force
Ok "Bộ cài $version → $kit"

# ------------------------------------------------------------------------------------------------ 2. Windows prerequisites
Step 'IIS, .NET 8 Hosting Bundle, URL Rewrite, tường lửa'
if (-not (Get-Command Install-WindowsFeature -ErrorAction SilentlyContinue)) { throw 'Cần Windows Server (Install-WindowsFeature).' }
$features = 'Web-Server', 'Web-WebServer', 'Web-Common-Http', 'Web-Static-Content', 'Web-Default-Doc', 'Web-Http-Errors', 'Web-Http-Logging',
            'Web-Request-Monitor', 'Web-Filtering', 'Web-Stat-Compression', 'Web-AppInit', 'Web-Mgmt-Console', 'Web-Scripting-Tools'
$r = Install-WindowsFeature -Name $features
if (-not $r.Success) { throw 'Cài vai trò IIS thất bại.' }
if ("$($r.RestartNeeded)" -eq 'Yes') { Warn 'Windows yêu cầu khởi động lại: khởi động lại máy rồi chạy lại đúng lệnh này.'; exit 3010 }
Ok 'Vai trò IIS'
$tmp = Join-Path $env:TEMP 'landcore-setup'
New-Item -ItemType Directory -Path $tmp -Force | Out-Null
$runtimes = @(); if (Get-Command dotnet -ErrorAction SilentlyContinue) { $runtimes = @(& dotnet --list-runtimes) }
$rt = Get-LcDotnet8Runtime $runtimes
if (-not (Test-Path 'HKLM:\SOFTWARE\Microsoft\IIS Extensions\IIS AspNetCore Module V2') -or -not $rt.AspNetCore -or -not $rt.NetCore) {
    $f = Join-Path $tmp 'dotnet-hosting-8-win.exe'
    Get-Download 'https://aka.ms/dotnet/8.0/dotnet-hosting-win.exe' $f
    $p = Start-Process $f -ArgumentList '/install', '/quiet', '/norestart' -Wait -PassThru
    if ($p.ExitCode -notin 0, 3010) { throw ".NET 8 Hosting Bundle cài lỗi (mã $($p.ExitCode))." }
    & net stop was /y | Out-Null; & net start w3svc | Out-Null
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    Ok '.NET 8 Hosting Bundle đã cài'
} else { Ok ".NET 8 (ASP.NET Core $($rt.AspNetCore))" }
if (-not (Test-Path (Join-Path $env:windir 'System32\inetsrv\rewrite.dll'))) {
    $f = Join-Path $tmp 'rewrite_amd64_en-US.msi'
    Get-Download 'https://download.microsoft.com/download/1/2/8/128E2E22-C1B9-44A4-BE2A-5859ED1D4592/rewrite_amd64_en-US.msi' $f
    $p = Start-Process msiexec.exe -ArgumentList '/i', "`"$f`"", '/quiet', '/norestart' -Wait -PassThru
    if ($p.ExitCode -notin 0, 3010) { throw "URL Rewrite cài lỗi (mã $($p.ExitCode))." }
    Ok 'URL Rewrite 2.1 đã cài'
} else { Ok 'URL Rewrite' }
foreach ($port in 80, 443) {
    $rule = "LandCore HTTP $port"
    if (-not (Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue)) {
        New-NetFirewallRule -DisplayName $rule -Direction Inbound -Protocol TCP -LocalPort $port -Action Allow | Out-Null
    }
}
Ok 'Tường lửa mở 80, 443 (KHÔNG mở 1433 / 8080 ra Internet)'

# ------------------------------------------------------------------------------------------------ 3. settings
Step 'Cấu hình máy chủ (không chứa bí mật)'
$configDir = 'C:\ProgramData\LandCore\config'
$cfg = Join-Path $configDir 'landcore.settings.psd1'
New-Item -ItemType Directory -Path $configDir -Force | Out-Null
$sqlHost = $SqlInstance -replace '^(\.|\(local\))(?=$|\\)', 'localhost'
$sqlMachine = ($sqlHost -split '\\')[0]
$sqlLocal = $sqlMachine -in 'localhost', '127.0.0.1', $env:COMPUTERNAME
$sqlInstanceName = if ($sqlHost -match '\\(.+)$') { $Matches[1] } else { '' }
$sqlService = if (-not $sqlLocal) { '' } elseif ($sqlInstanceName) { "MSSQL`$$sqlInstanceName" } else { 'MSSQLSERVER' }
function Find-Cert {
    Get-ChildItem Cert:\LocalMachine\My | Where-Object {
        $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(7) -and ($_.DnsNameList.Unicode -contains $HostName)
    } | Sort-Object NotAfter | Select-Object -Last 1
}
if (-not $CertThumbprint) { $c = Find-Cert; if ($c) { $CertThumbprint = $c.Thumbprint } }
if (-not (Test-Path $cfg)) {
    if (-not $DataRoot) { $DataRoot = if ((Get-PSDrive -Name D -PSProvider FileSystem -ErrorAction SilentlyContinue) -and (Get-Volume -DriveLetter D -ErrorAction SilentlyContinue).DriveType -eq 'Fixed') { 'D:\LandCoreData' } else { 'C:\LandCoreData' } }
    $text = [IO.File]::ReadAllText((Join-Path $deployDir 'landcore.settings.example.psd1'))
    $text = $text.Replace('erp.example.vn', $HostName).Replace("'D:\SqlBackup\LandBase'", "'$DataRoot\SqlBackup'").Replace("'D:\LandCoreData", "'$DataRoot")
    $text = $text -replace "(?m)(CertThumbprint\s*=\s*)''", "`$1'$CertThumbprint'"
    $text = $text -replace "(?m)(DependsOn\s*=\s*)'MSSQLSERVER'", "`$1'$sqlService'"
    $text = $text -replace "(?m)(SqlInstance\s*=\s*)'localhost'", "`$1'$sqlHost'"
    $text = Merge-LcApiSetting -Text $text -Name 'Auth__DefaultTenantCode' -Value $TenantCode
    [IO.File]::WriteAllText($cfg, $text, (New-Object Text.UTF8Encoding($true)))
    Ok "Tạo $cfg"
} else {
    $text = [IO.File]::ReadAllText($cfg)
    $before = $text
    if ($CertThumbprint) { $text = $text -replace "(?m)(CertThumbprint\s*=\s*)'[^']*'", "`$1'$CertThumbprint'" }
    # ADR-128: máy cài trước bản này chưa có Auth__DefaultTenantCode → thêm (mã công ty của máy này). Đã có thì giữ nguyên giá trị.
    if ($text -notmatch '(?m)^\s*Auth__DefaultTenantCode\s*=') { $text = Merge-LcApiSetting -Text $text -Name 'Auth__DefaultTenantCode' -Value $TenantCode }
    if ($text -ne $before) { [IO.File]::WriteAllText($cfg, $text, (New-Object Text.UTF8Encoding($true))); Ok "Giữ $cfg (cập nhật chứng chỉ / mã doanh nghiệp mặc định)" }
    else { Ok "Giữ $cfg" }
}
$s = Read-LcSettings $cfg
Write-Host "    Tên miền $($s.Site.HostName) · dữ liệu $(Split-Path -Parent $s.Paths.DocumentsRoot) · SQL $sqlHost"
if ($s.ApiEnvironment.Auth__DefaultTenantCode) { Write-Host "    Đăng nhập không cần mã doanh nghiệp (mặc định $($s.ApiEnvironment.Auth__DefaultTenantCode))" }

# ------------------------------------------------------------------------------------------------ 4. IIS site + Worker
Step 'Site IIS, application pool, dịch vụ Worker'
& (Join-Path $deployDir 'install-iis.ps1') -SettingsFile $cfg -SkipFeatures

# ------------------------------------------------------------------------------------------------ 5. SQL Server
Step "SQL Server $sqlHost"
$dbName = $s.Database.Name
try { $conn = New-LcSqlConnection -Instance $sqlHost }
catch { throw "Không kết nối được SQL Server '$sqlHost' bằng tài khoản Windows $env:USERDOMAIN\$env:USERNAME (cần quyền sysadmin): $($_.Exception.Message)" }
try {
    $ver = Invoke-LcSql $conn "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(50))" -As Scalar
    Ok "Phiên bản $ver"
    if ([int](Invoke-LcSql $conn "SELECT CAST(SERVERPROPERTY('IsIntegratedSecurityOnly') AS int)" -As Scalar) -eq 1) {
        if (-not $sqlService) { throw "SQL Server '$sqlHost' chỉ cho đăng nhập Windows. Bật 'SQL Server and Windows Authentication mode' trên máy SQL rồi chạy lại." }
        Warn 'SQL Server đang chỉ cho đăng nhập Windows → bật Mixed Mode và khởi động lại dịch vụ SQL'
        Invoke-LcSql $conn "EXEC xp_instance_regwrite N'HKEY_LOCAL_MACHINE', N'Software\Microsoft\MSSQLServer\MSSQLServer', N'LoginMode', REG_DWORD, 2"
        $conn.Dispose(); $conn = $null
        Restart-Service -Name $sqlService -Force
        foreach ($dep in (Get-Service -Name $sqlService).DependentServices) { if ($dep.StartType -eq 'Automatic') { Start-Service $dep.Name -ErrorAction SilentlyContinue } }
        Start-Sleep -Seconds 5
        $conn = New-LcSqlConnection -Instance $sqlHost
        Ok 'Mixed Mode đã bật'
    }
    $apiFile = Join-Path $configDir 'api.json'; $workerFile = Join-Path $configDir 'worker.json'; $migFile = Join-Path $configDir 'migration.secret'
    $haveSecrets = (Test-Path $migFile) -and (Read-LcSecretsFile $apiFile).Contains('Database:ConnectionString') -and (Read-LcSecretsFile $workerFile).Contains('Database:ConnectionString')
    if (-not $haveSecrets) {
        $pw = @{ Runtime = (New-Password); System = (New-Password); Migrator = (New-Password) }
        $vars = @{ DatabaseName = $dbName; RuntimeLogin = $s.Database.RuntimeUser; RuntimePassword = $pw.Runtime; SystemLogin = $s.Database.SystemUser
                   SystemPassword = $pw.System; MigratorLogin = 'landbase_migrator'; MigratorPassword = $pw.Migrator }
        $sql = [IO.File]::ReadAllText((Join-Path $kit 'database\security\create-logins.sql'))
        foreach ($k in $vars.Keys) { $sql = $sql.Replace("`$($k)", $vars[$k]) }
        foreach ($batch in ($sql -split '(?m)^\s*GO\s*$')) { if ($batch.Trim()) { Invoke-LcSql $conn $batch } }
        foreach ($l in @(@($vars.RuntimeLogin, $pw.Runtime), @($vars.SystemLogin, $pw.System), @($vars.MigratorLogin, $pw.Migrator))) {
            Invoke-LcSql $conn "ALTER LOGIN [$($l[0])] WITH PASSWORD = N'$($l[1])'; ALTER LOGIN [$($l[0])] ENABLE;"   # existing login from an earlier attempt
        }
        $cs = { param($user, $pass) "Server=$sqlHost;Database=$dbName;User Id=$user;Password=$pass;Encrypt=True;TrustServerCertificate=True" }
        foreach ($t in @(@($apiFile, $vars.RuntimeLogin, $pw.Runtime, "IIS AppPool\$($s.Site.AppPoolName)"), @($workerFile, $vars.SystemLogin, $pw.System, "NT SERVICE\$($s.Worker.ServiceName)"))) {
            $cur = Read-LcSecretsFile $t[0]
            $cur['Database:ConnectionString'] = & $cs $t[1] $t[2]
            Save-LcSecretsFile -Path $t[0] -Values $cur
            Set-LcRestrictedAcl -Path $t[0] -Grant @{ $t[3] = 'R' }
        }
        ConvertTo-Secure (& $cs $vars.MigratorLogin $pw.Migrator) | ConvertFrom-SecureString | Set-Content -Path $migFile -Encoding ASCII
        Set-LcRestrictedAcl -Path $migFile
        $pw.Clear(); $vars.Clear()
        Ok "CSDL $dbName + login $($s.Database.RuntimeUser) / $($s.Database.SystemUser) / landbase_migrator (mật khẩu ngẫu nhiên, chỉ nằm trong tệp bí mật)"
    } else { Ok 'CSDL và login đã có – giữ nguyên' }
    $firstInstall = [int](Invoke-LcSql $conn "SELECT COUNT(*) FROM [$dbName].sys.tables" -As Scalar) -eq 0
} finally { if ($conn) { $conn.Dispose() } }

# ------------------------------------------------------------------------------------------------ 6. keys
Step 'Khóa ký và khóa mã hóa dữ liệu cá nhân'
$desktop = [Environment]::GetFolderPath('Desktop')
$keysFile = Join-Path $desktop "landcore-keys-$(Get-Date -Format yyyyMMdd-HHmmss).txt"
& (Join-Path $deployDir 'set-secrets.ps1') -Generate -ExportTo $keysFile -SettingsFile $cfg
if ((Test-Path $keysFile) -and (Get-Item $keysFile).Length -lt 200) { Remove-Item $keysFile -Force }

# ------------------------------------------------------------------------------------------------ 7. deploy
Step "Deploy $version"
$deployArgs = @{ Package = $zip.FullName; SettingsFile = $cfg; Yes = $true }
if ($firstInstall) { $deployArgs.SkipBackup = $true } else {
    $bdir = [string]$s.Backup.BackupDir
    if ($sqlLocal) {
        New-Item -ItemType Directory -Path $bdir -Force | Out-Null
        if ($sqlService) { Add-LcAcl -Path $bdir -Principal "NT SERVICE\$sqlService" -Right M }
    }
    $deployArgs.BackupDir = $bdir
}
& (Join-Path $deployDir 'deploy.ps1') @deployArgs

# ------------------------------------------------------------------------------------------------ 8. first company + administrator
$marker = Join-Path $configDir 'bootstrap.done'
$loginFile = $null
if (-not (Test-Path $marker)) {
    Step 'Công ty và quản trị viên đầu tiên'
    while (-not $Email -or $Email -notmatch '^[^@\s]+@[^@\s]+\.[^@\s]+$') { $Email = Read-Host 'E-mail quản trị viên (cũng dùng cho thông báo chứng chỉ Let''s Encrypt)' }
    $adminPw = New-Password 16
    & (Join-Path $deployDir 'bootstrap-tenant.ps1') -TenantCode $TenantCode -TenantName $TenantName -AdminUserName $AdminUserName -AdminEmail $Email `
        -AdminFullName $AdminFullName -AdminPassword (ConvertTo-Secure $adminPw) -SettingsFile $cfg
    $loginFile = Join-Path $desktop 'landcore-dang-nhap.txt'
    if (Test-Path $loginFile) { Remove-Item $loginFile -Force }
    New-Item -ItemType File -Path $loginFile | Out-Null
    Set-LcRestrictedAcl -Path $loginFile
    Set-Content -Path $loginFile -Encoding UTF8 -Value @("https://$HostName", "Mã doanh nghiệp: $TenantCode (không cần nhập trên màn hình đăng nhập)", "Tên đăng nhập:  $AdminUserName",
        "Mật khẩu tạm:   $adminPw", '(bắt buộc đổi ở lần đăng nhập đầu; bật MFA; rồi XÓA tệp này)')
    Set-Content -Path $marker -Value (Get-Date -Format s) -Encoding ASCII
}

# ------------------------------------------------------------------------------------------------ 9. HTTPS
if (-not $SkipHttps -and -not (Find-Cert)) {
    Step "Chứng chỉ HTTPS Let's Encrypt cho $HostName"
    try {
        $dns = Resolve-DnsName $HostName -Type A -ErrorAction Stop | Where-Object Type -eq 'A' | Select-Object -First 1
        Write-Host "    DNS $HostName → $($dns.IPAddress) (phải là IP công khai của máy này, cổng 80 mở từ Internet)"
        while (-not $Email -or $Email -notmatch '^[^@\s]+@[^@\s]+\.[^@\s]+$') { $Email = Read-Host 'E-mail nhận thông báo chứng chỉ' }
        $wacsDir = 'C:\LandCore\tools\win-acme'
        $wacs = Join-Path $wacsDir 'wacs.exe'
        if (-not (Test-Path $wacs)) {
            if ($NoDownload) { throw 'Thiếu win-acme và đang chạy với -NoDownload.' }
            $rel = Invoke-RestMethod -Uri 'https://api.github.com/repos/win-acme/win-acme/releases/latest' -UseBasicParsing
            $asset = $rel.assets | Where-Object { $_.name -match 'x64\.trimmed\.zip$' } | Select-Object -First 1
            if (-not $asset) { throw 'Không tìm thấy bản win-acme x64.' }
            $f = Join-Path $tmp $asset.name
            Get-Download $asset.browser_download_url $f
            New-Item -ItemType Directory -Path $wacsDir -Force | Out-Null
            Expand-Archive -Path $f -DestinationPath $wacsDir -Force
        }
        $siteId = (Get-LcServerManager).Sites[$s.Site.SiteName].Id
        $p = Start-Process $wacs -ArgumentList '--source', 'iis', '--siteid', $siteId, '--host', $HostName, '--installation', 'iis',
            '--store', 'certificatestore', '--certificatestore', 'My', '--accepttos', '--emailaddress', $Email, '--closeonfinish' -Wait -PassThru -NoNewWindow
        $c = Find-Cert
        if ($p.ExitCode -ne 0 -or -not $c) { throw "win-acme không cấp được chứng chỉ (mã $($p.ExitCode)). Xem log trong C:\ProgramData\win-acme." }
        $text = [IO.File]::ReadAllText($cfg) -replace "(?m)(CertThumbprint\s*=\s*)'[^']*'", "`$1'$($c.Thumbprint)'"
        [IO.File]::WriteAllText($cfg, $text, (New-Object Text.UTF8Encoding($true)))
        & (Join-Path $deployDir 'install-iis.ps1') -SettingsFile $cfg -SkipFeatures
        Ok "Chứng chỉ $($c.Subject) đến $($c.NotAfter.ToString('dd/MM/yyyy')) – win-acme tự gia hạn (Task Scheduler)"
    } catch {
        Warn "Chưa có HTTPS: $($_.Exception.Message)"
        Warn "Kiểm tra DNS + cổng 80 rồi chạy lại lệnh này, hoặc nhập chứng chỉ PFX vào LocalMachine\My và chạy lại với -CertThumbprint <thumbprint>."
    }
}

# ------------------------------------------------------------------------------------------------ done
Step 'Xong'
try {
    $h = Invoke-WebRequest "http://127.0.0.1:$($s.Site.LocalHealthPort)/health/ready" -UseBasicParsing -TimeoutSec 30
    Ok "/health/ready → $($h.StatusCode)"
} catch { Warn "/health/ready chưa trả lời: $($_.Exception.Message) – xem $($s.Paths.LogsDir)" }
Write-Host "    Mở https://$HostName"
if ($loginFile) { Write-Host "    Thông tin đăng nhập lần đầu: $loginFile (chỉ Administrators đọc được) – đăng nhập, đổi mật khẩu, bật MFA rồi XÓA tệp." -ForegroundColor Yellow }
if (Get-ChildItem $desktop -Filter 'landcore-keys-*.txt' -ErrorAction SilentlyContinue) {
    Write-Host "    Bản sao khóa: $desktop\landcore-keys-*.txt – cất vào két / kho bí mật rồi XÓA (mất khóa PII = mất dữ liệu cá nhân đã mã hóa)." -ForegroundColor Yellow
}
Write-Host '    Nâng cấp: chép gói mới, giải nén, chạy lại đúng lệnh này. Kiểm tra hằng ngày: deploy\daily-check.ps1.'
