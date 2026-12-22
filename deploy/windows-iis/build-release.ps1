<#
.SYNOPSIS
  LandCore – builds the Windows Server / IIS release package: artifacts/landcore-<version>.zip (+ .zip.sha256) (ADR-107).

.DESCRIPTION
  Runs on the build machine or in CI with PowerShell 7 (Windows or Linux) or Windows PowerShell 5.1, from a clean checkout.
  Needs: .NET 8 SDK (global.json), Node.js 22.12+ / 24 LTS with npm. Does not need IIS or SQL Server.

    web      npm ci → tsc -b → vitest → vite build (docs/user-guide → dist/help/*.md, ADR-098)   (-SkipWebChecks: build only)
    api      dotnet publish src/Hosts/LandBase.Api      -r win-x64 --self-contained false (in-process IIS, dotnet LandBase.Api.dll)
    worker   dotnet publish src/Hosts/LandBase.Worker   -r win-x64 --self-contained false (LandBase.Worker.exe – Windows Service)
    migrator dotnet publish src/Hosts/LandBase.Migrator -r win-x64 --self-contained false (LandBase.Migrator.exe)
    pack     SPA → app/api/wwwroot, deploy kit web.config → app/api/web.config, no appsettings.Development.json / *.map,
             release.json (version, commit, build time, SDK / Node versions, latest migration, file count) + SHA256SUMS of every file
             under app/, the deploy kit (deploy/), database/security/create-logins.sql, zipped; .zip.sha256 next to it.

  Version: <tag without v>-<commit> when -Tag (or GITHUB_REF_NAME of a tag build) looks like v1.2.3, else <yyyyMMdd-HHmm UTC>-<commit>.
  Refuses uncommitted changes unless -AllowDirty (the version then ends with -dirty and must not go to production).
  Backend tests need SQL Server: they run in the ci workflow, not here (-RunBackendTests runs unit + architecture tests).

.EXAMPLE
  pwsh ./deploy/windows-iis/build-release.ps1
  pwsh ./deploy/windows-iis/build-release.ps1 -Tag v1.4.0 -Output /tmp/out
#>
[CmdletBinding()]
param(
    [string] $Output,
    [string] $Tag,
    [string] $Runtime = 'win-x64',
    [switch] $SkipWebChecks,
    [switch] $RunBackendTests,
    [switch] $AllowDirty
)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
Set-StrictMode -Version 3.0
Import-Module (Join-Path $here 'LandCore.Iis.psm1') -Force
$repo = (Resolve-Path (Join-Path $here '../..')).Path
if (-not $Output) { $Output = Join-Path $repo 'artifacts' }
if (-not (Test-Path $Output)) { New-Item -ItemType Directory -Path $Output | Out-Null }
$Output = (Resolve-Path $Output).Path
$onWindows = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT

function Invoke-Native([string] $File, [string[]] $Arguments, [string] $Dir, [hashtable] $Env = @{}) {
    Write-Host "  > $File $($Arguments -join ' ')" -ForegroundColor DarkGray
    $saved = @{}
    foreach ($k in $Env.Keys) { $saved[$k] = [Environment]::GetEnvironmentVariable($k); [Environment]::SetEnvironmentVariable($k, $Env[$k]) }
    Push-Location $Dir
    try {
        & $File @Arguments
        if ($LASTEXITCODE -ne 0) { throw "$File $($Arguments -join ' ') thất bại (mã $LASTEXITCODE)" }
    } finally {
        Pop-Location
        foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k]) }
    }
}

# ---------------------------------------------------------------- version
Write-LcStep 'Phiên bản'
$commit = 'nogit'; $dirty = $false
if (Get-Command git -ErrorAction SilentlyContinue) {
    Push-Location $repo
    try {
        $c = & git rev-parse --short=8 HEAD 2>$null
        if ($LASTEXITCODE -eq 0 -and $c) { $commit = "$c".Trim() }
        $fullCommit = "$(& git rev-parse HEAD 2>$null)".Trim()
        $st = & git status --porcelain --untracked-files=no 2>$null
        $dirty = [bool]("$st".Trim())
    } finally { Pop-Location }
}
if ($dirty -and -not $AllowDirty) { throw 'Có thay đổi chưa commit. Commit trước (bản phát hành phải truy được về một commit) hoặc thêm -AllowDirty cho bản thử.' }
if (-not $Tag -and $env:GITHUB_REF_TYPE -eq 'tag') { $Tag = $env:GITHUB_REF_NAME }
$built = (Get-Date).ToUniversalTime()
$version = Get-LcReleaseVersion -BuiltUtc $built -Commit $commit -Tag $Tag -Dirty:$dirty
Write-Host "  $version"

$name = "landcore-$version"
$stage = Join-Path $Output $name
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
$app = Join-Path $stage 'app'
New-Item -ItemType Directory -Path $app -Force | Out-Null

# ---------------------------------------------------------------- web
Write-LcStep 'Giao diện web (web/)'
$web = Join-Path $repo 'web'
$npm = if ($onWindows) { 'npm.cmd' } else { 'npm' }
$npx = if ($onWindows) { 'npx.cmd' } else { 'npx' }
$nodeV = "$(& node -v 2>$null)".Trim().TrimStart('v')
if (-not $nodeV) { throw 'Không thấy Node.js – cài Node.js 22.12+ hoặc 24 LTS (x64).' }
$nv = [version]($nodeV -replace '[^0-9.].*$', '')
if (-not (($nv.Major -eq 22 -and $nv.Minor -ge 12) -or $nv.Major -ge 24)) { throw "Node.js v$nodeV không được hỗ trợ – cần 22.12+ hoặc 24 LTS." }
Invoke-Native $npm @('ci', '--no-audit', '--no-fund') $web
if (-not $SkipWebChecks) {
    Invoke-Native $npx @('tsc', '-b') $web
    Invoke-Native $npx @('vitest', 'run') $web
}
$guides = Join-Path $repo 'docs/user-guide'
Invoke-Native $npx @('vite', 'build') $web @{ LANDBASE_USER_GUIDE = $guides }
$dist = Join-Path $web 'dist'
$guideCount = @(Get-ChildItem $guides -Filter '*.md' -File | Where-Object { $_.Name -match '^[\w-]+\.md$' }).Count
$helpCount = @(Get-ChildItem (Join-Path $dist 'help') -Filter '*.md' -File -ErrorAction SilentlyContinue).Count
if ($guideCount -eq 0 -or $helpCount -ne $guideCount) { throw "Hướng dẫn sử dụng trong bản build ($helpCount) khác docs/user-guide ($guideCount)." }
Write-LcOk "dist/ + $helpCount hướng dẫn trong help/"

# ---------------------------------------------------------------- .NET
Write-LcStep '.NET (API, Worker, Migrator)'
if ($RunBackendTests) {
    Invoke-Native 'dotnet' @('test', (Join-Path $repo 'tests/LandBase.UnitTests'), '-c', 'Release', '-nologo') $repo
    Invoke-Native 'dotnet' @('test', (Join-Path $repo 'tests/LandBase.ArchitectureTests'), '-c', 'Release', '-nologo') $repo
}
$components = [ordered]@{
    api      = @{ Project = 'src/Hosts/LandBase.Api/LandBase.Api.csproj'; AppHost = 'false' }
    worker   = @{ Project = 'src/Hosts/LandBase.Worker/LandBase.Worker.csproj'; AppHost = 'true' }
    migrator = @{ Project = 'src/Hosts/LandBase.Migrator/LandBase.Migrator.csproj'; AppHost = 'true' }
}
foreach ($c in $components.Keys) {
    $out = Join-Path $app $c
    Invoke-Native 'dotnet' @('publish', (Join-Path $repo $components[$c].Project), '-c', 'Release', '-r', $Runtime, '--self-contained', 'false',
        '-o', $out, "-p:UseAppHost=$($components[$c].AppHost)", "-p:SourceRevisionId=$commit", '-nologo') $repo
}

# ---------------------------------------------------------------- pack
Write-LcStep 'Đóng gói'
$api = Join-Path $app 'api'
Copy-Item -Path $dist -Destination (Join-Path $api 'wwwroot') -Recurse
Copy-Item -Path (Join-Path $here 'web.config') -Destination (Join-Path $api 'web.config') -Force
# development settings and source maps never ship
Get-ChildItem $app -Recurse -File -Include 'appsettings.Development.json', '*.map' | Remove-Item -Force
foreach ($f in Get-ChildItem $app -Recurse -File -Filter 'appsettings*.json') {
    if ((Get-Content $f.FullName -Raw) -match '(?i)"(SigningKey|UrlSigningKey|HashKey|Password|ConnectionString|SecretKey|ApiKey|AccessKey)"\s*:\s*"[^"]+"') {
        throw "$($f.FullName) chứa giá trị bí mật – bí mật chỉ đặt bằng set-secrets.ps1 trên máy chủ."
    }
}
foreach ($required in 'api/LandBase.Api.dll', 'api/web.config', 'api/wwwroot/index.html', 'worker/LandBase.Worker.exe', 'migrator/LandBase.Migrator.exe') {
    if (-not (Test-Path (Join-Path $app $required))) { throw "Thiếu app/$required" }
}
[xml](Get-Content (Join-Path $api 'web.config') -Raw) | Out-Null   # must be well-formed XML
$index = Get-Content (Join-Path $api 'wwwroot/index.html') -Raw
if ($index -match '<script(?![^>]*\bsrc=)[^>]*>' -or $index -match '\sstyle=') { throw 'index.html có script/style inline – CSP của site (script-src/style-src self) sẽ chặn.' }

$sums = New-Object System.Collections.Generic.List[string]
$appFull = (Resolve-Path $app).Path
Get-ChildItem $app -Recurse -File | Sort-Object FullName | ForEach-Object {
    $rel = $_.FullName.Substring($appFull.Length).TrimStart('\', '/') -replace '\\', '/'
    $sums.Add(('{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash, $rel))
}
[IO.File]::WriteAllLines((Join-Path $stage 'SHA256SUMS'), $sums)

$latestMigration = @(Get-ChildItem (Join-Path $repo 'database/migrations') -Recurse -Filter 'V*__*.sql' |
    ForEach-Object { if ($_.Name -match '^V(\d+)__') { [int]$Matches[1] } } | Sort-Object)[-1]
$manifest = [ordered]@{
    product         = 'LandCore'
    version         = $version
    commit          = $commit
    commitFull      = $(if (Get-Variable fullCommit -ErrorAction SilentlyContinue) { $fullCommit } else { '' })
    dirty           = $dirty
    builtUtc        = $built.ToString('yyyy-MM-ddTHH:mm:ssZ')
    runtime         = $Runtime
    targetFramework = 'net8.0'
    hosting         = 'IIS in-process (ASP.NET Core Module V2) + Windows Service'
    sdk             = "$(& dotnet --version)".Trim()
    node            = $nodeV
    latestMigration = $latestMigration
    userGuides      = $helpCount
    files           = $sums.Count
}
[IO.File]::WriteAllText((Join-Path $stage 'release.json'), ($manifest | ConvertTo-Json), (New-Object Text.UTF8Encoding($false)))

# operator material (outside app/, never served)
$kit = Join-Path $stage 'deploy'
New-Item -ItemType Directory -Path $kit | Out-Null
Get-ChildItem $here -File | Where-Object { $_.Name -notmatch '^landcore\.settings\.psd1$' -and $_.Name -ne 'build-release.ps1' } | Copy-Item -Destination $kit
foreach ($d in 'maintenance', 'backup', 'demo') { Copy-Item -Path (Join-Path $here $d) -Destination (Join-Path $kit $d) -Recurse }
New-Item -ItemType Directory -Path (Join-Path $stage 'database/security') -Force | Out-Null
Copy-Item (Join-Path $repo 'database/security/create-logins.sql') (Join-Path $stage 'database/security')

$zip = Join-Path $Output "$name.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$zipHash = (Get-FileHash $zip -Algorithm SHA256).Hash
[IO.File]::WriteAllText("$zip.sha256", "$zipHash  $name.zip`n", (New-Object Text.ASCIIEncoding))
Remove-Item $stage -Recurse -Force

# One-command bundle for the operator (like the ConBase website package): unzip, then
#   powershell -ExecutionPolicy Bypass -File .\cai-dat.ps1 -SqlInstance "."
$bundleStage = Join-Path ([IO.Path]::GetTempPath()) "landcore-iis-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $bundleStage | Out-Null
Copy-Item $zip, "$zip.sha256", (Join-Path $here 'cai-dat.ps1'), (Join-Path $here 'nap-du-lieu-demo.ps1') -Destination $bundleStage
$readme = @(
    "LandCore $version – cài / nâng cấp bằng một lệnh (Windows Server 2016+, IIS, SQL Server 2014 SP3 trở lên)",
    '',
    '1. Giải nén thư mục này lên máy chủ (ví dụ C:\landcore-setup), trỏ DNS tên miền về IP máy chủ, mở cổng 80 và 443.',
    '2. Mở PowerShell bằng "Run as Administrator", cd vào thư mục đã giải nén, chạy:',
    '     powershell -ExecutionPolicy Bypass -File .\cai-dat.ps1 -SqlInstance "."',
    '   Tên miền mặc định demo.landcore.vn; tên miền khác: thêm -HostName erp.congty.vn',
    '3. Lần đầu: thông tin đăng nhập ở Desktop\landcore-dang-nhap.txt, bản sao khóa ở Desktop\landcore-keys-*.txt (cất vào két rồi xóa).',
    '4. Nâng cấp: giải nén gói mới, chạy lại đúng lệnh ở bước 2 (giữ cấu hình, bí mật, dữ liệu; sao lưu CSDL trước khi migrate).',
    '5. (Tùy chọn, chỉ máy DEMO) nạp dữ liệu chạy thử dự án New Star – dữ liệu GIẢ LẬP, qua API, chạy lại an toàn:',
    '     powershell -ExecutionPolicy Bypass -File .\nap-du-lieu-demo.ps1',
    '',
    'Chi tiết từng bước: deploy\HUONG-DAN-CAI-DAT-WS2016-SQL2014.md trong gói landcore-*.zip.'
)
[IO.File]::WriteAllLines((Join-Path $bundleStage 'DOC-TRUOC.txt'), $readme, (New-Object Text.UTF8Encoding($true)))
$bundle = Join-Path $Output "landcore-iis-$version.zip"
if (Test-Path $bundle) { Remove-Item $bundle -Force }
[IO.Compression.ZipFile]::CreateFromDirectory($bundleStage, $bundle, [IO.Compression.CompressionLevel]::NoCompression, $false)
Remove-Item $bundleStage -Recurse -Force

Write-LcStep 'Xong'
Write-Host "  $zip"
Write-Host "  SHA-256 $zipHash  ($($sums.Count) tệp ứng dụng, migration mới nhất V$latestMigration)"
Write-Host "  $bundle  (gói một lệnh: giải nén rồi chạy cai-dat.ps1 -SqlInstance '.')"
Write-Host '  Chép zip + .zip.sha256 lên máy chủ, rồi: .\deploy.ps1 -Package <zip> -BackupDir <thư mục backup SQL>'
if ($env:GITHUB_OUTPUT) { Add-Content -Path $env:GITHUB_OUTPUT -Value "name=$name" -Encoding utf8 }
