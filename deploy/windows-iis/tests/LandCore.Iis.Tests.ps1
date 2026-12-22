# Pester 5 tests of the pure functions in LandCore.Iis.psm1 (ADR-107). Run: pwsh deploy/windows-iis/tests/run-tests.ps1
BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '../LandCore.Iis.psm1') -Force
    $script:example = Join-Path $PSScriptRoot '../landcore.settings.example.psd1'
}

Describe 'Test-LcSecretName' {
    It 'treats <_> as secret' -ForEach @('Database__ConnectionString', 'Auth__SigningKey', 'Documents__UrlSigningKey', 'Pii__HashKey', 'Pii__Keys__k1',
        'Email__Password', 'Messaging__Sms__ApiKey', 'Messaging__Sms__SecretKey', 'Messaging__Zalo__RefreshToken', 'Documents__S3__AccessKey',
        'Documents__S3__SecretKey', 'AiSecrets__anthropic_prod', 'Bootstrap__AdminPassword', 'Database__MigrationConnectionString') {
        Test-LcSecretName $_ | Should -BeTrue
    }
    It 'treats <_> as not secret' -ForEach @('Pii__ActiveKeyId', 'ApiKeys__PermitPerMinute', 'Email__Host', 'Database__RuntimeUser', 'Messaging__Zalo__AppId',
        'Logging__File__Path', 'Hosting__SecretsFile', 'RateLimit__AuthPerMinute') {
        Test-LcSecretName $_ | Should -BeFalse
    }
}

Describe 'ConvertTo-LcConfigKey' {
    It 'maps environment names to configuration keys' {
        ConvertTo-LcConfigKey 'Database__ConnectionString' | Should -Be 'Database:ConnectionString'
        ConvertTo-LcConfigKey 'Pii__Keys__k2' | Should -Be 'Pii:Keys:k2'
        ConvertTo-LcConfigKey 'Logging__LogLevel__Microsoft.AspNetCore' | Should -Be 'Logging:LogLevel:Microsoft.AspNetCore'
    }
    It 'rejects <_>' -ForEach @('', 'a b', 'Database:ConnectionString', '__x', 'x;y') { { ConvertTo-LcConfigKey $_ } | Should -Throw }
}

Describe 'Merge-LcApiSetting' {
    It 'fills the value already in the example and keeps the rest of the file' {
        $text = Get-Content $script:example -Raw
        $out = Merge-LcApiSetting -Text $text -Name 'Auth__DefaultTenantCode' -Value 'LANDCORE'
        $out | Should -Match "(?m)^\s*Auth__DefaultTenantCode\s*=\s*'LANDCORE'"
        ($out -replace "Auth__DefaultTenantCode(\s*)= 'LANDCORE'", "Auth__DefaultTenantCode`$1= ''") | Should -Be $text
        $p = Join-Path $TestDrive 'tenant.psd1'
        Set-Content -Path $p -Value $out
        (Read-LcSettings $p).ApiEnvironment.Auth__DefaultTenantCode | Should -Be 'LANDCORE'
    }
    It 'adds the line to an older settings file that does not have it' {
        $text = (Get-Content $script:example -Raw) -replace "(?m)^\s*Auth__DefaultTenantCode[^\r\n]*\r?\n", ''
        $text | Should -Not -Match 'Auth__DefaultTenantCode\s*='
        $p = Join-Path $TestDrive 'old.psd1'
        Set-Content -Path $p -Value (Merge-LcApiSetting -Text $text -Name 'Auth__DefaultTenantCode' -Value 'CONGTY_1')
        $s = Read-LcSettings $p
        $s.ApiEnvironment.Auth__DefaultTenantCode | Should -Be 'CONGTY_1'
        (Get-LcComponentEnvironment $s 'Api').Auth__DefaultTenantCode | Should -Be 'CONGTY_1'
        (Get-LcComponentEnvironment $s 'Worker').ContainsKey('Auth__DefaultTenantCode') | Should -BeFalse
    }
    It 'refuses a value that would need escaping' -ForEach @("a'b", 'a b', 'a$b') {
        { Merge-LcApiSetting -Text "ApiEnvironment = @{`n}" -Name 'Auth__DefaultTenantCode' -Value $_ } | Should -Throw
    }
}

Describe 'Read-LcSettings' {
    It 'accepts the example settings file' {
        $s = Read-LcSettings $script:example
        $s.Site.SiteName | Should -Be 'LandCore'
        $s.Database.RuntimeUser | Should -Be 'landbase_api'
    }
    It 'refuses a secret in an environment section' {
        $p = Join-Path $TestDrive 'bad.psd1'
        (Get-Content $script:example -Raw) -replace "Email__UserName(\s+)= ''", "Email__Password = 'x'" | Set-Content $p
        { Read-LcSettings $p } | Should -Throw '*bí mật*'
    }
    It 'refuses an invalid host name' {
        $p = Join-Path $TestDrive 'host.psd1'
        (Get-Content $script:example -Raw) -replace "HostName(\s+)= 'erp.example.vn'", "HostName = 'erp example'" | Set-Content $p
        { Read-LcSettings $p } | Should -Throw '*HostName*'
    }
    It 'refuses a relative path' {
        $p = Join-Path $TestDrive 'rel.psd1'
        (Get-Content $script:example -Raw) -replace "DocumentsRoot(\s+)= '[^']+'", "DocumentsRoot = 'data\docs'" | Set-Content $p
        { Read-LcSettings $p } | Should -Throw '*DocumentsRoot*'
    }
}

Describe 'Component environment' {
    It 'merges common and own settings and never contains secrets' {
        $s = Read-LcSettings $script:example
        $api = Get-LcComponentEnvironment $s 'Api'
        $api['Logging__Console__FormatterName'] | Should -Be 'json'
        $api.ContainsKey('Documents__Storage') | Should -BeTrue
        $api.Keys | Where-Object { Test-LcSecretName $_ } | Should -BeNullOrEmpty
        $worker = Get-LcComponentEnvironment $s 'Worker'
        $worker.ContainsKey('Documents__Storage') | Should -BeFalse   # least privilege: the Worker gets no document / PII settings
        $worker['Jobs__WorkerCount'] | Should -Be '4'
    }
    It 'builds sorted NAME=value lines for the service registry, skipping empty values' {
        $lines = ConvertTo-LcServiceEnvironment @{ B = '2'; A = '1'; Empty = '' }
        $lines | Should -Be @('A=1', 'B=2')
    }
    It 'refuses secrets and line breaks in the service registry' {
        { ConvertTo-LcServiceEnvironment @{ Database__ConnectionString = 'x' } } | Should -Throw
        { ConvertTo-LcServiceEnvironment @{ A = "1`n2" } } | Should -Throw
    }
}

Describe 'Secrets file' {
    It 'round-trips flat keys and keeps other keys when one is changed' {
        $p = Join-Path $TestDrive 'api.json'
        Save-LcSecretsFile -Path $p -Values ([ordered]@{ 'Database:ConnectionString' = 'Server=x;Password=a"b\c'; 'Pii:Keys:k1' = 'a2V5' })
        $h = Read-LcSecretsFile $p
        $h['Database:ConnectionString'] | Should -Be 'Server=x;Password=a"b\c'
        $h['Pii:Keys:k1'] = 'bmV3'; $h['Pii:ActiveKeyId'] = 'k1'
        Save-LcSecretsFile -Path $p -Values $h
        $again = Read-LcSecretsFile $p
        @($again.Keys) | Should -Be @('Database:ConnectionString', 'Pii:ActiveKeyId', 'Pii:Keys:k1')
        $again['Pii:Keys:k1'] | Should -Be 'bmV3'
        Get-ChildItem $TestDrive -Filter '*.tmp-*' | Should -BeNullOrEmpty
    }
    It 'returns an empty dictionary for a missing file and rejects nested values' {
        (Read-LcSecretsFile (Join-Path $TestDrive 'none.json')).Count | Should -Be 0
        $p = Join-Path $TestDrive 'nested.json'
        Set-Content $p '{ "Database": { "ConnectionString": "x" } }'
        { Read-LcSecretsFile $p } | Should -Throw
    }
    It 'generates 32-byte keys' {
        [Convert]::FromBase64String((New-LcRandomKey 32)).Length | Should -Be 32
        New-LcRandomKey | Should -Not -Be (New-LcRandomKey)
    }
}

Describe 'Release package helpers' {
    It 'names a tag build after the tag and other builds after the time' {
        Get-LcReleaseVersion -BuiltUtc ([datetime]'2026-12-19T08:05:00Z').ToUniversalTime() -Commit 'abc12345' -Tag 'v1.4.0' | Should -Be '1.4.0-abc12345'
        Get-LcReleaseVersion -BuiltUtc ([datetime]::new(2026, 12, 19, 8, 5, 0, [DateTimeKind]::Utc)) -Commit 'abc12345' -Tag 'main' -Dirty | Should -Be '20261219-0805-abc12345-dirty'
    }
    It 'parses SHA256SUMS and rejects path traversal' {
        $h = Read-LcSha256Sums @((('a' * 64) + '  api/LandBase.Api.dll'), '', (('B' * 64) + '  api/wwwroot/help/00-muc-luc.md'))
        $h['api/LandBase.Api.dll'] | Should -Be ('A' * 64)
        $h.Count | Should -Be 2
        { Read-LcSha256Sums @((('a' * 64) + '  ../web.config')) } | Should -Throw
        { Read-LcSha256Sums @((('a' * 64) + '  C:/x')) } | Should -Throw
        { Read-LcSha256Sums @('nothash  x') } | Should -Throw
    }
}

Describe 'Prerequisite checks' {
    It 'finds the newest .NET 8 runtimes in dotnet --list-runtimes' {
        $rt = Get-LcDotnet8Runtime @(
            'Microsoft.AspNetCore.App 8.0.8 [C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App]',
            'Microsoft.AspNetCore.App 8.0.22 [C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App]',
            'Microsoft.NETCore.App 8.0.22 [C:\Program Files\dotnet\shared\Microsoft.NETCore.App]',
            'Microsoft.NETCore.App 9.0.1 [C:\Program Files\dotnet\shared\Microsoft.NETCore.App]')
        $rt.AspNetCore | Should -Be '8.0.22'
        $rt.NetCore | Should -Be '8.0.22'
        (Get-LcDotnet8Runtime @('Microsoft.NETCore.App 9.0.1 [x]')).AspNetCore | Should -BeNullOrEmpty
    }
    It 'warns about SQL Server 2014 before SP3 and about its end of support' {
        $old = Get-LcSqlServerInfo '12.0.5000.0' 'Standard Edition (64-bit)'
        $old.IsSql2014 | Should -BeTrue
        ($old.Warnings -join ' ') | Should -Match 'SP3'
        $sp3 = Get-LcSqlServerInfo '12.0.6449.1' 'Standard Edition (64-bit)'
        ($sp3.Warnings -join ' ') | Should -Not -Match 'Chưa cài'
        ($sp3.Warnings -join ' ') | Should -Match '07/2024'
        $sp3.HasAgent | Should -BeTrue
        (Get-LcSqlServerInfo '16.0.4135.4' 'Express Edition (64-bit)').HasAgent | Should -BeFalse
    }
}

Describe 'Backup file names and chains' {
    BeforeAll {
        $script:files = @(
            'LandBase_full_20261210T011500Z.bak', 'LandBase_log_20261210T013000Z.trn',
            'LandBase_full_20261211T011500Z.bak', 'LandBase_diff_20261211T071500Z.dif', 'LandBase_log_20261211T070000Z.trn',
            'LandBase_log_20261211T074500Z.trn', 'LandBase_log_20261211T080000Z.trn', 'LandBase_log_20261211T081500Z.trn',
            'LandBase_predeploy_20261211T075000Z_1.4.0-abc12345.bak', 'Other_full_20261212T011500Z.bak', 'LandBase_full_20261211T011500Z.bak.sha256',
            'LandBase_full_20261212T011500Z.dif') | ForEach-Object { "D:\SqlBackup\$_" }
    }
    It 'parses names and rejects foreign or inconsistent files' {
        (Get-LcBackupInfo 'D:\x\LandBase_log_20261211T074500Z.trn' 'LandBase').Utc | Should -Be ([datetime]::new(2026, 12, 11, 7, 45, 0, [DateTimeKind]::Utc))
        Get-LcBackupInfo 'LandBase_full_20261212T011500Z.dif' 'LandBase' | Should -BeNullOrEmpty
        Get-LcBackupInfo 'Other_full_20261212T011500Z.bak' 'LandBase' | Should -BeNullOrEmpty
        (Get-LcBackupInfo 'LandBase_predeploy_20261211T075000Z_1.4.0-abc12345.bak' 'LandBase').Type | Should -Be 'predeploy'
    }
    It 'builds the same names as the Agent job step' {
        New-LcBackupFileName 'LandBase' 'log' ([datetime]::new(2026, 12, 11, 7, 45, 0, [DateTimeKind]::Utc)) | Should -Be 'LandBase_log_20261211T074500Z.trn'
        New-LcBackupFileName 'LandBase' 'predeploy' ([datetime]::new(2026, 12, 11, 7, 50, 0, [DateTimeKind]::Utc)) -Release '1.4.0-abc' | Should -Be 'LandBase_predeploy_20261211T075000Z_1.4.0-abc.bak'
        { New-LcBackupFileName 'Land;Base' 'full' (Get-Date) } | Should -Throw
    }
    It 'restores the latest chain: newest full, newest diff, logs after the diff' {
        $c = Select-LcBackupChain -Files $script:files -Database 'LandBase'
        $c.Full.Name | Should -Be 'LandBase_full_20261211T011500Z.bak'
        $c.Diff.Name | Should -Be 'LandBase_diff_20261211T071500Z.dif'
        $c.Logs.Name | Should -Be @('LandBase_log_20261211T074500Z.trn', 'LandBase_log_20261211T080000Z.trn', 'LandBase_log_20261211T081500Z.trn')
        $c.CoversStopAt | Should -BeTrue
    }
    It 'stops at a point in time and includes the first log after it' {
        $c = Select-LcBackupChain -Files $script:files -Database 'LandBase' -StopAtUtc ([datetime]::new(2026, 12, 11, 7, 50, 0, [DateTimeKind]::Utc))
        $c.Diff.Name | Should -Be 'LandBase_diff_20261211T071500Z.dif'
        $c.Logs.Name | Should -Be @('LandBase_log_20261211T074500Z.trn', 'LandBase_log_20261211T080000Z.trn')
        $c.CoversStopAt | Should -BeTrue
    }
    It 'uses an older full when the point in time is before the newest full' {
        $c = Select-LcBackupChain -Files $script:files -Database 'LandBase' -StopAtUtc ([datetime]::new(2026, 12, 10, 12, 0, 0, [DateTimeKind]::Utc))
        $c.Full.Name | Should -Be 'LandBase_full_20261210T011500Z.bak'
        $c.Diff | Should -BeNullOrEmpty
        # the log chain runs on across later full backups: the first log after the point closes the chain
        $c.Logs.Name | Should -Be @('LandBase_log_20261210T013000Z.trn', 'LandBase_log_20261211T070000Z.trn')
        $c.CoversStopAt | Should -BeTrue
        $none = Select-LcBackupChain -Files @('D:\x\LandBase_full_20261210T011500Z.bak', 'D:\x\LandBase_log_20261210T013000Z.trn') -Database 'LandBase' -StopAtUtc ([datetime]::new(2026, 12, 10, 12, 0, 0, [DateTimeKind]::Utc))
        $none.CoversStopAt | Should -BeFalse   # no log after the point yet: data only up to the last log
    }
    It 'returns nothing without a full backup' {
        Select-LcBackupChain -Files @('D:\x\LandBase_log_20261211T074500Z.trn') -Database 'LandBase' | Should -BeNullOrEmpty
    }
    It 'prunes old files but never the newest full chain; pre-deployment backups by age' {
        $now = [datetime]::new(2026, 12, 30, 0, 0, 0, [DateTimeKind]::Utc)
        $mk = { param($n, $daysOld) [pscustomobject]@{ Name = $n; FullName = "D:\b\$n"; LastWriteTimeUtc = $now.AddDays(-$daysOld) } }
        $set = @(
            (& $mk 'LandBase_full_20261210T011500Z.bak' 20), (& $mk 'LandBase_log_20261210T013000Z.trn' 20),
            (& $mk 'LandBase_full_20261211T011500Z.bak' 19), (& $mk 'LandBase_log_20261211T074500Z.trn' 19),
            (& $mk 'LandBase_predeploy_20261211T075000Z_1.4.0-a.bak' 19), (& $mk 'LandBase_predeploy_20261228T075000Z_1.5.0-b.bak' 2),
            (& $mk 'Other_full_20261201T011500Z.bak' 29))
        $gone = Select-LcPrunableBackups -Files $set -Database 'LandBase' -NowUtc $now -RetentionDays 7
        $gone.Name | Should -Be @('LandBase_full_20261210T011500Z.bak', 'LandBase_log_20261210T013000Z.trn', 'LandBase_predeploy_20261211T075000Z_1.4.0-a.bak')
    }
    It 'keeps everything when there is no full backup' {
        $now = [datetime]::new(2026, 12, 30, 0, 0, 0, [DateTimeKind]::Utc)
        $set = @([pscustomobject]@{ Name = 'LandBase_log_20261201T000000Z.trn'; FullName = 'x'; LastWriteTimeUtc = $now.AddDays(-30) })
        @(Select-LcPrunableBackups -Files $set -Database 'LandBase' -NowUtc $now -RetentionDays 7).Count | Should -Be 0
    }
}

Describe 'New-LcBackupStepSql' {
    It 'produces a SQL Server 2014 compatible step for <_>' -ForEach @('full', 'diff', 'log') {
        $sql = New-LcBackupStepSql -Database 'LandBase' -Type $_ -BackupDir 'D:\SqlBackup\LandBase\' -Compression $true
        $sql | Should -Match "@type varchar\(4\) = '$_'"
        $sql | Should -Match "@dir nvarchar\(260\) = N'D:\\SqlBackup\\LandBase'"
        $sql | Should -Match 'CHECKSUM'
        $sql | Should -Match 'RESTORE VERIFYONLY'
        $sql | Should -Match 'COMPRESSION'
        $sql | Should -Not -Match 'STRING_AGG|CREATE OR ALTER|DROP DATABASE IF EXISTS|OPENJSON|STRING_SPLIT|TRIM\('
    }
    It 'adds encryption only with a certificate and validates inputs' {
        New-LcBackupStepSql -Database 'LandBase' -Type 'full' -BackupDir 'D:\b' -EncryptCertificate 'LandCoreBackupCert' | Should -Match "@cert sysname = N'LandCoreBackupCert'"
        { New-LcBackupStepSql -Database "x'; DROP" -Type 'full' -BackupDir 'D:\b' } | Should -Throw
        { New-LcBackupStepSql -Database 'LandBase' -Type 'full' -BackupDir "D:\b'; --" } | Should -Throw
        { New-LcBackupStepSql -Database 'LandBase' -Type 'full' -BackupDir 'backup' } | Should -Throw
        { New-LcBackupStepSql -Database 'LandBase' -Type 'full' -BackupDir 'D:\b' -EncryptCertificate 'a b' } | Should -Throw
    }
}

Describe 'Package web.config' {
    BeforeAll { [xml]$script:wc = Get-Content (Join-Path $PSScriptRoot '../web.config') -Raw }
    It 'hosts the API in-process and keeps the SPA static' {
        $script:wc.configuration.'system.webServer'.aspNetCore.hostingModel | Should -Be 'inprocess'
        $script:wc.configuration.'system.webServer'.aspNetCore.arguments | Should -Be '.\LandBase.Api.dll'
        $loc = $script:wc.configuration.location | Where-Object { $_.path -eq 'wwwroot' }
        $loc.'system.webServer'.handlers.remove.name | Should -Be 'aspNetCore'
    }
    It 'limits uploads like nginx (52 MiB) and has no removeServerHeader (not on WS2016)' {
        $script:wc.configuration.'system.webServer'.security.requestFiltering.requestLimits.maxAllowedContentLength | Should -Be '54525952'
        $script:wc.SelectNodes('//@removeServerHeader').Count | Should -Be 0
    }
    It 'hides internal endpoints and falls back to index.html' {
        $rules = $script:wc.configuration.'system.webServer'.rewrite.rules.rule
        ($rules | Where-Object name -eq 'internal-only').match.url | Should -Be '^(health|metrics|hangfire|swagger)(/|$)'
        ($rules | Where-Object name -eq 'spa-fallback').action.url | Should -Be 'wwwroot/index.html'
        $names = @($rules.name)
        $names.IndexOf('health-live') | Should -BeLessThan $names.IndexOf('internal-only')
        $names.IndexOf('internal-only') | Should -BeLessThan $names.IndexOf('api')
    }
    It 'sends the same CSP as nginx to the SPA only' {
        $nginx = Get-Content (Join-Path $PSScriptRoot '../../nginx/templates/snippets/headers-web.conf.template') -Raw
        $csp = ($script:wc.configuration.location | Where-Object { $_.path -eq 'wwwroot' }).'system.webServer'.httpProtocol.customHeaders.add | Where-Object name -eq 'Content-Security-Policy'
        $nginx | Should -Match ([regex]::Escape($csp.value))
        $csp.value | Should -Not -Match 'unsafe-inline'
        @($script:wc.configuration.'system.webServer'.httpProtocol.customHeaders.add.name) | Should -Not -Contain 'Content-Security-Policy'
    }
}
