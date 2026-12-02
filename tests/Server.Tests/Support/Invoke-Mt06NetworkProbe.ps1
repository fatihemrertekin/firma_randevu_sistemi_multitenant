#Requires -Version 7.4
param([switch]$Application)

$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../../../deploy/LocalCompose.ps1')
$context=Get-MtDockerContext
$run=[guid]::NewGuid().ToString('N')
$label='tr.firmarandevu.mt06-network-run'
$network="fr-mt06-net-$run"
$alias='mt06-pg-probe'
$image='firma-randevu-mt-postgres:18.6-trixie'
$imageId=docker --context $context image inspect --format '{{.Id}}' $image
if ($LASTEXITCODE -or $imageId -cnotmatch '^sha256:[a-f0-9]{64}$' -or $env:POSTGRES_PASSWORD) { throw 'Güvenli MT PostgreSQL imajı veya test ortamı doğrulanamadı.' }
$networkId=$null
$target=$null
$applicationDb=$null
$applicationContainer=$null
$privateNetworkId=$null
$applicationFiles=$null
function Remove-OwnedContainer([string]$Id) {
    if ($Id -cmatch '^[a-f0-9]{64}$') {
        $owner=docker --context $context inspect --format '{{index .Config.Labels "tr.firmarandevu.mt06-network-run"}}' $Id 2>$null
        if (!$LASTEXITCODE -and $owner -ceq $run) { docker --context $context rm --force $Id | Out-Null }
    }
}
function Remove-OwnedNetwork([string]$Id) {
    if ($Id -cmatch '^[a-f0-9]{64}$') {
        $owner=docker --context $context network inspect --format '{{index .Labels "tr.firmarandevu.mt06-network-run"}}' $Id
        if (!$LASTEXITCODE -and $owner -ceq $run) { docker --context $context network rm $Id | Out-Null }
    }
}
try {
    $networkId=docker --context $context network create --internal --ipv6 --label "$label=$run" $network
    if ($LASTEXITCODE -or $networkId -cnotmatch '^[a-f0-9]{64}$') { throw 'Koşuya ait iç ağ oluşturulamadı.' }
    $env:POSTGRES_PASSWORD=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    try {
        $target=docker --context $context run --rm --pull never -d --name "fr-mt06-probe-$run" --label "$label=$run" `
            --network $network --network-alias $alias --memory 256m --tmpfs /var/lib/postgresql:rw,nosuid,nodev,size=192m `
            -e POSTGRES_PASSWORD $image
        if ($LASTEXITCODE -or $target -cnotmatch '^[a-f0-9]{64}$') { throw 'Sentetik hedef başlayamadı.' }
    } finally { Remove-Item Env:POSTGRES_PASSWORD }
    $verification=docker --context $context inspect --format '{{.Image}}|{{index .Config.Labels "tr.firmarandevu.mt06-network-run"}}|{{.HostConfig.NetworkMode}}|{{len .HostConfig.PortBindings}}|{{len .HostConfig.Binds}}' $target
    if ($LASTEXITCODE -or $verification -cne "$imageId|$run|$network|0|0") { throw 'Sentetik hedef kimliği uyuşmadı.' }
    $addresses=docker --context $context inspect --format '{{range .NetworkSettings.Networks}}{{.IPAddress}}|{{.GlobalIPv6Address}}{{end}}' $target
    if ($LASTEXITCODE -or $addresses -cnotmatch '^([0-9.]+)\|([0-9a-f:]+)$') { throw 'Koşu IPv4/IPv6 adresleri doğrulanamadı.' }
    $ipv4,$ipv6=$Matches[1],$Matches[2]
    for ($n=0; $n -lt 25; $n++) {
        docker --context $context exec $target pg_isready -q -h 127.0.0.1
        if (!$LASTEXITCODE) { break }
        Start-Sleep -Milliseconds 400
    }
    if ($LASTEXITCODE) { throw 'Sentetik hedef dinlemiyor.' }
    foreach ($destination in @($ipv4,$ipv6,$alias)) {
        docker --context $context run --rm --pull never --label "$label=$run" --network $network --entrypoint pg_isready $image -q -t 3 -h $destination
        if ($LASTEXITCODE) { throw 'Pozitif ağ kontrolü başarısız.' }
        docker --context $context run --rm --pull never --label "$label=$run" --network none --entrypoint pg_isready $image -q -t 3 -h $destination
        if ($LASTEXITCODE -ne 2) { throw 'İzole ağ kontrolü beklendiği gibi reddedilmedi.' }
    }
    'Koşuya ait dinleyen PostgreSQL hedefi için IPv4, IPv6 ve DNS pozitif kontrolü geçti. Ağsız container üç hedefe de erişemedi.'
    if ($Application) {
        $privateNetwork="fr-mt06-app-net-$run"
        $privateNetworkId=docker --context $context network create --internal --ipv6 --label "$label=$run" $privateNetwork
        if ($LASTEXITCODE -or $privateNetworkId -cnotmatch '^[a-f0-9]{64}$') { throw 'Uygulama iç ağı kurulamadı.' }
        $pgPassword=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).ToLowerInvariant()
        $runtimePassword=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).ToLowerInvariant()
        $env:POSTGRES_PASSWORD=$pgPassword
        try {
            $applicationDb=docker --context $context run --rm --pull never -d --name "fr-mt06-app-db-$run" --label "$label=$run" `
                --network $privateNetwork --network-alias mt06-app-db --memory 384m --tmpfs /var/lib/postgresql:rw,nosuid,nodev,size=256m `
                -e POSTGRES_PASSWORD -e POSTGRES_DB=mt06_network_app $image
        } finally { Remove-Item Env:POSTGRES_PASSWORD }
        if ($LASTEXITCODE -or $applicationDb -cnotmatch '^[a-f0-9]{64}$') { throw 'Uygulama DB fixture kurulamadı.' }
        $proof=docker --context $context inspect --format '{{.Image}}|{{index .Config.Labels "tr.firmarandevu.mt06-network-run"}}|{{.HostConfig.NetworkMode}}|{{.HostConfig.AutoRemove}}|{{len .HostConfig.Binds}}' $applicationDb
        if ($LASTEXITCODE -or $proof -cne "$imageId|$run|$privateNetwork|true|0") { throw 'Uygulama DB sahipliği uyuşmadı.' }
        for ($n=0; $n -lt 25; $n++) {
            docker --context $context exec $applicationDb pg_isready -q -h 127.0.0.1
            if (!$LASTEXITCODE) { break }
            Start-Sleep -Milliseconds 400
        }
        if ($LASTEXITCODE) { throw 'Uygulama DB fixture hazır değil.' }
        $db='mt06_network_app'
        $bin=Join-Path $MtRoot 'src/Server/bin/Release/net10.0'
        $ms=[Diagnostics.ProcessStartInfo]::new('dotnet')
        $ms.WorkingDirectory=$MtRoot
        $ms.UseShellExecute=$false
        $ms.RedirectStandardOutput=$true
        $ms.RedirectStandardError=$true
        foreach ($arg in (Join-Path $bin 'Server.dll'),'mt07-package') { $ms.ArgumentList.Add($arg) }
        $ms.Environment['FIRMA_MT07_LOCAL']='1'
        $ms.Environment['DOTNET_ENVIRONMENT']='Development'
        $ms.Environment['ASPNETCORE_ENVIRONMENT']='Development'
        $packageProcess=[Diagnostics.Process]::Start($ms)
        try {
            $packageOutput=$packageProcess.StandardOutput.ReadToEndAsync()
            $packageError=$packageProcess.StandardError.ReadToEndAsync()
            if (!$packageProcess.WaitForExit(25000)) { $packageProcess.Kill($true); throw 'Çevrimdışı migration paketi zaman aşımı.' }
            $null=$packageError.GetAwaiter().GetResult()
            if ($packageProcess.ExitCode) { throw 'Çevrimdışı migration paketi üretilemedi.' }
            $package=$packageOutput.GetAwaiter().GetResult() | ConvertFrom-Json
        } finally { $packageProcess.Dispose() }
        if ($package.Migrations.Count -ne 44) { throw 'Fixture migration zinciri değişti.' }
        $roles="SET log_min_error_statement='panic'; ALTER DATABASE $db SET app.mt06_network='$run'; CREATE ROLE app_user LOGIN NOINHERIT PASSWORD '$runtimePassword'; REVOKE ALL ON DATABASE $db FROM PUBLIC; GRANT CONNECT ON DATABASE $db TO app_user;"
        $sql="$roles`n$($package.Sql)`n$([IO.File]::ReadAllText((Join-Path $MtRoot 'deploy/app-user-grants.sql')))"
        $sql | docker --context $context exec -i $applicationDb psql -Xq -v ON_ERROR_STOP=1 -v VERBOSITY=sqlstate -U postgres -d $db
        if ($LASTEXITCODE) { throw 'Fixture şema kurulumu başarısız.' }
        $marker=docker --context $context exec $applicationDb psql -XqAt -v ON_ERROR_STOP=1 -U postgres -d $db -c "SELECT current_database() || '/' || current_setting('app.mt06_network',true) || '/' || (SELECT count(*)::text FROM public.`"__EFMigrationsHistory`");"
        if ($LASTEXITCODE -or $marker -cne "$db/$run/44") { throw 'Uygulama DB marker ve şema uyuşmadı.' }
        $appImage='firma-randevu-mt:local'
        $appImageId=docker --context $context image inspect --format '{{.Id}}' $appImage
        if ($LASTEXITCODE -or $appImageId -cnotmatch '^sha256:[a-f0-9]{64}$') { throw 'Yerel MT uygulama tabanı yok.' }
        $localDirectory=Get-Item -LiteralPath (Join-Path $MtRoot '.local')
        if ($localDirectory.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Ağ fixture dizini yönlendirilemez.' }
        $applicationFiles=Join-Path $localDirectory.FullName "mt06-network-$run"
        $null=New-Item -ItemType Directory -Path $applicationFiles
        # Publish the existing build without the Windows development static-asset manifest.
        dotnet publish (Join-Path $MtRoot 'src/Server/Server.csproj') -c Release --no-build --no-restore -o $applicationFiles | Out-Null
        if ($LASTEXITCODE -or !(Test-Path -LiteralPath (Join-Path $applicationFiles 'Server.dll') -PathType Leaf)) { throw 'Taşınabilir Kestrel çıktısı üretilemedi.' }
        $connectionName='ConnectionStrings__AppDatabase'
        if ([Environment]::GetEnvironmentVariable($connectionName)) { throw 'Uygulama bağlantısı miras alınamaz.' }
        [Environment]::SetEnvironmentVariable($connectionName,"Host=mt06-app-db;Port=5432;Database=$db;Username=app_user;Password=$runtimePassword;Pooling=false;Timeout=3;GSS Encryption Mode=Disable")
        try {
            $applicationContainer=docker --context $context run --pull never -d --name "fr-mt06-kestrel-$run" --label "$label=$run" `
                --network $privateNetwork --publish 127.0.0.1::8080 --memory 512m --read-only --tmpfs /tmp:rw,nosuid,nodev,mode=1777 `
                --cap-drop ALL --security-opt no-new-privileges --mount "type=bind,source=$applicationFiles,target=/fixture-app,readonly" `
                --workdir /fixture-app `
                -e $connectionName -e ASPNETCORE_ENVIRONMENT=Development -e TenantRouting__Mode=SingleTenant `
                -e Auth__KeysDirectory=/tmp/keys -e Auth__InstanceId=firma-randevu-mt-network -e IdentityEmail__Mode=Local `
                -e WhatsApp__Enabled=false -e WhatsApp__DispatchEnabled=false -e HTTP_PROXY=http://127.0.0.1:1 `
                -e HTTPS_PROXY=http://127.0.0.1:1 -e NO_PROXY=localhost,127.0.0.1,mt06-app-db `
                --entrypoint dotnet $appImage /fixture-app/Server.dll
        } finally { [Environment]::SetEnvironmentVariable($connectionName,$null) }
        if ($LASTEXITCODE -or $applicationContainer -cnotmatch '^[a-f0-9]{64}$') { throw 'Gerçek Kestrel fixture başlayamadı.' }
        $proof=docker --context $context inspect --format '{{.Image}}|{{index .Config.Labels "tr.firmarandevu.mt06-network-run"}}|{{len .NetworkSettings.Networks}}|{{.HostConfig.NetworkMode}}' $applicationContainer
        if ($LASTEXITCODE -or $proof -cne "$appImageId|$run|1|$privateNetwork") { throw 'Kestrel ağ sahipliği uyuşmadı.' }
        for ($n=0; $n -lt 20; $n++) {
            docker --context $context exec $applicationContainer curl -fsS --noproxy '*' http://127.0.0.1:8080/health/ready 2>$null | Out-Null
            if (!$LASTEXITCODE) { break }
            Start-Sleep -Milliseconds 450
        }
        if ($LASTEXITCODE) {
            $log=(docker --context $context logs --tail 35 $applicationContainer 2>&1) -join "`n"
            $code=[regex]::Matches($log,'(?m)(?:Unhandled exception\. )([A-Za-z0-9.]+Exception)|(?:It was not possible to find any compatible framework version|You must install or update .NET)').Value
            throw "Gerçek Kestrel ve iç PostgreSQL readiness doğrulanamadı. $($code -join ', ')"
        }
        foreach ($destination in @($ipv4,"[$ipv6]",$alias)) {
            $connected=docker --context $context exec $applicationContainer curl --noproxy '*' --max-time 3 --connect-timeout 2 `
                --silent --output /dev/null --write-out '%{time_connect}' "telnet://$($destination):5432"
            if ($LASTEXITCODE -notin @(6,7,28) -or $connected -cnotmatch '^0(?:\.0+)?$') { throw 'Uygulama ağ sınırında dış TCP erişimi reddedilmedi.' }
        }
        $binding=docker --context $context port $applicationContainer '8080/tcp' 2>$null
        if (!$LASTEXITCODE -and $binding -cmatch '^127\.0\.0\.1:(\d+)$') {
            $httpPort=[int]$Matches[1]
            if ($httpPort -in @(8080,9080,9092,56432)) { throw 'Kestrel portu kalıcı hedefle çakışıyor.' }
            try {
                $hostResponse=Invoke-WebRequest "http://127.0.0.1:$httpPort/health/ready" -NoProxy -TimeoutSec 4
                "Kestrel 44 migration ile iç PostgreSQL readiness ve loopback HTTP $($hostResponse.StatusCode). Dış IPv4, IPv6 ve DNS hedefi erişilemedi."
            } catch { 'Kestrel ve iç DB readiness 200. İzole Linux ağında doğrulandı. Host üzerinden HTTP erişimi doğrulanamadı.' }
        } else { 'Kestrel ve iç DB readiness 200. Dış IPv4, IPv6 ve DNS engeli Linux uygulama ağında doğrulandı. Host erişimi doğrulanamadı.' }
    }
} finally {
    Remove-OwnedContainer $applicationContainer
    Remove-OwnedContainer $applicationDb
    Remove-OwnedContainer $target
    Remove-OwnedNetwork $privateNetworkId
    Remove-OwnedNetwork $networkId
    if ($applicationFiles -and (Test-Path -LiteralPath $applicationFiles)) {
        $directory=Get-Item -LiteralPath $applicationFiles
        if ($directory.FullName -cne (Join-Path $localDirectory.FullName "mt06-network-$run") -or
            ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Temizlenecek ağ fixture dizini uyuşmadı.' }
        Remove-Item -LiteralPath $directory.FullName -Recurse -Force
    }
    $containers=@(docker --context $context ps -aq --filter "label=$label=$run")
    if ($LASTEXITCODE -or $containers.Count) { throw "MT06 ağ koşusu container bıraktı ($run)." }
    $networks=@(docker --context $context network ls -q --filter "label=$label=$run")
    if ($LASTEXITCODE -or $networks.Count) { throw "MT06 ağ koşusu ağ bıraktı ($run)." }
}
