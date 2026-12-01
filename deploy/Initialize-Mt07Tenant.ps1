#Requires -Version 7.4
[CmdletBinding(DefaultParameterSetName='Provision')]
param(
    [Parameter(Mandatory, ParameterSetName='Provision')][guid]$OperationId,
    [Parameter(Mandatory, ParameterSetName='Provision')][guid]$ServerId,
    [Parameter(Mandatory, ParameterSetName='Provision')][string]$Slug,
    [Parameter(Mandatory, ParameterSetName='Provision')][string]$DisplayName,
    [Parameter(Mandatory, ParameterSetName='Provision')][string]$OwnerEmail,
    [Parameter(ParameterSetName='Provision')][securestring]$OwnerPassword,
    [Parameter(Mandatory, ParameterSetName='Provision')][ValidateRange(1024,65535)][int]$ApplicationPort,
    [Parameter(Mandatory, ParameterSetName='Placement')][switch]$EnableVerifiedLocalServer
)

$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'MT07 yalnız Windows üzerindeki yerel sentetik MT ortamında çalışır.' }
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')
$compose = Get-MtComposeArgs Local
Assert-MtLocalDatabase $compose
$platform = 'firma_randevu_mt_platform'
$server = '3d010824-71b6-4d35-9258-eb166eca4e2a'
$maintenance = 'firma_randevu_mt'
$base = Join-Path $MtRoot '.local/mt/mt07'
$started = [Diagnostics.Stopwatch]::StartNew()

function Assert-NoRedirect([string]$Path) {
    for ($part = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue; $part;
         $part = if ($part -is [IO.FileInfo]) { $part.Directory } else { $part.Parent }) {
        if ($part.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'MT07 yolu yönlendirilemez.' }
    }
}
function New-PrivateDirectory([string]$Path) {
    Assert-NoRedirect (Split-Path -Parent $Path)
    Assert-NoRedirect $Path
    if (!(Test-Path -LiteralPath $Path)) {
        $null = [IO.Directory]::CreateDirectory($Path)
        $acl = [Security.AccessControl.DirectorySecurity]::new()
        $acl.SetOwner($identity)
        $acl.SetAccessRuleProtection($true, $false)
        $rule = [Security.AccessControl.FileSystemAccessRule]::new($identity, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')
        $acl.AddAccessRule($rule)
        Set-Acl -LiteralPath $Path -AclObject $acl
    }
    Assert-Private $Path
}
function Assert-Private([string]$Path) {
    Assert-NoRedirect $Path
    $acl = Get-Acl -LiteralPath $Path
    if (!$identity.Equals($acl.GetOwner([Security.Principal.SecurityIdentifier])) -or
        @($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]) | Where-Object {
            $_.AccessControlType -eq 'Allow' -and !$identity.Equals($_.IdentityReference)
        }).Count) { throw 'MT07 erişim kapsamı yalnız yerel çalıştıran kullanıcıya ait olmalıdır.' }
}
function Write-PrivateJson([string]$Path, $Value) {
    $parent = Split-Path -Parent $Path
    Assert-Private $parent
    $temporary = Join-Path $parent ([guid]::NewGuid().ToString('N') + '.tmp')
    $stream = [IO.File]::Open($temporary, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $Value -Depth 5 -Compress))
        $stream.Write($bytes)
        $stream.Flush($true)
    } finally { $stream.Dispose() }
    try {
        Assert-Private $temporary
        [IO.File]::Move($temporary, $Path)
    } finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
    }
}
function SqlText([string]$Value) {
    "convert_from(decode('$([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($Value)))','base64'),'UTF8')"
}
function Invoke-Sql([string]$Database, [string]$Role, [string]$Sql) {
    $preamble = "SET client_min_messages='warning'; SET statement_timeout='35s'; SET lock_timeout='5s'; SET standard_conforming_strings=on;"
    $result = ($preamble + "`n" + $Sql) | docker @compose exec -T db psql -X -qAt -v ON_ERROR_STOP=1 -v VERBOSITY=sqlstate -U $Role -d $Database 2>&1
    if ($LASTEXITCODE -ne 0) {
        $statusCode = $result | ForEach-Object { [regex]::Match($_.ToString(), 'ERROR:\s+([A-Z0-9]{5})\s*$').Groups[1].Value } |
            Where-Object { $_ } | Select-Object -First 1
        if ($statusCode) { Write-Warning "MT07 PostgreSQL SQLSTATE $statusCode ($stage)." }
        throw "MT07 PostgreSQL adımı durdu ($stage)."
    }
    $result | Where-Object { $_ -is [string] }
}
function Invoke-LocalComponent([string]$Command, [string]$InputJson = '') {
    $process = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $process.WorkingDirectory = $MtRoot
    $process.UseShellExecute = $false
    $process.RedirectStandardInput = $true
    $process.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
    $process.RedirectStandardOutput = $true
    $process.RedirectStandardError = $true
    $process.Environment['FIRMA_MT07_LOCAL'] = '1'
    $process.Environment['DOTNET_ENVIRONMENT'] = 'Development'
    $process.Environment['ASPNETCORE_ENVIRONMENT'] = 'Development'
    $process.ArgumentList.Add((Join-Path $MtRoot 'src/Server/bin/Release/net10.0/Server.dll'))
    $process.ArgumentList.Add($Command)
    $child = [Diagnostics.Process]::Start($process)
    try {
        $output = $child.StandardOutput.ReadToEndAsync()
        $errorText = $child.StandardError.ReadToEndAsync()
        if ($InputJson) { $child.StandardInput.WriteLine($InputJson) }
        $child.StandardInput.Close()
        if (!$child.WaitForExit(60000)) { $child.Kill($true); throw 'MT07 yerel bileşeni zaman aşımına uğradı.' }
        $null = $errorText.GetAwaiter().GetResult()
        if ($child.ExitCode) { throw "MT07 yerel bileşeni durdu ($stage)." }
        $output.GetAwaiter().GetResult()
    } finally { $child.Dispose() }
}
function Assert-Route([int]$Expected, [switch]$Readiness) {
    $path = if ($Readiness) { '/health/ready' } else { "/isletme/$Slug/api/auth/csrf" }
    $request = [Net.Http.HttpRequestMessage]::new('GET', "http://127.0.0.1:$ApplicationPort$path")
    $request.Headers.Host = "panel.firma.test:$ApplicationPort"
    $handler = [Net.Http.HttpClientHandler]::new()
    $handler.UseProxy = $false
    $handler.AllowAutoRedirect = $false
    $client = [Net.Http.HttpClient]::new($handler)
    $client.Timeout = [timespan]::FromSeconds(12)
    try {
        $response = $client.Send($request)
        try {
            if ([int]$response.StatusCode -ne $Expected) { throw 'MT07 loopback rotası beklenen durumda değil.' }
            if ($Readiness) {
                if ($response.Headers.CacheControl.NoStore -ne $true -or
                    !($response.Headers.GetValues('Content-Security-Policy') -like "*frame-ancestors 'none'*")) {
                    throw 'Doğrulanmış sentetik Identity readiness gerekli.'
                }
            } elseif ($Expected -eq 200) {
                $proof = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
                if (!$proof.token -or !($response.Headers.GetValues('Set-Cookie') -like 'FirmaRandevu.MT04B.Csrf=*')) {
                    throw 'Doğru sentetik Identity uygulaması doğrulanamadı.'
                }
            }
        } finally { $response.Dispose() }
    } finally { $request.Dispose(); $client.Dispose() }
}

$stage = 'hedef ve paket'
if ((git -C $MtRoot remote get-url origin) -cne 'https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant.git') {
    throw 'MT07 depo kimliği doğrulanamadı.'
}
if ($env:ConnectionStrings__AppDatabase -or $env:ASPNETCORE_FORWARDEDHEADERS_ENABLED -eq 'true') {
    throw 'MT07 tek işletme bağlantısı veya devralınan proxy ayarıyla çalışamaz.'
}
$budget = & (Join-Path $PSScriptRoot 'Test-Mt04aPerformanceBudget.ps1') -ExpectedGrowthBytes 5000000000 -UseAvailableCapacity | ConvertFrom-Json
if (!$budget.Allowed) { throw 'MT07 disk bütçesi aşılır.' }
$dbContainer = @(docker @compose ps -q db)
if ($LASTEXITCODE -or $dbContainer.Count -ne 1 -or $dbContainer[0] -cnotmatch '^[0-9a-f]{64}$') { throw 'MT DB container kimliği doğrulanamadı.' }
$actual = docker --context desktop-linux inspect --type container --format '{{.Config.Image}}|{{(index .NetworkSettings.Networks "firma-randevu-mt-local_default").IPAddress}}' $dbContainer[0]
$profilePath = Join-Path $MtRoot '.local/mt/mt04a/routing.json'
Assert-NoRedirect $profilePath
$profile = Get-Content -LiteralPath $profilePath -Raw | ConvertFrom-Json
$endpoint = $profile.Endpoints.'mt-local'
if ($LASTEXITCODE -or $endpoint.LoopbackPort -ne 56432 -or $profile.Platform.LoopbackPort -ne 56432 -or
    $profile.Platform.ServerAddress -cne $endpoint.ServerAddress -or $actual -cne "firma-randevu-mt-postgres:18.6-trixie|$($endpoint.ServerAddress)" -or
    $endpoint.ServerAddress -cnotmatch '^172\.\d+\.\d+\.\d+$') { throw 'İzinli yerel PostgreSQL adresi uyuşmuyor.' }
$package = Invoke-LocalComponent 'mt07-package' | ConvertFrom-Json
$revision = git -C $MtRoot rev-parse HEAD
if ($LASTEXITCODE -or $package.Revision -cne $revision) { throw 'MT07 Release derlemesi Git commit ile eşleşmiyor.' }
$reviewedHistory = @(git -C $MtRoot ls-tree --full-tree -r --name-only $revision -- src/Server/Infrastructure/Migrations |
    ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) } | Where-Object { $_ -cmatch '^[0-9]{14}_[A-Za-z0-9_]+$' })
if ($LASTEXITCODE -or !$reviewedHistory.Count -or ($package.Migrations -join ',') -cne ($reviewedHistory -join ',') -or
    (git -C $MtRoot status --porcelain -- ':(top)src/Server/Infrastructure/Migrations' ':(top)src/Server/Server.csproj' ':(top)deploy/app-user-grants.sql')) {
    throw 'MT07 migration paketi Git üzerindeki tam sıralı zincirle eşleşmiyor.'
}
$checksum = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($package.Sql)))
if ($checksum -cne $package.Sha256) { throw 'Migration paketi bütünlük doğrulaması başarısız.' }
$platformProof = Invoke-Sql $platform postgres @'
SELECT current_database(), pg_get_userbyid(d.datdba),
 (SELECT count(*) FROM pg_db_role_setting s WHERE s.setdatabase=d.oid AND s.setrole=0
   AND ARRAY(SELECT item FROM unnest(s.setconfig) AS item
     WHERE split_part(item,'=',1) IN ('app.platform_instance','app.operator_identity',
       'app.tenant_id','app.mt_local','app.subscription_instance','app.release_instance'))
     =ARRAY['app.platform_instance=firma-randevu-mt-platform']),
 (SELECT string_agg("MigrationId",',' ORDER BY "MigrationId" COLLATE "C") FROM control."__EFMigrationsHistory")
FROM pg_database d WHERE d.datname=current_database() AND current_user='postgres';
'@
$legacyPlatformProof = "$platform|operator_control_owner|1|$($package.PlatformMigrations -join ',')"
$platformProductProof = $platformProof -ceq "$legacyPlatformProof,$($package.ProductPlatformMigration)"
if (!$platformProductProof -and $platformProof -cne $legacyPlatformProof) { throw 'Platform DB kimliği doğrulanamadı.' }
if ($EnableVerifiedLocalServer) {
    $placement = Invoke-Sql $platform operator_control_migrator @"
SET ROLE operator_control_owner;
UPDATE control."Servers" SET "EnabledForProvisioning"=true,"Version"=gen_random_uuid(),"UpdatedAt"=now()
 WHERE "Id"='$server' AND "Code"='mt-local' AND "PostgresEndpointReference"='mt-local'
 AND "ManagementReference" IS NULL AND "CoolifyServerUuid" IS NULL AND NOT "EnabledForProvisioning";
SELECT "Id" FROM control."Servers" WHERE "Id"='$server' AND "Code"='mt-local'
 AND "PostgresEndpointReference"='mt-local' AND "EnabledForProvisioning";
"@
    if ($placement -cne $server) { throw 'Yerel yerleşim etkinleştirilemedi.' }
    return
}

$Slug = $Slug.Trim().ToLowerInvariant()
$DisplayName = $DisplayName.Trim()
$OwnerEmail = $OwnerEmail.Trim().ToLowerInvariant()
$reserved = @('admin','api','assets','giris','health','isletme','localhost','operator','panel','randevu','www','favicon','robots','sitemap','hatirlatma','yonetim')
if ($Slug -cnotmatch '^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$' -or $Slug -cin $reserved -or
    $DisplayName.Length -notin (1..160) -or $DisplayName -match '\p{C}' -or $OwnerEmail.Length -gt 254 -or
    $OwnerEmail -cnotmatch '^[a-z0-9.!_+%-]+@[a-z0-9-]+(\.[a-z0-9-]+)*\.test$' -or
    $OperationId -eq [guid]::Empty -or $ServerId.ToString('D') -cne $server -or
    $ApplicationPort -in @(8080,9080,9092,56432)) { throw 'MT07 girdileri geçersiz.' }
$placement = Invoke-Sql $platform operator_control_migrator @"
SET ROLE operator_control_owner;
SELECT "Id" FROM control."Servers" WHERE "Id"='$server' AND "Code"='mt-local' AND "PostgresEndpointReference"='mt-local'
 AND "ManagementReference" IS NULL AND "CoolifyServerUuid" IS NULL AND "EnabledForProvisioning";
"@
if ($placement -cne $server) { throw 'Mevcut yerel sunucu provisioning için izinli değil.' }
Assert-Route 200 -Readiness

$identity = [Security.Principal.WindowsIdentity]::GetCurrent().User
New-PrivateDirectory $base
foreach ($part in @('operations','credentials','pending')) {
    New-PrivateDirectory (Join-Path $base $part)
}
Assert-NoRedirect (Join-Path $base 'provision.lock')
# One local runner serializes cross-database operations. PostgreSQL still checks version and uniqueness.
$lease = [IO.File]::Open((Join-Path $base 'provision.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
$operation = $OperationId.ToString('D')
$journal = Join-Path $base "operations/$operation.json"
$nameSql = SqlText $DisplayName
$transition = $null
$attemptedActivation = $false
$wasVerified = $false
try {
    $stage = 'işlem kaydı'
    if (Test-Path -LiteralPath $journal) {
        Assert-Private $journal
        $intent = Get-Content -LiteralPath $journal -Raw | ConvertFrom-Json
        if ($intent.OperationId -cne $operation -or $intent.Slug -cne $Slug -or $intent.Server -cne $server -or
            $intent.Name -cne $DisplayName -or $intent.Email -cne $OwnerEmail -or
            $intent.TenantId -cnotmatch '^[a-f0-9]{8}(-[a-f0-9]{4}){3}-[a-f0-9]{12}$') { throw 'İşlem kimliği farklı bir kurulum isteğine ait.' }
        $tenant = [guid]$intent.TenantId
    } else {
        $occupied = Invoke-Sql $platform operator_control_migrator @"
SET ROLE operator_control_owner;
SELECT count(*) FROM control."Installations" WHERE "Code"='$Slug';
"@
        if ($occupied -cne '0') { throw 'Slug başka bir kurulum için ayrılmış.' }
        $tenant = [guid]::NewGuid()
        Write-PrivateJson $journal @{ OperationId=$operation; Slug=$Slug; Server=$server; Name=$DisplayName; Email=$OwnerEmail; TenantId=$tenant.ToString('D') }
    }
    $id = $tenant.ToString('D')
    $short = $tenant.ToString('N')
    $database = "firma_randevu_mt_tenant_$short"
    $owner = "mt07_owner_$short"
    $migrator = "mt07_migrator_$short"
    $runtime = "mt07_runtime_$short"
    $reference = "mt07-$short"
    $stamp = "mt07:$operation"
    $pending = Join-Path $base "pending/$short.json"
    $publish = Join-Path $base "credentials/$short.json"
    $latest = $package.Migrations[-1]
    $versionPattern = '[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}'
    function Read-Installation {
        Invoke-Sql $platform operator_control_migrator @"
SET ROLE operator_control_owner;
SELECT CASE WHEN "Status"='Provisioning' AND "ObservedSchemaVersion"='$latest'
        THEN 'ReadyForActivation' ELSE "Status" END,"Version","RoutingRevision",
 EXISTS (SELECT FROM control."OperationAuditLogs" WHERE "InstallationId"='$id' AND "CorrelationId"='$operation' AND "Outcome"='Verified')
FROM control."Installations" WHERE "Id"='$id' AND "Code"='$Slug' AND "ServerId"='$server'
 AND "RoutingMode"='CentralPath' AND "DisplayName"=$nameSql
 AND "DatabaseName"='$database' AND "RuntimeSecretReference"='$reference'
 AND ("ObservedSchemaVersion" IS NULL OR "ObservedSchemaVersion"='$latest')
 AND EXISTS (SELECT FROM control."OperationAuditLogs" WHERE "InstallationId"='$id' AND "CorrelationId"='$operation' AND "Outcome"='Draft');
"@
    }
    function Move-Installation([string]$From,[string]$To,[string]$Version) {
        if ($Version -cnotmatch "^$versionPattern$") { throw 'Platform Version doğrulanamadı.' }
        # The existing varchar(16) cannot hold ReadyForActivation. Keep it unroutable and record the milestone in audit.
        $storedFrom = if ($From -ceq 'ReadyForActivation') { 'Provisioning' } else { $From }
        $storedTo = if ($To -ceq 'ReadyForActivation') { 'Provisioning' } else { $To }
        $changed = Invoke-Sql $platform operator_control_migrator @"
BEGIN;
SET LOCAL ROLE operator_control_owner;
WITH changed AS (
 UPDATE control."Installations" SET "Status"='$storedTo',"Version"=gen_random_uuid(),
 "RoutingRevision"="RoutingRevision"+1,"UpdatedAt"=now(),
 "ObservedSchemaVersion"=CASE WHEN '$To' IN ('ReadyForActivation','Active') THEN '$latest'
   WHEN '$To'='Provisioning' THEN NULL ELSE "ObservedSchemaVersion" END
 WHERE "Id"='$id' AND "ServerId"='$server' AND "Code"='$Slug' AND "DatabaseName"='$database'
   AND "RuntimeSecretReference"='$reference' AND "Version"='$Version' AND "Status"='$storedFrom'
   AND ('$From'<>'ReadyForActivation' OR "ObservedSchemaVersion"='$latest')
   AND ('$From'<>'Provisioning' OR "ObservedSchemaVersion" IS NULL)
   AND ('$To'<>'Active' OR EXISTS (SELECT FROM control."Servers" WHERE "Id"='$server'
      AND "PostgresEndpointReference"='mt-local' AND "EnabledForProvisioning"))
 RETURNING "Id","Version"
), audited AS (
 INSERT INTO control."OperationAuditLogs" ("Id","OperatorId","InstallationId","Operation","Outcome","OccurredAt","CorrelationId")
 SELECT gen_random_uuid(),'00000000-0000-0000-0000-000000000000',"Id",'MT07Provision','$To',now(),'$operation' FROM changed
)
SELECT "Version" FROM changed;
COMMIT;
"@
        if ($changed -cnotmatch "^$versionPattern$") { throw 'Platform durum geçişi güvenle uygulanamadı.' }
        $changed
    }

    $state = Read-Installation
    if (!$state) {
        Assert-Route 404
        Invoke-Sql $platform operator_control_migrator @"
BEGIN;
SET LOCAL ROLE operator_control_owner;
SELECT pg_advisory_xact_lock(70407,1);
WITH draft AS (
 INSERT INTO control."Installations" ("Id","Code","DisplayName","ServerId","Status","RoutingMode",
 "DatabaseName","RuntimeSecretReference","RoutingRevision","CreatedAt","UpdatedAt","Version")
 SELECT '$id','$Slug',$nameSql,"Id",'Draft','CentralPath','$database','$reference',0,now(),now(),gen_random_uuid()
 FROM control."Servers" WHERE "Id"='$server' AND "PostgresEndpointReference"='mt-local' AND "EnabledForProvisioning"
 AND NOT EXISTS (SELECT FROM control."OperationAuditLogs" WHERE "Operation"='MT07Provision' AND "CorrelationId"='$operation')
 RETURNING "Id"
)
INSERT INTO control."OperationAuditLogs" ("Id","OperatorId","InstallationId","Operation","Outcome","OccurredAt","CorrelationId")
 SELECT gen_random_uuid(),'00000000-0000-0000-0000-000000000000',"Id",'MT07Provision','Draft',now(),'$operation' FROM draft;
COMMIT;
"@ | Out-Null
        $state = Read-Installation
    }
    if (!$state) { throw 'Platform işi bulunamadı veya çakışıyor.' }
    $status,$version,$routeRevision,$verified = $state.Split('|')
    $wasVerified = $verified -ceq 't'
    if ($status -ceq 'Active') {
        $attemptedActivation = !$wasVerified
        if ($attemptedActivation -and !(Test-Path -LiteralPath $publish)) {
            $version = Move-Installation 'Active' 'Failed' $version
            $status = 'Failed'
            $attemptedActivation = $false
        }
    }
    if ($status -cne 'Active') {
        if ($status -cnotin @('Draft','Failed','Provisioning','ReadyForActivation')) { throw 'Tenant bu durumdan kuruluma alınamaz.' }
        Assert-Route 404
        $stage = 'Provisioning'
        if ($status -cin @('Draft','Failed')) {
            $version = Move-Installation $status 'Provisioning' $version
            $status = 'Provisioning'
            Assert-Route 404
        }
        $transition = $status
        $stage = 'credential hazırlığı'
        if (Test-Path -LiteralPath $publish) { Assert-Private $publish }
        if (!(Test-Path -LiteralPath $pending)) {
            if (Test-Path -LiteralPath $publish) {
                $credential = Get-Content -LiteralPath $publish -Raw | ConvertFrom-Json
            } else {
                $secret = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).ToLowerInvariant()
                $credential = @{TenantId=$id;Database=$database;Role=$runtime;EndpointReference='mt-local';Password=$secret}
            }
            Write-PrivateJson $pending $credential
        }
        Assert-Private $pending
        $credential = Get-Content -LiteralPath $pending -Raw | ConvertFrom-Json
        if ($credential.TenantId -cne $id -or $credential.Database -cne $database -or $credential.Role -cne $runtime -or
            $credential.EndpointReference -cne 'mt-local' -or $credential.Password -cnotmatch '^[0-9a-f]{64}$') {
            throw 'MT07 erişim kaydı hedefle eşleşmiyor.'
        }

        $stage = 'rol ve kapalı DB'
        Invoke-Sql $maintenance postgres @"
SET log_statement='none';
SET log_min_error_statement='panic';
SELECT (count(*)=0) AS fresh_roles FROM pg_roles WHERE rolname IN ('$owner','$migrator','$runtime')
\gset
\if :fresh_roles
DO `$guard`$ BEGIN IF EXISTS (SELECT FROM pg_database WHERE datname='$database') THEN
 RAISE EXCEPTION 'MT07 occupied database'; END IF; END `$guard`$;
BEGIN;
CREATE ROLE $owner NOLOGIN NOINHERIT;
CREATE ROLE $migrator LOGIN NOINHERIT;
GRANT $owner TO $migrator WITH INHERIT FALSE, SET TRUE;
CREATE ROLE $runtime LOGIN NOINHERIT PASSWORD '$($credential.Password)';
COMMENT ON ROLE $owner IS '$stamp';
COMMENT ON ROLE $migrator IS '$stamp';
COMMENT ON ROLE $runtime IS '$stamp';
COMMIT;
\endif
DO `$proof`$ BEGIN
 IF (SELECT count(*) FROM pg_roles r WHERE r.rolname IN ('$owner','$migrator','$runtime')
   AND shobj_description(r.oid,'pg_authid')='$stamp' AND NOT (r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls OR r.rolinherit)
   AND r.rolcanlogin=(r.rolname<>'$owner'))<>3
 OR (SELECT count(*) FROM pg_auth_members m JOIN pg_roles r ON r.oid=m.member WHERE r.rolname IN ('$owner','$migrator','$runtime'))<>1
 OR (SELECT count(*) FROM pg_auth_members m JOIN pg_roles r ON r.oid=m.roleid WHERE r.rolname IN ('$owner','$migrator','$runtime'))<>1
 OR NOT EXISTS (SELECT FROM pg_auth_members m JOIN pg_roles r ON r.oid=m.member JOIN pg_roles o ON o.oid=m.roleid
   WHERE r.rolname='$migrator' AND o.rolname='$owner' AND NOT m.admin_option AND NOT m.inherit_option AND m.set_option)
 THEN RAISE EXCEPTION 'MT07 role proof mismatch'; END IF;
END `$proof`$;
SELECT NOT EXISTS (SELECT FROM pg_database WHERE datname='$database') AS new_db
\gset
\if :new_db
CREATE DATABASE $database OWNER $owner TEMPLATE template0 ALLOW_CONNECTIONS false;
\endif
DO `$proof`$ BEGIN
 IF NOT EXISTS (SELECT FROM pg_database d WHERE d.datname='$database' AND pg_get_userbyid(d.datdba)='$owner'
    AND ((NOT d.datallowconn AND NOT EXISTS (SELECT FROM pg_db_role_setting s WHERE s.setdatabase=d.oid))
    OR (d.datallowconn AND EXISTS (SELECT FROM pg_db_role_setting s WHERE s.setdatabase=d.oid AND s.setrole=0
        AND 'app.tenant_id=$id'=ANY(s.setconfig) AND 'app.mt07_operation_id=$operation'=ANY(s.setconfig))
       AND NOT EXISTS (SELECT FROM aclexplode(COALESCE(d.datacl,acldefault('d',d.datdba))) a
          WHERE a.grantee=0 OR a.grantee NOT IN (d.datdba,(SELECT oid FROM pg_roles WHERE rolname='$migrator'),
          (SELECT oid FROM pg_roles WHERE rolname='$runtime'))))))
 THEN RAISE EXCEPTION 'MT07 database proof mismatch'; END IF;
END `$proof`$;
SELECT NOT datallowconn AS closed FROM pg_database WHERE datname='$database'
\gset
\if :closed
BEGIN;
REVOKE ALL ON DATABASE $database FROM PUBLIC;
ALTER DATABASE $database SET app.tenant_id='$id';
ALTER DATABASE $database SET app.mt07_operation_id='$operation';
GRANT CONNECT ON DATABASE $database TO $runtime,$migrator;
ALTER DATABASE $database ALLOW_CONNECTIONS true;
COMMIT;
\endif
"@ | Out-Null

        $stage = 'migration ve izinler'
        $applied = @(Invoke-Sql $database $migrator @"
SET ROLE $owner;
SELECT to_regclass('public."__EFMigrationsHistory"') IS NOT NULL AS has_history
\gset
\if :has_history
SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C";
\endif
"@)
        if ($applied.Count -gt $package.Migrations.Count) { throw 'Migration geçmişi paketin önüne geçmiş.' }
        for ($index = 0; $index -lt $applied.Count; $index++) {
            if ($applied[$index] -cne $package.Migrations[$index]) { throw 'Migration geçmişi beklenen zincirin öneki değil.' }
        }
        $grants = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'app-user-grants.sql') -Raw) -creplace '\bapp_user\b', $runtime
        Invoke-Sql $database $migrator @"
SET ROLE $owner;
DO `$proof`$ BEGIN
 IF current_database()<>'$database' OR session_user<>'$migrator' OR current_user<>'$owner'
 OR NOT EXISTS (SELECT FROM pg_db_role_setting s JOIN pg_database d ON d.oid=s.setdatabase
  WHERE d.datname=current_database() AND s.setrole=0 AND 'app.tenant_id=$id'=ANY(s.setconfig)
    AND 'app.mt07_operation_id=$operation'=ANY(s.setconfig))
 THEN RAISE EXCEPTION 'MT07 migrator proof mismatch'; END IF;
END `$proof`$;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO $runtime;
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
$($package.Sql)
BEGIN;
$grants
UPDATE "BusinessProfiles" SET "Name"=$nameSql WHERE "Id"=1 AND "Name"='';
COMMIT;
"@ | Out-Null

        $stage = 'Owner ve anahtar doğrulaması'
        $keys = Join-Path $MtRoot '.local/mt/mt04b/keys/tenants'
        Assert-NoRedirect (Join-Path $MtRoot '.local/mt')
        Assert-NoRedirect (Join-Path $MtRoot '.local/mt/mt04b')
        Assert-NoRedirect (Split-Path $keys -Parent)
        Assert-NoRedirect $keys
        $null = [IO.Directory]::CreateDirectory($keys)
        New-PrivateDirectory (Join-Path $keys $short)
        $ownerCount = Invoke-Sql $database $migrator "SET ROLE $owner; SELECT count(*) FROM public.`"AspNetUsers`";"
        if ($ownerCount -ceq '0' -and !$OwnerPassword) { $OwnerPassword = Read-Host -Prompt 'İlk sentetik Owner parolası' -AsSecureString }
        $password = if ($ownerCount -ceq '0' -and $OwnerPassword) { [Net.NetworkCredential]::new('', $OwnerPassword).Password }
        try {
            $inputJson = @{Id=$id;OperationId=$operation;Slug=$Slug;Name=$DisplayName;Email=$OwnerEmail;Password=$password} | ConvertTo-Json -Compress
            Invoke-LocalComponent 'mt07-prepare' $inputJson | Out-Null
        } finally { $password = $null; $inputJson = $null }

        $stage = 'yayımlama ve aktivasyon'
        if (Test-Path -LiteralPath $publish) {
            Assert-Private $publish
            $existing = Get-Content -LiteralPath $publish -Raw | ConvertFrom-Json
            foreach ($field in @('TenantId','Database','Role','EndpointReference','Password')) {
                if ($existing.$field -cne $credential.$field) { throw 'Yayımlanmış erişim kaydı değiştirilemez.' }
            }
        } else { Write-PrivateJson $publish $credential }
        if ($status -ceq 'Provisioning') {
            $version = Move-Installation 'Provisioning' 'ReadyForActivation' $version
            $status = 'ReadyForActivation'
            $transition = $status
        }
        Assert-Route 404
        $attemptedActivation = $true
        $version = Move-Installation 'ReadyForActivation' 'Active' $version
        $transition = $null
    }
    $stage = 'loopback kabulü'
    Assert-Route 200
    if (!$wasVerified) {
        $proofColumn = if ($platformProductProof) { ', "ProofRevision"' } else { '' }
        $proofValue = if ($platformProductProof) { ', "RoutingRevision"' } else { '' }
        $verifiedNow = Invoke-Sql $platform operator_control_migrator @"
SET ROLE operator_control_owner;
WITH audited AS (
 INSERT INTO control."OperationAuditLogs" ("Id","OperatorId","InstallationId","Operation","Outcome","OccurredAt","CorrelationId"$proofColumn)
 SELECT gen_random_uuid(),'00000000-0000-0000-0000-000000000000',"Id",'MT07Provision','Verified',now(),'$operation'$proofValue
 FROM control."Installations" WHERE "Id"='$id' AND "Status"='Active' AND "Version"='$version'
 RETURNING "InstallationId"
) SELECT "InstallationId" FROM audited;
"@
        if ($verifiedNow -cne $id) { throw 'Aktivasyon denetim kaydı yazılamadı.' }
    }
    if (Test-Path -LiteralPath $pending) { Assert-Private $pending; Remove-Item -LiteralPath $pending }
    [pscustomobject]@{TenantId=$id;OperationId=$operation;Slug=$Slug;Status='Active';ElapsedMs=$started.ElapsedMilliseconds
        MigrationCount=$reviewedHistory.Count;PackageCommit=$revision;PackageSha256=$checksum} | ConvertTo-Json -Compress
} catch {
    $deactivated = $false
    try {
        if ($tenant -and $id) {
            $recovery = Read-Installation
            if ($recovery) {
                $current,$currentVersion,$unusedRevision,$completed = $recovery.Split('|')
                if ($attemptedActivation -and $current -ceq 'Active' -and $completed -ceq 'f') {
                    Move-Installation 'Active' 'Failed' $currentVersion | Out-Null
                    $deactivated = $true
                } elseif ($transition -and $current -cin @('Provisioning','ReadyForActivation')) {
                    Move-Installation $current 'Failed' $currentVersion | Out-Null
                }
            }
        }
    } catch { Write-Warning 'Platform sonucu belirsiz. Aynı işlem kimliğiyle yeniden çalıştırıp mevcut durumu doğrulayın.' }
    if ($attemptedActivation -and !$deactivated -and !$wasVerified -and
        (Test-Path -LiteralPath $pending) -and (Test-Path -LiteralPath $publish)) {
        # If platform compensation cannot be confirmed, block fresh routing locally and keep the pending copy.
        Assert-Private $pending
        Assert-Private $publish
        if ((Get-FileHash -LiteralPath $pending).Hash -ceq (Get-FileHash -LiteralPath $publish).Hash) {
            Remove-Item -LiteralPath $publish
        }
    }
    throw "MT07 kurulumu durdu ($stage). Aynı işlem kimliğiyle güvenli biçimde yeniden denenebilir."
} finally { $lease.Dispose() }
