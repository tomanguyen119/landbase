<#
.SYNOPSIS
  LandCore – stores secrets in the ACL-protected secrets files without ever printing them (ADR-107).

.DESCRIPTION
  Secrets live in two JSON files in Paths.ConfigDir (default C:\ProgramData\LandCore\config), outside the release folders, never in the
  zip, never in git, never in applicationHost.config or the service registry:
    api.json     readable by Administrators, SYSTEM and IIS AppPool\<pool> only
    worker.json  readable by Administrators, SYSTEM and NT SERVICE\<worker service> only
  The API / Worker load them through Hosting__SecretsFile (src/Hosts/Shared/OnPremHosting.cs). The ACL is re-applied after every write.

  -Generate                 Creates the API keys that do not exist yet: Auth__SigningKey, Documents__UrlSigningKey, Pii__HashKey and the
                            first PII encryption key Pii__Keys__k1 + Pii__ActiveKeyId=k1 (32 random bytes each, base64). Never replaces
                            an existing key (rotation: docs/operations/RUNBOOK.md §9). -ExportTo <file>: also writes the new keys to a file
                            readable by Administrators only, to copy into the company's secret vault – then DELETE the file.
  -Name <VAR> -Target Api|Worker|Both
                            Prompts twice (hidden) for one value, e.g. Database__ConnectionString (Api: landbase_api, Worker: landbase_worker
                            – different logins), Email__Password (Both), Messaging__Sms__ApiKey, AiSecrets__<name>. -Replace to overwrite.
  -Remove <VAR> -Target …   Removes a value.
  -List                     Lists the NAMES in both files and what is missing (values are never shown).
  -SaveMigrationConnection  Prompts for the MIGRATION connection string (landbase_migrator, db_owner of the LandCore database) and stores it
                            encrypted with Windows DPAPI for the CURRENT Windows user on THIS machine (ConfigDir\migration.secret). It is
                            never given to the API or the Worker; deploy.ps1 / bootstrap-tenant.ps1 pass it to the migrator process only.

.EXAMPLE
  .\set-secrets.ps1 -Generate -ExportTo $env:USERPROFILE\Desktop\landcore-keys.txt -SettingsFile .\landcore.settings.psd1
  .\set-secrets.ps1 -Name Database__ConnectionString -Target Api -SettingsFile .\landcore.settings.psd1
  .\set-secrets.ps1 -SaveMigrationConnection -SettingsFile .\landcore.settings.psd1
  .\set-secrets.ps1 -List -SettingsFile .\landcore.settings.psd1
#>
[CmdletBinding(DefaultParameterSetName = 'List')]
param(
    [Parameter(ParameterSetName = 'Generate', Mandatory)] [switch] $Generate,
    [Parameter(ParameterSetName = 'Generate')] [string] $ExportTo,
    [Parameter(ParameterSetName = 'Set', Mandatory)] [string] $Name,
    [Parameter(ParameterSetName = 'Set')] [switch] $Replace,
    [Parameter(ParameterSetName = 'Remove', Mandatory)] [string] $Remove,
    [Parameter(ParameterSetName = 'Set', Mandatory)] [Parameter(ParameterSetName = 'Remove', Mandatory)]
    [ValidateSet('Api', 'Worker', 'Both')] [string] $Target,
    [Parameter(ParameterSetName = 'List')] [switch] $List,
    [Parameter(ParameterSetName = 'Migration', Mandatory)] [switch] $SaveMigrationConnection,
    [string] $SettingsFile
)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
if (-not $SettingsFile) { $SettingsFile = Join-Path $here 'landcore.settings.psd1' }
Import-Module (Join-Path $here 'LandCore.Iis.psm1') -Force
Assert-LcHost
$s = Read-LcSettings $SettingsFile
$configDir = $s.Paths.ConfigDir
if (-not (Test-Path $configDir)) { throw "Chưa có $configDir – chạy install-iis.ps1 trước." }
$files = @{
    Api    = @{ Path = (Join-Path $configDir 'api.json');    Reader = "IIS AppPool\$($s.Site.AppPoolName)" }
    Worker = @{ Path = (Join-Path $configDir 'worker.json'); Reader = "NT SERVICE\$($s.Worker.ServiceName)" }
}
$required = @{ Api = @('Database:ConnectionString', 'Auth:SigningKey', 'Documents:UrlSigningKey', 'Pii:HashKey', 'Pii:ActiveKeyId'); Worker = @('Database:ConnectionString') }

function Save-Target([string] $Which, [System.Collections.IDictionary] $Values) {
    $f = $files[$Which]
    Save-LcSecretsFile -Path $f.Path -Values $Values
    Set-LcRestrictedAcl -Path $f.Path -Grant @{ $f.Reader = 'R' }   # the file replaced by Move-Item inherits nothing useful: set it again
}
function Read-Hidden([string] $Prompt) {
    $a = Read-Host -AsSecureString "$Prompt (ẩn)"
    $b = Read-Host -AsSecureString 'Nhập lại để xác nhận'
    $pa = ConvertFrom-LcSecureString $a; $pb = ConvertFrom-LcSecureString $b
    if ([string]::IsNullOrEmpty($pa)) { throw 'Giá trị rỗng.' }
    if ($pa -cne $pb) { throw 'Hai lần nhập không khớp.' }
    $pa
}

switch ($PSCmdlet.ParameterSetName) {
    'Generate' {
        $current = Read-LcSecretsFile $files.Api.Path
        $new = [ordered]@{}
        foreach ($k in 'Auth:SigningKey', 'Documents:UrlSigningKey', 'Pii:HashKey') {
            if ($current.Contains($k) -and $current[$k]) { Write-LcOk "$k đã có – giữ nguyên (xoay khóa: RUNBOOK §9)"; continue }
            $new[$k] = New-LcRandomKey 32
        }
        $ring = @($current.Keys | Where-Object { $_ -like 'Pii:Keys:*' })
        if ($ring.Count -eq 0) { $new['Pii:Keys:k1'] = New-LcRandomKey 32; if (-not $current.Contains('Pii:ActiveKeyId')) { $new['Pii:ActiveKeyId'] = 'k1' } }
        else { Write-LcOk "Vòng khóa PII đã có ($($ring.Count) khóa) – giữ nguyên" }
        if ($new.Count -eq 0) { Write-LcOk 'Không có khóa mới.'; break }
        if ($ExportTo) {
            if (Test-Path $ExportTo) { throw "$ExportTo đã tồn tại – chọn tệp khác (không ghi đè)." }
            New-Item -ItemType File -Path $ExportTo | Out-Null
            Set-LcRestrictedAcl -Path $ExportTo
            $lines = @("# LandCore keys generated $(Get-Date -Format s) on $env:COMPUTERNAME – copy into the secret vault, then DELETE this file.")
            $lines += $new.Keys | ForEach-Object { "$($_ -replace ':', '__')=$($new[$_])" }
            Set-Content -Path $ExportTo -Value $lines -Encoding UTF8
            Write-LcWarn "Bản sao khóa: $ExportTo (chỉ Administrators/SYSTEM đọc được). Chép vào két / kho bí mật rồi XÓA tệp."
        } else {
            Write-LcWarn "Không có -ExportTo: khóa chỉ nằm trong $($files.Api.Path). Sao lưu tệp này vào két – mất khóa PII = mất dữ liệu cá nhân đã mã hóa."
        }
        foreach ($k in $new.Keys) { $current[$k] = $new[$k] }
        Save-Target 'Api' $current
        $new.Keys | ForEach-Object { Write-LcOk "Đã đặt $_" }
        $new.Clear()
    }
    'Set' {
        $key = ConvertTo-LcConfigKey $Name
        if ($key -eq 'Database:MigrationConnectionString') { throw 'Chuỗi kết nối migration không đưa cho API/Worker – dùng -SaveMigrationConnection.' }
        if ($key -in 'Auth:SigningKey', 'Pii:HashKey' -or $key -like 'Pii:Keys:*') {
            $cur = Read-LcSecretsFile $files.Api.Path
            if ($cur.Contains($key)) { throw "Không thay $key trực tiếp: làm theo quy trình xoay khóa (RUNBOOK §9; PII: thêm khóa mới, giữ khóa cũ)." }
        }
        if ($key -eq 'Database:ConnectionString' -and $Target -eq 'Both') { throw 'API và Worker dùng hai login khác nhau: đặt riêng -Target Api và -Target Worker.' }
        if (-not (Test-LcSecretName $Name)) { Write-LcWarn "$Name không phải bí mật – nên đặt trong $SettingsFile (Environment) để dễ xem lại." }
        $targets = if ($Target -eq 'Both') { @('Api', 'Worker') } else { @($Target) }
        foreach ($t in $targets) {
            if ((Read-LcSecretsFile $files[$t].Path).Contains($key) -and -not $Replace) { throw "$Name đã có trong $($files[$t].Path). Thêm -Replace nếu chắc chắn muốn thay." }
        }
        $value = Read-Hidden "Giá trị cho $Name"
        try {
            if ($key -eq 'Database:ConnectionString') {
                $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder $value
                if ($b.UserID -eq 'sa' -or $b.IntegratedSecurity) { throw 'Không dùng sa hay Windows auth của máy chủ cho ứng dụng – dùng login riêng (landbase_api / landbase_worker).' }
                $expected = if ($Target -eq 'Worker') { $s.Database.SystemUser } else { $s.Database.RuntimeUser }
                if ($b.UserID -ne $expected) { Write-LcWarn "Login là '$($b.UserID)', cấu hình chờ '$expected' (Database.$(if ($Target -eq 'Worker') { 'SystemUser' } else { 'RuntimeUser' }))." }
            }
            foreach ($t in $targets) {
                $cur = Read-LcSecretsFile $files[$t].Path
                $cur[$key] = $value
                Save-Target $t $cur
                Write-LcOk "Đã đặt $Name cho $t (không hiển thị giá trị)"
            }
        } finally { $value = $null }
        Write-Host '    Ứng dụng nhận giá trị mới sau khi khởi động lại: Restart-WebAppPool <pool> / Restart-Service <worker>, hoặc ở lần deploy sau.'
    }
    'Remove' {
        $key = ConvertTo-LcConfigKey $Remove
        $targets = if ($Target -eq 'Both') { @('Api', 'Worker') } else { @($Target) }
        foreach ($t in $targets) {
            $cur = Read-LcSecretsFile $files[$t].Path
            if ($cur.Contains($key)) { $cur.Remove($key); Save-Target $t $cur; Write-LcOk "Đã xóa $Remove khỏi $t" } else { Write-LcWarn "$Remove không có trong $t" }
        }
    }
    'Migration' {
        $path = Join-Path $configDir 'migration.secret'
        $sec = Read-Host -AsSecureString 'Chuỗi kết nối MIGRATION (landbase_migrator, ẩn)'
        $plain = ConvertFrom-LcSecureString $sec
        try {
            if ([string]::IsNullOrWhiteSpace($plain)) { throw 'Giá trị rỗng.' }
            $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder $plain
            if (-not $b.InitialCatalog) { throw 'Chuỗi kết nối migration thiếu Database=…' }
            if ($b.InitialCatalog -ne $s.Database.Name) { Write-LcWarn "Database=$($b.InitialCatalog) khác Database.Name=$($s.Database.Name) trong $SettingsFile." }
        } finally { $plain = $null }
        $sec | ConvertFrom-SecureString | Set-Content -Path $path -Encoding ASCII   # DPAPI: current user + this machine
        Set-LcRestrictedAcl -Path $path
        Write-LcOk "Đã lưu (DPAPI cho $env:USERDOMAIN\$env:USERNAME trên $env:COMPUTERNAME): $path"
        Write-Host '    Chỉ tài khoản Windows này giải mã được: ai chạy deploy.ps1 thì người đó chạy lệnh này.'
    }
    default {
        foreach ($t in 'Api', 'Worker') {
            $f = $files[$t]
            Write-LcStep "$t – $($f.Path) (chỉ tên, đọc bởi $($f.Reader))"
            if (-not (Test-Path $f.Path)) { Write-LcWarn 'Chưa có tệp'; continue }
            $cur = Read-LcSecretsFile $f.Path
            foreach ($k in ($cur.Keys | Sort-Object)) { Write-Host "    $k" }
            foreach ($k in $required[$t]) { if (-not $cur.Contains($k)) { Write-LcWarn "Thiếu $k" } }
        }
        $mig = Join-Path $configDir 'migration.secret'
        if (Test-Path $mig) { Write-LcOk "migration.secret có (DPAPI) – $mig" } else { Write-LcWarn 'Chưa có migration.secret → -SaveMigrationConnection' }
    }
}
