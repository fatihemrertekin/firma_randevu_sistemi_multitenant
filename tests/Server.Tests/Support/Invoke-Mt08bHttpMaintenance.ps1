# Loaded by Invoke-Mt07ProvisioningTests.ps1 -HttpMaintenance.
function Invoke-Mt08bHttpMaintenance {
    $targetArgs = New-Mt07Arguments $operation $slug $email $safePassword
    $target = & $tool @targetArgs | ConvertFrom-Json
    $sideOperation = [guid]::NewGuid()
    $sideSlug = "mt07-test-$($sideOperation.ToString('N'))"
    $sideEmail = "http-$($sideOperation.ToString('N'))@example.test"
    try {
        $sideArgs = New-Mt07Arguments $sideOperation $sideSlug $sideEmail $safePassword
        $side = & $tool @sideArgs | ConvertFrom-Json
        $session = [Microsoft.PowerShell.Commands.WebRequestSession]::new()
        Complete-OwnerMfa $session $sideSlug $sideEmail $password
        $ownerBefore = Get-OwnerFingerprint ([guid]$side.TenantId)
        $keysBefore = @(Get-RunKeyHashes ([guid]$side.TenantId))
        $sessionCookies = $session.Cookies.GetAllCookies()
        if (!($sessionCookies.Name -like 'FirmaRandevu.MT04B.App.*') -or
            'FirmaRandevu.MT04B.Active' -cnotin $sessionCookies.Name) { throw 'Sentetik Owner oturumu eksik.' }
        $cookie = ($sessionCookies | Where-Object { $_.Name -like 'FirmaRandevu.MT04B.App.*' -or $_.Name -ceq 'FirmaRandevu.MT04B.Active' } |
            ForEach-Object { $_.Name + '=' + $_.Value }) -join '; '
        $container = @(docker @compose ps -q db)
        if ($LASTEXITCODE -or $container.Count -ne 1 -or $container[0] -cnotmatch '^[a-f0-9]{64}$') {
            throw 'MT08B HTTP PostgreSQL hedefi doğrulanamadı.'
        }
        $httpOperation = [guid]::NewGuid()
        $process = [Diagnostics.ProcessStartInfo]::new('dotnet')
        $process.WorkingDirectory = $MtRoot
        $process.UseShellExecute = $false
        $process.RedirectStandardInput = $true
        foreach ($arg in 'tests/Server.Tests/bin/Release/net10.0/Server.Tests.dll','-explicit','only','-diagnostics',
                     '-method','Server.Tests.TenantHttpMaintenanceTests.QueuedHttpRequestAndReopenedConnectionsRespectRealMaintenance') {
            $process.ArgumentList.Add($arg)
        }
        $process.Environment['FIRMA_MT08B_HTTP_FIXTURE'] = (@{
            Container=$container[0]; Target=$target.TenantId; Slug=$slug; Operation=$httpOperation.ToString('D')
            SideSlug=$sideSlug; SideEmail=$sideEmail
        } | ConvertTo-Json -Compress)
        $child = [Diagnostics.Process]::Start($process)
        try {
            $child.StandardInput.WriteLine($cookie)
            $child.StandardInput.Close()
            if (!$child.WaitForExit(120000)) { $child.Kill($true); throw 'HTTP bakım kabul süresi aşıldı.' }
            if ($child.ExitCode) { throw 'HTTP bakım kabulü başarısız.' }
        } finally { $child.Dispose() }
        Assert-Equals (Get-OwnerFingerprint ([guid]$side.TenantId)) $ownerBefore 'diğer tenant Identity'
        if (Compare-Object $keysBefore @(Get-RunKeyHashes ([guid]$side.TenantId)) -SyncWindow 0) {
            throw 'Diğer tenant anahtar halkası değişti.'
        }
    } finally {
        try {
            if ($httpOperation -and $target.TenantId -match '^[a-f0-9-]{36}$') {
                $null = Read-Sql $platform @"
DELETE FROM control."OperationAuditLogs" WHERE "InstallationId"='$($target.TenantId)'
 AND "CorrelationId"='$httpOperation' AND "Operation"='MT08BMigration'
 AND EXISTS (SELECT FROM control."Installations" WHERE "Id"='$($target.TenantId)' AND "Code"='$slug');
"@
            }
        } finally { Clear-RunFixture $sideOperation $sideSlug }
    }
}
