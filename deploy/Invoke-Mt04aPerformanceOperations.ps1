#Requires -Version 7.4
[CmdletBinding()]
param(
    [ValidatePattern('^[0-9a-f]{12}$')]
    [string]$RunId = [Guid]::NewGuid().ToString('N').Substring(0, 12),
    [switch]$CleanOnly,
    [switch]$ProvisionOnly,
    [switch]$IdentityFixture,
    [ValidatePattern('^[0-9a-f]{32}$')]
    [string]$SqlPackageId
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')
$mt = Get-MtComposeArgs Local
Assert-MtLocalDatabase $mt
$maintenance = 'firma_randevu_mt'
$platform = 'firma_randevu_mt_platform'
$source = "firma_randevu_mt_tenant_p$RunId"
$restore = "${source}_restore"
$owner = "mt04_owner_p$RunId"
$migrator = "mt04_migrator_p$RunId"
$runtime = "mt04_runtime_p$RunId"
$roleList = "'$owner','$migrator','$runtime'"
$slug = "mtp-$RunId"
$label = "MT04A-P $RunId"
$stamp = "mt04a-p-$RunId"
$tenantId = "9f74af90-b599-4a93-ad29-$RunId"
$restoreId = "bf74af90-b599-4a93-ad29-$RunId"
$archive = "/tmp/mt04ap-$RunId.dump"
$directory = Join-Path $MtRoot '.local/mt/mt04a-p'
if ((Test-Path -LiteralPath $directory) -and
    ((Get-Item -LiteralPath $directory).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Benchmark dizini yeniden yönlendirilemez.'
}
$credentialFile = Join-Path $directory "$RunId.credential.json"

function Invoke-ProbeSql([string]$Database, [string]$Role, [string]$Sql) {
    $Sql | docker @mt exec -T db psql -X -qAt -v ON_ERROR_STOP=1 -U $Role -d $Database
    if ($LASTEXITCODE) { throw "MT04A-P SQL başarısız ($Database)." }
}

function Clear-Probe {
    # Prefix alone is insufficient for deletion. Check the run tag and owner before any DROP.
    $checks = @"
DO `$`$ BEGIN
  IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname IN ($roleList)
       AND shobj_description(oid,'pg_authid') IS DISTINCT FROM '$stamp')
    OR EXISTS (
      SELECT 1 FROM pg_database d JOIN pg_roles r ON r.oid=d.datdba
      LEFT JOIN pg_db_role_setting s ON s.setdatabase=d.oid AND s.setrole=0
      WHERE datname IN ('$source','$restore')
        AND (r.rolname <> '$owner' OR shobj_description(r.oid, 'pg_authid') IS DISTINCT FROM '$stamp'
          OR (datallowconn AND NOT coalesce(
               (datname='$source' AND s.setconfig=ARRAY['app.tenant_id=$tenantId'])
               OR (datname='$restore' AND s.setconfig=ARRAY['app.tenant_id=$restoreId']), false))))
  THEN RAISE EXCEPTION 'Benchmark cleanup target mismatch'; END IF;
END `$`$;
"@
    Invoke-ProbeSql $maintenance postgres $checks
    Invoke-ProbeSql $platform postgres @"
DELETE FROM control."Installations" WHERE "Id"='$tenantId' AND "Code"='$slug'
  AND "RoutingMode"='CentralPath' AND "DatabaseName"='$source' AND "RuntimeSecretReference"='$stamp';
"@
    Invoke-ProbeSql $maintenance postgres "SET client_min_messages=warning;`nDROP DATABASE IF EXISTS $restore;`nDROP DATABASE IF EXISTS $source;`nDROP ROLE IF EXISTS $runtime,$migrator,$owner;"
    docker @mt exec -T db rm -f -- $archive
    if ($LASTEXITCODE) { throw 'MT04A-P geçici arşivi temizlenemedi.' }
    $remaining = Invoke-ProbeSql $maintenance postgres "SELECT (SELECT count(*) FROM pg_database WHERE datname IN ('$source','$restore')) + (SELECT count(*) FROM pg_roles WHERE rolname IN ($roleList));"
    $routes = Invoke-ProbeSql $platform postgres "SELECT count(*) FROM control.`"Installations`" WHERE `"Id`"='$tenantId';"
    if ($remaining -cne '0' -or $routes -cne '0') { throw 'MT04A-P geçici kaynakları kaldı.' }
    if (Test-Path -LiteralPath $credentialFile) {
        $file = Get-Item -LiteralPath $credentialFile
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Geçici erişim kaydı yeniden yönlendirilmiş.' }
        Remove-Item -LiteralPath $credentialFile
    }
}

if ($CleanOnly) {
    if (!$PSBoundParameters.ContainsKey('RunId')) { throw 'Temizlik için önceki koşunun açık RunId değeri gerekli.' }
    Clear-Probe
    return
}
if ($IdentityFixture -and !$ProvisionOnly) { throw 'Kimlik fixture yalnız geçici tenant kurulumu içindir.' }

$null = pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Test-Mt04aPerformanceBudget.ps1')
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$occupied = Invoke-ProbeSql $maintenance postgres "SELECT (SELECT count(*) FROM pg_database WHERE datname IN ('$source','$restore')) + (SELECT count(*) FROM pg_roles WHERE rolname IN ($roleList));"
$occupiedRoute = Invoke-ProbeSql $platform postgres "SELECT count(*) FROM control.`"Installations`" WHERE `"Id`"='$tenantId' OR `"Code`"='$slug';"
if ($occupied -cne '0' -or $occupiedRoute -cne '0' -or (Test-Path -LiteralPath $credentialFile)) {
    throw 'Koşu kimliği başka bir kurulumla çakışıyor.'
}
docker @mt exec -T db test '!' -e $archive
if ($LASTEXITCODE) { throw 'Koşu arşivi zaten mevcut.' }

if ($SqlPackageId) {
    if (!$ProvisionOnly) { throw 'Paylaşılan SQL paketi yalnız ölçek hazırlığı içindir.' }
    $package = Get-Item -LiteralPath (Join-Path $directory "$SqlPackageId.ef.sql")
    if ($package.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'SQL paketi yeniden yönlendirilemez.' }
    $migrations = Get-Content -LiteralPath $package.FullName
} else {
    $previous = $env:ConnectionStrings__AppDatabase
    $mode = $env:TenantRouting__Mode
    try {
        $env:TenantRouting__Mode = 'SingleTenant'
        $env:ConnectionStrings__AppDatabase = 'Host=127.0.0.1;Port=1;Database=ef_offline;Username=ef_offline;Timeout=1'
        $migrations = dotnet tool run dotnet-ef migrations script --idempotent --no-build --configuration Release --project src/Server --startup-project src/Server
        if ($LASTEXITCODE) { throw 'Çevrimdışı migration SQL paketi üretilemedi.' }
    } finally {
        $env:ConnectionStrings__AppDatabase = $previous
        $env:TenantRouting__Mode = $mode
    }
}

function New-ProbeDatabase([string]$Database, [string]$Marker, [string]$AllowedRole) {
    Invoke-ProbeSql $maintenance postgres @"
CREATE DATABASE $Database OWNER $owner TEMPLATE template0 ALLOW_CONNECTIONS false;
BEGIN;
REVOKE ALL ON DATABASE $Database FROM PUBLIC;
ALTER DATABASE $Database SET app.tenant_id='$Marker';
GRANT CONNECT ON DATABASE $Database TO $AllowedRole;
ALTER DATABASE $Database ALLOW_CONNECTIONS true;
COMMIT;
"@
}

$report = [ordered]@{ RunId=$RunId; Cleanup=$false }
$retained = $false
try {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $password = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).ToLowerInvariant()
    Invoke-ProbeSql $maintenance postgres @"
SET log_statement='none';
SET log_min_error_statement='panic';
BEGIN;
CREATE ROLE $owner NOLOGIN NOINHERIT;
CREATE ROLE $migrator LOGIN NOINHERIT;
GRANT $owner TO $migrator WITH INHERIT FALSE, SET TRUE;
CREATE ROLE $runtime LOGIN NOINHERIT PASSWORD '$password';
COMMENT ON ROLE $owner IS '$stamp';
COMMENT ON ROLE $migrator IS '$stamp';
COMMENT ON ROLE $runtime IS '$stamp';
COMMIT;
"@
    New-ProbeDatabase $source $tenantId "$runtime,$migrator"
    $report.DatabaseAndRolesMs = $watch.ElapsedMilliseconds
    $watch.Restart()
    $grants = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'app-user-grants.sql') -Raw) -creplace '\bapp_user\b', $runtime
    Invoke-ProbeSql $source $migrator @"
SET ROLE $owner;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO $runtime;
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
$($migrations -join "`n")
BEGIN;
$grants
UPDATE "BusinessProfiles" SET "Name"='$label' WHERE "Id"=1;
COMMIT;
"@
    $report.EfAndGrantsMs = $watch.ElapsedMilliseconds
    $watch.Restart()
    $expected = '20261120005532_StaffAppointmentMoveAudit'
    Invoke-ProbeSql $platform operator_control_migrator @"
SET ROLE operator_control_owner;
INSERT INTO control."Installations" ("Id","Code","DisplayName","ServerId","Status","RoutingMode",
  "DatabaseName","RuntimeSecretReference","ObservedSchemaVersion","RoutingRevision","CreatedAt","UpdatedAt","Version")
SELECT '$tenantId','$slug','$label',"ServerId",'Active','CentralPath','$source','$stamp','$expected',1,now(),now(),gen_random_uuid()
FROM control."RoutingTargets" WHERE "Slug"='ahmet-kuafor' AND "PostgresEndpointReference"='mt-local';
"@
    $route = Invoke-ProbeSql $platform operator_control_router "SELECT `"TenantId`" FROM control.`"RoutingTargets`" WHERE `"Slug`"='$slug';"
    $identity = Invoke-ProbeSql $source $runtime @"
SELECT current_database(),current_user,s.setconfig[1],(SELECT count(*) FROM "__EFMigrationsHistory"),
       (SELECT max("MigrationId") FROM "__EFMigrationsHistory")
FROM pg_database d JOIN pg_db_role_setting s ON s.setdatabase=d.oid AND s.setrole=0
WHERE d.datname=current_database() AND NOT has_database_privilege('mt04_runtime_a',d.oid,'CONNECT')
  AND NOT has_database_privilege('operator_control_router',d.oid,'CONNECT');
"@
    if ($route -cne $tenantId -or $identity -cne "$source|$runtime|app.tenant_id=$tenantId|43|$expected") {
        throw 'Geçici kurulum rotası, rolü, marker veya şeması eşleşmiyor.'
    }
    $report.ActivationAndProofMs = $watch.ElapsedMilliseconds
    $report.ProvisionMs = $report.DatabaseAndRolesMs + $report.EfAndGrantsMs + $report.ActivationAndProofMs

    $watch.Restart()
    if (!$IdentityFixture) {
        $seed = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'mt04a-performance-seed.sql') -Raw
        Invoke-ProbeSql $source $migrator "SET ROLE $owner;`n$seed"
        $report.SeedMs = $watch.ElapsedMilliseconds
    }
    $counts = @'
SELECT (SELECT count(*) FROM "StaffMembers"), (SELECT count(*) FROM "ServiceDefinitions"),
  (SELECT count(*) FROM "StaffServiceAssignments"), (SELECT count(*) FROM "StaffWorkingDays"),
  (SELECT count(DISTINCT "CustomerName") FROM "Appointments"), (SELECT count(*) FROM "Appointments"),
  (SELECT count(*) FROM "AppointmentTimeBlocks"), (SELECT count(*) FROM "AppointmentAudits"),
  (SELECT count(*) FROM "__EFMigrationsHistory");
'@
    $sourceCounts = Invoke-ProbeSql $source postgres $counts
    $expectedCounts = if ($IdentityFixture) { '0|0|0|0|0|0|0|0|43' } else { '5|10|50|35|500|3000|3000|3000|43' }
    if ($sourceCounts -cne $expectedCounts) { throw 'Sentetik veri profili eksik.' }
    $fingerprint = @'
SELECT md5(string_agg(row_to_json(a)::text, ',' ORDER BY "Id")) FROM "Appointments" a
UNION ALL SELECT md5(string_agg(row_to_json(b)::text, ',' ORDER BY "AppointmentId")) FROM "AppointmentTimeBlocks" b
UNION ALL SELECT md5(string_agg(row_to_json(c)::text, ',' ORDER BY "Id")) FROM "AppointmentAudits" c;
'@
    $sourceHash = @(Invoke-ProbeSql $source postgres $fingerprint)
    $report.SourceBytes = [long](Invoke-ProbeSql $source postgres 'SELECT pg_database_size(current_database());')
    $report.DatasetCounts = $sourceCounts
    if ($ProvisionOnly) {
        [void][IO.Directory]::CreateDirectory($directory)
        $access = [pscustomobject]@{
            Slug=$slug; Label=$label; Reference=$stamp; TenantId=$tenantId; Database=$source
            Role=$runtime; Password=$password; EndpointReference='mt-local'
        } | ConvertTo-Json -Compress
        $stream = [IO.File]::Open($credentialFile, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
        $writer = [IO.StreamWriter]::new($stream)
        try { $writer.Write($access) } finally { $writer.Dispose() }
        $retained = $true
        return
    }

    $watch.Restart()
    docker @mt exec -T db pg_dump -U postgres --format=custom --file=$archive --dbname=$source
    if ($LASTEXITCODE) { throw 'Sentetik pg_dump başarısız.' }
    $report.DumpMs = $watch.ElapsedMilliseconds
    $report.DumpBytes = [long](docker @mt exec -T db stat -c %s -- $archive)
    if ($LASTEXITCODE -or $report.DumpBytes -le 0) { throw 'Sentetik arşiv boyutu okunamadı.' }
    New-ProbeDatabase $restore $restoreId $migrator
    $watch.Restart()
    docker @mt exec -T db pg_restore -U postgres --exit-on-error --single-transaction --no-owner --no-privileges --role=$owner --dbname=$restore $archive
    if ($LASTEXITCODE) { throw 'Sentetik restore başarısız.' }
    $report.RestoreMs = $watch.ElapsedMilliseconds
    Invoke-ProbeSql $restore $migrator "SET ROLE $owner; REVOKE ALL ON SCHEMA public FROM PUBLIC;"
    $restoreCounts = Invoke-ProbeSql $restore postgres $counts
    $restoreHash = @(Invoke-ProbeSql $restore postgres $fingerprint)
    $restoreProof = Invoke-ProbeSql $restore postgres "SELECT s.setconfig[1],has_database_privilege('$runtime',d.oid,'CONNECT'),has_database_privilege('operator_control_router',d.oid,'CONNECT') FROM pg_database d JOIN pg_db_role_setting s ON s.setdatabase=d.oid AND s.setrole=0 WHERE d.datname=current_database();"
    if ($restoreCounts -cne $sourceCounts -or $restoreProof -cne "app.tenant_id=$restoreId|f|f" -or
        $sourceHash.Count -ne 3 -or (Compare-Object $sourceHash $restoreHash)) {
        throw 'Sentetik restore veri veya erişim doğrulaması başarısız.'
    }
    $report.RestoreVerified = $true

    $ddl = "SET ROLE $owner; SET lock_timeout='2s'; SET statement_timeout='10s'; ALTER TABLE public.`"StaffMembers`" ADD COLUMN IF NOT EXISTS mt04ap_probe integer;"
    $watch.Restart()
    Invoke-ProbeSql $source $migrator $ddl
    $report.SingleDdlMs = $watch.ElapsedMilliseconds
    $watch.Restart()
    Invoke-ProbeSql $source $migrator $ddl
    $report.RepeatDdlMs = $watch.ElapsedMilliseconds

    $lock = [Diagnostics.ProcessStartInfo]::new('docker')
    $lock.UseShellExecute = $false
    $lock.CreateNoWindow = $true
    $lock.RedirectStandardOutput = $true
    foreach ($argument in @($mt) + @('exec','-T','db','psql','-X','-qAt','-v','ON_ERROR_STOP=1','-U',$migrator,'-d',$source,'-c',
        ('BEGIN; SET LOCAL ROLE {0}; LOCK TABLE public."StaffMembers" IN ACCESS EXCLUSIVE MODE; SELECT pg_sleep(5); ROLLBACK;' -f $owner))) {
        $lock.ArgumentList.Add($argument)
    }
    $blocker = [Diagnostics.Process]::Start($lock)
    try {
        $held = $false
        for ($attempt=0; $attempt -lt 10 -and !$blocker.HasExited; $attempt++) {
            $held = (Invoke-ProbeSql $source postgres @'
SELECT EXISTS (SELECT 1 FROM pg_locks
WHERE database=(SELECT oid FROM pg_database WHERE datname=current_database())
  AND relation='public."StaffMembers"'::regclass AND mode='AccessExclusiveLock' AND granted);
'@) -ceq 't'
            if ($held) { break }
            Start-Sleep -Milliseconds 100
        }
        if (!$held) { throw 'Temsili migration kilidi doğrulanamadı.' }
        $negative = "SET ROLE $owner; SET lock_timeout='300ms'; ALTER TABLE public.`"StaffMembers`" ADD COLUMN mt04ap_recovery integer;"
        $watch.Restart()
        $failure = docker @mt exec -T db psql -X -qAt -v ON_ERROR_STOP=1 -v VERBOSITY=verbose -U $migrator -d $source -c $negative 2>&1
        if (!$LASTEXITCODE -or ($failure -join "`n") -notmatch '\b55P03\b') {
            throw 'Kilitli DDL beklenen PostgreSQL SQLSTATE 55P03 ile durmadı.'
        }
        $report.LockFailureMs = $watch.ElapsedMilliseconds
        if (!$blocker.WaitForExit(8000) -or $blocker.ExitCode) { throw 'Temsili DDL kilidi zamanında kapanmadı.' }
        Invoke-ProbeSql $source $migrator $negative
        $report.LockRetryVerified = $true
    } finally {
        if (!$blocker.HasExited) {
            $blocker.Kill($true)
            $blocker.WaitForExit()
        }
        $blocker.Dispose()
    }
} finally {
    if (!$retained) {
        Clear-Probe
        $report.Cleanup = $true
    }
    [pscustomobject]$report | ConvertTo-Json -Compress
}
