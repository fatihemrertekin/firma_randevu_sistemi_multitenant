#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{64}$')][string]$Container,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{32}$')][string]$Run,
    [Parameter(Mandatory)][ValidatePattern('^sha256:[a-f0-9]{64}$')][string]$ImageId,
    [Parameter(Mandatory)][ValidateRange(1024,65535)][int]$Port,
    [Parameter(Mandatory)][ValidatePattern('^172\.\d+\.\d+\.\d+$')][string]$Address,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{64}$')][string]$RouterPassword,
    [Parameter(Mandatory)][guid]$PlatformServer
)
$ErrorActionPreference='Stop'
if ($Port -in @(8080,9080,9092,56432)) { throw 'Kalıcı PostgreSQL portu.' }
$format='{{.Name}}|{{.Image}}|{{index .Config.Labels "tr.firmarandevu.mt05a-run"}}|{{.HostConfig.NetworkMode}}|{{.HostConfig.AutoRemove}}|{{.HostConfig.Privileged}}|{{index .HostConfig.Tmpfs "/var/lib/postgresql"}}|{{len .HostConfig.Binds}}'
$identity=docker --context desktop-linux inspect --format $format $Container
if ($LASTEXITCODE -or $identity -cne "/fr-mt05a-db-$Run|$ImageId|$Run|fr-mt05a-$Run|true|false|rw,nosuid,nodev,size=384m|0") { throw 'Geçici Docker hedefi doğrulanamadı.' }
$listener=docker --context desktop-linux port $Container 5432/tcp
if ($LASTEXITCODE -or $listener -cne "127.0.0.1:${Port}") { throw 'Geçici PostgreSQL portu doğrulanamadı.' }
$actual=docker --context desktop-linux inspect --format '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' $Container
if ($LASTEXITCODE -or $actual -cne $Address) { throw 'Geçici PostgreSQL adresi doğrulanamadı.' }
function Invoke-FixtureSql($database,$role,$sql) {
    $result=$sql | docker --context desktop-linux exec -i $Container psql -X -qAt -v ON_ERROR_STOP=1 -v VERBOSITY=sqlstate -d $database -U $role
    if ($LASTEXITCODE) { throw 'Geçici routing SQL başarısız.' }
    $result
}
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$start=[Diagnostics.ProcessStartInfo]::new('dotnet')
$start.WorkingDirectory=$root
$start.ArgumentList.Add((Join-Path $root 'src/Server/bin/Release/net10.0/Server.dll'))
$start.ArgumentList.Add('mt07-package')
$start.Environment['FIRMA_MT07_LOCAL']='1'
$start.Environment['DOTNET_ENVIRONMENT']='Development'
$start.Environment['ASPNETCORE_ENVIRONMENT']='Development'
$start.UseShellExecute=$false
$start.RedirectStandardOutput=$true
$proc=[Diagnostics.Process]::Start($start)
try {
    $json=$proc.StandardOutput.ReadToEndAsync()
    if (!$proc.WaitForExit(25000)) { $proc.Kill($true); $null=$proc.WaitForExit(5000); throw 'Çevrimdışı migration paketi zaman aşımı.' }
    if ($proc.ExitCode) { throw 'Çevrimdışı migration paketi başarısız.' }
    $package=$json.GetAwaiter().GetResult() | ConvertFrom-Json
} finally { $proc.Dispose() }
$expectedTenantMigrations=@(Get-ChildItem -LiteralPath (Join-Path $root 'src/Server/Infrastructure/Migrations') -File |
    Where-Object Name -cmatch '^\d{14}_[^.]+\.cs$' |
    Sort-Object -Property Name | ForEach-Object BaseName)
if (($package.Migrations -join '|') -cne ($expectedTenantMigrations -join '|') -or
    $package.PlatformMigrations.Count -ne 3) { throw 'Legacy test migration zinciri değişti.' }
$grants=[IO.File]::ReadAllText((Join-Path $root 'deploy/app-user-grants.sql'))
$credentials=@{}
foreach ($key in 'a','b') {
    $id=[guid]::NewGuid().ToString('D')
    $suffix="r$($Run.Substring(0,28))_$key"
    $database="firma_randevu_mt_tenant_$suffix"
    $role="mt04_runtime_$suffix"
    $owner="mt04_owner_$suffix"
    $migrator="mt04_migrator_$suffix"
    $pass=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).ToLowerInvariant()
    $slug,$label=if ($key -ceq 'a') { 'ahmet-kuafor','MT04A Ahmet' } else { 'mehmet-berber','MT04A Mehmet' }
    $ref="mt04a-tenant-$key"
    Invoke-FixtureSql 'postgres' 'postgres' @"
SET log_statement='none';
SET log_min_error_statement='panic';
CREATE ROLE $owner NOLOGIN NOINHERIT;
CREATE ROLE $migrator LOGIN NOINHERIT;
GRANT $owner TO $migrator WITH INHERIT FALSE, SET TRUE;
CREATE ROLE $role LOGIN NOINHERIT PASSWORD '$pass';
CREATE DATABASE $database OWNER $owner TEMPLATE template0;
REVOKE ALL ON DATABASE $database FROM PUBLIC;
ALTER DATABASE $database SET app.tenant_id='$id';
GRANT CONNECT ON DATABASE $database TO $role,$migrator;
"@ | Out-Null
    $runtimeGrants=($grants -creplace '\bapp_user\b',$role) + "`nGRANT SELECT, INSERT, UPDATE, DELETE ON public.`"TenantSessions`" TO $role;"
    Invoke-FixtureSql $database $migrator @"
SET ROLE $owner;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO $role;
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
$($package.Sql)
$runtimeGrants
UPDATE public."BusinessProfiles" SET "Name"='$label' WHERE "Id"=1 AND "Name"='';
"@ | Out-Null
    Invoke-FixtureSql 'firma_randevu_mt_platform' 'operator_control_migrator' @"
SET ROLE operator_control_owner;
INSERT INTO control."Installations"
  ("Id","Code","DisplayName","ServerId","Status","RoutingMode","DatabaseName","RuntimeSecretReference","ObservedSchemaVersion","RoutingRevision","UpdatedAt","CreatedAt","Version")
VALUES ('$id','$slug','$label','$PlatformServer','Active','CentralPath','$database','$ref','$($package.Migrations[-1])',1,now(),now(),gen_random_uuid());
"@ | Out-Null
    $credentials[$ref]=@{TenantId=$id;Database=$database;Role=$role;Password=$pass;EndpointReference='mt-local'}
}
$endpoint=@{LoopbackPort=$Port;ServerAddress=$Address}
@{Run=$Run;Container=$Container;ImageId=$ImageId;Settings=@{Platform=$endpoint;PlatformPassword=$RouterPassword;Endpoints=@{'mt-local'=$endpoint};Credentials=$credentials}}
