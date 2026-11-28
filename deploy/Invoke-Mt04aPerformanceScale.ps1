#Requires -Version 7.4
[CmdletBinding(DefaultParameterSetName='Scale')]
param(
    [Parameter(Mandatory, ParameterSetName='Scale')]
    [ValidateSet(10, 50, 100)]
    [int]$TenantCount,
    [Parameter(ParameterSetName='Scale')]
    [Parameter(ParameterSetName='Resume')]
    [switch]$UseAvailableHostRam,
    [Parameter(ParameterSetName='Scale')]
    [switch]$OperationsOnly,
    [Parameter(Mandatory, ParameterSetName='Recover')]
    [ValidatePattern('^[0-9a-f]{32}$')]
    [string]$RecoverManifest,
    [Parameter(Mandatory, ParameterSetName='Resume')]
    [ValidatePattern('^[0-9a-f]{32}$')]
    [string]$ResumeOperations
)

$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')
$mt = Get-MtComposeArgs Local
Assert-MtLocalDatabase $mt
$operations = Join-Path $PSScriptRoot 'Invoke-Mt04aPerformanceOperations.ps1'
$load = Join-Path $PSScriptRoot 'Invoke-Mt04aPerformanceBaseline.ps1'
$disk = Join-Path $PSScriptRoot 'Test-Mt04aPerformanceBudget.ps1'
$directory = Join-Path $MtRoot '.local/mt/mt04a-p'
if ((Test-Path -LiteralPath $directory) -and
    ((Get-Item -LiteralPath $directory).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Benchmark dizini yeniden yönlendirilemez.'
}
[void][IO.Directory]::CreateDirectory($directory)
$id = if ($RecoverManifest) { $RecoverManifest } elseif ($ResumeOperations) { $ResumeOperations } else { [Guid]::NewGuid().ToString('N') }
$manifest = Join-Path $directory "$id.manifest.json"
$package = Join-Path $directory "$id.ef.sql"

function Clear-Scale([string[]]$Ids) {
    if (!$Ids.Count -or @($Ids | Where-Object { $_ -cnotmatch '^[0-9a-f]{12}$' }).Count) {
        throw 'Benchmark manifest kimlikleri geçersiz.'
    }
    $failed = @($Ids | ForEach-Object -Parallel {
        $null = pwsh -NoProfile -File $using:operations -RunId $_ -CleanOnly
        if ($LASTEXITCODE) { $_ }
    } -ThrottleLimit 4)
    if ($failed) { throw "Temizlik tamamlanamadı. Manifest $id korunuyor." }
    if (Test-Path -LiteralPath $package) {
        if ((Get-Item -LiteralPath $package).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw 'Geçici SQL paketi yeniden yönlendirilmiş.'
        }
        Remove-Item -LiteralPath $package
    }
    Remove-Item -LiteralPath $manifest
}

function Read-ScaleManifest {
    if ((Get-Item -LiteralPath $manifest).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Benchmark manifesti yeniden yönlendirilemez.'
    }
    $known = @(Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json)
    if (!$known.Count -or @($known | Where-Object { $_ -cnotmatch '^[0-9a-f]{12}$' }).Count -or
        @($known | Select-Object -Unique).Count -ne $known.Count) {
        throw 'Manifest benzersiz ve geçerli koşu kimlikleri içermeli.'
    }
    $known
}

if ($RecoverManifest) {
    Clear-Scale @(Read-ScaleManifest)
    return
}

function Assert-ScaleHeadroom {
    $memory = Get-CimInstance Win32_OperatingSystem
    if ($memory.FreePhysicalMemory -lt 524288 -or
        (!$UseAvailableHostRam -and 1.0 - $memory.FreePhysicalMemory / $memory.TotalVisibleMemorySize -gt 0.75)) {
        throw 'Windows RAM durumu koşuya başlamak için uygun değil.'
    }
    $reading = pwsh -NoProfile -File $disk -ExpectedGrowthBytes 0
    if ($LASTEXITCODE) { throw 'Benchmark disk kapısı kapandı.' }
    $reading = ($reading -join "`n") | ConvertFrom-Json
    $growth = 0L
    foreach ($initialVolume in $initial.Storage | Where-Object Scope -Match '^[A-Za-z]:\\$') {
        $volume = $reading.Storage | Where-Object Scope -eq $initialVolume.Scope
        if (!$volume) { throw 'Benchmark saklama hedefi değişti.' }
        $growth += [math]::Max(0L, $initialVolume.FreeBytes - $volume.FreeBytes)
    }
    if ($growth -gt 5000000000) { throw 'Benchmark 5 GB ek saklama bütçesini aştı.' }
}

function Measure-ScaleDdl([string[]]$Ids,[string]$ColumnPrefix,[string]$OutputName) {
    $ddlResults = foreach ($parallelism in 1,4) {
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $targets = @($Ids | ForEach-Object -Parallel {
            $compose = $using:mt
            $parallelism = $using:parallelism
            $database = "firma_randevu_mt_tenant_p$_"
            $role = "mt04_migrator_p$_"
            $owner = "mt04_owner_p$_"
            $marker = "9f74af90-b599-4a93-ad29-$_"
            $prefix = $using:ColumnPrefix
            $column = "${prefix}_$parallelism"
            $sql = @"
BEGIN;
SET LOCAL ROLE $owner;
SET LOCAL lock_timeout='2s';
SET LOCAL statement_timeout='10s';
DO `$`$ BEGIN
  IF current_database() <> '$database' OR current_user <> '$owner'
    OR NOT EXISTS (SELECT 1 FROM pg_database d JOIN pg_db_role_setting s ON s.setdatabase=d.oid AND s.setrole=0
      WHERE d.datname=current_database() AND s.setconfig=ARRAY['app.tenant_id=$marker'])
  THEN RAISE EXCEPTION 'DDL target identity mismatch'; END IF;
END `$`$;
ALTER TABLE public."StaffMembers" ADD COLUMN IF NOT EXISTS $column integer;
COMMIT;
"@
            $timer = [Diagnostics.Stopwatch]::StartNew()
            $null = $sql | docker @compose exec -T db psql -X -qAt -v ON_ERROR_STOP=1 -U $role -d $database
            [pscustomobject]@{RunId=$_;Ms=$timer.ElapsedMilliseconds;Succeeded=($LASTEXITCODE -eq 0)}
        } -ThrottleLimit $parallelism)
        [pscustomobject]@{Parallelism=$parallelism;TotalMs=$watch.ElapsedMilliseconds;Targets=$targets}
        if ( @($targets | Where-Object { !$_.Succeeded }).Count) { break }
    }
    ConvertTo-Json -InputObject @($ddlResults) -Depth 6 | Set-Content -LiteralPath (Join-Path $directory $OutputName) -Encoding UTF8
    if (@($ddlResults.Targets | Where-Object { !$_.Succeeded }).Count) { throw 'Bir veya daha fazla sentetik DDL hedefi başarısız.' }
}

$preflight = pwsh -NoProfile -File $disk
if ($LASTEXITCODE) { $preflight; exit $LASTEXITCODE }
$initial = ($preflight -join "`n") | ConvertFrom-Json
Assert-ScaleHeadroom
if ($ResumeOperations) {
    $ids = @(Read-ScaleManifest)
    $backupPath = Get-Item -LiteralPath (Join-Path $directory "$id.backup.json")
    $setupPath = Get-Item -LiteralPath (Join-Path $directory "$id.setup.json")
    if (($backupPath.Attributes -bor $setupPath.Attributes) -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Operasyon kanıtı yeniden yönlendirilemez.'
    }
    $backup = Get-Content -LiteralPath $backupPath.FullName -Raw | ConvertFrom-Json
    $setup = @(Get-Content -LiteralPath $setupPath.FullName -Raw | ConvertFrom-Json)
    if (!$backup.RestoreVerified -or !$backup.LockRetryVerified -or $setup.Count -ne $ids.Count -or
        (Compare-Object ($setup.RunId | Sort-Object) ($ids | Sort-Object))) {
        throw 'Kurtarılan manifest için tamamlanmış kurulum ve restore kanıtı gerekli.'
    }
    if (Test-Path -LiteralPath (Join-Path $directory "$id.ddl.json")) {
        throw 'DDL sonucu mevcut. Yeniden ölçmek yerine normal manifest temizliğini kullanın.'
    }
    if (Test-Path -LiteralPath (Join-Path $directory "$id.resume-ddl.json")) {
        throw 'Kurtarma DDL sonucu zaten mevcut. Manifesti temizleyin.'
    }
    try {
        Measure-ScaleDdl $ids ('mt04ap_' + [Guid]::NewGuid().ToString('N').Substring(0,12)) "$id.resume-ddl.json"
    } finally {
        Clear-Scale $ids
    }
    return
}
$ids = @(1..$TenantCount | ForEach-Object { [Guid]::NewGuid().ToString('N').Substring(0,12) })
if (@($ids | Select-Object -Unique).Count -ne $TenantCount) { throw 'Benchmark koşu kimlikleri benzersiz olmalı.' }
ConvertTo-Json -InputObject $ids -Compress | Set-Content -LiteralPath $manifest -Encoding UTF8
"MT04A-P ölçek manifesti: $id"
try {
    $previous = $env:ConnectionStrings__AppDatabase
    $mode = $env:TenantRouting__Mode
    try {
        $env:TenantRouting__Mode = 'SingleTenant'
        $env:ConnectionStrings__AppDatabase = 'Host=127.0.0.1;Port=1;Database=ef_offline;Username=ef_offline;Timeout=1'
        if (Test-Path -LiteralPath $package) { throw 'Geçici SQL paketi yolu dolu.' }
        dotnet tool run dotnet-ef migrations script --idempotent --no-build --configuration Release --project src/Server --startup-project src/Server --output $package
        if ($LASTEXITCODE) { throw 'Ölçek için çevrimdışı EF paketi oluşturulamadı.' }
    } finally {
        $env:ConnectionStrings__AppDatabase = $previous
        $env:TenantRouting__Mode = $mode
    }
    $width = if ($TenantCount -eq 100) { 4 } else { 2 }
    $setup = for ($offset=0; $offset -lt $ids.Count; $offset+=$width) {
        Assert-ScaleHeadroom
        $last = [math]::Min($offset + $width - 1, $ids.Count - 1)
        $batch = @($ids[$offset..$last] | ForEach-Object -Parallel {
            $entry = pwsh -NoProfile -File $using:operations -RunId $_ -ProvisionOnly -SqlPackageId $using:id
            if ($LASTEXITCODE) {
                [pscustomobject]@{Failed=$true; RunId=$_}
            } else {
                $entry | Where-Object { $_ -match '^\{' } | ConvertFrom-Json
            }
        } -ThrottleLimit $width)
        if ($batch.Count -ne ($last - $offset + 1) -or ($batch | Where-Object Failed)) {
            throw 'Geçici tenant kurulum grubunda hata oluştu.'
        }
        $batch
    }
    ConvertTo-Json -InputObject @($setup) -Depth 4 | Set-Content -LiteralPath (Join-Path $directory "$id.setup.json") -Encoding UTF8
    $pools = @(if (!$OperationsOnly) {
        if ($TenantCount -eq 10) { 'off', 'a', 'b', 'platform' } else { 'off', 'platform' }
    })
    $ramArgs = @(if ($UseAvailableHostRam) { '-UseAvailableHostRam' })
    foreach ($pool in $pools) {
        # Db creation and host filesystem scanning can outlive provisioning itself.
        $settle = [Diagnostics.Stopwatch]::StartNew()
        $quiet = 0
        while ($quiet -lt 3 -and $settle.Elapsed.TotalSeconds -lt 90) {
            $cpu = (Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'").PercentProcessorTime
            $quiet = if ($cpu -le 50) { $quiet + 1 } else { 0 }
            if ($quiet -lt 3) { Start-Sleep -Seconds 5 }
        }
        if ($quiet -lt 3) { throw 'Provisioning sonrası Windows CPU yükü ölçüm için düşmedi.' }
        Assert-ScaleHeadroom
        pwsh -NoProfile -File $load -ScaleManifest $id -Pool $pool @ramArgs
        if ($LASTEXITCODE) { throw "Benchmark veya güvenlik kontrolü başarısız (pool=$pool)." }
    }
    Assert-ScaleHeadroom
    $restoreEvidence = pwsh -NoProfile -File $operations
    $backupResult = $restoreEvidence | Where-Object { $_ -match '^\{' } | ConvertFrom-Json
    if ($LASTEXITCODE -or !$backupResult.RestoreVerified -or !$backupResult.LockRetryVerified) {
        throw 'Temsili DDL öncesi doğrulanmış yedek ve restore provası gerekli.'
    }
    $backupResult | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $directory "$id.backup.json") -Encoding UTF8
    Measure-ScaleDdl $ids "mt04ap_probe" "$id.ddl.json"
} finally {
    Clear-Scale $ids
}
