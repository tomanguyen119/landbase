<#
.SYNOPSIS
  LandCore – after the SQL Server Agent backups: checksums, off-server copy, document store copy, retention, staleness alarm (ADR-107).

.DESCRIPTION
  Run every 30 minutes by the scheduled task "LandCore - backup copy" (install-backup-jobs.ps1); can be run by hand.
   1. <file>.sha256 for every finished backup file of the database (same format as sha256sum on Linux).
   2. Backup.OffsiteDir (UNC share / NAS / other disk): copies new backup files + .sha256 with robocopy – never deletes there except by
      retention (step 4); checks the size of each copied file.
   3. Backup.DocumentsBackupDir: incremental copy of the document store (Paths.DocumentsRoot). Stored files are immutable (new versions are new
      files), so copying without deleting keeps every version; nothing is removed at the destination.
   4. Retention: local files older than LocalRetentionDays, off-server older than OffsiteRetentionDays – never the newest full backup and the
      chain after it (Select-LcPrunableBackups). Copy-only pre-deployment backups expire by age only.
   5. Staleness: Event Log warning (LandCoreBackup, 3002) when the newest full is older than 26 h or, in FULL recovery, the newest log backup
      older than 45 min. Any failure: Event Log error 3001 and exit code 1. Log: <LogsDir>\backup\backup-files-<date>.log.
#>
[CmdletBinding()]
param([string] $SettingsFile)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
$kit = Split-Path -Parent $here
if (-not $SettingsFile) { $SettingsFile = Join-Path $kit 'landcore.settings.psd1' }
Import-Module (Join-Path $kit 'LandCore.Iis.psm1') -Force
$s = Read-LcSettings $SettingsFile
$b = $s.Backup
$db = $s.Database.Name
$dir = [string]$b.BackupDir
$logDir = Join-Path $s.Paths.LogsDir 'backup'
if (-not (Test-Path $logDir)) { New-Item -ItemType Directory -Path $logDir -Force | Out-Null }
$logFile = Join-Path $logDir ("backup-files-{0:yyyyMMdd}.log" -f (Get-Date))
function Log([string] $Text) { $line = '{0:yyyy-MM-ddTHH:mm:ss} {1}' -f (Get-Date), $Text; Add-Content -Path $logFile -Value $line -Encoding UTF8; Write-Host $line }

$mutex = New-Object Threading.Mutex($false, 'Global\LandCoreBackupFiles')
if (-not $mutex.WaitOne(0)) { Log 'Lần chạy trước chưa xong – bỏ qua.'; exit 0 }
$failed = $false
try {
    $now = (Get-Date).ToUniversalTime()
    $mine = { param($folder) @(Get-ChildItem -LiteralPath $folder -File | Where-Object { $null -ne (Get-LcBackupInfo -FileName $_.Name -Database $db) }) }

    # ---- 1. checksums (files still being written are skipped: they cannot be opened exclusively)
    foreach ($f in (& $mine $dir)) {
        $sumFile = "$($f.FullName).sha256"
        if (Test-Path -LiteralPath $sumFile) { continue }
        if ($f.LastWriteTimeUtc -gt $now.AddMinutes(-2)) { continue }
        try { $h = [IO.File]::Open($f.FullName, 'Open', 'Read', 'None'); $h.Dispose() } catch { continue }
        $hash = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        [IO.File]::WriteAllText($sumFile, "$hash  $($f.Name)`n", (New-Object Text.ASCIIEncoding))
        Log "sha256 $($f.Name)"
    }

    # ---- 2. off-server copy
    if ($b.OffsiteDir) {
        $off = [string]$b.OffsiteDir
        if (-not (Test-Path -LiteralPath $off)) { New-Item -ItemType Directory -Path $off -Force | Out-Null }
        $ready = @(& $mine $dir | Where-Object { Test-Path -LiteralPath "$($_.FullName).sha256" })   # only files with a checksum are complete
        foreach ($f in $ready) {
            $dest = Join-Path $off $f.Name
            if ((Test-Path -LiteralPath $dest) -and (Get-Item -LiteralPath $dest).Length -eq $f.Length -and (Test-Path -LiteralPath "$dest.sha256")) { continue }
            & robocopy $dir $off $f.Name "$($f.Name).sha256" /R:2 /W:10 /NP /NFL /NDL /NJH /NJS | Out-Null
            if ($LASTEXITCODE -ge 8) { throw "robocopy $($f.Name) → $off thất bại (mã $LASTEXITCODE)" }
            if ((Get-Item -LiteralPath $dest).Length -ne $f.Length) { throw "Bản sao $dest khác kích thước bản gốc." }
            Log "offsite $($f.Name)"
        }
    }

    # ---- 3. document store
    if ($b.DocumentsBackupDir) {
        & robocopy $s.Paths.DocumentsRoot ([string]$b.DocumentsBackupDir) /E /XO /COPY:DAT /DCOPY:T /R:2 /W:10 /NP /NFL /NDL /NJH | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "robocopy kho tệp thất bại (mã $LASTEXITCODE)" }
        Log "documents → $($b.DocumentsBackupDir) (robocopy $LASTEXITCODE)"
    }

    # ---- 4. retention
    $targets = @(@{ Dir = $dir; Days = [int]$b.LocalRetentionDays })
    if ($b.OffsiteDir) { $targets += @{ Dir = [string]$b.OffsiteDir; Days = [int]$b.OffsiteRetentionDays } }
    foreach ($t in $targets) {
        foreach ($f in (Select-LcPrunableBackups -Files (& $mine $t.Dir) -Database $db -NowUtc $now -RetentionDays $t.Days)) {
            Remove-Item -LiteralPath $f.FullName -Force
            Remove-Item -LiteralPath "$($f.FullName).sha256" -Force -ErrorAction SilentlyContinue
            Log "retention: đã xóa $($f.Name) ($($t.Dir))"
        }
    }

    # ---- 5. staleness
    $all = @(& $mine $dir | ForEach-Object { Get-LcBackupInfo -FileName $_.Name -Database $db })
    $fulls = @($all | Where-Object { $_.Type -eq 'full' } | Sort-Object Stamp)
    $lastFull = if ($fulls.Count) { $fulls[-1] } else { $null }
    $lastLog = @($all | Where-Object { $_.Type -eq 'log' } | Sort-Object Stamp)
    $problems = @()
    if ($null -eq $lastFull -or $lastFull.Utc -lt $now.AddHours(-26)) { $problems += 'không có bản full trong 26 giờ qua' }
    try {
        $c = New-LcSqlConnection -Instance $(if ($b.SqlInstance) { [string]$b.SqlInstance } else { 'localhost' })
        try { $recovery = Invoke-LcSql $c 'SELECT recovery_model_desc FROM sys.databases WHERE name = @db' -Parameters @{ db = $db } -As Scalar } finally { $c.Dispose() }
    } catch { $recovery = 'unknown' }
    if ($recovery -eq 'FULL' -and ($lastLog.Count -eq 0 -or $lastLog[-1].Utc -lt $now.AddMinutes(-45))) { $problems += 'không có bản log trong 45 phút qua' }
    if ($problems) {
        $msg = "LandCore backup cũ: $($problems -join '; ') (thư mục $dir). Kiểm tra SQL Server Agent › Jobs › LandCore - backup *."
        Log "CẢNH BÁO $msg"
        Write-LcEvent -Source 'LandCoreBackup' -EventId 3002 -Type Warning -Message $msg
    }
    Log 'Xong.'
} catch {
    $failed = $true
    Log "LỖI: $($_.Exception.Message)"
    Write-LcEvent -Source 'LandCoreBackup' -EventId 3001 -Type Error -Message "LandCore backup-files.ps1 thất bại: $($_.Exception.Message)"
} finally {
    $mutex.ReleaseMutex(); $mutex.Dispose()
}
if ($failed) { exit 1 }
