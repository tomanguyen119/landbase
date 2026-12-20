<#
.SYNOPSIS
  LandCore – restore drill (ADR-107): restores the newest backup chain into a scratch database, checks it, records the result and the time
  it took (RTO evidence), then drops the scratch database. Never touches the production database.

.DESCRIPTION
  Same checks as deploy/backup/restore-test.sh (Linux):
   1. restore-database.ps1 into <db>_restoretest_<time> (checksums of the files, full → diff → logs);
   2. RESTRICTED_USER at once (the application logins exist in the copy with the same SIDs);
   3. DBCC CHECKDB WITH NO_INFOMSGS, ALL_ERRORMSGS;
   4. schema version (dbo.SchemaVersion) and number of tables compared with the production database;
   5. rows of the 15 largest tables and core.Tenant / core.LegalEntity / core.AppUser (sys.partitions – independent of row-level security).
  Report: <LogsDir>\backup\restore-drill-<time>.log – result ĐẠT / KHÔNG ĐẠT, exit code 0 / 1, Event Log LandCoreBackup 3100 / 3101.
  Needs a Windows account that is sysadmin on SQL Server. -KeepRestored keeps the copy for inspection (drop it afterwards).

.EXAMPLE
  .\restore-drill.ps1 -SettingsFile C:\LandCore\ops\landcore.settings.psd1
#>
[CmdletBinding()]
param([string] $SettingsFile, [string] $StopAtUtc, [switch] $KeepRestored)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
$kit = Split-Path -Parent $here
if (-not $SettingsFile) { $SettingsFile = Join-Path $kit 'landcore.settings.psd1' }
Import-Module (Join-Path $kit 'LandCore.Iis.psm1') -Force
$s = Read-LcSettings $SettingsFile
$db = $s.Database.Name
$instance = if ($s.Backup.SqlInstance) { [string]$s.Backup.SqlInstance } else { 'localhost' }
$scratch = '{0}_restoretest_{1:yyyyMMddHHmmss}' -f $db, (Get-Date).ToUniversalTime()
$logDir = Join-Path $s.Paths.LogsDir 'backup'
$report = Join-Path $logDir ('restore-drill-{0:yyyyMMdd-HHmmss}.log' -f (Get-Date))
Start-Transcript -Path $report | Out-Null
$fail = $false
$started = Get-Date
try {
    Write-Host "Diễn tập khôi phục $(Get-Date -Format s) – nguồn $db trên $instance → $scratch"
    $restoreArgs = @{ Target = $scratch; SourceDatabase = $db; SettingsFile = $SettingsFile; Yes = $true }
    if ($StopAtUtc) { $restoreArgs.StopAtUtc = $StopAtUtc }
    & (Join-Path $here 'restore-database.ps1') @restoreArgs
    $restoreSeconds = ((Get-Date) - $started).TotalSeconds
    $q = "[$scratch]"
    $conn = New-LcSqlConnection -Instance $instance
    try {
        Invoke-LcSql $conn "ALTER DATABASE $q SET RESTRICTED_USER WITH ROLLBACK IMMEDIATE;"

        Write-LcStep '1. DBCC CHECKDB'
        try { Invoke-LcSql $conn "DBCC CHECKDB($q) WITH NO_INFOMSGS, ALL_ERRORMSGS;"; Write-LcOk 'Không phát hiện hỏng dữ liệu' }
        catch { $fail = $true; Write-LcWarn "CHECKDB báo lỗi: $($_.Exception.Message)" }

        Write-LcStep '2. Phiên bản schema và số bảng'
        $vr = Invoke-LcSql $conn "SELECT ISNULL(MAX(Version), 0) FROM $q.dbo.SchemaVersion" -As Scalar
        $vs = try { Invoke-LcSql $conn "SELECT ISNULL(MAX(Version), 0) FROM [$db].dbo.SchemaVersion" -As Scalar } catch { '?' }
        Write-Host "    bản khôi phục V$vr – CSDL nguồn hiện tại V$vs"
        if ([int]$vr -le 0) { $fail = $true; Write-LcWarn 'Không có migration nào trong bản khôi phục' }
        elseif ("$vr" -ne "$vs") { Write-LcWarn 'Khác phiên bản – bình thường nếu đã nâng cấp sau thời điểm backup.' }
        $tr = Invoke-LcSql $conn "SELECT COUNT(*) FROM $q.sys.tables" -As Scalar
        $ts = try { Invoke-LcSql $conn "SELECT COUNT(*) FROM [$db].sys.tables" -As Scalar } catch { '?' }
        Write-Host "    số bảng: khôi phục $tr – nguồn $ts"
        if ([int]$tr -le 0) { $fail = $true; Write-LcWarn 'Bản khôi phục không có bảng' }

        Write-LcStep '3. Số dòng (sys.partitions)'
        $counts = { param($d) "SELECT s.name + '.' + t.name AS TableName, SUM(p.rows) AS RowCnt FROM [$d].sys.tables t JOIN [$d].sys.schemas s ON s.schema_id = t.schema_id JOIN [$d].sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1) GROUP BY s.name, t.name" }
        $top = Invoke-LcSql $conn "SELECT TOP 15 r.TableName, r.RowCnt AS Restored, s.RowCnt AS Source FROM ($(& $counts $scratch)) r LEFT JOIN ($(& $counts $db)) s ON s.TableName = r.TableName ORDER BY r.RowCnt DESC, r.TableName" -As Table
        $top | Format-Table -AutoSize | Out-String -Width 160 | Write-Host
        foreach ($t in 'core.Tenant', 'core.LegalEntity', 'core.AppUser') {
            $n = Invoke-LcSql $conn "SELECT SUM(p.rows) FROM $q.sys.partitions p WHERE p.object_id = OBJECT_ID(@o) AND p.index_id IN (0, 1)" -Parameters @{ o = "$scratch.$t" } -As Scalar
            Write-Host "    $t : $(if ($n -is [DBNull]) { 'không có bảng' } else { $n })"
        }
    } finally { $conn.Dispose() }
    $result = if ($fail) { 'KHÔNG ĐẠT' } else { 'ĐẠT' }
    Write-Host ("== Kết quả: {0} – khôi phục {1:N0} s, tổng {2:N0} s" -f $result, $restoreSeconds, ((Get-Date) - $started).TotalSeconds)
} catch {
    $fail = $true
    Write-Host "LỖI: $($_.Exception.Message)" -ForegroundColor Red
} finally {
    # also after a failed restore (the scratch database is then left in RESTORING state)
    if (-not $KeepRestored) {
        try {
            $c = New-LcSqlConnection -Instance $instance
            try { Invoke-LcSql $c "IF DB_ID(@d) IS NOT NULL BEGIN IF DATABASEPROPERTYEX(@d, 'Status') = 'ONLINE' ALTER DATABASE [$scratch] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$scratch]; END" -Parameters @{ d = $scratch } }
            finally { $c.Dispose() }
        } catch { Write-LcWarn "Không xóa được $scratch : $($_.Exception.Message)" }
    } else { Write-LcWarn "Giữ lại $scratch theo -KeepRestored – nhớ DROP DATABASE sau khi xem." }
    Stop-Transcript | Out-Null
}
if ($fail) { Write-LcEvent -Source 'LandCoreBackup' -EventId 3101 -Type Error -Message "LandCore restore drill KHÔNG ĐẠT – biên bản $report" ; exit 1 }
Write-LcEvent -Source 'LandCoreBackup' -EventId 3100 -Message "LandCore restore drill ĐẠT – biên bản $report"
exit 0
