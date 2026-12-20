<#
.SYNOPSIS
  LandCore – one-time (idempotent) preparation of a Windows Server 2016 host: IIS site + application pool + Worker service (ADR-107).

.DESCRIPTION
  1. IIS role services LandCore needs (static content, request filtering, logging, static compression, Application Initialization,
     management tools). No WebDAV, no dynamic compression (it would buffer the notification stream), no WebSocket (LandCore uses SSE).
  2. Checks the prerequisites it cannot install itself: .NET 8 Hosting Bundle (ASP.NET Core Module V2 + runtimes) and IIS URL Rewrite 2.1.
  3. Folders and ACLs: RootPath (releases, maintenance – read only for the pool / service), LogsDir\{api,worker,deploy,backup}
     (each identity writes only its own), DocumentsRoot (only the pool), ConfigDir (Administrators + SYSTEM; each secrets file adds
     read for its one identity – set-secrets.ps1).
  4. Application pool: No Managed Code, AlwaysRunning, idle timeout 0, no periodic recycle, no overlapping recycle (one API instance:
     SSE streams and rate-limit counters are in memory, ADR-071), dedicated identity IIS AppPool\<pool>, rapid-fail protection.
  5. Site: https *:443:<HostName> (SNI, certificate by thumbprint), http *:80:<HostName> (redirects to HTTPS in web.config),
     http 127.0.0.1:<LocalHealthPort> (server-only health checks). Preload on (Application Initialization).
  6. Worker Windows Service (NT SERVICE\<name> virtual account, delayed start, restart on failure) – created once; deploy.ps1 points it
     at each release.
  7. Event Log sources "LandCore API", <Worker.ServiceName>, "LandCoreDeploy", "LandCoreBackup".
  8. Non-secret settings of the .psd1 → pool environment (applicationHost.config) and the service's registry environment.
  Re-running is safe: objects are updated, never deleted; secrets and the deployed release are not touched.

.PARAMETER DisableLegacyTls
  Also disables TLS 1.0 / 1.1 (SCHANNEL server + client) and makes .NET Framework use strong crypto. Machine-wide, needs a reboot.
  Install SQL Server 2014 SP3 + the latest GDR/CU first (TLS 1.2 support) and check other applications on this server.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\install-iis.ps1 -SettingsFile .\landcore.settings.psd1
#>
[CmdletBinding()]
param(
    [string] $SettingsFile,
    [switch] $SkipFeatures,
    [switch] $DisableLegacyTls
)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
if (-not $SettingsFile) { $SettingsFile = Join-Path $here 'landcore.settings.psd1' }
Import-Module (Join-Path $here 'LandCore.Iis.psm1') -Force
Assert-LcHost
$s = Read-LcSettings $SettingsFile
$site = $s.Site
$poolName = $site.AppPoolName
$poolPrincipal = "IIS AppPool\$poolName"
$svcName = $s.Worker.ServiceName
$svcPrincipal = "NT SERVICE\$svcName"
$root = $site.RootPath
$logs = $s.Paths.LogsDir
$configDir = $s.Paths.ConfigDir
$documents = $s.Paths.DocumentsRoot
Write-Host "Cấu hình: $SettingsFile  (HostName=$($site.HostName), RootPath=$root, Documents=$documents, Logs=$logs)"

# ---------------------------------------------------------------- 1. IIS role services
if (-not $SkipFeatures) {
    Write-LcStep 'Cài vai trò IIS'
    if (-not (Get-Command Install-WindowsFeature -ErrorAction SilentlyContinue)) { throw 'Install-WindowsFeature chỉ có trên Windows Server.' }
    $features = 'Web-Server', 'Web-WebServer', 'Web-Common-Http', 'Web-Static-Content', 'Web-Default-Doc', 'Web-Http-Errors',
                'Web-Http-Logging', 'Web-Request-Monitor', 'Web-Filtering', 'Web-Stat-Compression', 'Web-AppInit',
                'Web-Mgmt-Console', 'Web-Scripting-Tools'
    $r = Install-WindowsFeature -Name $features
    if (-not $r.Success) { throw 'Cài vai trò IIS thất bại.' }
    if ("$($r.RestartNeeded)" -eq 'Yes') { Write-LcWarn 'Windows yêu cầu khởi động lại sau khi cài IIS: khởi động lại rồi chạy lại script này.' }
    foreach ($unwanted in 'Web-DAV-Publishing', 'Web-Dyn-Compression') {
        if ((Get-WindowsFeature $unwanted).Installed) { Write-LcWarn "$unwanted đang được cài; web.config của LandCore đã tắt cho site này, nhưng nên gỡ: Uninstall-WindowsFeature $unwanted" }
    }
    Write-LcOk 'Vai trò IIS'
}

# ---------------------------------------------------------------- 2. prerequisites
Write-LcStep 'Kiểm tra .NET 8 Hosting Bundle và URL Rewrite'
$ancm = Test-Path 'HKLM:\SOFTWARE\Microsoft\IIS Extensions\IIS AspNetCore Module V2'
$runtimes = @()
if (Get-Command dotnet -ErrorAction SilentlyContinue) { $runtimes = @(& dotnet --list-runtimes) }
$rt = Get-LcDotnet8Runtime $runtimes
if (-not $ancm -or -not $rt.AspNetCore -or -not $rt.NetCore) {
    throw ('Thiếu .NET 8 Hosting Bundle (ASP.NET Core Module V2 + ASP.NET Core Runtime 8 + .NET Runtime 8). Tải "ASP.NET Core Runtime 8.0.x – ' +
           'Windows Hosting Bundle" (dotnet-hosting-8.0.x-win.exe) từ dotnet.microsoft.com/download/dotnet/8.0, cài SAU IIS, chạy "net stop was /y" ' +
           'rồi "net start w3svc", sau đó chạy lại script.')
}
Write-LcOk "ANCM V2 · ASP.NET Core $($rt.AspNetCore) · .NET $($rt.NetCore)"
$rewrite = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\IIS Extensions\URL Rewrite' -ErrorAction SilentlyContinue
if ($null -eq $rewrite -or -not (Test-Path (Join-Path $env:windir 'System32\inetsrv\rewrite.dll'))) {
    throw 'Thiếu IIS URL Rewrite 2.1 (rewrite_amd64_en-US.msi, trang iis.net/downloads/microsoft/url-rewrite). Cài rồi chạy lại script.'
}
Write-LcOk "URL Rewrite $($rewrite.Version)"

# ---------------------------------------------------------------- 3. folders
Write-LcStep 'Thư mục'
foreach ($p in $root, $logs, $configDir, $documents) {
    $drive = [IO.Path]::GetPathRoot($p)
    if (-not $drive -or -not (Test-Path $drive)) { throw "Ổ đĩa '$drive' của '$p' không tồn tại – sửa $SettingsFile." }
}
$rootFull = [IO.Path]::GetFullPath($root).TrimEnd('\')
foreach ($p in $documents, $logs, $configDir) {
    if ([IO.Path]::GetFullPath($p).TrimEnd('\').StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "$p phải nằm ngoài RootPath ($root): thư mục bản phát hành không chứa dữ liệu." }
}
$releases = Join-Path $root 'releases'
$placeholder = Join-Path $releases '_placeholder'
$maintenance = Join-Path $root 'maintenance'
$newDirs = @{}
foreach ($d in $root, $releases, $placeholder, $maintenance, $logs, (Join-Path $logs 'api'), (Join-Path $logs 'worker'), (Join-Path $logs 'deploy'),
               (Join-Path $logs 'backup'), $configDir, $documents) {
    if (-not (Test-Path $d)) { New-Item -ItemType Directory -Path $d | Out-Null; $newDirs[$d] = $true }
}
Copy-Item -Path (Join-Path $here 'maintenance\*') -Destination $maintenance -Force
# Before the first deployment the site shows the maintenance page (no ASP.NET Core yet).
Copy-Item -Path (Join-Path $here 'maintenance\*') -Destination $placeholder -Force
Write-LcOk "$releases · $maintenance · $logs · $configDir · $documents"

# ---------------------------------------------------------------- 4. application pool
Write-LcStep "Application pool $poolName"
$sm = Get-LcServerManager
$pool = $sm.ApplicationPools[$poolName]
if ($null -eq $pool) { $pool = $sm.ApplicationPools.Add($poolName); Write-LcOk "Tạo application pool $poolName" }
$pool.ManagedRuntimeVersion = ''                                   # No Managed Code (ASP.NET Core)
$pool.ManagedPipelineMode = 'Integrated'
$pool.Enable32BitAppOnWin64 = $false
$pool.StartMode = 'AlwaysRunning'                                   # background services (automation, report schedules, SSE) start with IIS
$pool.AutoStart = $true
$pool.ProcessModel.IdentityType = 'ApplicationPoolIdentity'         # dedicated virtual account IIS AppPool\<pool>, not LocalSystem
$pool.ProcessModel.LoadUserProfile = $true                          # Data Protection keys in the pool's profile
$pool.ProcessModel.IdleTimeout = [TimeSpan]::Zero                   # never stop when idle
$pool.ProcessModel.MaxProcesses = 1                                 # one API instance (in-memory SSE + rate limits)
$pool.ProcessModel.ShutdownTimeLimit = [TimeSpan]::FromSeconds(60)
$pool.Recycling.PeriodicRestart.Time = [TimeSpan]::Zero             # no 29-hour recycle
$pool.Recycling.DisallowOverlappingRotation = $true                 # never two API processes
$pool.Failure.RapidFailProtection = $true
$pool.QueueLength = 5000
$sm.CommitChanges()
Write-LcOk 'No Managed Code · AlwaysRunning · idle 0 · không recycle định kỳ · không chồng tiến trình'

# ---------------------------------------------------------------- 5. Worker service
Write-LcStep "Dịch vụ Windows $svcName (Worker – job nền)"
$svc = Get-Service -Name $svcName -ErrorAction SilentlyContinue
if ($null -eq $svc) {
    $exe = Join-Path $placeholder 'worker\LandBase.Worker.exe'   # real path set by deploy.ps1
    & sc.exe create $svcName binPath= "`"$exe`"" start= demand obj= $svcPrincipal DisplayName= "$($s.Worker.DisplayName)" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe create $svcName thất bại (mã $LASTEXITCODE)" }
    Write-LcOk "Tạo dịch vụ $svcName (chạy bằng $svcPrincipal; deploy.ps1 bật tự khởi động)"
}
& sc.exe description $svcName 'LandCore: outbox, e-mail, job nghiệp vụ theo lịch (Hangfire). ADR-107.' | Out-Null
& sc.exe failure $svcName reset= 86400 actions= restart/60000/restart/60000/restart/300000 | Out-Null
& sc.exe failureflag $svcName 1 | Out-Null
$dep = [string]$s.Worker.DependsOn
if ($dep) {
    if (Get-Service -Name $dep -ErrorAction SilentlyContinue) { & sc.exe config $svcName depend= $dep | Out-Null; Write-LcOk "Phụ thuộc dịch vụ $dep" }
    else { Write-LcWarn "Không thấy dịch vụ $dep trên máy này: bỏ qua phụ thuộc (SQL ở máy khác → Worker.DependsOn = '')." }
}
Write-LcOk 'Tự khởi động lại khi lỗi: sau 1 phút, 1 phút, 5 phút'

# ---------------------------------------------------------------- 6. ACLs
Write-LcStep 'Phân quyền (least privilege)'
Add-LcAcl -Path $root -Principal $poolPrincipal -Right 'RX'
Add-LcAcl -Path $root -Principal $svcPrincipal -Right 'RX'
Set-LcRestrictedAcl -Path (Join-Path $logs 'api') -Grant @{ $poolPrincipal = 'M' }
Set-LcRestrictedAcl -Path (Join-Path $logs 'worker') -Grant @{ $svcPrincipal = 'M' }
Set-LcRestrictedAcl -Path (Join-Path $logs 'deploy')
Set-LcRestrictedAcl -Path (Join-Path $logs 'backup')
Set-LcRestrictedAcl -Path $configDir            # files inside get their own read grant from set-secrets.ps1
if ($newDirs.ContainsKey($documents)) { Set-LcRestrictedAcl -Path $documents -Grant @{ $poolPrincipal = 'M' } }
else {
    Add-LcAcl -Path $documents -Principal $poolPrincipal -Right 'M'
    Write-LcWarn "$documents đã tồn tại: chỉ cấp thêm Modify cho $poolPrincipal. Kiểm tra không còn quyền cho Users/Everyone (icacls `"$documents`")."
}
Write-LcOk "Bản phát hành: RX · log: mỗi danh tính ghi thư mục của mình · kho tệp: chỉ pool · cấu hình: Administrators + SYSTEM"

# ---------------------------------------------------------------- 7. site
Write-LcStep "Site $($site.SiteName)"
$hostName = $site.HostName
$healthPort = [int]$site.LocalHealthPort
$sm = Get-LcServerManager
$w = $sm.Sites[$site.SiteName]
if ($null -eq $w) {
    $w = $sm.Sites.Add($site.SiteName, 'https', "*:443:$hostName", $placeholder)
    $w.Applications['/'].ApplicationPoolName = $poolName
    Write-LcOk "Tạo site → $placeholder (trang chờ tới lần triển khai đầu)"
} else {
    $w.Applications['/'].ApplicationPoolName = $poolName
    Write-LcOk 'Site đã có (giữ nguyên thư mục đang chạy)'
}
$w.ServerAutoStart = $true
$w.Applications['/'].SetAttributeValue('preloadEnabled', $true)   # Application Initialization starts the app after boot / recycle
$w.Limits.ConnectionTimeout = [TimeSpan]::FromSeconds(120)        # SSE sends a heartbeat every 25 s
$want = @(@{ P = 'https'; B = "*:443:$hostName" }, @{ P = 'http'; B = "*:80:$hostName" }, @{ P = 'http'; B = "127.0.0.1:${healthPort}:" })
foreach ($b in @($w.Bindings)) {
    if (-not ($want | Where-Object { $_.P -eq $b.Protocol -and $_.B -eq $b.BindingInformation })) { Write-LcWarn "Gỡ binding lạ $($b.Protocol) $($b.BindingInformation)"; $w.Bindings.Remove($b) }
}
foreach ($x in $want) {
    if (-not (@($w.Bindings) | Where-Object { $_.Protocol -eq $x.P -and $_.BindingInformation -eq $x.B })) { [void]$w.Bindings.Add($x.B, $x.P) }
}
$https = @($w.Bindings | Where-Object { $_.Protocol -eq 'https' })[0]
$thumb = ([string]$site.CertThumbprint) -replace '[^0-9A-Fa-f]', ''
if ($thumb) {
    $cert = Get-Item "Cert:\LocalMachine\My\$thumb" -ErrorAction SilentlyContinue
    if ($null -eq $cert) { throw "Không thấy chứng chỉ $thumb trong Cert:\LocalMachine\My" }
    if (-not $cert.HasPrivateKey) { throw 'Chứng chỉ không có private key.' }
    $names = @($cert.DnsNameList | ForEach-Object { $_.Unicode })
    if (-not ($names | Where-Object { $_ -eq $hostName -or ($_ -like '`*.*' -and $hostName -like $_) })) { Write-LcWarn "Chứng chỉ không có tên $hostName (có: $($names -join ', '))." }
    if ($cert.NotAfter -lt (Get-Date).AddDays(21)) { Write-LcWarn "Chứng chỉ hết hạn ngày $($cert.NotAfter.ToString('yyyy-MM-dd'))." }
    $hash = New-Object byte[] ($thumb.Length / 2)
    for ($i = 0; $i -lt $hash.Length; $i++) { $hash[$i] = [Convert]::ToByte($thumb.Substring($i * 2, 2), 16) }
    $https.CertificateHash = $hash
    $https.CertificateStoreName = 'My'
    $https.SetAttributeValue('sslFlags', 1)   # SNI
    Write-LcOk "HTTPS *:443:$hostName (SNI) · chứng chỉ hết hạn $($cert.NotAfter.ToString('yyyy-MM-dd'))"
} else {
    Write-LcWarn 'Chưa có CertThumbprint: binding HTTPS chưa gắn chứng chỉ. Nhập chứng chỉ vào LocalMachine\My, điền thumbprint rồi chạy lại.'
}
$sm.CommitChanges()
Write-LcOk "http *:80:$hostName → HTTPS (301) · http 127.0.0.1:$healthPort chỉ cho chính máy chủ"
$default = $sm.Sites['Default Web Site']
if ($null -ne $default -and "$($default.State)" -eq 'Started') { Write-LcWarn "'Default Web Site' đang chạy trên cổng 80 cho mọi tên khác. Nếu không dùng: Stop-Website 'Default Web Site'." }

# ---------------------------------------------------------------- 8. event log sources
Write-LcStep 'Nguồn Event Log'
Register-LcEventSource -Source 'LandCore API', $svcName, 'LandCoreDeploy', 'LandCoreBackup'
Write-LcOk "Application: 'LandCore API', '$svcName', 'LandCoreDeploy', 'LandCoreBackup'"

# ---------------------------------------------------------------- 9. non-secret settings
Write-LcStep 'Cấu hình (không bí mật)'
$apiEnv = Get-LcComponentEnvironment $s 'Api'
$apiEnv['Hosting__SecretsFile'] = Join-Path $configDir 'api.json'
$apiEnv['Logging__File__Path'] = Join-Path $logs 'api'
$apiEnv['Logging__EventLog__SourceName'] = 'LandCore API'
$apiEnv['Documents__LocalRoot'] = $documents
Set-LcPoolEnvironment -Pool $poolName -Values $apiEnv
Write-LcOk "Pool $poolName : $($apiEnv.Count) biến"
$workerEnv = Get-LcComponentEnvironment $s 'Worker'
$workerEnv['Hosting__SecretsFile'] = Join-Path $configDir 'worker.json'
$workerEnv['Hosting__ServiceName'] = $svcName
$workerEnv['Logging__File__Path'] = Join-Path $logs 'worker'
$workerEnv['Logging__EventLog__SourceName'] = $svcName
Set-LcServiceEnvironment -ServiceName $svcName -Values $workerEnv
Write-LcOk "Dịch vụ $svcName : $($workerEnv.Count) biến"

# ---------------------------------------------------------------- 10. optional TLS hardening
if ($DisableLegacyTls) {
    Write-LcStep 'Tắt TLS 1.0 / 1.1 (toàn máy, cần khởi động lại)'
    $base = 'HKLM:\SYSTEM\CurrentControlSet\Control\SecurityProviders\SCHANNEL\Protocols'
    foreach ($proto in @{ 'TLS 1.0' = 0; 'TLS 1.1' = 0; 'TLS 1.2' = 1 }.GetEnumerator()) {
        foreach ($side in 'Server', 'Client') {
            $k = "$base\$($proto.Key)\$side"
            New-Item -Path $k -Force | Out-Null
            New-ItemProperty -Path $k -Name 'Enabled' -PropertyType DWord -Value $proto.Value -Force | Out-Null
            New-ItemProperty -Path $k -Name 'DisabledByDefault' -PropertyType DWord -Value ([int](-not $proto.Value)) -Force | Out-Null
        }
    }
    foreach ($k in 'HKLM:\SOFTWARE\Microsoft\.NETFramework\v4.0.30319', 'HKLM:\SOFTWARE\Wow6432Node\Microsoft\.NETFramework\v4.0.30319') {
        New-ItemProperty -Path $k -Name 'SchUseStrongCrypto' -PropertyType DWord -Value 1 -Force | Out-Null
        New-ItemProperty -Path $k -Name 'SystemDefaultTlsVersions' -PropertyType DWord -Value 1 -Force | Out-Null
    }
    Write-LcWarn 'Đã đặt. KHỞI ĐỘNG LẠI máy chủ, rồi kiểm tra SQL Server, RDP và các ứng dụng khác.'
}

Write-LcStep 'Tiếp theo'
foreach ($f in 'api.json', 'worker.json') {
    if (-not (Test-Path (Join-Path $configDir $f))) { Write-LcWarn "Chưa có $f → .\set-secrets.ps1 (hướng dẫn Bước 7)." }
}
Write-Host '    Sau đó triển khai: .\deploy.ps1 -Package <landcore-*.zip> -BackupDir <thư mục backup SQL>'
