<#
.SYNOPSIS
  LandCore – restores a backup chain (full → newest diff → logs, optionally to a point in time) into a database (ADR-107).

.DESCRIPTION
  Same rules as deploy/backup/sql-restore.sh (Linux), in PowerShell + T-SQL that runs on SQL Server 2014:
  - the chain is chosen from the FILE NAMES in -BackupDir (works on a new server without msdb history – copy the files from the off-server
    folder first); copy-only pre-deployment backups are not part of a chain;
  - every file with a .sha256 next to it is checked before anything is restored;
  - new physical files in the instance's default data / log folders (RESTORE FILELISTONLY + MOVE), so a copy never collides with the source;
  - -StopAtUtc 2026-12-19T08:30:00Z (UTC = Vietnam time − 7 h) is converted to the server's local time for STOPAT;
  - an existing database is never overwritten unless -ForceOverwrite AND the name is typed again. With -TailLog the tail of the log of
    the database being overwritten is backed up first (WITH NORECOVERY) and restored last – no committed transaction is lost.
  Needs a Windows account that is sysadmin on SQL Server (restores are not done with the application or backup logins).

.EXAMPLE
  .\restore-database.ps1 -Target LandBase_tra_cuu -StopAtUtc 2026-12-19T08:30:00Z -DryRun -SettingsFile C:\LandCore\ops\landcore.settings.psd1
  .\restore-database.ps1 -Target LandBase -ForceOverwrite -TailLog -SettingsFile ...      # incident only, with written approval
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Target,
    [string] $StopAtUtc,
    [string] $BackupDir,
    [string] $SourceDatabase,
    [switch] $DryRun,
    [switch] $ForceOverwrite,
    [switch] $TailLog,
    [switch] $Yes,
    [string] $SettingsFile
)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
$kit = Split-Path -Parent $here
if (-not $SettingsFile) { $SettingsFile = Join-Path $kit 'landcore.settings.psd1' }
Import-Module (Join-Path $kit 'LandCore.Iis.psm1') -Force
$s = Read-LcSettings $SettingsFile
if (-not $SourceDatabase) { $SourceDatabase = $s.Database.Name }
if (-not $BackupDir) { $BackupDir = [string]$s.Backup.BackupDir }
$instance = if ($s.Backup.SqlInstance) { [string]$s.Backup.SqlInstance } else { 'localhost' }
foreach ($n in $Target, $SourceDatabase) { if (-not (Test-LcSqlIdentifier $n)) { throw "Tên CSDL không hợp lệ: '$n' (chỉ chữ, số, _)." } }
$stopAt = $null
if ($StopAtUtc) {
    if ($StopAtUtc -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$') { throw '-StopAtUtc phải có dạng 2026-12-19T08:30:00Z (UTC).' }
    $stopAt = [datetime]::ParseExact($StopAtUtc, "yyyy-MM-dd'T'HH:mm:ss'Z'", [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::AdjustToUniversal -bor [Globalization.DateTimeStyles]::AssumeUniversal)
}

$conn = New-LcSqlConnection -Instance $instance
try {
    $exists = (Invoke-LcSql $conn 'SELECT COUNT(*) FROM sys.databases WHERE name = @t' -Parameters @{ t = $Target } -As Scalar) -gt 0
    if ($exists -and -not $ForceOverwrite) { throw "CSDL $Target đã tồn tại. Chọn tên khác, hoặc -ForceOverwrite (ghi đè – chỉ khi sự cố, có phê duyệt)." }

    if ($TailLog) {
        if (-not ($exists -and $ForceOverwrite -and $Target -eq $SourceDatabase)) { throw '-TailLog chỉ dùng khi ghi đè chính CSDL nguồn (-Target = CSDL nguồn, -ForceOverwrite).' }
        if ($DryRun) { Write-LcWarn '-DryRun: chưa sao lưu phần đuôi log.' }
    }
    $files = @(Get-ChildItem -LiteralPath $BackupDir -File | ForEach-Object { $_.FullName })
    $chain = Select-LcBackupChain -Files $files -Database $SourceDatabase -StopAtUtc $stopAt
    if ($null -eq $chain) { throw "Không có bản full nào của $SourceDatabase trong $BackupDir trước thời điểm đã chọn." }

    Write-LcStep "Kế hoạch khôi phục vào $Target ($instance)"
    Write-Host "    full : $($chain.Full.Name)"
    if ($chain.Diff) { Write-Host "    diff : $($chain.Diff.Name)" }
    foreach ($l in $chain.Logs) { Write-Host "    log  : $($l.Name)" }
    if ($TailLog) { Write-Host '    log  : (phần đuôi log sao lưu ngay trước khi khôi phục)' }
    if ($stopAt -and -not $chain.CoversStopAt -and -not $TailLog) { Write-LcWarn "Chưa có bản log nào sau $StopAtUtc – dữ liệu chỉ tới bản log cuối cùng." }
    $chainFiles = @($chain.Full) + @($chain.Diff | Where-Object { $_ }) + @($chain.Logs)
    foreach ($f in $chainFiles) {
        $sum = "$($f.Path).sha256"
        if (-not (Test-Path -LiteralPath $sum)) { Write-LcWarn "Không có $([IO.Path]::GetFileName($sum)) – bỏ qua kiểm tra checksum tệp này."; continue }
        $want = ((Get-Content -LiteralPath $sum -Raw).Trim() -split '\s+')[0]
        if ((Get-FileHash -LiteralPath $f.Path -Algorithm SHA256).Hash -ne $want.ToUpperInvariant()) { throw "Sai checksum: $($f.Name)" }
    }
    Write-LcOk 'Checksum các tệp khớp'
    if ($DryRun) { Write-LcOk '-DryRun: không khôi phục.'; return }
    if ($exists -and -not $Yes -and (Read-Host "GHI ĐÈ CSDL $Target – gõ lại tên CSDL để xác nhận") -ne $Target) { throw 'Đã hủy.' }

    $started = Get-Date
    $tailFile = $null
    if ($exists) {
        Write-LcStep "Ngắt kết nối khỏi $Target"
        Invoke-LcSql $conn "ALTER DATABASE $('[' + $Target + ']') SET SINGLE_USER WITH ROLLBACK IMMEDIATE;"
        if ($TailLog) {
            $tailFile = Join-Path $BackupDir (New-LcBackupFileName -Database $SourceDatabase -Type 'log' -Utc (Get-Date).ToUniversalTime())
            Invoke-LcSql $conn "BACKUP LOG $('[' + $Target + ']') TO DISK = @f WITH CHECKSUM, NORECOVERY, INIT, FORMAT;" -Parameters @{ f = $tailFile }
            Write-LcOk "Đuôi log: $tailFile"
        }
    }
    $stopLocal = $null
    if ($stopAt) {
        $stopLocal = Invoke-LcSql $conn 'SELECT DATEADD(MINUTE, DATEDIFF(MINUTE, SYSUTCDATETIME(), SYSDATETIME()), @u)' -Parameters @{ u = $stopAt } -As Scalar
    }

    # new physical file names per logical file, in the instance's default folders (SERVERPROPERTY exists since SQL Server 2012)
    $list = Invoke-LcSql $conn 'RESTORE FILELISTONLY FROM DISK = @f' -Parameters @{ f = $chain.Full.Path } -As Table
    $dataPath = [string](Invoke-LcSql $conn "SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(260))" -As Scalar)
    $logPath = [string](Invoke-LcSql $conn "SELECT CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(260))" -As Scalar)
    $move = @(); $p = @{ full = $chain.Full.Path }; $i = 0
    foreach ($r in $list.Rows) {
        $i++
        $ext = if ($r.Type -eq 'L') { '.ldf' } elseif ([int64]$r.FileId -eq 1) { '.mdf' } else { '.ndf' }
        $folder = if ($r.Type -eq 'L') { $logPath } else { $dataPath }
        $p["l$i"] = [string]$r.LogicalName
        $p["p$i"] = (Join-Path $folder "$Target`_$($r.FileId)$ext")
        $move += "MOVE @l$i TO @p$i"
    }
    $replace = if ($exists) { ', REPLACE' } else { '' }
    $q = '[' + $Target + ']'
    Write-LcStep 'Khôi phục'
    Invoke-LcSql $conn "RESTORE DATABASE $q FROM DISK = @full WITH NORECOVERY, CHECKSUM, STATS = 25$replace, $($move -join ', ');" -Parameters $p
    Write-LcOk "full $($chain.Full.Name)"
    if ($chain.Diff) {
        Invoke-LcSql $conn "RESTORE DATABASE $q FROM DISK = @f WITH NORECOVERY, CHECKSUM;" -Parameters @{ f = $chain.Diff.Path }
        Write-LcOk "diff $($chain.Diff.Name)"
    }
    $logs = @($chain.Logs | ForEach-Object { $_.Path })
    if ($tailFile) { $logs += $tailFile }
    foreach ($l in $logs) {
        if ($stopLocal) { Invoke-LcSql $conn "RESTORE LOG $q FROM DISK = @f WITH NORECOVERY, CHECKSUM, STOPAT = @s;" -Parameters @{ f = $l; s = $stopLocal } }
        else { Invoke-LcSql $conn "RESTORE LOG $q FROM DISK = @f WITH NORECOVERY, CHECKSUM;" -Parameters @{ f = $l } }
    }
    if ($logs.Count) { Write-LcOk "$($logs.Count) bản log" }
    Invoke-LcSql $conn "RESTORE DATABASE $q WITH RECOVERY;"
    if ($exists) { Invoke-LcSql $conn "ALTER DATABASE $q SET MULTI_USER;" }
    Write-LcOk ("Khôi phục {0} xong sau {1:N0} giây" -f $Target, ((Get-Date) - $started).TotalSeconds)
    if ($Target -eq $SourceDatabase) {
        Write-LcWarn 'Đã ghi đè CSDL production: chạy lại migrator một lần (deploy cùng bản) để gắn lại user vào vai trò nếu máy chủ mới; khởi động pool + Worker; ghi biên bản sự cố.'
    }
} finally { $conn.Dispose() }
