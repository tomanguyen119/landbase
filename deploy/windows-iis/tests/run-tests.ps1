<#
.SYNOPSIS
  LandCore – checks the Windows deployment kit (ADR-107): parses every script, runs PSScriptAnalyzer (when installed) and the Pester tests.
  Runs with PowerShell 7 on Linux (CI) or Windows. Needs the modules Pester (5.x) and PSScriptAnalyzer (1.2x); -ModulePath points at a folder
  that holds them when they are not installed for the current user.
#>
[CmdletBinding()]
param([string] $ModulePath)
$ErrorActionPreference = 'Stop'
$kit = Split-Path -Parent $PSScriptRoot
if ($ModulePath) { $env:PSModulePath = $ModulePath + [IO.Path]::PathSeparator + $env:PSModulePath }
$failed = 0

Write-Host '==> Cú pháp PowerShell'
$scripts = Get-ChildItem $kit -Recurse -Include '*.ps1', '*.psm1', '*.psd1' -File
foreach ($f in $scripts) {
    $tokens = $null; $errors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$tokens, [ref]$errors)
    if ($errors) { $failed++; $errors | ForEach-Object { Write-Host "  $($f.Name):$($_.Extent.StartLineNumber) $($_.Message)" -ForegroundColor Red } }
    # Windows PowerShell 5.1 reads a .ps1 without BOM as the ANSI code page: Vietnamese text needs UTF-8 WITH BOM
    $bytes = [IO.File]::ReadAllBytes($f.FullName)
    $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $nonAscii = @($bytes | Where-Object { $_ -gt 127 }).Count -gt 0
    if ($nonAscii -and -not $hasBom) { $failed++; Write-Host "  $($f.Name): có ký tự ngoài ASCII nhưng thiếu BOM UTF-8 (PowerShell 5.1 sẽ đọc sai)" -ForegroundColor Red }
}
Write-Host "  $($scripts.Count) tệp"

if (Get-Module -ListAvailable PSScriptAnalyzer) {
    Write-Host '==> PSScriptAnalyzer'
    Import-Module PSScriptAnalyzer
    # Write-Host is intended (interactive operator scripts, coloured output, transcript); BOM is checked above.
    # PSUseShouldProcess…: operator scripts confirm with their own prompt (-Yes); PSReviewUnusedParameter: false positives for
    # parameter-set switches and for variables used in nested script blocks.
    $exclude = 'PSAvoidUsingWriteHost', 'PSUseBOMForUnicodeEncodedFile', 'PSUseSingularNouns', 'PSUseShouldProcessForStateChangingFunctions', 'PSReviewUnusedParameter'
    $findings = @(Invoke-ScriptAnalyzer -Path $kit -Recurse -Severity Error, Warning -ExcludeRule $exclude)
    $findings | Format-Table -AutoSize RuleName, Severity, ScriptName, Line, Message | Out-String -Width 220 | Write-Host
    $errorsFound = @($findings | Where-Object Severity -eq 'Error')
    if ($errorsFound) { $failed += $errorsFound.Count }
    Write-Host "  $($findings.Count) cảnh báo/lỗi ($($errorsFound.Count) lỗi)"
} else { Write-Host '==> PSScriptAnalyzer: chưa cài – bỏ qua' -ForegroundColor Yellow }

Write-Host '==> Pester'
Import-Module Pester -MinimumVersion 5.0
$cfg = New-PesterConfiguration
$cfg.Run.Path = (Join-Path $PSScriptRoot 'LandCore.Iis.Tests.ps1')
$cfg.Run.PassThru = $true
$cfg.Output.Verbosity = 'Normal'
$r = Invoke-Pester -Configuration $cfg
$failed += $r.FailedCount

if ($failed) { Write-Host "THẤT BẠI: $failed" -ForegroundColor Red; exit 1 }
Write-Host 'ĐẠT' -ForegroundColor Green
