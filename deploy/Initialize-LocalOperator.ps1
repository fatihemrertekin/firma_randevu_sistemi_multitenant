param([SecureString]$Password, [switch]$PlatformOnly)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')
$local = Get-MtComposeArgs Local
$operator = Get-MtComposeArgs Operator
Assert-MtLocalDatabase $local
$secrets = Get-MtLocalSecrets
$db = 'firma_randevu_mt_operator'
$identity = 'firma-randevu-mt-operator'

function Initialize-MtPlatform {
    $oldControl = docker @operator exec -T identity-db psql -X -U postgres -d $db -At -v ON_ERROR_STOP=1 -c "SELECT to_regnamespace('control') IS NOT NULL"
    if ($LASTEXITCODE -ne 0 -or $oldControl -cne 'f') {
        throw 'Eski kontrol şeması varsa önce kayıtları inceleyin ve ayrı aktarım onayı alın.'
    }

    $directory = Join-Path $PSScriptRoot 'operator-control'
    $prepare = "\set operator_password $($secrets.MT_PLATFORM_OPERATOR_PASSWORD)`n\set router_password $($secrets.MT_PLATFORM_ROUTER_PASSWORD)`n"
    $prepare += Get-Content -LiteralPath (Join-Path $directory 'prepare-mt-local.sql') -Raw
    $prepare | docker @local exec -T db psql -X -q -U postgres -d firma_randevu_mt -v ON_ERROR_STOP=1 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'MT platform veritabanı veya yerel rol sınırı doğrulanamadı.' }

    $guard = Get-Content -LiteralPath (Join-Path $directory 'check-target.sql') -Raw
    $migrations = Get-Content -LiteralPath (Join-Path $directory 'migrations.sql') -Raw
    $install = (Get-Content -LiteralPath (Join-Path $directory 'install.sql') -Raw).Replace('\ir check-target.sql', $guard).Replace('\ir migrations.sql', $migrations)
    $seed = (Get-Content -LiteralPath (Join-Path $directory 'bootstrap-server.sql') -Raw).Replace('\ir check-target.sql', $guard)
    ($install + "`n" + $seed) | docker @local exec -T db psql -X -q -U operator_control_migrator -d firma_randevu_mt_platform -v ON_ERROR_STOP=1 -v database_name=firma_randevu_mt_platform -v instance_id=firma-randevu-mt-platform -v server_id=3d010824-71b6-4d35-9258-eb166eca4e2a -v code=mt-local -v display_name="MT Yerel PostgreSQL" -v postgres_endpoint_reference=mt-local | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'MT platform şeması ve kayıtlı sunucu doğrulanamadı.' }
}

if ($PlatformOnly) {
    Initialize-MtPlatform
    return
}

$provisionTarget = "\set database_name firma_randevu_mt`n\set instance_id firma-randevu-mt-local`n\set target_password $($secrets.MT_OPERATOR_TARGET_PASSWORD)`n"
$provisionTarget += Get-Content -LiteralPath (Join-Path $PSScriptRoot 'subscription-operator-target.sql') -Raw
$provisionTarget | docker @local exec -T db psql -X -U postgres -d firma_randevu_mt -v ON_ERROR_STOP=1 | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'MT abonelik hedefi doğrulanamadı.' }

$identityConfig = "\set database_name $db`n\set instance_id $identity`n\set identity_password $($secrets.MT_OPERATOR_IDENTITY_PASSWORD)`n"
$identityConfig += Get-Content -LiteralPath (Join-Path $PSScriptRoot 'subscription-operator-identity.sql') -Raw
$identityConfig | docker @operator exec -T identity-db psql -X -U postgres -d $db -v ON_ERROR_STOP=1 | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'MT operatör kimlik hedefi doğrulanamadı.' }

$ready = docker @operator exec -T identity-db psql -X -U postgres -d $db -At -c "SELECT to_regclass('public.`"AspNetUsers`"') IS NOT NULL"
if ($LASTEXITCODE -ne 0) { throw 'Kimlik şeması okunamadı.' }
if ($ready -ceq 'f') {
    if (-not $Password) { $Password = Read-Host 'Sentetik operatör parolası' -AsSecureString }
    $buffer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Password)
    $names = 'OPERATOR_BOOTSTRAP_EMAIL', 'OPERATOR_BOOTSTRAP_PASSWORD', 'ConnectionStrings__OperatorIdentity'
    $previous = @{}
    foreach ($name in $names) { $previous[$name] = [Environment]::GetEnvironmentVariable($name) }
    try {
        $env:OPERATOR_BOOTSTRAP_EMAIL = 'operator@example.test'
        $env:OPERATOR_BOOTSTRAP_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($buffer)
        $env:ConnectionStrings__OperatorIdentity = "Host=identity-db;Database=$db;Username=postgres;Password=$($secrets.MT_OPERATOR_ADMIN_PASSWORD);GSS Encryption Mode=Disable;Timeout=3"
        docker @operator run --rm --no-deps -e OPERATOR_BOOTSTRAP_EMAIL -e OPERATOR_BOOTSTRAP_PASSWORD -e ConnectionStrings__OperatorIdentity operator initialize-operator
        if ($LASTEXITCODE -ne 0) { throw 'Sentetik operatör kurulamadı.' }
    } finally {
        foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($buffer)
    }
    $identityConfig | docker @operator exec -T identity-db psql -X -U postgres -d $db -v ON_ERROR_STOP=1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Operatör şema yetkileri uygulanamadı.' }
} elseif ($ready -cne 't') { throw 'Beklenmeyen kimlik şeması durumu.' }

Initialize-MtPlatform
