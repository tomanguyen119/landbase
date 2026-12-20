<#
.SYNOPSIS
  LandCore – installs the backup schedule on the Windows server (ADR-107): SQL Server Agent jobs + Windows scheduled tasks.

.DESCRIPTION
  SQL Server Agent (Standard edition) – T-SQL steps, run by the Agent service account (no stored password needed):
    "LandCore - backup full"  daily 01:15        BACKUP DATABASE … WITH CHECKSUM, COMPRESSION [, ENCRYPTION] + RESTORE VERIFYONLY
    "LandCore - backup diff"  07:15, 13:15, 19:15  DIFFERENTIAL, same options
    "LandCore - backup log"   every 15 minutes    BACKUP LOG (refuses SIMPLE recovery / no full yet) → RPO ≤ 15 minutes
    File names: <db>_<full|diff|log>_<yyyyMMddTHHmmssZ>.<bak|dif|trn> (same as deploy/backup on Linux). A failed job writes to the Windows
    Application log (notify_level_eventlog = on failure) and retries once after 5 minutes.
  Windows Task Scheduler:
    "LandCore - backup copy"  every 30 minutes    backup-files.ps1: .sha256 files, copy to Backup.OffsiteDir, incremental copy of the
                                                 document store, retention (never the newest full chain), staleness warning in Event Log.
    "LandCore - restore drill" weekly (optional, -DrillUser): restore-drill.ps1 – needs a Windows account that is sysadmin on SQL Server.
  The scripts, module and settings are copied to <RootPath>\ops so the tasks do not depend on the unpacked kit.

.EXAMPLE
  .\install-backup-jobs.ps1 -SettingsFile ..\landcore.settings.psd1 -SetRecoveryFull
  .\install-backup-jobs.ps1 -SettingsFile ..\landcore.settings.psd1 -DrillUser 'CONGTY\svc-landcore-drill'
#>
[CmdletBinding()]
param(
    [string] $SettingsFile,
    [switch] $SetRecoveryFull,
    [switch] $SkipAgentJobs,
    [string] $DrillUser
)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
$kit = Split-Path -Parent $here
if (-not $SettingsFile) { $SettingsFile = Join-Path $kit 'landcore.settings.psd1' }
Import-Module (Join-Path $kit 'LandCore.Iis.psm1') -Force
Assert-LcHost
$s = Read-LcSettings $SettingsFile
if (-not $s.ContainsKey('Backup')) { throw "Thiếu mục Backup trong $SettingsFile" }
$b = $s.Backup
$db = $s.Database.Name
$instance = if ($b.SqlInstance) { [string]$b.SqlInstance } else { 'localhost' }

# ---------------------------------------------------------------- SQL Server checks
Write-LcStep "SQL Server $instance – CSDL $db"
$conn = New-LcSqlConnection -Instance $instance -Database 'msdb'
try {
    $info = Invoke-LcSql $conn "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(32)) AS V, CAST(SERVERPROPERTY('Edition') AS nvarchar(128)) AS E, IS_SRVROLEMEMBER('sysadmin') AS SA, (SELECT recovery_model_desc FROM sys.databases WHERE name = @db) AS R, CAST(SERVERPROPERTY('InstanceName') AS nvarchar(128)) AS I" -Parameters @{ db = $db } -As Table
    $row = $info.Rows[0]
    if ($row.SA -ne 1) { throw 'Tài khoản Windows đang chạy không phải sysadmin trên SQL Server – chạy bằng tài khoản DBA.' }
    if ($row.R -is [DBNull]) { throw "Không có CSDL $db trên $instance." }
    $sql = Get-LcSqlServerInfo -ProductVersion $row.V -Edition $row.E
    Write-LcOk "$($sql.Name) $($sql.Version) $($row.E) · recovery $($row.R)"
    foreach ($w in $sql.Warnings) { Write-LcWarn $w }
    if (-not $sql.HasAgent -and -not $SkipAgentJobs) { throw 'Bản Express không có SQL Server Agent: dùng -SkipAgentJobs và lập lịch backup bằng Task Scheduler (deploy/backup trên Linux là mẫu).' }
    if ($row.R -eq 'SIMPLE') {
        if ($SetRecoveryFull) {
            Invoke-LcSql $conn "DECLARE @sql nvarchar(400) = N'ALTER DATABASE ' + QUOTENAME(@db) + N' SET RECOVERY FULL;'; EXEC sys.sp_executesql @sql;" -Parameters @{ db = $db }
            Write-LcOk "Đã chuyển $db sang RECOVERY FULL – chạy job full ngay (bên dưới) để bắt đầu chuỗi log."
        } else { Write-LcWarn "$db đang ở SIMPLE: job log sẽ báo lỗi. Thêm -SetRecoveryFull (cần phê duyệt; log giao dịch phải được backup đều đặn)." }
    }
    $instanceName = if ($row.I -is [DBNull]) { $null } else { [string]$row.I }
} finally { $conn.Dispose() }

# backup folder (on this server): written by the SQL Server service, read by the copy task; nobody else
$dir = [string]$b.BackupDir
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
$sqlSvc = if ($instanceName) { "NT SERVICE\MSSQL`$$instanceName" } else { 'NT SERVICE\MSSQLSERVER' }
Set-LcRestrictedAcl -Path $dir -Grant @{ $sqlSvc = 'M' }
Write-LcOk "$dir : Administrators, SYSTEM, $sqlSvc"

# ---------------------------------------------------------------- SQL Server Agent jobs
if (-not $SkipAgentJobs) {
    Write-LcStep 'Job SQL Server Agent'
    $agent = if ($instanceName) { "SQLAgent`$$instanceName" } else { 'SQLSERVERAGENT' }
    $svc = Get-Service -Name $agent -ErrorAction SilentlyContinue
    if ($null -eq $svc) { throw "Không thấy dịch vụ $agent." }
    if ($svc.StartType -ne 'Automatic') { Set-Service -Name $agent -StartupType Automatic; Write-LcOk "$agent → Automatic" }
    if ($svc.Status -ne 'Running') { Start-Service -Name $agent; Write-LcOk "Đã khởi động $agent" }

    $jobs = @(
        @{ Name = 'LandCore - backup full'; Type = 'full'; Schedule = @{ freq_type = 4; freq_interval = 1; freq_subday_type = 1; freq_subday_interval = 0; active_start_time = 11500; active_end_time = 235959 } },
        @{ Name = 'LandCore - backup diff'; Type = 'diff'; Schedule = @{ freq_type = 4; freq_interval = 1; freq_subday_type = 8; freq_subday_interval = 6; active_start_time = 71500; active_end_time = 191500 } },
        @{ Name = 'LandCore - backup log'; Type = 'log'; Schedule = @{ freq_type = 4; freq_interval = 1; freq_subday_type = 4; freq_subday_interval = 15; active_start_time = 500; active_end_time = 235959 } }
    )
    $conn = New-LcSqlConnection -Instance $instance -Database 'msdb'
    try {
        $owner = Invoke-LcSql $conn 'SELECT SUSER_SNAME(0x01)' -As Scalar   # the built-in sa principal, even when renamed / disabled
        foreach ($j in $jobs) {
            $step = New-LcBackupStepSql -Database $db -Type $j.Type -BackupDir $dir -Compression ([bool]$b.Compression) -EncryptCertificate ([string]$b.EncryptCertificate)
            if ((Invoke-LcSql $conn 'SELECT COUNT(*) FROM msdb.dbo.sysjobs WHERE name = @n' -Parameters @{ n = $j.Name } -As Scalar) -gt 0) {
                Invoke-LcSql $conn 'EXEC msdb.dbo.sp_delete_job @job_name = @n, @delete_history = 0' -Parameters @{ n = $j.Name }
            }
            Invoke-LcSql $conn ('EXEC msdb.dbo.sp_add_job @job_name = @n, @description = @d, @owner_login_name = @o, @category_name = N''Database Maintenance'', ' +
                '@notify_level_eventlog = 2, @enabled = 1') -Parameters @{ n = $j.Name; d = "LandCore ADR-107: $($j.Type) backup of [$db] to $dir. Recreated by install-backup-jobs.ps1."; o = $owner }
            Invoke-LcSql $conn ('EXEC msdb.dbo.sp_add_jobstep @job_name = @n, @step_name = N''backup'', @subsystem = N''TSQL'', @database_name = N''master'', ' +
                '@command = @c, @retry_attempts = 1, @retry_interval = 5, @on_success_action = 1, @on_fail_action = 2') -Parameters @{ n = $j.Name; c = $step }
            $p = @{ n = $j.Name; sn = "$($j.Name) schedule" }; foreach ($k in $j.Schedule.Keys) { $p[$k] = $j.Schedule[$k] }
            Invoke-LcSql $conn ('EXEC msdb.dbo.sp_add_jobschedule @job_name = @n, @name = @sn, @enabled = 1, @freq_type = @freq_type, @freq_interval = @freq_interval, ' +
                '@freq_subday_type = @freq_subday_type, @freq_subday_interval = @freq_subday_interval, @active_start_time = @active_start_time, @active_end_time = @active_end_time') -Parameters $p
            Invoke-LcSql $conn 'EXEC msdb.dbo.sp_add_jobserver @job_name = @n, @server_name = N''(local)''' -Parameters @{ n = $j.Name }
            Write-LcOk $j.Name
        }
        $hasFull = Invoke-LcSql $conn "SELECT COUNT(*) FROM msdb.dbo.backupset WHERE database_name = @db AND type = 'D' AND is_copy_only = 0" -Parameters @{ db = $db } -As Scalar
        if ($hasFull -eq 0) {
            Invoke-LcSql $conn 'EXEC msdb.dbo.sp_start_job @job_name = N''LandCore - backup full'''
            Write-LcOk 'Chưa có bản full nào: đã chạy job full ngay (xem lịch sử job trong SSMS › SQL Server Agent › Jobs).'
        }
    } finally { $conn.Dispose() }
}

# ---------------------------------------------------------------- stable copy of the scripts
Write-LcStep 'Chép script vận hành vào RootPath\ops'
$ops = Join-Path $s.Site.RootPath 'ops'
New-Item -ItemType Directory -Path (Join-Path $ops 'backup') -Force | Out-Null
if ((Resolve-Path $kit).Path.TrimEnd('\') -ne (Resolve-Path $ops).Path.TrimEnd('\')) {   # not when run from the ops copy itself
    Copy-Item (Join-Path $kit 'LandCore.Iis.psm1') $ops -Force
    Copy-Item (Join-Path $here '*.ps1') (Join-Path $ops 'backup') -Force
    Copy-Item (Join-Path $kit 'daily-check.ps1') $ops -Force
}
$opsSettings = Join-Path $ops 'landcore.settings.psd1'
if ((Resolve-Path $SettingsFile).Path -ne $opsSettings) { Copy-Item $SettingsFile $opsSettings -Force }   # may already be the ops copy
Set-LcRestrictedAcl -Path $ops    # Administrators + SYSTEM only: the tasks run these scripts with high rights
Write-LcOk $ops

# ---------------------------------------------------------------- scheduled tasks
Write-LcStep 'Tác vụ theo lịch (Task Scheduler)'
$ps = Join-Path $env:windir 'System32\WindowsPowerShell\v1.0\powershell.exe'
$settingsCopy = Join-Path $ops 'landcore.settings.psd1'
$taskSettings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit (New-TimeSpan -Hours 3) -MultipleInstances IgnoreNew -StartWhenAvailable
$copyAction = New-ScheduledTaskAction -Execute $ps -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$ops\backup\backup-files.ps1`" -SettingsFile `"$settingsCopy`""
# WS2016: omit -RepetitionDuration to repeat indefinitely ([TimeSpan]::MaxValue is rejected there)
$copyTrigger = New-ScheduledTaskTrigger -Once -At (Get-Date).Date.AddMinutes(20) -RepetitionInterval (New-TimeSpan -Minutes 30)
$taskUser = if ($b.TaskUser) { [string]$b.TaskUser } else { 'SYSTEM' }
if ($taskUser -eq 'SYSTEM') {
    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    Register-ScheduledTask -TaskName 'LandCore - backup copy' -TaskPath '\LandCore\' -Action $copyAction -Trigger $copyTrigger -Settings $taskSettings -Principal $principal -Force | Out-Null
} else {
    $cred = Get-Credential -UserName $taskUser -Message "Mật khẩu của $taskUser (tài khoản chạy tác vụ sao chép ra $($b.OffsiteDir))"
    Register-ScheduledTask -TaskName 'LandCore - backup copy' -TaskPath '\LandCore\' -Action $copyAction -Trigger $copyTrigger -Settings $taskSettings `
        -User $cred.UserName -Password $cred.GetNetworkCredential().Password -RunLevel Highest -Force | Out-Null
    Add-LcAcl -Path $dir -Principal $taskUser -Right 'M'
}
Write-LcOk "\LandCore\LandCore - backup copy (30 phút / lần, chạy bằng $taskUser)"
if (-not $b.OffsiteDir) { Write-LcWarn 'Backup.OffsiteDir trống: bản sao lưu chỉ nằm trên máy chủ này – KHÔNG đạt yêu cầu DR. Cấu hình ổ mạng / NAS rồi chạy lại.' }

if ($DrillUser) {
    $cred = Get-Credential -UserName $DrillUser -Message "Mật khẩu của $DrillUser (phải là sysadmin trên SQL Server)"
    $drillAction = New-ScheduledTaskAction -Execute $ps -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$ops\backup\restore-drill.ps1`" -SettingsFile `"$settingsCopy`""
    $drillTrigger = New-ScheduledTaskTrigger -Weekly -DaysOfWeek Sunday -At '04:30'
    Register-ScheduledTask -TaskName 'LandCore - restore drill' -TaskPath '\LandCore\' -Action $drillAction -Trigger $drillTrigger -Settings $taskSettings `
        -User $cred.UserName -Password $cred.GetNetworkCredential().Password -RunLevel Highest -Force | Out-Null
    Add-LcAcl -Path $ops -Principal $DrillUser -Right 'RX'
    Write-LcOk "\LandCore\LandCore - restore drill (Chủ nhật 04:30, chạy bằng $DrillUser)"
} else {
    Write-LcWarn 'Chưa lập lịch diễn tập khôi phục: chạy tay mỗi tháng .\restore-drill.ps1 (tài khoản sysadmin) hoặc chạy lại với -DrillUser.'
}
Write-LcStep 'Xong – kiểm tra: SSMS › SQL Server Agent › Jobs (lịch sử), Task Scheduler › LandCore, thư mục log backup trong LogsDir\backup.'
