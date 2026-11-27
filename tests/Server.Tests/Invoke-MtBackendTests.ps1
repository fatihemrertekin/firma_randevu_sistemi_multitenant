[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [string[]]$TestArguments = @('-noColor', '-maxThreads', '4')
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../deploy/LocalCompose.ps1')
$context = Get-MtDockerContext
$binary = Join-Path $PSScriptRoot "bin/$Configuration/net10.0/Server.Tests.exe"
if (-not (Test-Path -LiteralPath $binary -PathType Leaf)) { throw 'Önce sunucu test projesini derleyin.' }

$run = [guid]::NewGuid().ToString('N')
$filters = @('--filter', 'label=tr.firmarandevu.project=mt-test', '--filter', "label=tr.firmarandevu.test-run=$run")
$start = [Diagnostics.ProcessStartInfo]::new($binary)
$start.WorkingDirectory = $MtRoot
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$start.Environment['FIRMA_MT_TEST_RUN'] = $run
foreach ($argument in $TestArguments) { $start.ArgumentList.Add($argument) }

$process = [Diagnostics.Process]::Start($start)
try {
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    Write-Output "MT test run $run (PID $($process.Id))"
    if (-not $process.HasExited) { Wait-Process -InputObject $process }
    $testExit = $process.ExitCode
    $testOutput = $stdout.GetAwaiter().GetResult()
    $testErrors = $stderr.GetAwaiter().GetResult()
} finally {
    if (-not $process.HasExited) {
        $process.Kill($true)
        $process.WaitForExit()
    }
    $containers = @(docker --context $context ps -aq @filters)
    if ($LASTEXITCODE -ne 0) { throw "MT test kaynakları doğrulanamadı ($run)." }
    if ($containers.Count) {
        foreach ($id in $containers) {
            $identity = docker --context $context inspect --type container --format '{{.Config.Image}} {{.HostConfig.AutoRemove}}' $id
            if ($LASTEXITCODE -ne 0 -or $identity -cne 'firma-randevu-mt-postgres:18.6-trixie true') {
                throw "Beklenmeyen test konteyneri ($run)."
            }
        }
        docker --context $context rm --force --volumes @containers | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "MT test kaynakları temizlenemedi ($run)." }
    }
    $remaining = @(docker --context $context ps -aq @filters)
    if ($LASTEXITCODE -ne 0 -or $remaining.Count) { throw "Bu MT koşusunun konteynerleri kaldı ($run)." }
    Write-Output "MT test run ${run}: $($containers.Count) kalan konteyner temizlendi."
    $process.Dispose()
}
if ($testOutput) { Write-Output $testOutput }
if ($testErrors) { [Console]::Error.Write($testErrors) }
exit $testExit
