<#
.SYNOPSIS
  LandCore – deploys one release package (API in IIS + Worker service + migrations), or rolls back to the previous release (ADR-107).

.DESCRIPTION
  Each release lives in its own folder <RootPath>\releases\<version>\{api,worker,migrator}; the running release is never overwritten, so the
  previous one stays on disk as the file backup and the rollback target.

   1. Checks the package: .zip.sha256 (when next to the zip), release.json, SHA256SUMS of every file, required files.
   2. Checks the server: secrets files, migration connection (DPAPI), shows the plan, asks to type the site name (unless -Yes).
   3. Stops the Worker service and the application pool; the site shows the maintenance page (pool restarted on the maintenance folder).
   4. COPY_ONLY full backup WITH CHECKSUM + RESTORE VERIFYONLY (does not disturb the scheduled full/diff/log chain), unless -SkipBackup.
   5. LandBase.Migrator.exe with the MIGRATION login (passed to that process only), Database__RuntimeUser / SystemUser from the settings.
   6. Switches the site and the Worker service to the new release, starts them.
   7. Health: GET http://127.0.0.1:<LocalHealthPort>/health/ready = ready|degraded, Worker --healthcheck (Hangfire heartbeat), security headers.
   8. Failure after the switch: the FILES of the previous release are put back automatically (site + service) and checked again.
      The DATABASE is NOT rolled back: migrations only go forward; restoring the backup of step 4 is a manual, approved decision
      (HUONG-DAN-CAI-DAT-WS2016-SQL2014.md, "Quay lại bản trước").
  Failure in steps 4–5: nothing is switched, the previous release is started again, the new folder is removed.
  Every run writes a transcript to <LogsDir>\deploy\deploy-<time>.log and an entry in Event Viewer › Application (source LandCoreDeploy).

.EXAMPLE
  .\deploy.ps1 -Package C:\landcore-kit\landcore-1.4.0-1a2b3c4d.zip -BackupDir D:\SqlBackup\LandBase -SettingsFile .\landcore.settings.psd1
  .\deploy.ps1 -Rollback -SettingsFile .\landcore.settings.psd1
#>
[CmdletBinding(DefaultParameterSetName = 'Deploy')]
param(
    [Parameter(ParameterSetName = 'Deploy', Mandatory)] [string] $Package,
    [Parameter(ParameterSetName = 'Deploy')] [string] $BackupDir,               # folder as seen by the SQL Server service; default Backup.BackupDir
    [Parameter(ParameterSetName = 'Deploy')] [switch] $SkipBackup,              # first install only (empty database)
    [Parameter(ParameterSetName = 'Deploy')] [switch] $NoAutoRollback,
    [Parameter(ParameterSetName = 'Rollback', Mandatory)] [switch] $Rollback,
    [string] $SettingsFile,
    [string] $MigrationSecretFile,
    [ValidateRange(30, 1800)] [int] $HealthTimeoutSeconds = 240,
    [switch] $Yes
)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
if (-not $SettingsFile) { $SettingsFile = Join-Path $here 'landcore.settings.psd1' }
Import-Module (Join-Path $here 'LandCore.Iis.psm1') -Force
Assert-LcHost
$s = Read-LcSettings $SettingsFile
$siteName = $s.Site.SiteName
$poolName = $s.Site.AppPoolName
$svcName = $s.Worker.ServiceName
$root = $s.Site.RootPath
$releases = Join-Path $root 'releases'
$maintenance = Join-Path $root 'maintenance'
$deployLogs = Join-Path $s.Paths.LogsDir 'deploy'
$configDir = $s.Paths.ConfigDir
$historyFile = Join-Path $releases 'history.json'
$readyUrl = "http://127.0.0.1:$($s.Site.LocalHealthPort)/health/ready"
$keep = if ($s.Site.ContainsKey('KeepReleases')) { [Math]::Max(2, [int]$s.Site.KeepReleases) } else { 5 }
if (-not $MigrationSecretFile) { $MigrationSecretFile = Join-Path $configDir 'migration.secret' }
if (-not $BackupDir -and $s.ContainsKey('Backup')) { $BackupDir = [string]$s.Backup.BackupDir }
$started = Get-Date
$stamp = $started.ToString('yyyyMMdd-HHmmss')
if (-not (Test-Path $deployLogs)) { throw "Chưa có $deployLogs – chạy install-iis.ps1 trước." }
Start-Transcript -Path (Join-Path $deployLogs "deploy-$stamp.log") | Out-Null   # the script never prints secret values

# ------------------------------------------------------------------------------------------------ helpers
function Get-SitePath {
    $sm = Get-LcServerManager
    $w = $sm.Sites[$siteName]
    if ($null -eq $w) { throw "Không có site '$siteName'. Chạy install-iis.ps1 trước." }
    [Environment]::ExpandEnvironmentVariables($w.Applications['/'].VirtualDirectories['/'].PhysicalPath)
}
function Wait-PoolState([string] $Want) {
    for ($i = 0; $i -lt 60; $i++) {
        $sm = Get-LcServerManager
        if ("$($sm.ApplicationPools[$poolName].State)" -eq $Want) { return }
        Start-Sleep -Seconds 1
    }
    throw "Application pool $poolName không chuyển sang $Want sau 60 giây."
}
function Stop-Pool {
    $sm = Get-LcServerManager
    $p = $sm.ApplicationPools[$poolName]
    if ("$($p.State)" -ne 'Stopped') { [void]$p.Stop(); Wait-PoolState 'Stopped' }
}
function Start-Pool {
    $sm = Get-LcServerManager
    $p = $sm.ApplicationPools[$poolName]
    if ("$($p.State)" -ne 'Started') { [void]$p.Start(); Wait-PoolState 'Started' }
}
# stop pool → point the site at $Path → start pool (the pool's process never runs two releases)
function Switch-Site([string] $Path) {
    Stop-Pool
    $sm = Get-LcServerManager
    $sm.Sites[$siteName].Applications['/'].VirtualDirectories['/'].PhysicalPath = $Path
    $sm.CommitChanges()
    Start-Pool
}
function Stop-Worker {
    $svc = Get-Service -Name $svcName -ErrorAction SilentlyContinue
    if ($null -eq $svc) { throw "Không có dịch vụ $svcName. Chạy install-iis.ps1 trước." }
    if ($svc.Status -ne 'Stopped') {
        Stop-Service -Name $svcName -Force
        $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(90))
    }
}
function Set-WorkerRelease([string] $ReleaseRoot) {
    $exe = Join-Path $ReleaseRoot 'worker\LandBase.Worker.exe'
    & sc.exe config $svcName binPath= "`"$exe`"" start= delayed-auto | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe config $svcName thất bại (mã $LASTEXITCODE)" }
}
function Start-Worker {
    Start-Service -Name $svcName
    (Get-Service -Name $svcName).WaitForStatus('Running', [TimeSpan]::FromSeconds(60))
}
function Test-IsRelease([string] $ApiPath) { $ApiPath -and (Test-Path (Join-Path $ApiPath 'LandBase.Api.dll')) }
function Read-History { if (Test-Path $historyFile) { @(Get-Content $historyFile -Raw -Encoding UTF8 | ConvertFrom-Json) } else { @() } }
function Add-DeployHistory([string] $Release, [string] $Previous, [string] $Commit, [string] $Result) {
    $h = @(Read-History) + @([pscustomobject]@{ time = (Get-Date).ToString('s'); release = $Release; previous = $Previous; commit = $Commit; result = $Result; user = "$env:USERDOMAIN\$env:USERNAME" })
    ConvertTo-Json -InputObject $h -Depth 4 | Set-Content -Path $historyFile -Encoding UTF8
}

function Test-ApiReady {
    $deadline = (Get-Date).AddSeconds($HealthTimeoutSeconds)
    $last = ''
    while ((Get-Date) -lt $deadline) {
        try {
            $r = Invoke-WebRequest -Uri $readyUrl -UseBasicParsing -TimeoutSec 30
            $body = $r.Content | ConvertFrom-Json
            if ($r.StatusCode -eq 200 -and $body.status -in 'ready', 'degraded') {
                Write-LcOk "$readyUrl → $($body.status) ($(($body.checks.PSObject.Properties | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ', '))"
                if ($body.status -eq 'degraded') { Write-LcWarn 'degraded: máy quét ClamAV không trả lời – tải tệp lên bị từ chối cho tới khi có (ADR-057).' }
                return $true
            }
            $last = "HTTP $($r.StatusCode) $($body.status)"
        } catch {
            $resp = $_.Exception.Response
            $last = if ($resp) { "HTTP $([int]$resp.StatusCode)" } else { $_.Exception.Message }
            if ($resp) {
                try { $b = (New-Object IO.StreamReader($resp.GetResponseStream())).ReadToEnd() | ConvertFrom-Json; $last += " $($b.status) $($b.checks | ConvertTo-Json -Compress)" } catch { $null = $_ }   # body is not JSON: keep the status code
            }
        }
        Start-Sleep -Seconds 5
    }
    Write-LcWarn "API không sẵn sàng: $last"
    $false
}
function Test-WorkerHealthy([string] $ReleaseRoot) {
    $exe = Join-Path $ReleaseRoot 'worker\LandBase.Worker.exe'
    $env2 = @{ Hosting__SecretsFile = (Join-Path $configDir 'worker.json'); DOTNET_ENVIRONMENT = 'Production' }
    $deadline = (Get-Date).AddSeconds($HealthTimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if ((Get-Service -Name $svcName).Status -ne 'Running') { Write-LcWarn "Dịch vụ $svcName không chạy (xem Event Viewer › Application, nguồn $svcName / .NET Runtime)."; return $false }
        if ((Invoke-LcProcess -FilePath $exe -Arguments @('--healthcheck') -Environment $env2) -eq 0) { Write-LcOk "Worker: Hangfire server của $env:COMPUTERNAME có heartbeat"; return $true }
        Start-Sleep -Seconds 10
    }
    Write-LcWarn 'Worker chưa có heartbeat Hangfire.'
    $false
}
function Test-PublicHeaders {
    $url = "https://$($s.Site.HostName)/"
    try {
        $r = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 20 -MaximumRedirection 0
        foreach ($h in 'Content-Security-Policy', 'Strict-Transport-Security', 'X-Content-Type-Options', 'X-Frame-Options') {
            if ($r.Headers[$h]) { Write-LcOk "header $h" } else { Write-LcWarn "Thiếu header $h" }
        }
        if ($r.Headers['Server'] -or $r.Headers['X-Powered-By']) { Write-LcWarn 'Header Server/X-Powered-By vẫn lộ ra.' }
    } catch { Write-LcWarn "Không gọi được $url từ máy chủ ($($_.Exception.Message)) – thêm '127.0.0.1 $($s.Site.HostName)' vào tệp hosts để kiểm tra header (không bắt buộc)." }
}
function Show-StartupWarnings {
    $ev = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $started; Level = 1, 2, 3 } -ErrorAction SilentlyContinue |
        Where-Object { $_.ProviderName -in 'LandCore API', $svcName, 'IIS AspNetCore Module V2', '.NET Runtime', 'Application Error' } | Select-Object -First 15)
    if ($ev.Count -eq 0) { Write-LcOk 'Event Log Application: không có cảnh báo / lỗi của LandCore kể từ lúc bắt đầu'; return }
    Write-LcWarn 'Event Log Application có cảnh báo / lỗi (xem đầy đủ trong Event Viewer):'
    foreach ($e in $ev) { Write-Host ("      [{0:HH:mm:ss}] {1}: {2}" -f $e.TimeCreated, $e.ProviderName, (($e.Message -split "`n")[0]).Trim()) }
}
function Restore-Previous([string] $PreviousApi, [bool] $WorkerWasRunning) {
    if (Test-IsRelease $PreviousApi) {
        Switch-Site $PreviousApi
        Set-WorkerRelease (Split-Path -Parent $PreviousApi)
        if ($WorkerWasRunning) { try { Start-Worker } catch { Write-LcWarn "Không khởi động lại được $svcName : $($_.Exception.Message)" } }
    } else {
        Switch-Site $maintenance   # first install: nothing to go back to
    }
}

$exitCode = 0
try {
    $current = Get-SitePath
    if ($current.TrimEnd('\') -ieq $maintenance.TrimEnd('\')) {
        $last = @(Read-History | Where-Object { $_.result -in 'deployed', 'rolled-back' }) | Select-Object -Last 1
        if ($last) { $current = Join-Path $last.release 'api' }
        Write-LcWarn "Site đang ở trang bảo trì (lần chạy trước bị dừng giữa chừng?) – coi bản đang chạy là $current"
    }
    $workerWasRunning = (Get-Service -Name $svcName -ErrorAction SilentlyContinue).Status -eq 'Running'

    # ============================================================================ rollback
    if ($Rollback) {
        $last = @(Read-History | Where-Object { $_.result -in 'deployed', 'rolled-back' }) | Select-Object -Last 1
        if ($null -eq $last -or -not $last.previous -or -not (Test-IsRelease (Join-Path $last.previous 'api'))) { throw 'Không có bản phát hành trước để quay lại.' }
        $prevRoot = $last.previous
        Write-LcStep 'Quay lại bản trước (chỉ tệp ứng dụng)'
        Write-Host "    Hiện tại : $(Split-Path -Parent $current)"
        Write-Host "    Quay về  : $prevRoot"
        Write-LcWarn 'CSDL giữ nguyên. Nếu bản mới đã chạy migration không tương thích ngược, bản cũ có thể lỗi – xem hướng dẫn "Quay lại bản trước" (khôi phục CSDL cần phê duyệt).'
        if (-not $Yes -and (Read-Host "Gõ tên site '$siteName' để xác nhận") -ne $siteName) { throw 'Đã hủy.' }
        Stop-Worker
        Switch-Site (Join-Path $prevRoot 'api')
        Set-WorkerRelease $prevRoot
        Start-Worker
        $ok = (Test-ApiReady) -and (Test-WorkerHealthy $prevRoot)
        Show-StartupWarnings
        Add-DeployHistory $prevRoot (Split-Path -Parent $current) '' $(if ($ok) { 'rolled-back' } else { 'rollback-unhealthy' })
        Write-LcEvent -Source 'LandCoreDeploy' -EventId $(if ($ok) { 2000 } else { 2901 }) -Type $(if ($ok) { 'Information' } else { 'Error' }) -Message "LandCore rollback to $prevRoot : $(if ($ok) { 'healthy' } else { 'UNHEALTHY' })"
        if (-not $ok) { throw 'Bản trước cũng không đạt kiểm tra sức khỏe – xem Event Log và log JSON trong LogsDir.' }
        return
    }

    # ============================================================================ 1. package
    Write-LcStep 'Kiểm tra gói phát hành'
    if (-not (Test-Path $Package -PathType Leaf)) { throw "Không thấy tệp zip $Package" }
    $zipHashFile = "$Package.sha256"
    if (Test-Path $zipHashFile) {
        $expected = ((Get-Content $zipHashFile -Raw).Trim() -split '\s+')[0]
        if ((Get-FileHash $Package -Algorithm SHA256).Hash -ne $expected.ToUpperInvariant()) { throw "SHA-256 của $Package không khớp $zipHashFile" }
        Write-LcOk 'SHA-256 của tệp zip khớp'
    } else { Write-LcWarn "Không có $zipHashFile cạnh tệp zip: chỉ kiểm tra từng tệp theo SHA256SUMS bên trong." }
    $work = Join-Path $releases "_incoming-$stamp"
    Expand-Archive -Path $Package -DestinationPath $work
    $manifest = Get-Content (Join-Path $work 'release.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $app = Join-Path $work 'app'
    $sums = Read-LcSha256Sums -Lines @(Get-Content (Join-Path $work 'SHA256SUMS') -Encoding UTF8)
    $bad = 0
    foreach ($rel in $sums.Keys) {
        $p = Join-Path $app ($rel -replace '/', '\')
        if (-not (Test-Path -LiteralPath $p) -or (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash -ne $sums[$rel]) { $bad++; Write-LcWarn "Sai/thiếu: $rel" }
    }
    $extra = @(Get-ChildItem $app -Recurse -File | Where-Object { -not $sums.ContainsKey($_.FullName.Substring($app.Length + 1).Replace('\', '/')) })
    if ($bad -gt 0 -or $extra.Count -gt 0) { Remove-Item $work -Recurse -Force; throw "$bad tệp không khớp SHA256SUMS, $($extra.Count) tệp lạ – gói hỏng hoặc bị sửa." }
    foreach ($f in 'api\LandBase.Api.dll', 'api\web.config', 'api\wwwroot\index.html', 'worker\LandBase.Worker.exe', 'migrator\LandBase.Migrator.exe') {
        if (-not (Test-Path (Join-Path $app $f))) { Remove-Item $work -Recurse -Force; throw "Gói thiếu app\$f" }
    }
    if (@(Get-ChildItem $app -Recurse -Filter 'appsettings.Development.json').Count) { Remove-Item $work -Recurse -Force; throw 'Gói chứa appsettings.Development.json – build lại bằng build-release.ps1.' }
    $releaseId = "$($manifest.version)"
    if ($releaseId -notmatch '^[0-9A-Za-z.-]+$') { Remove-Item $work -Recurse -Force; throw "release.json có version không hợp lệ: $releaseId" }
    $target = Join-Path $releases $releaseId
    if (Test-Path $target) { Remove-Item $work -Recurse -Force; throw "Bản $releaseId đã có ở $target. Chạy lại bản cũ: -Rollback; hoặc xóa thư mục đó (khi nó không phải bản đang chạy)." }
    Move-Item -Path $app -Destination $target
    Copy-Item (Join-Path $work 'release.json') $target
    Remove-Item $work -Recurse -Force
    # stdout log (troubleshooting a failed start only, off by default) goes to the API log folder, never into the release folder
    $wc = Join-Path $target 'api\web.config'
    (Get-Content $wc -Raw -Encoding UTF8).Replace('.\logs\stdout', (Join-Path (Join-Path $s.Paths.LogsDir 'api') 'stdout')) | Set-Content -Path $wc -Encoding UTF8
    Write-LcOk "Bản $releaseId (commit $($manifest.commit), build $($manifest.builtUtc), migration mới nhất V$($manifest.latestMigration)) → $target"
    if ($manifest.dirty) { Write-LcWarn 'Gói build từ mã chưa commit (-dirty): không dùng cho production.' }

    # ============================================================================ 2. checks + plan
    try {
        foreach ($f in 'api.json', 'worker.json') { if (-not (Test-Path (Join-Path $configDir $f))) { throw "Thiếu $configDir\$f – chạy set-secrets.ps1." } }
        $apiSecrets = Read-LcSecretsFile (Join-Path $configDir 'api.json')
        foreach ($k in 'Database:ConnectionString', 'Auth:SigningKey', 'Documents:UrlSigningKey', 'Pii:HashKey') { if (-not $apiSecrets.Contains($k)) { throw "api.json thiếu $k – chạy set-secrets.ps1." } }
        $apiSecrets.Clear()
        if (-not (Test-Path $MigrationSecretFile)) { throw "Thiếu $MigrationSecretFile – chạy set-secrets.ps1 -SaveMigrationConnection (bằng chính tài khoản Windows chạy deploy)." }
        $migSecure = (Get-Content $MigrationSecretFile -Raw).Trim() | ConvertTo-SecureString   # DPAPI: only this user on this machine
        $migBuilder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder (ConvertFrom-LcSecureString $migSecure)
        $dbName = $migBuilder.InitialCatalog
        if (-not (Test-LcSqlIdentifier $dbName)) { throw 'Chuỗi kết nối migration thiếu Database=… hoặc tên CSDL không hợp lệ.' }
        if (-not $SkipBackup -and -not $BackupDir) { throw 'Cần -BackupDir (hoặc Backup.BackupDir trong cấu hình) – thư mục mà dịch vụ SQL Server ghi được; -SkipBackup chỉ cho lần cài đầu.' }

        # SQL Server version (the SQL 2014 compatibility of the migrations themselves is the migrator's job)
        $conn = New-Object System.Data.SqlClient.SqlConnection $migBuilder.ConnectionString
        $conn.Open()
        try {
            $cmd = $conn.CreateCommand()
            $cmd.CommandText = "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(32)), CAST(SERVERPROPERTY('Edition') AS nvarchar(128)), (SELECT recovery_model_desc FROM sys.databases WHERE name = DB_NAME())"
            $rd = $cmd.ExecuteReader(); [void]$rd.Read()
            $sql = Get-LcSqlServerInfo -ProductVersion $rd.GetString(0) -Edition $rd.GetString(1); $recovery = $rd.GetString(2); $rd.Close()
        } finally { $conn.Dispose() }

        Write-LcStep 'Kế hoạch'
        Write-Host "    Site / pool    : $siteName / $poolName      Worker: $svcName"
        Write-Host "    Đang chạy      : $(if (Test-IsRelease $current) { Split-Path -Parent $current } else { '(chưa có – lần cài đầu)' })"
        Write-Host "    Bản mới        : $target"
        Write-Host "    CSDL           : $dbName trên $($migBuilder.DataSource) – $($sql.Name) $($sql.Version), recovery $recovery"
        foreach ($w in $sql.Warnings) { Write-LcWarn $w }
        Write-Host ("    Sao lưu        : " + $(if ($SkipBackup) { 'BỎ QUA (-SkipBackup)' } else { "$BackupDir (COPY_ONLY)" }))
        Write-Host "    Kiểm tra       : $readyUrl + Worker --healthcheck"
        Write-Host '    Người dùng thấy trang bảo trì trong lúc sao lưu + migration.'
        if (-not $Yes -and (Read-Host "Gõ tên site '$siteName' để tiếp tục") -ne $siteName) { throw 'Đã hủy – không thay đổi gì.' }
    } catch {
        if (Test-Path $target) { Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue }
        throw
    }

    # ============================================================================ 3. stop
    Write-LcStep 'Dừng Worker và application pool, bật trang bảo trì'
    Stop-Worker
    Switch-Site $maintenance
    Write-LcOk "Đã dừng $svcName và ứng dụng; site → $maintenance"

    try {
        # ======================================================================== 4. backup
        if (-not $SkipBackup) {
            Write-LcStep "Sao lưu CSDL $dbName (COPY_ONLY)"
            $file = $BackupDir.TrimEnd('\') + '\' + (New-LcBackupFileName -Database $dbName -Type 'predeploy' -Utc (Get-Date).ToUniversalTime() -Release $releaseId)
            $conn = New-Object System.Data.SqlClient.SqlConnection $migBuilder.ConnectionString
            $conn.Open()
            try {
                $cmd = $conn.CreateCommand(); $cmd.CommandTimeout = 0
                $compress = if ($sql.HasAgent -and -not ($s.ContainsKey('Backup') -and $s.Backup.Compression -eq $false)) { ', COMPRESSION' } else { '' }   # Express: no compression
                $cmd.CommandText = "BACKUP DATABASE @db TO DISK = @file WITH COPY_ONLY, CHECKSUM, INIT, FORMAT$compress, NAME = @name;"
                [void]$cmd.Parameters.AddWithValue('@db', $dbName)
                [void]$cmd.Parameters.AddWithValue('@file', $file)
                [void]$cmd.Parameters.AddWithValue('@name', "$dbName before $releaseId")
                [void]$cmd.ExecuteNonQuery()
                Write-LcOk "Đã sao lưu: $file"
                try {
                    $v = $conn.CreateCommand(); $v.CommandTimeout = 0
                    $v.CommandText = 'RESTORE VERIFYONLY FROM DISK = @file WITH CHECKSUM;'
                    [void]$v.Parameters.AddWithValue('@file', $file)
                    [void]$v.ExecuteNonQuery()
                    Write-LcOk 'RESTORE VERIFYONLY: hợp lệ'
                } catch { Write-LcWarn "Login migration không chạy được RESTORE VERIFYONLY ($($_.Exception.Message.Split([Environment]::NewLine)[0])). Bản sao lưu đã có CHECKSUM; diễn tập khôi phục định kỳ bằng backup\restore-drill.ps1." }
            } finally { $conn.Dispose() }
        } else { Write-LcWarn 'Bỏ qua sao lưu theo -SkipBackup.' }

        # ======================================================================== 5. migrate
        Write-LcStep 'Migration CSDL (LandBase.Migrator)'
        $migEnv = @{
            Database__MigrationConnectionString = $migBuilder.ConnectionString   # this process only
            Database__RuntimeUser               = $s.Database.RuntimeUser
            Database__SystemUser                = $s.Database.SystemUser
            DOTNET_ENVIRONMENT                  = 'Production'
        }
        $code = Invoke-LcProcess -FilePath (Join-Path $target 'migrator\LandBase.Migrator.exe') -Environment $migEnv
        $migEnv.Clear()
        if ($code -ne 0) { throw "Migration thất bại (mã $code). Bước lỗi đã được rollback trong transaction của nó." }
        Write-LcOk 'Migration xong'
    } catch {
        Write-LcWarn $_.Exception.Message
        Write-LcWarn 'Chạy lại bản cũ; site KHÔNG chuyển sang bản mới.'
        Restore-Previous $current $workerWasRunning
        Add-DeployHistory $target (Split-Path -Parent $current) "$($manifest.commit)" 'failed-before-switch'
        Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue   # never served: the same package can be deployed again
        Write-LcEvent -Source 'LandCoreDeploy' -EventId 2902 -Type Error -Message "LandCore $releaseId : backup/migration failed, previous release restarted. $($_.Exception.Message)"
        throw
    } finally { $migBuilder = $null; $migSecure = $null }

    # ============================================================================ 6. switch
    Write-LcStep 'Chuyển sang bản mới'
    Switch-Site (Join-Path $target 'api')
    Set-WorkerRelease $target
    Start-Worker
    Write-LcOk "$siteName → $target\api · $svcName → $target\worker"

    # ============================================================================ 7. verify
    Write-LcStep 'Kiểm tra sau triển khai'
    $ok = Test-ApiReady
    if ($ok) { $ok = Test-WorkerHealthy $target }
    if ($ok) { Test-PublicHeaders }
    Show-StartupWarnings
    $previousRoot = if (Test-IsRelease $current) { Split-Path -Parent $current } else { '' }
    if ($ok) {
        Add-DeployHistory $target $previousRoot "$($manifest.commit)" 'deployed'
        Write-LcEvent -Source 'LandCoreDeploy' -EventId 2001 -Message "LandCore $releaseId deployed (commit $($manifest.commit)) by $env:USERDOMAIN\$env:USERNAME."
    } elseif (-not $NoAutoRollback -and $previousRoot) {
        # ======================================================================== 8. automatic file rollback
        Write-LcStep 'Bản mới không đạt kiểm tra → đưa TỆP bản trước trở lại'
        Stop-Worker
        Restore-Previous $current $true
        Add-DeployHistory $target $previousRoot "$($manifest.commit)" 'auto-rolled-back'
        $back = Test-ApiReady
        Write-LcWarn 'CSDL ĐÃ ở phiên bản mới (migration đã chạy) và KHÔNG được tự khôi phục. Nếu bản cũ báo lỗi do lược đồ mới: xem hướng dẫn "Quay lại bản trước" (khôi phục bản sao lưu COPY_ONLY ở bước 4 – cần phê duyệt, mất dữ liệu phát sinh sau thời điểm sao lưu).'
        Write-LcEvent -Source 'LandCoreDeploy' -EventId 2903 -Type Error -Message "LandCore $releaseId unhealthy after switch: files rolled back to $previousRoot ($(if ($back) { 'healthy' } else { 'UNHEALTHY' })). Database not rolled back."
        throw ("Triển khai thất bại, đã quay lại $previousRoot" + $(if ($back) { ' (đang hoạt động).' } else { ' – nhưng bản cũ cũng không đạt kiểm tra!' }))
    } else {
        Add-DeployHistory $target $previousRoot "$($manifest.commit)" 'unhealthy'
        Write-LcEvent -Source 'LandCoreDeploy' -EventId 2904 -Type Error -Message "LandCore $releaseId unhealthy after switch (no automatic rollback)."
        throw 'Bản mới không đạt kiểm tra. Xem Event Log và log JSON (LogsDir\api, LogsDir\worker); quay lại: .\deploy.ps1 -Rollback'
    }

    # ============================================================================ 9. prune old releases
    $protected = @($target, $previousRoot) + @(Read-History | Select-Object -Last 5 | ForEach-Object { $_.previous; $_.release })
    $old = @(Get-ChildItem $releases -Directory | Where-Object { $_.Name -notlike '_*' -and $protected -notcontains $_.FullName } |
        Sort-Object CreationTime -Descending | Select-Object -Skip ([Math]::Max(0, $keep - 2)))
    foreach ($d in $old) { Remove-Item $d.FullName -Recurse -Force; Write-LcOk "Dọn bản cũ $($d.Name)" }

    Write-LcStep "HOÀN TẤT – LandCore $releaseId đang chạy"
} catch {
    $exitCode = 1
    Write-Host ''
    Write-Host "LỖI: $($_.Exception.Message)" -ForegroundColor Red
} finally {
    Stop-Transcript | Out-Null
}
exit $exitCode
