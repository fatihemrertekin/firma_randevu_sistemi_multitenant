# Dot-source before using Docker in an MT PowerShell entry point.
$MtRoot = Split-Path $PSScriptRoot -Parent
$MtEnvFile = Join-Path $MtRoot '.local/mt/development.env'
$MtBaseSecretNames = @(
    'MT_POSTGRES_PASSWORD', 'MT_APP_DB_PASSWORD', 'MT_OPERATOR_ADMIN_PASSWORD',
    'MT_OPERATOR_IDENTITY_PASSWORD', 'MT_OPERATOR_TARGET_PASSWORD'
)
$MtSecretNames = $MtBaseSecretNames + @('MT_PLATFORM_OPERATOR_PASSWORD', 'MT_PLATFORM_ROUTER_PASSWORD')

function Get-MtDockerContext {
    if ($env:DOCKER_HOST -or $env:DOCKER_CONTEXT -or $env:DOCKER_CONFIG) {
        throw 'Docker hedefi ortam değişkeninden seçilemez.'
    }
    $context = docker context show
    if ($LASTEXITCODE -ne 0 -or $context -cne 'desktop-linux') { throw 'Yerel Docker Desktop Linux context gerekli.' }
    $endpoint = docker context inspect $context --format '{{.Endpoints.docker.Host}}'
    if ($LASTEXITCODE -ne 0 -or $endpoint -cne 'npipe:////./pipe/dockerDesktopLinuxEngine') {
        throw 'Yerel Docker Desktop pipe doğrulanamadı.'
    }
    $context
}

function Get-MtLocalSecrets([switch]$AllowMissingPlatform) {
    foreach ($path in @($MtEnvFile, (Split-Path $MtEnvFile -Parent), (Join-Path $MtRoot '.local'))) {
        if ((Get-Item -LiteralPath $path -Force -ErrorAction Stop).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw 'MT yerel ortam yolu başka bir konuma yönlendirilemez.'
        }
    }
    $secrets = @{}
    foreach ($line in Get-Content -LiteralPath $MtEnvFile -ErrorAction Stop) {
        if ($line -cnotmatch '^(MT_[A-Z_]+)=([0-9a-f]{64})$' -or $Matches[1] -cnotin $MtSecretNames -or $secrets.ContainsKey($Matches[1])) {
            throw 'MT ortam dosyası yalnız üretilmiş yerel erişim bilgilerini içermeli.'
        }
        $secrets[$Matches[1]] = $Matches[2]
    }
    $required = if ($AllowMissingPlatform) { $MtBaseSecretNames } else { $MtSecretNames }
    if (@($required | Where-Object { -not $secrets.ContainsKey($_) }).Count) { throw 'MT ortam dosyasında eksik değer var.' }
    $secrets
}

function Get-MtComposeArgs([ValidateSet('Local','Operator','Auth')][string]$Stack) {
    $context = Get-MtDockerContext
    if (Get-ChildItem Env: | Where-Object { $_.Name -like 'COMPOSE_*' -or $_.Name -in $MtSecretNames }) {
        throw 'Compose veya MT erişim bilgisi süreç ortamından devralınamaz.'
    }
    $null = Get-MtLocalSecrets
    $project = switch ($Stack) {
        Local { 'firma-randevu-mt-local' }
        Operator { 'firma-randevu-mt-operator' }
        Auth { 'firma-randevu-mt-auth-v2-test' }
    }
    $file = switch ($Stack) {
        Local { 'deploy/compose.local.yaml' }
        Operator { 'deploy/compose.subscription-operator.yaml' }
        Auth { 'tests/Web.E2E/auth-v2-compose.yaml' }
    }
    $composeFile = Join-Path $MtRoot $file
    $existing = @(docker --context $context ps -aq --filter "label=com.docker.compose.project=$project")
    if ($LASTEXITCODE -ne 0) { throw 'MT proje envanteri doğrulanamadı.' }
    foreach ($id in $existing) {
        $owner = docker --context $context inspect --format '{{index .Config.Labels "com.docker.compose.project.config_files"}}' $id
        if ($LASTEXITCODE -ne 0 -or $owner.Replace('\', '/') -ine $composeFile.Replace('\', '/')) {
            throw 'Aynı proje adı başka bir çalışma klasörüne veya yapılandırmaya ait.'
        }
    }
    $ownedVolumes = switch ($Stack) {
        Local { @('db_data','auth_keys') }
        Operator { @('identity_data','operator_keys') }
        Auth { @('keys') }
    }
    foreach ($volume in @(docker --context $context volume ls --format '{{.Name}}')) {
        if ($volume -notin @($ownedVolumes | ForEach-Object { "${project}_$_" })) { continue }
        $owner = docker --context $context volume inspect --format '{{index .Labels "com.docker.compose.project"}}' $volume
        if ($LASTEXITCODE -ne 0 -or $owner -cne $project) { throw 'Beklenen MT volume başka bir projeye ait.' }
    }
    $networks = @(docker --context $context network ls --format '{{.Name}}')
    if ($LASTEXITCODE -ne 0) { throw 'MT ağ envanteri doğrulanamadı.' }
    if ("${project}_default" -in $networks) {
        $owner = docker --context $context network inspect --format '{{index .Labels "com.docker.compose.project"}} {{.Driver}} {{index .Options "com.docker.network.bridge.enable_ip_masquerade"}} {{index .Options "com.docker.network.bridge.host_binding_ipv4"}}' "${project}_default"
        if ($LASTEXITCODE -ne 0 -or $owner -cne "$project bridge false 127.0.0.1") { throw 'Beklenen MT ağı izole değil.' }
    }
    if ($Stack -eq 'Operator') {
        $network = docker --context $context network inspect --format '{{index .Labels "com.docker.compose.project"}} {{.Driver}} {{index .Options "com.docker.network.bridge.enable_ip_masquerade"}} {{index .Options "com.docker.network.bridge.host_binding_ipv4"}}' firma-randevu-mt-local_default
        if ($LASTEXITCODE -ne 0 -or $network -cne 'firma-randevu-mt-local bridge false 127.0.0.1') {
            throw 'Operatör yalnız MT uygulamasının loopback yayımlı ağına bağlanabilir.'
        }
    }
    @('--context', $context, 'compose', '--project-name', $project, '--env-file', $MtEnvFile, '-f', $composeFile)
}

function Assert-MtLocalDatabase([string[]]$ComposeArgs) {
    $databaseIdentity = docker @ComposeArgs exec -T db psql -X -U postgres -d firma_randevu_mt -At -v ON_ERROR_STOP=1 -c "SELECT current_database() || '/' || current_setting('app.mt_local', true)"
    if ($LASTEXITCODE -ne 0 -or $databaseIdentity -cne 'firma_randevu_mt/firma-randevu-mt-local') {
        throw 'MT veritabanı kimliği doğrulanamadı.'
    }
}
