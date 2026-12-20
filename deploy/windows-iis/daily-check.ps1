<#
.SYNOPSIS
  LandCore – daily check of the Windows server (ADR-107). Read-only: changes nothing.

.DESCRIPTION
  Application pool and Worker service running · GET /health/ready (from the server) · certificate expiry · free disk space ·
  last full / diff / log backups (msdb) and SQL Server Agent job failures in the last 24 h · LandCore errors in Event Viewer › Application
  in the last 24 h · Error/Critical lines in today's JSON log files. Prints OK / !! per line; exit code 1 when something needs attention.

.EXAMPLE
  .\daily-check.ps1 -SettingsFile C:\LandCore\ops\landcore.settings.psd1
#>
[CmdletBinding()]
param([string] $SettingsFile)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
if (-not $SettingsFile) { $SettingsFile = Join-Path $here 'landcore.settings.psd1' }
Import-Module (Join-Path $here 'LandCore.Iis.psm1') -Force
Assert-LcHost
$s = Read-LcSettings $SettingsFile
$issues = 0
function Bad([string] $t) { $script:issues++; Write-LcWarn $t }

Write-LcStep 'Ứng dụng'
$sm = Get-LcServerManager
$poolState = "$($sm.ApplicationPools[$s.Site.AppPoolName].State)"
if ($poolState -eq 'Started') { Write-LcOk "Pool $($s.Site.AppPoolName): Started" } else { Bad "Pool $($s.Site.AppPoolName): $poolState" }
$svc = Get-Service -Name $s.Worker.ServiceName -ErrorAction SilentlyContinue
if ($svc -and $svc.Status -eq 'Running') { Write-LcOk "$($s.Worker.ServiceName): Running" } else { Bad "$($s.Worker.ServiceName): $(if ($svc) { $svc.Status } else { 'không có' })" }
try {
    $r = Invoke-WebRequest -Uri "http://127.0.0.1:$($s.Site.LocalHealthPort)/health/ready" -UseBasicParsing -TimeoutSec 20
    $b = $r.Content | ConvertFrom-Json
    $detail = ($b.checks.PSObject.Properties | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ', '
    if ($b.status -eq 'ready') { Write-LcOk "/health/ready: ready ($detail)" } else { Bad "/health/ready: $($b.status) ($detail)" }
} catch { Bad "/health/ready: $($_.Exception.Message)" }

Write-LcStep 'Chứng chỉ và ổ đĩa'
$thumb = ([string]$s.Site.CertThumbprint) -replace '[^0-9A-Fa-f]', ''
if ($thumb) {
    $cert = Get-Item "Cert:\LocalMachine\My\$thumb" -ErrorAction SilentlyContinue
    if ($null -eq $cert) { Bad "Không thấy chứng chỉ $thumb" }
    elseif ($cert.NotAfter -lt (Get-Date).AddDays(21)) { Bad "Chứng chỉ hết hạn $($cert.NotAfter.ToString('yyyy-MM-dd')) – gia hạn ngay" }
    else { Write-LcOk "Chứng chỉ hết hạn $($cert.NotAfter.ToString('yyyy-MM-dd'))" }
} else { Bad 'Chưa cấu hình CertThumbprint' }
$drives = @($s.Site.RootPath, $s.Paths.DocumentsRoot, $s.Paths.LogsDir) + $(if ($s.ContainsKey('Backup')) { @([string]$s.Backup.BackupDir) } else { @() })
foreach ($d in ($drives | ForEach-Object { [IO.Path]::GetPathRoot($_) } | Sort-Object -Unique)) {
    $di = New-Object IO.DriveInfo $d
    $pct = [math]::Round(100 * $di.AvailableFreeSpace / $di.TotalSize, 1)
    if ($pct -lt 20) { Bad "Ổ $d còn $pct % trống" } else { Write-LcOk "Ổ $d còn $pct % trống ($([math]::Round($di.AvailableFreeSpace / 1GB, 1)) GB)" }
}

if ($s.ContainsKey('Backup')) {
    Write-LcStep 'Sao lưu'
    try {
        $c = New-LcSqlConnection -Instance $(if ($s.Backup.SqlInstance) { [string]$s.Backup.SqlInstance } else { 'localhost' }) -Database 'msdb'
        try {
            $t = Invoke-LcSql $c ("SELECT type, MAX(backup_finish_date) AS last FROM msdb.dbo.backupset WHERE database_name = @db AND is_copy_only = 0 GROUP BY type") -Parameters @{ db = $s.Database.Name } -As Table
            $limits = @{ D = @('full', 26); I = @('diff', 13); L = @('log', 1) }
            foreach ($k in 'D', 'I', 'L') {
                $row = @($t.Rows | Where-Object { $_.type -eq $k })
                if ($row.Count -eq 0) { Bad "Chưa có bản $($limits[$k][0])"; continue }
                $age = ((Get-Date) - [datetime]$row[0].last).TotalHours
                if ($age -gt $limits[$k][1]) { Bad ("Bản {0} cuối cùng cách đây {1:N1} giờ" -f $limits[$k][0], $age) } else { Write-LcOk ("Bản {0} cuối: {1:yyyy-MM-dd HH:mm}" -f $limits[$k][0], [datetime]$row[0].last) }
            }
            $failedJobs = Invoke-LcSql $c ("SELECT COUNT(*) FROM msdb.dbo.sysjobhistory h JOIN msdb.dbo.sysjobs j ON j.job_id = h.job_id WHERE j.name LIKE N'LandCore - %' AND h.step_id = 0 " +
                "AND h.run_status = 0 AND msdb.dbo.agent_datetime(h.run_date, h.run_time) > DATEADD(HOUR, -24, GETDATE())") -As Scalar
            if ($failedJobs -gt 0) { Bad "$failedJobs lần chạy job backup thất bại trong 24 giờ (SSMS › SQL Server Agent › Job Activity Monitor)" } else { Write-LcOk 'Job backup: không có lần thất bại trong 24 giờ' }
        } finally { $c.Dispose() }
    } catch { Bad "Không đọc được lịch sử backup: $($_.Exception.Message)" }
    $drills = @(Get-ChildItem (Join-Path $s.Paths.LogsDir 'backup') -Filter 'restore-drill-*.log' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime)
    if ($drills.Count -eq 0 -or $drills[-1].LastWriteTime -lt (Get-Date).AddDays(-35)) { Bad 'Chưa diễn tập khôi phục trong 35 ngày (backup\restore-drill.ps1)' }
    elseif ((Get-Content $drills[-1].FullName -Raw) -notmatch 'Kết quả: ĐẠT') { Bad "Diễn tập gần nhất không đạt: $($drills[-1].Name)" }
    else { Write-LcOk "Diễn tập khôi phục gần nhất ĐẠT: $($drills[-1].Name)" }
}

Write-LcStep 'Event Log và log JSON (24 giờ)'
$ev = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddDays(-1); Level = 1, 2 } -ErrorAction SilentlyContinue |
    Where-Object { $_.ProviderName -in 'LandCore API', $s.Worker.ServiceName, 'LandCoreDeploy', 'LandCoreBackup', 'IIS AspNetCore Module V2', 'SQLSERVERAGENT' })
if ($ev.Count) { Bad "$($ev.Count) lỗi trong Event Viewer › Application (nguồn LandCore / ANCM / SQL Agent)"; $ev | Select-Object -First 5 | ForEach-Object { Write-Host ("      [{0:MM-dd HH:mm}] {1}: {2}" -f $_.TimeCreated, $_.ProviderName, (($_.Message -split "`n")[0]).Trim()) } }
else { Write-LcOk 'Event Log: không có lỗi của LandCore' }
foreach ($comp in 'api', 'worker') {
    $today = @(Get-ChildItem (Join-Path $s.Paths.LogsDir $comp) -Filter "$comp-$(Get-Date -Format yyyyMMdd)-*.log" -ErrorAction SilentlyContinue)
    $n = 0; foreach ($f in $today) { $n += @(Select-String -LiteralPath $f.FullName -Pattern '"LogLevel":"(Error|Critical)"').Count }
    if ($n) { Bad "$comp : $n dòng Error/Critical hôm nay (tìm theo CorrelationId / traceId người dùng báo)" } else { Write-LcOk "$comp : không có Error/Critical hôm nay" }
}
Write-Host ''
if ($issues) { Write-Host "$issues mục cần xử lý." -ForegroundColor Yellow; exit 1 } else { Write-Host 'Tất cả bình thường.' -ForegroundColor Green }
