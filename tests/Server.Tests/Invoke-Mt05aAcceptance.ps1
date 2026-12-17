#Requires -Version 7.4
[CmdletBinding()]
param(
    [ValidateSet('Products','Maintenance','Accounts','Browser','Session','SessionAuthority','Booking','BookingMaintenance','BookingLedger','BookingGrant','StaffLeave','OwnerEmail','Workers','WorkersThree','Routing','WorkerSafety','Identity','IdentityBrowser','Integrated','Migration','MigrationCli')]
    [string]$Scenario = 'Products',
    [switch]$CaptureScreenshots,
    [switch]$CompareTraffic,
    [switch]$WorkersDisabled,
    [switch]$VisibleBrowser,
    [switch]$LeaveLayoutOnly
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$expectedTenantMigrations=@(Get-ChildItem -LiteralPath (Join-Path $root 'src/Server/Infrastructure/Migrations') -File |
    Where-Object Name -cmatch '^\d{14}_[^.]+\.cs$').Count
$local=Join-Path $root '.local'
$run=[guid]::NewGuid().ToString('N')
$network="fr-mt05a-$run"
$name="fr-mt05a-db-$run"
$work=Join-Path $local "mt05a-$run"
$db='firma_randevu_mt_platform'
$serverId='3d010824-71b6-4d35-9258-eb166eca4e2a'
$image='firma-randevu-mt-postgres:18.6-trixie'
$label='tr.firmarandevu.mt05a-run'
$container=$null
$app=$null
if (!$IsWindows -or (Get-Location).Path -cne $root -or $env:POSTGRES_PASSWORD -or
    (git -C $root remote get-url origin) -cne 'https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant.git' -or
    ((Get-Item -LiteralPath $local -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'MT05A kabulünü hedef MT deposu kökünde çalıştırın.'
}
$routing = $Scenario -ceq 'Routing'
$identityTests = $Scenario -in @('Identity','IdentityBrowser')
$legacy = $routing -or $identityTests
$workerSafety = $Scenario -ceq 'WorkerSafety'
$ownerEmail = $Scenario -ceq 'OwnerEmail'
$workersThree = $Scenario -ceq 'WorkersThree'
$workers = $Scenario -ceq 'Workers' -or $workersThree -or $workerSafety
$integrated = $Scenario -ceq 'Integrated'
if (($CompareTraffic -or $WorkersDisabled) -and !$integrated -or $WorkersDisabled -and !$CompareTraffic) {
    throw 'Worker açık/kapalı ölçümü Integrated -CompareTraffic moduna aittir.'
}
$hostedWorkers = $integrated -and !$WorkersDisabled
$booking = $Scenario.StartsWith('Booking') -or $Scenario -ceq 'StaffLeave' -or $workers -or $integrated
$grant = $Scenario -ceq 'BookingGrant'
if ($CaptureScreenshots -and $Scenario -notin @('Products','Booking','BookingLedger','StaffLeave','Workers')) { throw 'Bu senaryoda ekran görüntüsü desteklenmiyor.' }
if ($VisibleBrowser -and $Scenario -cne 'StaffLeave') { throw 'Görünür tarayıcı yalnız StaffLeave senaryosunda destekleniyor.' }
if ($LeaveLayoutOnly -and $Scenario -cne 'StaffLeave') { throw 'İzin yerleşimi yalnız StaffLeave senaryosunda destekleniyor.' }
$testAssembly = 'tests/Server.Tests/bin/Release/net10.0/Server.Tests.dll'
$requiredFiles = @('src/Server/bin/Release/net10.0/Server.dll')
if (!$legacy -and !$workerSafety -or $Scenario -ceq 'IdentityBrowser') { $requiredFiles += 'src/Server/wwwroot/index.html' }
$requiredFiles += if ($grant -or $workers -or $legacy -or $ownerEmail) { $testAssembly } else { 'tests/Web.E2E/node_modules/playwright/package.json' }
if ($Scenario -ceq 'IdentityBrowser') { $requiredFiles += 'tests/Web.E2E/node_modules/playwright/package.json' }
if ($workers -and $CaptureScreenshots) { $requiredFiles += 'tests/Web.E2E/node_modules/playwright/package.json' }
foreach ($file in $requiredFiles) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "README içindeki MT05A hazırlığı eksik: $file" }
}
. (Join-Path $root 'deploy/LocalCompose.ps1')
$null=Get-MtDockerContext
$budget=& ./deploy/Test-Mt04aPerformanceBudget.ps1 -ExpectedGrowthBytes 1000000000 -UseAvailableCapacity -DisposableFixture | ConvertFrom-Json
if (!$budget.Allowed) { throw 'Disk sınırı.' }
$imageId=docker --context desktop-linux image inspect --format '{{.Id}}' $image
if ($LASTEXITCODE -or $imageId -cnotmatch '^sha256:[a-f0-9]{64}$') { throw 'MT imajı doğrulanamadı.' }
function Secret { [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).ToLowerInvariant() }
function Save-File($path,$value) { [IO.File]::WriteAllText($path,$value,[Text.UTF8Encoding]::new($false)) }
function Replace-Once($source,$before,$after) {
    if ([regex]::Matches($source,[regex]::Escape($before)).Count -ne 1) { throw "Geçici CLI uyarlaması eşleşmedi: $before" }
    $source.Replace($before,$after)
}
function Sql([string]$target,[string]$inputSql,[string]$role='postgres') {
    if ($target -cnotmatch '^(postgres|firma_randevu_mt(_platform|_tenant_(?:[0-9a-f]{32}|r[0-9a-f]{28}_[ab]))?)$') { throw 'Fixture DB allowlist.' }
    $r=$inputSql | docker --context desktop-linux exec -i $container psql -X -qAt -v ON_ERROR_STOP=1 -v VERBOSITY=sqlstate -U $role -d $target
    if ($LASTEXITCODE) { throw "İzole SQL hatası: $target/$role." }
    $r
}
try {
    $null=New-Item -Path $work -ItemType Directory
    $identity=[Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl=[Security.AccessControl.DirectorySecurity]::new()
    $acl.SetOwner($identity)
    $acl.SetAccessRuleProtection($true,$false)
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($identity,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))
    Set-Acl -LiteralPath $work -AclObject $acl
    Save-File (Join-Path $work 'FirmaRandevu.slnx') '<Solution />'
    $tmpDeploy=(New-Item -Path (Join-Path $work 'deploy') -ItemType Directory).FullName
    $profile=(New-Item -Path (Join-Path $work '.local/mt/mt04a') -ItemType Directory -Force).FullName
    $appRoot=(New-Item -Path (Join-Path $work 'src/Server') -ItemType Directory -Force).FullName
    $bin=(New-Item -Path (Join-Path $appRoot 'bin/Release/net10.0') -ItemType Directory -Force).FullName
    $null=New-Item -Path (Join-Path $work '.local/mt/mt04b') -ItemType Directory -Force
    # Runtime and web artifacts come from this checkout. No developer configuration or local data is copied.
    Get-ChildItem -LiteralPath 'src/Server/bin/Release/net10.0' -File |
        Where-Object { $_.Extension -in @('.dll','.exe') -or $_.Name -in @('Server.deps.json','Server.runtimeconfig.json') } |
        Copy-Item -Destination $bin
    $runtimes = Join-Path $root 'src/Server/bin/Release/net10.0/runtimes'
    if (Test-Path -LiteralPath $runtimes) { Copy-Item -LiteralPath $runtimes -Destination $bin -Recurse }
    Copy-Item -LiteralPath 'src/Server/appsettings.json' -Destination $appRoot
    if (!$legacy -and !$workerSafety) {
        Copy-Item -LiteralPath 'src/Server/wwwroot' -Destination $appRoot -Recurse
    }
    Copy-Item -LiteralPath 'deploy/app-user-grants.sql' -Destination $tmpDeploy
    $networkId=docker --context desktop-linux network create --driver bridge --opt com.docker.network.bridge.enable_ip_masquerade=false --opt com.docker.network.bridge.host_binding_ipv4=127.0.0.1 --label "$label=$run" $network
    if ($LASTEXITCODE -or $networkId -cnotmatch '^[a-f0-9]{64}$') { throw 'Geçici ağ oluşturulamadı.' }
    $env:POSTGRES_PASSWORD=Secret
    if ($grant -or $workers -or $ownerEmail) { $fixtureAdminPassword=$env:POSTGRES_PASSWORD }
    $container=docker --context desktop-linux run -d --pull never --rm --name $name --label "$label=$run" --network $network -p 127.0.0.1::5432 --memory 768m --cpus 2 --tmpfs /var/lib/postgresql:rw,nosuid,nodev,size=384m -e POSTGRES_PASSWORD -e POSTGRES_INITDB_ARGS=--locale=en_US.utf8 $image
    Remove-Item Env:POSTGRES_PASSWORD
    if ($container -cnotmatch '^[a-f0-9]{64}$') { throw 'Geçici PG kurulamadı.' }
    $proof=docker --context desktop-linux inspect --format '{{.Name}}|{{.Image}}|{{index .Config.Labels "tr.firmarandevu.mt05a-run"}}|{{.HostConfig.NetworkMode}}|{{.HostConfig.AutoRemove}}|{{.HostConfig.Privileged}}|{{index .HostConfig.Tmpfs "/var/lib/postgresql"}}|{{len .HostConfig.Binds}}' $container
    if ($LASTEXITCODE -or $proof -cne "/$name|$imageId|$run|$network|true|false|rw,nosuid,nodev,size=384m|0") { throw 'Geçici PostgreSQL kimliği.' }
    $listen=docker --context desktop-linux port $container 5432/tcp
    if ($LASTEXITCODE -or $listen -cnotmatch '^127\.0\.0\.1:(\d+)$') { throw 'PG loopback portu.' }
    $pgPort=[int]$Matches[1]
    if ($pgPort -le 1024 -or $pgPort -in @(8080,9080,9092,56432)) { throw 'Geçici PostgreSQL portu kalıcı hedefle çakışıyor.' }
    $address=docker --context desktop-linux inspect --format '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' $container
    if ($LASTEXITCODE -or $address -cnotmatch '^172\.\d+\.\d+\.\d+$') { throw 'PG ağ adresi.' }
    for ($probe=0;$probe -lt 25;$probe++) {
        docker --context desktop-linux exec $container pg_isready -q -h 127.0.0.1 -U postgres
        if (!$LASTEXITCODE) { break }
        Start-Sleep -Milliseconds 400
    }
    if ($LASTEXITCODE) { throw 'PG hazır değil.' }
    $router=Secret
    $setup=@'
SET log_statement='none';
SET log_min_error_statement='panic';
CREATE ROLE operator_control_owner NOLOGIN NOINHERIT;
CREATE ROLE operator_control_migrator LOGIN NOINHERIT;
CREATE ROLE operator_control_user LOGIN NOINHERIT;
CREATE ROLE operator_control_router LOGIN NOINHERIT PASSWORD '__ROUTER__';
GRANT operator_control_owner TO operator_control_migrator WITH INHERIT FALSE, SET TRUE;
CREATE DATABASE firma_randevu_mt_platform OWNER operator_control_owner TEMPLATE template0;
CREATE DATABASE firma_randevu_mt TEMPLATE template0;
REVOKE ALL ON DATABASE firma_randevu_mt_platform,firma_randevu_mt,postgres,template1 FROM PUBLIC;
GRANT CONNECT ON DATABASE firma_randevu_mt_platform TO operator_control_migrator,operator_control_user,operator_control_router;
ALTER DATABASE firma_randevu_mt_platform SET app.platform_instance='firma-randevu-mt-platform';
ALTER DATABASE firma_randevu_mt SET app.mt_local='firma-randevu-mt-local';
'@
    $setup += "`nALTER DATABASE postgres SET app.mt05c_fixture='$run';"
    Sql postgres ($setup.Replace('__ROUTER__',$router)) | Out-Null
    foreach ($file in 'check-target','bootstrap-server','migrations','install') {
        $sqlFile = "deploy/operator-control/$file.sql"
        if ($legacy -and $file -in @('migrations','install')) {
            $sqlFile = Join-Path $tmpDeploy "$file.sql"
            $content = [IO.File]::ReadAllText((Join-Path $root "deploy/operator-control/$file.sql")).Replace("`r`n","`n")
            if ($file -eq 'migrations') {
                $anchor = 'DO $EF$' + "`nBEGIN`n    IF NOT EXISTS(SELECT 1 FROM control.`"__EFMigrationsHistory`" WHERE `"MigrationId`" = '20261129204000_TenantProductReadiness')"
                $offset = $content.IndexOf($anchor,[StringComparison]::Ordinal)
                if ($offset -lt 0) { throw 'Üç migration sonu doğrulanamadı.' }
                $content = $content.Substring(0,$offset)
            } else {
                $content = Replace-Once $content ",'20261129204000_TenantProductReadiness'" ''
                $content = Replace-Once $content 'GRANT SELECT ON control."ProductRoutingTargets" TO operator_control_router;' ''
            }
            Save-File $sqlFile $content
        }
        docker --context desktop-linux cp $sqlFile ('{0}:/tmp/{1}.sql' -f $container,$file)
        if ($LASTEXITCODE) { throw 'Fixture migration kopyası.' }
    }
    $dbArgs=@('--context','desktop-linux','exec',$container,'psql','-X','-q','-U','operator_control_migrator','-d',$db,'-v',"database_name=$db",'-v','instance_id=firma-randevu-mt-platform')
    docker @dbArgs -f /tmp/install.sql
    if ($LASTEXITCODE) { throw 'Fixture platform kurulumu.' }
    if ($ownerEmail) {
        docker --context desktop-linux cp 'deploy/operator-control/owner-email-quota.sql' ('{0}:/tmp/owner-email-quota.sql' -f $container)
        if ($LASTEXITCODE) { throw 'Fixture kota SQL kopyası.' }
        docker @dbArgs -f /tmp/owner-email-quota.sql
        if ($LASTEXITCODE) { throw 'Fixture Owner e-posta kotası.' }
    }
    docker @dbArgs -v "server_id=$serverId" -v 'code=mt-local' -v 'display_name=MT05A isolated' -v 'postgres_endpoint_reference=mt-local' -f /tmp/bootstrap-server.sql
    if ($LASTEXITCODE) { throw 'Fixture yerleşimi.' }
    if ($legacy) {
        # Routing and Identity use the same disposable three-migration platform contract.
        $settings = & (Join-Path $PSScriptRoot 'Support/Initialize-MtRoutingTestTenants.ps1') -Container $container -Run $run -ImageId $imageId -Port $pgPort -Address $address -RouterPassword $router -PlatformServer $serverId
        $priorRun = $env:FIRMA_MT05C_ROUTING_RUN
        try {
            $env:FIRMA_MT05C_ROUTING_RUN = $run
            Save-File (Join-Path $work 'legacy-routing.json') ($settings | ConvertTo-Json -Depth 5 -Compress)
            $selection = switch ($Scenario) {
                Routing { '-class','Server.Tests.TenantRoutingTests' }
                Identity { '-class','Server.Tests.TenantIdentityTests','-method-','Server.Tests.TenantIdentityTests.Browser' }
                IdentityBrowser { '-method','Server.Tests.TenantIdentityTests.Browser' }
            }
            dotnet $testAssembly @selection -explicit on -noColor
            if ($LASTEXITCODE) { throw "İzole $Scenario kabulü başarısız." }
        } finally { $env:FIRMA_MT05C_ROUTING_RUN = $priorRun }
        return
    }
    $ep=@{LoopbackPort=$pgPort;ServerAddress=$address}
    Save-File (Join-Path $profile 'routing.json') (@{Platform=$ep;PlatformPassword=$router;Endpoints=@{'mt-local'=$ep};Credentials=@{}} | ConvertTo-Json -Depth 4)
    $compose=@'
$MtRoot=Split-Path $PSScriptRoot -Parent
function Get-MtComposeArgs([string]$stack) {
    if ($stack -cne 'Local') { throw 'Fixture stack.' }
    $proof=docker --context desktop-linux inspect --format '{{.Name}}|{{index .Config.Labels "tr.firmarandevu.mt05a-run"}}' '__CONTAINER__'
    if ($LASTEXITCODE -or $proof -cne '/__NAME__|__RUN__') { throw 'Fixture ownership.' }
    @('--context','desktop-linux')
}
function Assert-MtLocalDatabase([string[]]$fixtureContext) {
    $proof=docker @fixtureContext exec '__CONTAINER__' psql -X -U postgres -d firma_randevu_mt -At -v ON_ERROR_STOP=1 -c "SELECT current_database() || '/' || current_setting('app.mt_local', true)"
    if ($LASTEXITCODE -or $proof -cne 'firma_randevu_mt/firma-randevu-mt-local') { throw 'Fixture DB marker.' }
}
'@
    Save-File (Join-Path $tmpDeploy 'LocalCompose.ps1') ($compose.Replace('__CONTAINER__',$container).Replace('__NAME__',$name).Replace('__RUN__',$run))
    # Reuse MT07 provisioning and retarget only the fixture copy's Docker and disk checks.
    $source=Get-Content -LiteralPath 'deploy/Initialize-Mt07Tenant.ps1' -Raw
    $source=Replace-Once $source 'docker @compose exec -T db psql' "docker @compose exec -i $container psql"
    $source=Replace-Once $source '$dbContainer = @(docker @compose ps -q db)' ('$dbContainer = @('''+$container+''')')
    $source=Replace-Once $source 'firma-randevu-mt-local_default' $network
    $source=Replace-Once $source '$endpoint.LoopbackPort -ne 56432 -or $profile.Platform.LoopbackPort -ne 56432' ('$endpoint.LoopbackPort -ne '+$pgPort+' -or $profile.Platform.LoopbackPort -ne '+$pgPort)
    $budgetPath = (Join-Path $root 'deploy/Test-Mt04aPerformanceBudget.ps1').Replace("'", "''")
    $fixtureBudget = '$budget = & '''+$budgetPath+''' -ExpectedGrowthBytes 1000000000 -UseAvailableCapacity -DisposableFixture'
    $source=Replace-Once $source '$budget = & (Join-Path $PSScriptRoot ''Test-Mt04aPerformanceBudget.ps1'') -ExpectedGrowthBytes 5000000000 -UseAvailableCapacity | ConvertFrom-Json' ($fixtureBudget+' | ConvertFrom-Json')
    $cli=Join-Path $tmpDeploy 'Initialize-Mt07Tenant.ps1'
    Save-File $cli $source
    & $cli -EnableVerifiedLocalServer
    $start=[Diagnostics.ProcessStartInfo]::new('dotnet')
    $start.WorkingDirectory=$appRoot
    $start.ArgumentList.Add((Join-Path $bin 'Server.dll'))
    foreach ($key in @($start.Environment.Keys)) {
        if ($key -match '^(TenantRouting|IdentityEmail|WhatsApp|ConnectionStrings)(__|:)') { $null=$start.Environment.Remove($key) }
    }
    $start.Environment['TenantRouting__Mode']='SyntheticManagement'
    $start.Environment['TenantRouting__EnablePublicBooking']=$booking.ToString().ToLowerInvariant()
    $start.Environment['TenantRouting__EnableWorkers']=$hostedWorkers.ToString().ToLowerInvariant()
    $start.Environment['DOTNET_ENVIRONMENT']='Development'
    $start.Environment['ASPNETCORE_ENVIRONMENT']='Development'
    $start.Environment['ConnectionStrings__AppDatabase']=''
    $start.Environment['Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command']='Warning'
    $start.Environment['Logging__LogLevel__Microsoft.Hosting.Lifetime']='Information'
    $start.UseShellExecute=$false
    $start.RedirectStandardOutput=$true
    $start.RedirectStandardError=$true
    $app=[Diagnostics.Process]::Start($start)
    $stderr=$app.StandardError.ReadToEndAsync()
    $wait=[Threading.CancellationTokenSource]::new([timespan]::FromSeconds(25))
    try {
        while (!$app.HasExited) {
            $line=$app.StandardOutput.ReadLineAsync($wait.Token).AsTask().GetAwaiter().GetResult()
            if ($null -eq $line) { break }
            if ($line -match 'Now listening on: http://127\.0\.0\.1:(\d+)$') { $port=[int]$Matches[1]; break }
        }
    } finally { $wait.Dispose() }
    if (!$port -or $port -in @(8080,9080,9092,56432,$pgPort)) { throw 'Geçici Kestrel portu doğrulanamadı.' }
    $stdout=$app.StandardOutput.ReadToEndAsync()
    $email='owner-mt05a@example.test'
    $tenants=@()
    $fixtureKeys=if ($workersThree) { 'a','b','c' } else { 'a','b' }
    foreach ($key in $fixtureKeys) {
        $password='Z!9'+(Secret)
        $slug="mt05a-$key"
        $operation=[guid]::NewGuid()
        $synthetic=& $cli -OperationId $operation -ServerId $serverId -Slug $slug -DisplayName "Sentetik MT05A $($key.ToUpperInvariant())" -OwnerEmail $email -OwnerPassword (ConvertTo-SecureString $password -AsPlainText -Force) -ApplicationPort $port | ConvertFrom-Json
        if ($synthetic.Status -cne 'Active' -or $synthetic.MigrationCount -ne $expectedTenantMigrations) { throw 'MT07 kurulum sonucu.' }
        $tenants+=@{Slug=$slug;Tenant=$synthetic.TenantId;Operation=$operation.ToString('D');Password=$password;Database="firma_randevu_mt_tenant_$(([guid]$synthetic.TenantId).ToString('N'))"}
        "MT07 $key Active, $expectedTenantMigrations migration, $($synthetic.ElapsedMs) ms"
    }
    if ($grant -or $workers -or $ownerEmail) {
        $testClass = if ($ownerEmail) { 'Server.Tests.TenantOwnerEmailAcceptanceTests' } elseif ($workerSafety) { 'Server.Tests.TenantWorkerSafetyTests' } elseif ($workers) { 'Server.Tests.TenantWorkerTests' } else { 'Server.Tests.TenantBookingGrantTests' }
        @{
            Run=$run; Container=$container; ImageId=$imageId; Port=$port; PgPort=$pgPort; AdminPassword=$fixtureAdminPassword; Browser=[bool]$CaptureScreenshots
            Tenants=@($tenants | ForEach-Object { @{ Slug=$_.Slug; Tenant=$_.Tenant; Operation=$_.Operation; Password=$(if ($grant) { $_.Password } else { $null }) } })
        } | ConvertTo-Json -Depth 4 -Compress | dotnet $testAssembly -class $testClass -explicit only -noColor
        $fixtureAdminPassword=$null
    } else {
        $sharedUser=[guid]::NewGuid().ToString('D')
        $collision=@'
BEGIN;
CREATE TEMP TABLE owner_role ON COMMIT DROP AS SELECT * FROM "AspNetUserRoles";
DELETE FROM "AspNetUserRoles";
UPDATE "AspNetUsers" SET "Id"='__USER__';
INSERT INTO "AspNetUserRoles" ("UserId","RoleId") SELECT '__USER__',"RoleId" FROM owner_role;
COMMIT;
SELECT count(*)=1 FROM "AspNetUsers" WHERE "Id"='__USER__';
'@
        foreach ($tenant in $tenants) {
            if ((Sql $tenant.Database ($collision.Replace('__USER__',$sharedUser))) -cne 't') {
                throw 'Ortak sentetik Owner kimliği kurulamadı.'
            }
        }
        $photoDir = $null
        if ($CaptureScreenshots) {
            $photoDir=(New-Item -Path (Join-Path $local "mt05a-screens-$run") -ItemType Directory).FullName
        }
        if ($integrated) {
            Save-File (Join-Path $tmpDeploy 'provision-c.ps1') @'
$ErrorActionPreference='Stop'
[Console]::InputEncoding=[Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
$OutputEncoding=[Console]::OutputEncoding
$request=[Console]::In.ReadToEnd() | ConvertFrom-Json
try {
    & (Join-Path $PSScriptRoot 'Initialize-Mt07Tenant.ps1') -OperationId ([guid]$request.Operation) `
        -ServerId ([guid]'3d010824-71b6-4d35-9258-eb166eca4e2a') -Slug 'mt05a-c' -DisplayName 'Sentetik MT06 C' `
        -OwnerEmail 'owner-mt05a@example.test' -OwnerPassword (ConvertTo-SecureString $request.Password -AsPlainText -Force) `
        -ApplicationPort ([int]$request.Port)
} catch {
    if ($_.Exception.Message -cmatch '^MT07 kurulumu durdu \([a-zA-ZğüşöçıİĞÜŞÖÇ /-]+\)\.') {
        [Console]::Error.WriteLine($Matches[0])
    } else {
        $line=$_.InvocationInfo.ScriptLineNumber
        $file=[IO.Path]::GetFileName($_.InvocationInfo.ScriptName)
        [Console]::Error.WriteLine("MT07 child error: $($_.Exception.GetType().Name) at ${file}:$line")
    }
    exit 1
}
'@
        }
        @{
            Port=$port; Email=$email; Tenants=$tenants; Screens=$photoDir; Work=$work
            Scenario=$Scenario; Container=$container; Run=$run; User=$sharedUser; PgPort=$pgPort
            CompareTraffic=[bool]$CompareTraffic; HostedWorkers=$hostedWorkers; AppProcess=$app.Id
            CapacityVerified=$budget.Allowed; VisibleBrowser=[bool]$VisibleBrowser; LeaveLayoutOnly=[bool]$LeaveLayoutOnly
        } | ConvertTo-Json -Depth 5 -Compress | node (Join-Path $root 'tests/Web.E2E/tenant-management.cjs')
    }
    if ($LASTEXITCODE) { throw "MT05A $Scenario senaryosu başarısız." }
    if ($grant) {
        $retention=Get-Content -Raw -LiteralPath (Join-Path $root 'deploy/public-booking-quota-retention.sql')
        $tenant=$tenants[0]
        $other=$tenants[1]
        $suffix=([guid]$tenant.Tenant).ToString('N')
        $role="mt07_migrator_$suffix"
        function QuotaRetention($database, $target, $user, $expected, [bool]$apply) {
            if ($database -cnotmatch '^firma_randevu_mt_tenant_[a-f0-9]{32}$' -or
                $user -cnotmatch '^mt07_(migrator|runtime)_[a-f0-9]{32}$') { throw 'Fixture quota allowlist.' }
            $output=@($retention | docker --context desktop-linux exec -i $container psql -X -qAt -v ON_ERROR_STOP=1 -v VERBOSITY=sqlstate -U $user -d $database -v "tenant=$target" -v "expected_utc=$expected" -v "apply=$($apply.ToString().ToLowerInvariant())" 2>$null)
            @{Code=$LASTEXITCODE; Output=$output}
        }
        $oldRows=@'
INSERT INTO "PublicBookingQuotaEvents" ("Id","PhoneHash","IpHash","OccurredAt")
SELECT gen_random_uuid(), repeat('A',64), repeat('B',64), clock_timestamp() - interval '49 hours'
FROM generate_series(1,101);
'@
        $null=Sql $tenant.Database $oldRows
        $null=Sql $other.Database $oldRows
        $null=Sql $tenant.Database 'INSERT INTO "PublicBookingQuotaEvents" ("Id","PhoneHash","IpHash","OccurredAt") VALUES (gen_random_uuid(), repeat(''C'',64), repeat(''D'',64), clock_timestamp() - interval ''47 hours'');'
        $countSql='SELECT count(*) FROM "PublicBookingQuotaEvents";'
        $aBefore=[int](Sql $tenant.Database $countSql)
        $bBefore=[int](Sql $other.Database $countSql)
        $expected=[datetimeoffset]::UtcNow.ToString('O')
        $preview=QuotaRetention $tenant.Database $tenant.Tenant $role $expected $false
        if ($preview.Code -or '100|0' -cnotin $preview.Output -or [int](Sql $tenant.Database $countSql) -ne $aBefore -or
            !(QuotaRetention $tenant.Database $other.Tenant $role $expected $true).Code -or
            !(QuotaRetention $tenant.Database $tenant.Tenant "mt07_runtime_$suffix" $expected $true).Code -or
            !(QuotaRetention $tenant.Database $tenant.Tenant $role ([datetimeoffset]::UtcNow.AddMinutes(-10).ToString('O')) $true).Code) {
            throw 'Kota bakım önizleme, rol, tenant veya saat kanıtı.'
        }
        foreach ($batch in 100,1,0) {
            $result=QuotaRetention $tenant.Database $tenant.Tenant $role $expected $true
            if ($result.Code -or "$batch|$batch" -cnotin $result.Output) { throw 'Kota bakım batch kanıtı.' }
        }
        if ([int](Sql $tenant.Database $countSql) -ne ($aBefore - 101) -or [int](Sql $other.Database $countSql) -ne $bBefore -or
            (Sql $tenant.Database 'SELECT count(*) FROM "PublicBookingQuotaEvents" WHERE "PhoneHash"=repeat(''C'',64);') -cne '1') {
            throw 'Kota bakımında aktif kayıt veya diğer tenant değişti.'
        }
        'Kota bakım önizleme, 100/1/0 batch, aktif kayıtlar, tenant, rol ve saat kanıtı geçti.'
    }
    if (!$workers -and !$integrated) {
        foreach ($tenant in $tenants) {
            if ((Sql $tenant.Database 'SELECT count(*) FROM "WhatsAppJobs";') -cne '0') {
                throw 'Sentetik modda bildirim işi üretildi.'
            }
        }
    }
    if ($photoDir) { "Sentetik ekran görüntüleri: $photoDir" }
} finally {
    if ($app) {
        if (!$app.HasExited) { $app.Kill($true);$null=$app.WaitForExit(10000) }
        $app.Dispose()
    }
    if ($container -cmatch '^[a-f0-9]{64}$') {
        $owner=docker --context desktop-linux inspect --format '{{index .Config.Labels "tr.firmarandevu.mt05a-run"}}' $container 2>$null
        if (!$LASTEXITCODE -and $owner -ceq $run) { docker --context desktop-linux stop --time 8 $container | Out-Null }
    }
    if ($networkId -cmatch '^[a-f0-9]{64}$') {
        $owner=docker --context desktop-linux network inspect --format '{{index .Labels "tr.firmarandevu.mt05a-run"}}' $networkId 2>$null
        if (!$LASTEXITCODE -and $owner -ceq $run) { docker --context desktop-linux network rm $networkId | Out-Null }
    }
    Remove-Item Env:POSTGRES_PASSWORD -ErrorAction SilentlyContinue
    $path=Get-Item -LiteralPath $work -ErrorAction SilentlyContinue
    if ($path -and $path.Parent.FullName -ceq $local -and $path.Name -ceq "mt05a-$run" -and !($path.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $path.FullName -Recurse -Force
    }
    if (@(docker --context desktop-linux ps -aq --filter "label=$label=$run").Count -or
        @(docker --context desktop-linux network ls -q --filter "label=$label=$run").Count -or
        @(docker --context desktop-linux volume ls -q --filter "label=$label=$run").Count -or
        (Test-Path -LiteralPath $work)) { throw "MT05A geçici koşu kaynağı kaldı: $run" }
    "Koşu $run temizlendi."
}
