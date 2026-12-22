# LandCore – shared helpers for the Windows Server / IIS deployment scripts (ADR-107).
# Target: Windows PowerShell 5.1 (powershell.exe) as Administrator on Windows Server 2016. Pure functions (no IIS, registry, ACL or SQL)
# also run under PowerShell 7 on Linux so the Pester tests (tests/LandCore.Iis.Tests.ps1) can run in CI.
# Never writes a secret value to the console, a transcript or a log: only setting NAMES are printed.
Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

# ======================================================================================================================== settings
# Secret settings: set with set-secrets.ps1 into the ACL-protected JSON files, never in the .psd1 file, the pool or the service registry.
# A name is secret when its last segment contains password/secret or ends with a key/token word, or it belongs to a key ring
# (Pii__Keys__<id>, AiSecrets__<name>). "Pii__ActiveKeyId" and "ApiKeys__PermitPerMinute" are not secret.
function Test-LcSecretName {
    [CmdletBinding()] [OutputType([bool])]
    param([Parameter(Mandatory)] [AllowEmptyString()] [string] $Name)
    if ($Name -match '(?i)^(pii__keys__|aisecrets__)') { return $true }
    $last = ($Name -split '__')[-1]
    if ($last -match '(?i)^secretsfile$') { return $false }   # Hosting__SecretsFile is the path of the secrets file, not a secret
    return [bool]($last -match '(?i)(password|secret)' -or $last -match '(?i)(signingkey|connectionstring|hashkey|apikey|api_key|accesskey|token)$')
}

# "Database__ConnectionString" (environment-variable form) → "Database:ConnectionString" (configuration key, used in the JSON secrets file).
function ConvertTo-LcConfigKey {
    [CmdletBinding()] [OutputType([string])]
    param([Parameter(Mandatory)] [string] $Name)
    if ($Name -notmatch '^[A-Za-z][A-Za-z0-9_.]*(__[A-Za-z0-9_.]+)*$') { throw "Tên thiết lập không hợp lệ: '$Name' (dạng Muc__Khoa, ví dụ Database__ConnectionString)." }
    return ($Name -replace '__', ':')
}

# Plain SQL identifiers only (database names are interpolated into T-SQL by the backup / restore scripts).
function Test-LcSqlIdentifier {
    [CmdletBinding()] [OutputType([bool])]
    param([AllowEmptyString()] [string] $Name)
    return [bool]($Name -cmatch '^[A-Za-z][A-Za-z0-9_]{0,99}$')
}

# Reads and validates a settings .psd1 file. Refuses secrets (by name) anywhere in the environment sections.
function Read-LcSettings {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [string] $Path)
    if (-not (Test-Path -LiteralPath $Path)) { throw "Không thấy tệp cấu hình $Path (sao chép landcore.settings.example.psd1 thành landcore.settings.psd1 rồi sửa)." }
    $s = Import-PowerShellDataFile -LiteralPath $Path
    foreach ($section in 'Site', 'Worker', 'Paths', 'Database', 'CommonEnvironment', 'ApiEnvironment', 'WorkerEnvironment') {
        if (-not $s.ContainsKey($section) -or $s[$section] -isnot [hashtable]) { throw "Thiếu mục $section trong $Path" }
    }
    foreach ($k in 'SiteName', 'AppPoolName', 'HostName', 'RootPath', 'LocalHealthPort') {
        if (-not $s.Site.ContainsKey($k) -or [string]::IsNullOrWhiteSpace([string]$s.Site[$k])) { throw "Thiếu Site.$k trong $Path" }
    }
    if ([string]$s.Site.HostName -notmatch '^(?=.{1,253}$)([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}$') {
        throw "Site.HostName '$($s.Site.HostName)' không phải tên miền hợp lệ (ví dụ erp.congty.vn)."
    }
    foreach ($k in 'ServiceName') {
        if (-not $s.Worker.ContainsKey($k) -or [string]$s.Worker[$k] -notmatch '^[A-Za-z][A-Za-z0-9_-]{2,79}$') { throw "Worker.$k không hợp lệ trong $Path" }
    }
    foreach ($k in 'ConfigDir', 'DocumentsRoot', 'LogsDir') {
        if (-not $s.Paths.ContainsKey($k) -or -not (Test-LcAbsoluteWindowsPath ([string]$s.Paths[$k]))) { throw "Paths.$k phải là đường dẫn tuyệt đối (ví dụ D:\LandCoreData\documents)." }
    }
    foreach ($k in 'Name', 'RuntimeUser', 'SystemUser') {
        if (-not (Test-LcSqlIdentifier ([string]$s.Database[$k]))) { throw "Database.$k phải là tên đơn giản (chữ, số, _)." }
    }
    foreach ($section in 'CommonEnvironment', 'ApiEnvironment', 'WorkerEnvironment') {
        foreach ($name in $s[$section].Keys) {
            if (Test-LcSecretName $name) { throw "$section.$name là bí mật: không đặt trong $Path – dùng set-secrets.ps1." }
            [void](ConvertTo-LcConfigKey $name)
        }
    }
    if ($s.ContainsKey('Backup')) {
        if (-not (Test-LcSqlIdentifier ([string]$s.Database.Name))) { throw 'Database.Name không hợp lệ.' }
        if (-not (Test-LcAbsoluteWindowsPath ([string]$s.Backup.BackupDir))) { throw 'Backup.BackupDir phải là đường dẫn tuyệt đối trên máy SQL Server (ví dụ D:\SqlBackup).' }
    }
    $s
}

function Test-LcAbsoluteWindowsPath {
    [CmdletBinding()] [OutputType([bool])]
    param([AllowEmptyString()] [string] $Path)
    return [bool]($Path -match '^([A-Za-z]:\\|\\\\[^\\/:*?"<>|]+\\[^\\/:*?"<>|]+)' -and $Path -notmatch '[*?"<>|]' -and $Path -notmatch "'")
}

# ADR-128: sets one ApiEnvironment value in the TEXT of a settings file (comments and layout kept): replaces the value when the name is
# there, otherwise adds the line at the top of ApiEnvironment. Only plain values (letters, digits, . _ - : / ;) – nothing to escape.
function Merge-LcApiSetting {
    [CmdletBinding()] [OutputType([string])]
    param([Parameter(Mandatory)] [string] $Text, [Parameter(Mandatory)] [string] $Name, [AllowEmptyString()] [string] $Value)
    [void](ConvertTo-LcConfigKey $Name)
    if ($Value -notmatch '^[A-Za-z0-9._:/;-]*$') { throw "Giá trị '$Value' của $Name có ký tự không cho phép." }
    $pattern = "(?m)^([ \t]*$([regex]::Escape($Name))[ \t]*=[ \t]*)'[^']*'"
    if ($Text -match $pattern) { return [regex]::Replace($Text, $pattern, { param($m) $m.Groups[1].Value + "'" + $Value + "'" }) }
    $section = [regex]::Match($Text, '(?m)^([ \t]*)ApiEnvironment\s*=\s*@\{[^\r\n]*(\r?\n)')
    if (-not $section.Success) { throw 'Không thấy mục ApiEnvironment trong tệp cấu hình.' }
    $line = $section.Groups[1].Value + '    ' + $Name + " = '" + $Value + "'" + $section.Groups[2].Value
    return $Text.Insert($section.Index + $section.Length, $line)
}

# Environment of one component: common settings + its own (its own win). Values are strings; empty = not set.
function Get-LcComponentEnvironment {
    [CmdletBinding()] [OutputType([hashtable])]
    param([Parameter(Mandatory)] [hashtable] $Settings, [Parameter(Mandatory)] [ValidateSet('Api', 'Worker')] [string] $Component)
    $h = @{}
    foreach ($k in $Settings.CommonEnvironment.Keys) { $h[$k] = [string]$Settings.CommonEnvironment[$k] }
    $own = if ($Component -eq 'Api') { $Settings.ApiEnvironment } else { $Settings.WorkerEnvironment }
    foreach ($k in $own.Keys) { $h[$k] = [string]$own[$k] }
    $h
}

# REG_MULTI_SZ "Environment" value of a Windows service: NAME=value lines, sorted, no empty values, no line breaks.
function ConvertTo-LcServiceEnvironment {
    [CmdletBinding()] [OutputType([string[]])]
    param([Parameter(Mandatory)] [hashtable] $Values)
    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($k in ($Values.Keys | Sort-Object)) {
        $v = [string]$Values[$k]
        if ([string]::IsNullOrEmpty($v)) { continue }
        if ($v -match "[`r`n`0]" -or $k -match '[=\s]') { throw "Giá trị/tên không hợp lệ cho biến môi trường dịch vụ: $k" }
        if (Test-LcSecretName $k) { throw "$k là bí mật: không ghi vào registry của dịch vụ." }
        $lines.Add("$k=$v")
    }
    , $lines.ToArray()
}

# ======================================================================================================================== secrets file
# Flat JSON object { "Section:Key": "value" } – read by OnPremHosting.AddSecretsFile (Hosting:SecretsFile) in the API / Worker.
function Read-LcSecretsFile {
    [CmdletBinding()] [OutputType([System.Collections.Specialized.OrderedDictionary])]
    param([Parameter(Mandatory)] [string] $Path)
    $h = [ordered]@{}
    if (-not (Test-Path -LiteralPath $Path)) { return $h }
    $raw = [IO.File]::ReadAllText($Path)
    if ([string]::IsNullOrWhiteSpace($raw)) { return $h }
    $obj = $raw | ConvertFrom-Json
    foreach ($p in $obj.PSObject.Properties) {
        if ($p.Value -isnot [string]) { throw "Tệp bí mật $Path chỉ được chứa khóa dạng phẳng với giá trị chuỗi (khóa $($p.Name))." }
        $h[$p.Name] = $p.Value
    }
    $h
}

# Writes the file through a temporary file in the same folder (never a half-written file). The caller re-applies the ACL afterwards.
function Save-LcSecretsFile {
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)] [string] $Path, [Parameter(Mandatory)] [System.Collections.IDictionary] $Values)
    $sorted = [ordered]@{}
    foreach ($k in ($Values.Keys | Sort-Object)) { $sorted[$k] = [string]$Values[$k] }
    $json = if ($sorted.Count -eq 0) { '{}' } else { $sorted | ConvertTo-Json -Depth 2 }
    $tmp = "$Path.tmp-$([guid]::NewGuid().ToString('N'))"
    if ($PSCmdlet.ShouldProcess($Path, 'Ghi tệp bí mật')) {
        [IO.File]::WriteAllText($tmp, $json, (New-Object Text.UTF8Encoding($false)))
        Move-Item -LiteralPath $tmp -Destination $Path -Force
    }
}

function New-LcRandomKey {
    [CmdletBinding()] [OutputType([string])]
    param([ValidateRange(16, 128)] [int] $Bytes = 32)
    $b = New-Object byte[] $Bytes
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($b) } finally { $rng.Dispose() }
    [Convert]::ToBase64String($b)
}

function ConvertFrom-LcSecureString {
    [CmdletBinding()] [OutputType([string])]
    param([Parameter(Mandatory)] [Security.SecureString] $Secure)
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Secure)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
}

# ======================================================================================================================== release package
function Get-LcReleaseVersion {
    [CmdletBinding()] [OutputType([string])]
    param([Parameter(Mandatory)] [datetime] $BuiltUtc, [Parameter(Mandatory)] [string] $Commit, [string] $Tag, [switch] $Dirty)
    $base = if ($Tag -and $Tag -match '^v?\d+\.\d+\.\d+([-.][0-9A-Za-z.-]+)?$') { $Tag.TrimStart('v') } else { $BuiltUtc.ToString('yyyyMMdd-HHmm') }
    $v = '{0}-{1}' -f $base, $Commit
    if ($Dirty) { $v += '-dirty' }
    if ($v -notmatch '^[0-9A-Za-z.-]+$') { throw "Phiên bản không hợp lệ: $v" }
    $v
}

# "HASH  relative/path" lines → hashtable path → HASH (upper case). Rejects absolute paths and "..".
function Read-LcSha256Sums {
    [CmdletBinding()] [OutputType([hashtable])]
    param([Parameter(Mandatory)] [AllowEmptyCollection()] [AllowEmptyString()] [string[]] $Lines)
    $h = @{}
    foreach ($line in $Lines) {
        if (-not $line.Trim()) { continue }
        if ($line -notmatch '^([0-9A-Fa-f]{64})  (.+)$') { throw "Dòng SHA256SUMS sai định dạng: $line" }
        $rel = $Matches[2]
        if ($rel -match '(^|[\\/])\.\.([\\/]|$)' -or $rel -match '^([\\/]|[A-Za-z]:)') { throw "Đường dẫn không hợp lệ trong SHA256SUMS: $rel" }
        $h[$rel] = $Matches[1].ToUpperInvariant()
    }
    $h
}

# ======================================================================================================================== prerequisites
# Lines of `dotnet --list-runtimes` → newest ASP.NET Core 8 / .NET 8 runtime versions (or $null).
function Get-LcDotnet8Runtime {
    [CmdletBinding()]
    param([AllowEmptyCollection()] [string[]] $ListRuntimesOutput)
    $pick = {
        param($name)
        $v = @($ListRuntimesOutput | ForEach-Object { if ($_ -match "^$([regex]::Escape($name)) (8\.\d+\.\d+)\s") { [version]$Matches[1] } } | Sort-Object)
        if ($v.Count) { $v[-1].ToString() } else { $null }
    }
    [pscustomobject]@{ AspNetCore = (& $pick 'Microsoft.AspNetCore.App'); NetCore = (& $pick 'Microsoft.NETCore.App') }
}

# SERVERPROPERTY('ProductVersion') → what the scripts need to know about the SQL Server.
function Get-LcSqlServerInfo {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [string] $ProductVersion, [string] $Edition = '')
    $v = [version]$ProductVersion
    $name = switch ($v.Major) { 12 { 'SQL Server 2014' } 13 { 'SQL Server 2016' } 14 { 'SQL Server 2017' } 15 { 'SQL Server 2019' } 16 { 'SQL Server 2022' } default { "SQL Server $($v.Major).x" } }
    $warnings = New-Object System.Collections.Generic.List[string]
    if ($v.Major -lt 12) { $warnings.Add('Phiên bản SQL Server quá cũ: LandCore cần tối thiểu SQL Server 2014 SP3.') }
    if ($v.Major -eq 12) {
        # 12.0.6024 = SP3 RTM; later GDR/CU builds are higher (12.0.6164+ = GDR 2022/2023)
        if ($v -lt [version]'12.0.6024.0') { $warnings.Add('Chưa cài SQL Server 2014 SP3: cài SP3 rồi bản bảo mật GDR/CU mới nhất của SP3 (có TLS 1.2).') }
        $warnings.Add('SQL Server 2014 đã hết hỗ trợ mở rộng (07/2024): không còn bản vá bảo mật – lên kế hoạch nâng cấp SQL Server 2019/2022.')
    }
    if ($Edition -match 'Express') { $warnings.Add('Bản Express: không có SQL Server Agent và không nén backup – dùng tác vụ theo lịch thay cho job Agent.') }
    [pscustomobject]@{ Version = $v; Name = $name; IsSql2014 = ($v.Major -eq 12); HasAgent = ($Edition -notmatch 'Express'); Warnings = $warnings.ToArray() }
}

# ======================================================================================================================== backups
# Backup file names (same as deploy/backup/*.sh on Linux): <db>_<full|diff|log>_<yyyyMMddTHHmmssZ>.<bak|dif|trn>;
# copy-only backups taken by deploy.ps1: <db>_predeploy_<stamp>_<release>.bak (never part of a restore chain).
function Get-LcBackupInfo {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [string] $FileName, [Parameter(Mandatory)] [string] $Database)
    $name = ($FileName -split '[\\/]')[-1]   # Windows or POSIX separators (IO.Path on Linux does not split on \)
    $re = '^' + [regex]::Escape($Database) + '_(full|diff|log|predeploy)_(\d{8}T\d{6}Z)(_[0-9A-Za-z.-]+)?\.(bak|dif|trn)$'
    if ($name -notmatch $re) { return $null }
    $type = $Matches[1]; $stamp = $Matches[2]; $ext = $Matches[4]
    $expected = @{ full = 'bak'; diff = 'dif'; log = 'trn'; predeploy = 'bak' }[$type]
    if ($ext -ne $expected) { return $null }
    [pscustomobject]@{
        Path  = $FileName
        Name  = $name
        Type  = $type
        Stamp = $stamp
        Utc   = [datetime]::ParseExact($stamp, "yyyyMMdd'T'HHmmss'Z'", [Globalization.CultureInfo]::InvariantCulture,
                    [Globalization.DateTimeStyles]::AdjustToUniversal -bor [Globalization.DateTimeStyles]::AssumeUniversal)
    }
}

function New-LcBackupFileName {
    [CmdletBinding()] [OutputType([string])]
    param([Parameter(Mandatory)] [string] $Database, [Parameter(Mandatory)] [ValidateSet('full', 'diff', 'log', 'predeploy')] [string] $Type,
          [Parameter(Mandatory)] [datetime] $Utc, [string] $Release)
    if (-not (Test-LcSqlIdentifier $Database)) { throw "Tên CSDL không hợp lệ: $Database" }
    $ext = @{ full = 'bak'; diff = 'dif'; log = 'trn'; predeploy = 'bak' }[$Type]
    $suffix = if ($Type -eq 'predeploy' -and $Release) {
        if ($Release -notmatch '^[0-9A-Za-z.-]+$') { throw "Tên bản phát hành không hợp lệ: $Release" }
        "_$Release"
    } else { '' }
    '{0}_{1}_{2}{3}.{4}' -f $Database, $Type, $Utc.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'"), $suffix, $ext
}

# Restore chain at a point in time (UTC; $null = latest): newest full ≤ point, newest diff after it ≤ point, then the logs after the base,
# up to and including the first log taken after the point (it contains the point). Same rules as deploy/backup/sql-restore.sh.
function Select-LcBackupChain {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [AllowEmptyCollection()] [string[]] $Files, [Parameter(Mandatory)] [string] $Database, [Nullable[datetime]] $StopAtUtc)
    $limit = if ($null -ne $StopAtUtc) { ([datetime]$StopAtUtc).ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'") } else { '99999999T999999Z' }
    $all = @($Files | ForEach-Object { Get-LcBackupInfo -FileName $_ -Database $Database } | Where-Object { $null -ne $_ } | Sort-Object Stamp, Name)
    $full = @($all | Where-Object { $_.Type -eq 'full' -and [string]::CompareOrdinal($_.Stamp, $limit) -le 0 }) | Select-Object -Last 1
    if ($null -eq $full) { return $null }
    $base = $full.Stamp
    $diff = @($all | Where-Object { $_.Type -eq 'diff' -and [string]::CompareOrdinal($_.Stamp, $base) -gt 0 -and [string]::CompareOrdinal($_.Stamp, $limit) -le 0 }) | Select-Object -Last 1
    if ($null -ne $diff) { $base = $diff.Stamp }
    $logs = New-Object System.Collections.Generic.List[object]
    foreach ($l in @($all | Where-Object { $_.Type -eq 'log' -and [string]::CompareOrdinal($_.Stamp, $base) -gt 0 })) {
        $logs.Add($l)
        if ([string]::CompareOrdinal($l.Stamp, $limit) -gt 0) { break }
    }
    $covers = ($null -eq $StopAtUtc) -or ($logs.Count -gt 0 -and [string]::CompareOrdinal($logs[$logs.Count - 1].Stamp, $limit) -gt 0)
    [pscustomobject]@{ Full = $full; Diff = $diff; Logs = $logs.ToArray(); CoversStopAt = $covers }
}

# Files that may be deleted: older than RetentionDays, but never the newest full backup or anything after it (the current chain).
# Copy-only pre-deployment backups only expire by age. .sha256 companions follow their backup file.
function Select-LcPrunableBackups {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [AllowEmptyCollection()] [object[]] $Files, [Parameter(Mandatory)] [string] $Database,
          [Parameter(Mandatory)] [datetime] $NowUtc, [Parameter(Mandatory)] [ValidateRange(1, 3650)] [int] $RetentionDays)
    # $Files: objects with Name and LastWriteTimeUtc (FileInfo or test doubles)
    $cut = $NowUtc.ToUniversalTime().AddDays(-$RetentionDays)
    $infos = @($Files | ForEach-Object { $i = Get-LcBackupInfo -FileName $_.Name -Database $Database; if ($i) { [pscustomobject]@{ File = $_; Info = $i } } })
    $newestFull = @($infos | Where-Object { $_.Info.Type -eq 'full' } | Sort-Object { $_.Info.Stamp }) | Select-Object -Last 1
    $keepFrom = if ($newestFull) { $newestFull.Info.Stamp } else { $null }
    $out = New-Object System.Collections.Generic.List[object]
    foreach ($x in $infos) {
        if ($x.File.LastWriteTimeUtc -ge $cut) { continue }
        if ($x.Info.Type -ne 'predeploy') {
            if ($null -eq $keepFrom) { continue }                                           # no full yet: keep everything
            if ([string]::CompareOrdinal($x.Info.Stamp, $keepFrom) -ge 0) { continue }       # current chain
        }
        $out.Add($x.File)
    }
    $out.ToArray()   # enumerated: none, one or more FileInfo
}

# T-SQL of one SQL Server Agent job step (full | diff | log). Values are validated here; the database name and folder are also passed
# through QUOTENAME / sp_executesql parameters inside the batch. Compatible with SQL Server 2014 (no STRING_AGG, CREATE OR ALTER, …).
function New-LcBackupStepSql {
    [CmdletBinding()] [OutputType([string])]
    param([Parameter(Mandatory)] [string] $Database, [Parameter(Mandatory)] [ValidateSet('full', 'diff', 'log')] [string] $Type,
          [Parameter(Mandatory)] [string] $BackupDir, [bool] $Compression = $true, [string] $EncryptCertificate)
    if (-not (Test-LcSqlIdentifier $Database)) { throw "Tên CSDL không hợp lệ: $Database" }
    if (-not (Test-LcAbsoluteWindowsPath $BackupDir)) { throw "Thư mục backup không hợp lệ: $BackupDir" }
    if ($EncryptCertificate -and -not (Test-LcSqlIdentifier $EncryptCertificate)) { throw "Tên certificate không hợp lệ: $EncryptCertificate" }
    $dir = $BackupDir.TrimEnd('\')
    $compress = if ($Compression) { 1 } else { 0 }
    $cert = if ($EncryptCertificate) { $EncryptCertificate } else { '' }
    @"
-- LandCore $Type backup (ADR-107) – generated by deploy/windows-iis/backup/install-backup-jobs.ps1. Do not edit here: re-run the script.
SET NOCOUNT ON;
DECLARE @db sysname = N'$Database', @type varchar(4) = '$Type', @dir nvarchar(260) = N'$dir', @cert sysname = N'$cert', @msg nvarchar(2048);
IF DB_ID(@db) IS NULL BEGIN SET @msg = N'Database ' + @db + N' not found.'; THROW 50001, @msg, 1; END;
IF @type = 'log' AND (SELECT recovery_model_desc FROM sys.databases WHERE name = @db) = 'SIMPLE'
BEGIN SET @msg = @db + N' uses the SIMPLE recovery model: no log backup. ALTER DATABASE ... SET RECOVERY FULL, then run the full job.'; THROW 50002, @msg, 1; END;
IF @type <> 'full' AND NOT EXISTS (SELECT 1 FROM msdb.dbo.backupset WHERE database_name = @db AND type = 'D' AND is_copy_only = 0)
BEGIN SET @msg = N'No full backup of ' + @db + N' yet: run the full backup job first.'; THROW 50003, @msg, 1; END;
DECLARE @now datetime2(0) = SYSUTCDATETIME();
DECLARE @stamp nvarchar(16) = CONVERT(nchar(8), @now, 112) + N'T' + REPLACE(CONVERT(nchar(8), @now, 108), N':', N'') + N'Z';
DECLARE @file nvarchar(4000) = @dir + N'\' + @db + N'_' + @type + N'_' + @stamp + N'.' + CASE @type WHEN 'full' THEN N'bak' WHEN 'diff' THEN N'dif' ELSE N'trn' END;
DECLARE @opts nvarchar(max) = N'CHECKSUM, FORMAT, INIT, STATS = 25' + CASE WHEN @type = 'diff' THEN N', DIFFERENTIAL' ELSE N'' END;
-- Express (EngineEdition 4) has neither backup compression nor backup encryption.
IF $compress = 1 AND CAST(SERVERPROPERTY('EngineEdition') AS int) <> 4 SET @opts += N', COMPRESSION';
IF @cert <> N'' SET @opts += N', ENCRYPTION (ALGORITHM = AES_256, SERVER CERTIFICATE = ' + QUOTENAME(@cert) + N')';
DECLARE @sql nvarchar(max) = N'BACKUP ' + CASE WHEN @type = 'log' THEN N'LOG ' ELSE N'DATABASE ' END + QUOTENAME(@db) + N' TO DISK = @file WITH ' + @opts + N';';
EXEC sys.sp_executesql @sql, N'@file nvarchar(4000)', @file = @file;
RESTORE VERIFYONLY FROM DISK = @file WITH CHECKSUM;
PRINT N'OK ' + @file;
"@
}

# ======================================================================================================================== Windows / IIS (Windows only)
function Assert-LcHost {
    [CmdletBinding()] param()
    if ($PSVersionTable.PSEdition -ne 'Desktop') {
        throw 'Chạy bằng Windows PowerShell 5.1 (powershell.exe), không phải PowerShell 7: các script cần Microsoft.Web.Administration và System.Data.SqlClient của .NET Framework.'
    }
    $id = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $id.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Cần chạy PowerShell bằng quyền Administrator (Run as Administrator).' }
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
}

function Get-LcServerManager {
    [CmdletBinding()] param()
    $dll = Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll'
    if (-not (Test-Path $dll)) { throw 'Chưa cài IIS (thiếu Microsoft.Web.Administration.dll). Chạy install-iis.ps1 trước.' }
    Add-Type -Path $dll
    New-Object Microsoft.Web.Administration.ServerManager
}

function Get-LcPoolEnvironment {
    [CmdletBinding()] [OutputType([hashtable])]
    param([Parameter(Mandatory)] [string] $Pool)
    $sm = Get-LcServerManager
    $p = $sm.ApplicationPools[$Pool]
    if ($null -eq $p) { throw "Không có application pool '$Pool'. Chạy install-iis.ps1 trước." }
    $h = @{}
    foreach ($e in $p.GetCollection('environmentVariables')) { $h[[string]$e['name']] = [string]$e['value'] }
    $h
}

# Replaces the pool's environment variables with exactly $Values (non-secret settings only; empty value = not set).
function Set-LcPoolEnvironment {
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)] [string] $Pool, [Parameter(Mandatory)] [hashtable] $Values)
    $sm = Get-LcServerManager
    $p = $sm.ApplicationPools[$Pool]
    if ($null -eq $p) { throw "Không có application pool '$Pool'." }
    $coll = $p.GetCollection('environmentVariables')
    if (-not $PSCmdlet.ShouldProcess($Pool, 'Đặt biến môi trường')) { return }
    $coll.Clear()
    foreach ($name in ($Values.Keys | Sort-Object)) {
        if ([string]::IsNullOrEmpty([string]$Values[$name])) { continue }   # IIS rejects empty values
        if (Test-LcSecretName $name) { throw "$name là bí mật: không đặt vào application pool." }
        # SetAttributeValue with plain [string]: the indexer receives PSObject-wrapped values that the COM layer rejects (DISP_E_TYPEMISMATCH)
        $el = $coll.CreateElement('add')
        $el.SetAttributeValue('name', [string]$name)
        $el.SetAttributeValue('value', [string]$Values[$name])
        [void]$coll.Add($el)
    }
    $sm.CommitChanges()
}

function Set-LcServiceEnvironment {
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)] [string] $ServiceName, [Parameter(Mandatory)] [hashtable] $Values)
    $key = "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName"
    if (-not (Test-Path $key)) { throw "Không có dịch vụ $ServiceName." }
    $lines = ConvertTo-LcServiceEnvironment $Values
    if ($PSCmdlet.ShouldProcess($ServiceName, 'Đặt biến môi trường dịch vụ')) {
        New-ItemProperty -Path $key -Name 'Environment' -PropertyType MultiString -Value $lines -Force | Out-Null
    }
}

# Removes inherited rights: Administrators + SYSTEM full control (+ optional principals with the given rights, e.g. @{ 'IIS AppPool\LandCore' = 'R' }).
function Set-LcRestrictedAcl {
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)] [string] $Path, [hashtable] $Grant = @{})
    if (-not $PSCmdlet.ShouldProcess($Path, 'Đặt ACL')) { return }
    $inherit = if ((Get-Item -LiteralPath $Path).PSIsContainer) { '(OI)(CI)' } else { '' }
    & icacls $Path /inheritance:r /grant:r "*S-1-5-32-544:${inherit}F" "*S-1-5-18:${inherit}F" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls thất bại trên $Path" }
    foreach ($principal in $Grant.Keys) { Add-LcAcl -Path $Path -Principal $principal -Right $Grant[$principal] }
}

function Add-LcAcl {
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)] [string] $Path, [Parameter(Mandatory)] [string] $Principal, [Parameter(Mandatory)] [ValidateSet('R', 'RX', 'M', 'F')] [string] $Right)
    if (-not $PSCmdlet.ShouldProcess($Path, "Cấp $Right cho $Principal")) { return }
    $inherit = if ((Get-Item -LiteralPath $Path).PSIsContainer) { '(OI)(CI)' } else { '' }
    & icacls $Path /grant "${Principal}:$inherit$Right" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls không cấp được quyền $Right cho $Principal trên $Path" }
}

function Register-LcEventSource {
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)] [string[]] $Source)
    foreach ($s in $Source) {
        if (-not [Diagnostics.EventLog]::SourceExists($s) -and $PSCmdlet.ShouldProcess($s, 'Đăng ký nguồn Event Log')) {
            New-EventLog -LogName Application -Source $s
        }
    }
}

function Write-LcEvent {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [string] $Source, [Parameter(Mandatory)] [int] $EventId,
          [ValidateSet('Information', 'Warning', 'Error')] [string] $Type = 'Information', [Parameter(Mandatory)] [string] $Message)
    try { Write-EventLog -LogName Application -Source $Source -EventId $EventId -EntryType $Type -Message $Message } catch { Write-Warning "Không ghi được Event Log ($Source): $($_.Exception.Message)" }
}

# Runs a .NET console program with extra environment variables for THAT process only (secrets never enter this session's environment),
# echoing its output (so Start-Transcript records it). Returns the exit code.
function Invoke-LcProcess {
    [CmdletBinding()] [OutputType([int])]
    param([Parameter(Mandatory)] [string] $FilePath, [string[]] $Arguments = @(), [hashtable] $Environment = @{}, [string] $WorkingDirectory)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.Arguments = ($Arguments | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    $psi.WorkingDirectory = if ($WorkingDirectory) { $WorkingDirectory } else { Split-Path -Parent $FilePath }
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    foreach ($k in $Environment.Keys) { $psi.EnvironmentVariables[$k] = [string]$Environment[$k] }
    $p = [Diagnostics.Process]::Start($psi)
    try {
        while ($null -ne ($line = $p.StandardOutput.ReadLine())) { Write-Host "      $line" }
        $p.WaitForExit()
        $p.ExitCode
    } finally { $psi.EnvironmentVariables.Clear(); $p.Dispose() }
}

# ---------------------------------------------------------------- SQL (System.Data.SqlClient of .NET Framework; Windows authentication by default)
function New-LcSqlConnection {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [string] $Instance, [string] $Database = 'master', [string] $ConnectionString)
    $cs = if ($ConnectionString) { $ConnectionString } else {
        $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
        # The builder is an IDictionary: PowerShell turns "$b.DataSource = x" into $b['DataSource'] (not a keyword) → use the real keywords
        $b['Data Source'] = $Instance; $b['Initial Catalog'] = $Database; $b['Integrated Security'] = $true; $b['Application Name'] = 'LandCore ops'
        $b.ConnectionString
    }
    $c = New-Object System.Data.SqlClient.SqlConnection $cs
    # PRINT / informational messages (RESTORE progress, DBCC) go to the console and the transcript
    $c.add_InfoMessage({ param($src, $e) [void]$src; foreach ($m in $e.Errors) { Write-Host "      $($m.Message)" } })
    $c.FireInfoMessageEventOnUserErrors = $false
    $c.Open()
    $c
}

function Invoke-LcSql {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [System.Data.SqlClient.SqlConnection] $Connection, [Parameter(Mandatory)] [string] $Sql,
          [hashtable] $Parameters = @{}, [ValidateSet('NonQuery', 'Scalar', 'Table')] [string] $As = 'NonQuery', [int] $TimeoutSeconds = 0)
    $cmd = $Connection.CreateCommand()
    $cmd.CommandText = $Sql
    $cmd.CommandTimeout = $TimeoutSeconds
    foreach ($k in $Parameters.Keys) { [void]$cmd.Parameters.AddWithValue("@$k", $Parameters[$k]) }
    try {
        switch ($As) {
            'NonQuery' { [void]$cmd.ExecuteNonQuery() }
            'Scalar' { $cmd.ExecuteScalar() }
            'Table' { $t = New-Object System.Data.DataTable; [void](New-Object System.Data.SqlClient.SqlDataAdapter $cmd).Fill($t); , $t }
        }
    } finally { $cmd.Dispose() }
}

function Write-LcStep([string] $Text) { Write-Host ''; Write-Host "==> $Text" -ForegroundColor Cyan }
function Write-LcOk([string] $Text) { Write-Host "    OK  $Text" -ForegroundColor Green }
function Write-LcWarn([string] $Text) { Write-Host "    !!  $Text" -ForegroundColor Yellow }

Export-ModuleMember -Function *-Lc*
