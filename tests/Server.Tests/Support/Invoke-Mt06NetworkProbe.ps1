#Requires -Version 7.4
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
} finally {
    if ($target -cmatch '^[a-f0-9]{64}$') {
        $owner=docker --context $context inspect --format '{{index .Config.Labels "tr.firmarandevu.mt06-network-run"}}' $target
        if (!$LASTEXITCODE -and $owner -ceq $run) { docker --context $context stop $target | Out-Null }
    }
    if ($networkId -cmatch '^[a-f0-9]{64}$') {
        $owner=docker --context $context network inspect --format '{{index .Labels "tr.firmarandevu.mt06-network-run"}}' $networkId
        if (!$LASTEXITCODE -and $owner -ceq $run) { docker --context $context network rm $networkId | Out-Null }
    }
    $containers=@(docker --context $context ps -aq --filter "label=$label=$run")
    if ($LASTEXITCODE -or $containers.Count) { throw "MT06 ağ koşusu container bıraktı ($run)." }
    $networks=@(docker --context $context network ls -q --filter "label=$label=$run")
    if ($LASTEXITCODE -or $networks.Count) { throw "MT06 ağ koşusu ağ bıraktı ($run)." }
}
