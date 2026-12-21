<#
.SYNOPSIS
  LandCore – creates the first tenant and its administrator, or adds a second administrator, with LandBase.Migrator (ADR-107).

.DESCRIPTION
  Runs the migrator of the release the site is running (--bootstrap / --add-admin) with the MIGRATION login from migration.secret (DPAPI).
  The temporary password is typed twice (hidden), passed to the migrator process only and never written anywhere. The administrator must
  change it at the first sign-in. A tenant needs TWO administrators: critical role assignments are approved by a second person (05 §9 #15).
  --bootstrap is idempotent: when the tenant exists, nothing changes.

.EXAMPLE
  .\bootstrap-tenant.ps1 -TenantCode CONGTY -TenantName 'Công ty CP Địa ốc ABC' -AdminUserName admin -AdminEmail it@congty.vn `
                         -AdminFullName 'Quản trị hệ thống' -SettingsFile .\landcore.settings.psd1
  .\bootstrap-tenant.ps1 -AddAdmin -TenantCode CONGTY -AdminUserName admin2 -AdminEmail it2@congty.vn -AdminFullName 'Quản trị 2' -SettingsFile ...
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidatePattern('^[A-Za-z0-9_-]{2,30}$')] [string] $TenantCode,
    [string] $TenantName,
    [Parameter(Mandatory)] [ValidatePattern('^[A-Za-z0-9._-]{3,64}$')] [string] $AdminUserName,
    [Parameter(Mandatory)] [ValidatePattern('^[^@\s]+@[^@\s]+\.[^@\s]+$')] [string] $AdminEmail,
    [Parameter(Mandatory)] [string] $AdminFullName,
    [switch] $AddAdmin,
    [securestring] $AdminPassword,                # non-interactive (cai-dat.ps1): the temporary password, generated and shown once by the caller
    [string] $SettingsFile,
    [string] $MigrationSecretFile
)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
if (-not $SettingsFile) { $SettingsFile = Join-Path $here 'landcore.settings.psd1' }
Import-Module (Join-Path $here 'LandCore.Iis.psm1') -Force
Assert-LcHost
$s = Read-LcSettings $SettingsFile
if (-not $MigrationSecretFile) { $MigrationSecretFile = Join-Path $s.Paths.ConfigDir 'migration.secret' }
if (-not $AddAdmin -and -not $TenantName) { throw 'Cần -TenantName khi tạo tenant đầu tiên.' }

$sm = Get-LcServerManager
$apiPath = [Environment]::ExpandEnvironmentVariables($sm.Sites[$s.Site.SiteName].Applications['/'].VirtualDirectories['/'].PhysicalPath)
$migrator = Join-Path (Split-Path -Parent $apiPath) 'migrator\LandBase.Migrator.exe'
if (-not (Test-Path $migrator)) { throw "Site chưa chạy bản phát hành nào ($apiPath). Chạy deploy.ps1 trước." }
if (-not (Test-Path $MigrationSecretFile)) { throw "Thiếu $MigrationSecretFile – set-secrets.ps1 -SaveMigrationConnection." }

if ($AdminPassword) { $a = $AdminPassword; $b = $AdminPassword } else {
    $a = Read-Host -AsSecureString "Mật khẩu tạm cho $AdminUserName (ẩn, ≥ 12 ký tự; bắt buộc đổi ở lần đăng nhập đầu)"
    $b = Read-Host -AsSecureString 'Nhập lại'
}
$pa = ConvertFrom-LcSecureString $a; $pb = ConvertFrom-LcSecureString $b
$migSecure = (Get-Content $MigrationSecretFile -Raw).Trim() | ConvertTo-SecureString
$migEnv = @{}
try {
    if ($pa -cne $pb) { throw 'Hai lần nhập không khớp.' }
    if ($pa.Length -lt 12) { throw 'Mật khẩu tạm phải có ít nhất 12 ký tự (Auth:MinPasswordLength).' }
    $migEnv = @{
        Database__MigrationConnectionString = (ConvertFrom-LcSecureString $migSecure)
        Database__RuntimeUser               = $s.Database.RuntimeUser
        Database__SystemUser                = $s.Database.SystemUser
        Bootstrap__TenantCode               = $TenantCode
        Bootstrap__TenantName               = $(if ($TenantName) { $TenantName } else { '' })
        Bootstrap__AdminUserName            = $AdminUserName
        Bootstrap__AdminEmail               = $AdminEmail
        Bootstrap__AdminFullName            = $AdminFullName
        Bootstrap__AdminPassword            = $pa
        DOTNET_ENVIRONMENT                  = 'Production'
    }
    $flag = if ($AddAdmin) { '--add-admin' } else { '--bootstrap' }
    Write-LcStep "LandBase.Migrator $flag ($TenantCode / $AdminUserName)"
    $code = Invoke-LcProcess -FilePath $migrator -Arguments @($flag) -Environment $migEnv
    if ($code -ne 0) { throw "Migrator $flag thất bại (mã $code)." }
    Write-LcOk 'Xong. Trao mật khẩu tạm tận tay; người dùng đổi ở lần đăng nhập đầu và bật MFA.'
    if (-not $AddAdmin) { Write-LcWarn 'Tạo ngay quản trị viên thứ hai: .\bootstrap-tenant.ps1 -AddAdmin ... (gán vai trò trọng yếu cần người thứ hai duyệt).' }
} finally {
    $pa = $null; $pb = $null; $migEnv.Clear(); $migSecure = $null
}
