$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')
$compose = Get-MtComposeArgs Local
Assert-MtLocalDatabase $compose
$secrets = Get-MtLocalSecrets
$directory = Join-Path $MtRoot '.local/mt/mt04a'
[void][IO.Directory]::CreateDirectory($directory)
$file = Join-Path $directory 'routing.json'
foreach ($path in @($directory, $file)) {
    if ((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Sentetik profil başka bir konuma yönlendirilemez.'
    }
}

$container = docker @compose ps -q db
if ($LASTEXITCODE -ne 0 -or !$container) { throw 'MT PostgreSQL çalışmıyor.' }
$address = docker --context desktop-linux inspect $container --format '{{(index .NetworkSettings.Networks "firma-randevu-mt-local_default").IPAddress}}'
if ($LASTEXITCODE -ne 0 -or $address -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'MT PostgreSQL endpoint adresi doğrulanamadı.' }
$endpoint = @{ LoopbackPort = 56432; ServerAddress = $address }
$existing = if (Test-Path -LiteralPath $file) { Get-Content -LiteralPath $file -Raw | ConvertFrom-Json -AsHashtable }
$credentials = @{}
$tenants = @(
    @{ Key = 'a'; Id = '4cc61a04-a019-4218-8445-0021b8cc11a1'; Slug = 'ahmet-kuafor'; Label = 'MT04A Ahmet' },
    @{ Key = 'b'; Id = '4cc61a04-a019-4218-8445-0021b8cc11b2'; Slug = 'mehmet-berber'; Label = 'MT04A Mehmet' }
)
foreach ($tenant in $tenants) {
    $key = $tenant.Key
    $reference = "mt04a-tenant-$key"
    $prior = if ($existing) { $existing.Credentials[$reference] }
    if ($existing -and ($prior.TenantId -cne $tenant.Id -or $prior.Database -cne "firma_randevu_mt_tenant_$key" -or
        $prior.Role -cne "mt04_runtime_$key" -or $prior.EndpointReference -cne 'mt-local' -or
        $prior.Password -cnotmatch '^[0-9a-f]{64}$')) { throw 'Mevcut sentetik profil doğrulanamadı.' }
    $password = if ($prior) { $prior.Password } else {
        [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).ToLowerInvariant()
    }
    $credentials[$reference] = @{ TenantId = $tenant.Id; Database = "firma_randevu_mt_tenant_$key"; Role = "mt04_runtime_$key";
        Password = $password; EndpointReference = 'mt-local' }
}

function Invoke-MtTenantSql([string]$Database, [string]$Role, [string]$Sql) {
    $Sql | docker @compose exec -T db psql -X -q -U $Role -d $Database -v ON_ERROR_STOP=1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'MT04A SQL adımı başarısız oldu.' }
}

Set-Location $MtRoot
$previous = $env:ConnectionStrings__AppDatabase
$mode = $env:TenantRouting__Mode
try {
    $env:TenantRouting__Mode = 'SingleTenant'
    $env:ConnectionStrings__AppDatabase = 'Host=127.0.0.1;Port=1;Database=ef_offline;Username=ef_offline;Timeout=1'
    $migrations = dotnet tool run dotnet-ef migrations script --idempotent --no-build --project src/Server --startup-project src/Server
    if ($LASTEXITCODE -ne 0) { throw 'Çevrimdışı uygulama migration SQL çıktısı üretilemedi.' }
} finally {
    $env:ConnectionStrings__AppDatabase = $previous
    $env:TenantRouting__Mode = $mode
}

if (!$existing) {
    $private = @{ Platform = $endpoint; PlatformPassword = $secrets.MT_PLATFORM_ROUTER_PASSWORD;
        Endpoints = @{ 'mt-local' = $endpoint }; Credentials = $credentials }
    $stream = [IO.File]::Open($file, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    $writer = [IO.StreamWriter]::new($stream)
    try { $writer.Write(($private | ConvertTo-Json -Depth 8)) } finally { $writer.Dispose() }
} elseif ($existing.Platform.ServerAddress -cne $address -or $existing.Platform.LoopbackPort -ne 56432 -or
    $existing.PlatformPassword -cne $secrets.MT_PLATFORM_ROUTER_PASSWORD -or
    $existing.Endpoints['mt-local'].ServerAddress -cne $address -or $existing.Endpoints['mt-local'].LoopbackPort -ne 56432) {
    throw 'Sentetik profil ve mevcut MT endpoint eşleşmiyor.'
}

$grants = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'app-user-grants.sql') -Raw
$last = '20261120005532_StaffAppointmentMoveAudit'
foreach ($tenant in $tenants) {
    $key = $tenant.Key
    $id = $tenant.Id
    $access = $credentials["mt04a-tenant-$key"]
    $db = $access.Database
    $runtime = $access.Role
    $owner = "mt04_owner_$key"
    $migrator = "mt04_migrator_$key"
    $setup = @"
SET log_statement = 'none';
SET log_min_error_statement = 'panic';
SET statement_timeout = '30s';
SELECT pg_advisory_lock(70404, 1);
SELECT NOT EXISTS (SELECT 1 FROM pg_database WHERE datname='$db') AS create_tenant
\gset
\if :create_tenant
BEGIN;
CREATE ROLE $owner NOLOGIN NOINHERIT;
CREATE ROLE $migrator LOGIN NOINHERIT;
GRANT $owner TO $migrator WITH INHERIT FALSE, SET TRUE;
CREATE ROLE $runtime LOGIN NOINHERIT PASSWORD '$($access.Password)';
COMMIT;
CREATE DATABASE $db OWNER $owner TEMPLATE template0;
BEGIN;
REVOKE ALL ON DATABASE $db FROM PUBLIC;
ALTER DATABASE $db SET app.tenant_id = '$id';
GRANT CONNECT ON DATABASE $db TO $runtime, $migrator;
COMMIT;
\endif
DO 'BEGIN IF NOT EXISTS (
    SELECT 1 FROM pg_database d JOIN pg_roles r ON r.oid=d.datdba
    JOIN pg_db_role_setting s ON s.setdatabase=d.oid AND s.setrole=0
    WHERE d.datname=''$db'' AND r.rolname=''$owner'' AND NOT r.rolcanlogin
        AND s.setconfig = ARRAY[''app.tenant_id=$id'']
        AND NOT EXISTS (SELECT FROM aclexplode(coalesce(d.datacl, acldefault(''d'',d.datdba))) a WHERE a.grantee=0)
) THEN RAISE EXCEPTION ''Existing synthetic tenant target does not match''; END IF; END';
"@
    $setup | docker @compose exec -T db psql -X -q -U postgres -d firma_randevu_mt -v ON_ERROR_STOP=1 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Sentetik tenant $key DB veya rol kurulumu doğrulanamadı." }

    $roleGrants = $grants -creplace '\bapp_user\b', $runtime
    $schema = @"
SET ROLE $owner;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO $runtime;
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
$($migrations -join "`n")
BEGIN;
$roleGrants
UPDATE public."BusinessProfiles" SET "Name" = '$($tenant.Label)' WHERE "Id" = 1 AND "Name" = '';
DO 'BEGIN IF NOT EXISTS (SELECT FROM public."BusinessProfiles" WHERE "Id"=1 AND "Name" LIKE ''MT04A %'')
THEN RAISE EXCEPTION ''Synthetic profile missing''; END IF; END';
COMMIT;
"@
    Invoke-MtTenantSql $db $migrator $schema

    $inventory = @"
BEGIN;
SET ROLE operator_control_owner;
INSERT INTO control."Installations" (
    "Id", "Code", "DisplayName", "ServerId", "Status", "RoutingMode", "DatabaseName",
    "RuntimeSecretReference", "ObservedSchemaVersion", "RoutingRevision", "UpdatedAt", "CreatedAt", "Version")
VALUES ('$id', '$($tenant.Slug)', '$($tenant.Label)', '3d010824-71b6-4d35-9258-eb166eca4e2a',
    'Active', 'CentralPath', '$db', 'mt04a-tenant-$key', '$last', 1, now(), now(), gen_random_uuid())
ON CONFLICT DO NOTHING;
DO 'BEGIN IF NOT EXISTS (
    SELECT FROM control."RoutingTargets" WHERE "TenantId"=''$id'' AND "Slug"=''$($tenant.Slug)''
        AND "DatabaseName"=''$db'' AND "RuntimeSecretReference"=''mt04a-tenant-$key''
        AND "PostgresEndpointReference"=''mt-local'' AND "ObservedSchemaVersion"=''$last''
) THEN RAISE EXCEPTION ''Existing synthetic routing record does not match''; END IF; END';
COMMIT;
"@
    Invoke-MtTenantSql 'firma_randevu_mt_platform' 'operator_control_migrator' $inventory
    Write-Output "MT04A: $($tenant.Slug) hazır."
}
