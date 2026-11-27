#Requires -Version 7.4
[CmdletBinding()]
param(
    [switch]$NoisyNeighbor,
    [ValidatePattern('^[0-9a-f]{32}$')]
    [string]$ScaleManifest,
    [ValidateSet('off', 'a', 'b', 'platform')]
    [string]$Pool = 'off',
    [switch]$UseAvailableHostRam
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')
$mt = Get-MtComposeArgs Local
Assert-MtLocalDatabase $mt
$gate = pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Test-Mt04aPerformanceBudget.ps1')
if ($LASTEXITCODE) { $gate; exit $LASTEXITCODE }
$initial = ($gate -join "`n") | ConvertFrom-Json
$windows = @($initial.Storage | Where-Object { $_.Scope -match '^[A-Za-z]:\\$' })
if (!$windows.Count) { throw 'İzlenecek Windows birimi doğrulanamadı.' }
$directory = Join-Path $MtRoot '.local/mt/mt04a-p'
if ((Test-Path -LiteralPath $directory) -and
    ((Get-Item -LiteralPath $directory).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Benchmark çıktı dizini yeniden yönlendirilemez.'
}
[void][IO.Directory]::CreateDirectory($directory)
$binary = Join-Path $MtRoot 'tests/Server.Tests/bin/Release/net10.0/Server.Tests.exe'
if (!(Test-Path -LiteralPath $binary -PathType Leaf)) { throw 'Önce Release test runner derlenmelidir.' }
$run = [Guid]::NewGuid().ToString('N')
$dbContainer = docker @mt ps -q db
if ($LASTEXITCODE -ne 0 -or !$dbContainer) { throw 'Yerel MT PostgreSQL container kimliği okunamadı.' }
$probe = @'
SELECT json_build_object(
 'active', count(*) FILTER (WHERE application_name='firma-randevu-mt04a' AND state='active'),
 'idle', count(*) FILTER (WHERE application_name='firma-randevu-mt04a' AND state='idle'),
 'open', count(*) FILTER (WHERE application_name='firma-randevu-mt04a'),
 'clients', count(*) FILTER (WHERE backend_type='client backend'),
 'wal_bytes',(SELECT wal_bytes FROM pg_stat_wal),
 'tenant_stats', (SELECT json_agg(d) FROM
   (SELECT datname, sessions, xact_commit, xact_rollback, blks_read, blks_hit, tup_returned
    FROM pg_stat_database WHERE datname LIKE 'firma_randevu_mt_tenant_%' OR datname='firma_randevu_mt_platform') d))
FROM pg_stat_activity;
'@

$start = [Diagnostics.ProcessStartInfo]::new($binary)
$start.WorkingDirectory = $MtRoot
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$start.Environment['FIRMA_MT04AP_RUN'] = $run
if ($ScaleManifest -and $NoisyNeighbor) { throw 'Ölçek ve A/B noisy-neighbor ayrı koşulardır.' }
$scenario = if ($ScaleManifest) {
    $start.Environment['FIRMA_MT04AP_MANIFEST'] = $ScaleManifest
    $start.Environment['FIRMA_MT04AP_POOL'] = $Pool
    'Scale'
} elseif ($NoisyNeighbor) { 'NoisyNeighbor' } else { 'Baseline' }
foreach ($argument in @('-explicit','only','-method',"Server.Tests.TenantPerformanceTests.$scenario",'-noColor','-result-xml',(Join-Path $directory "$run.xml"))) {
    $start.ArgumentList.Add($argument)
}
$process = [Diagnostics.Process]::Start($start)
$stdout = $process.StandardOutput.ReadToEndAsync()
$stderr = $process.StandardError.ReadToEndAsync()
$clock = [Diagnostics.Stopwatch]::StartNew()
$resources = [Collections.Generic.Queue[object]]::new()
try {
    do {
        if ($clock.Elapsed.TotalMinutes -gt 15) { throw 'A/B koşusu süre bütçesini aştı.' }
        $growth = 0L
        $diskFree = [ordered]@{}
        foreach ($volume in $windows) {
            $free = [IO.DriveInfo]::new($volume.Scope).AvailableFreeSpace
            $growth += [math]::Max(0L, $volume.FreeBytes - $free)
            if ($free -lt $volume.TotalBytes / 5 -or $growth -gt 5000000000) { throw 'A/B koşusu Windows disk bütçesini aştı.' }
            $diskFree[$volume.Scope] = $free
        }
        $hostCpu = (Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'").PercentProcessorTime
        $hostMem = Get-CimInstance Win32_OperatingSystem
        $process.Refresh()
        $runner = Get-Process -Id $process.Id -ErrorAction SilentlyContinue
        $sample = docker --context desktop-linux stats --no-stream --format '{{json .}}' $dbContainer
        if ($LASTEXITCODE) { throw 'MT PostgreSQL kaynak örneği okunamadı.' }
        $guest = docker @mt exec -T db sh -c "grep -E '^(MemTotal|MemAvailable):' /proc/meminfo; head -n 1 /proc/stat"
        if ($LASTEXITCODE) { throw 'Docker VM kaynak örneği okunamadı.' }
        $database = $probe | docker @mt exec -T db psql -X -qAt -v ON_ERROR_STOP=1 -U postgres -d firma_randevu_mt
        if ($LASTEXITCODE) { throw 'MT PostgreSQL bağlantı örneği okunamadı.' }
        $observation = [pscustomobject]@{
            ElapsedMs = $clock.ElapsedMilliseconds
            HostCpuPercent = $hostCpu
            HostRamUsedPercent = 100.0 * (1.0 - $hostMem.FreePhysicalMemory / $hostMem.TotalVisibleMemorySize)
            HostDiskFreeBytes = $diskFree
            RunnerWorkingSetBytes = $runner.WorkingSet64
            RunnerCpuMs = $runner.TotalProcessorTime.TotalMilliseconds
            DockerVmCounters = $guest -join ' | '
            PostgresContainer = $sample | ConvertFrom-Json
            Postgres = $database | ConvertFrom-Json
        }
        $observation | ConvertTo-Json -Depth 7 -Compress | Add-Content -LiteralPath (Join-Path $directory "$run.samples.jsonl") -Encoding UTF8
        if ($ScaleManifest) {
            $resources.Enqueue($observation)
            while ($resources.Count -gt 1 -and $observation.ElapsedMs - $resources.Peek().ElapsedMs -gt 65000) {
                $null = $resources.Dequeue()
            }
            if ($hostMem.FreePhysicalMemory -lt 524288 -or $observation.Postgres.open -gt 88 -or
                ($observation.ElapsedMs - $resources.Peek().ElapsedMs -ge 55000 -and
                 ((!$UseAvailableHostRam -and ($resources | Measure-Object HostRamUsedPercent -Average).Average -gt 75) -or
                  ($resources | Measure-Object HostCpuPercent -Average).Average -gt 70))) {
                throw 'Ölçek koşusunda bağlantı veya sürekli Windows kaynak sınırı aşıldı.'
            }
        }
    } while (!$process.WaitForExit(3000))
    $stdout.GetAwaiter().GetResult() | Set-Content -LiteralPath (Join-Path $directory "$run.log") -Encoding UTF8
    $messages = $stderr.GetAwaiter().GetResult()
    if ($messages) { [Console]::Error.Write($messages) }
    "A/B $scenario koşusu: $run"
    exit $process.ExitCode
} finally {
    if (!$process.HasExited) {
        $process.Kill($true)
        $process.WaitForExit()
    }
    $process.Dispose()
}
