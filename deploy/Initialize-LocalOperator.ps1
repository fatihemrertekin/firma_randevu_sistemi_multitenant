param([SecureString]$Password)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')
$local = Get-MtComposeArgs Local
$operator = Get-MtComposeArgs Operator
Assert-MtLocalDatabase $local
$secrets = Get-MtLocalSecrets
$db = 'firma_randevu_mt_operator'
$identity = 'firma-randevu-mt-operator'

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
