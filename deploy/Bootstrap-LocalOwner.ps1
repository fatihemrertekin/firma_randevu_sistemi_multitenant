param([string]$Email, [SecureString]$Password)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')

$compose = Get-MtComposeArgs Local
Assert-MtLocalDatabase $compose
$ownerEmail = if ($Email) { $Email } else { Read-Host 'Sentetik Owner e-posta adresi (.test)' }
if ($ownerEmail -cnotmatch '^[A-Za-z0-9._+-]+@[A-Za-z0-9.-]+\.test$') { throw 'Yalnız .test adresi kabul edilir.' }
$securePassword = if ($Password) { $Password } else { Read-Host 'Sentetik Owner parolası' -AsSecureString }
$passwordBuffer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)
try {
    $env:APP_BOOTSTRAP_OWNER_EMAIL = $ownerEmail
    $env:APP_BOOTSTRAP_OWNER_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($passwordBuffer)
    docker @compose run --rm --no-deps `
        -e APP_BOOTSTRAP_OWNER_EMAIL -e APP_BOOTSTRAP_OWNER_PASSWORD app bootstrap-owner
    if ($LASTEXITCODE -ne 0) {
        throw 'Owner hesabı oluşturulamadı.'
    }
}
finally {
    Remove-Item Env:APP_BOOTSTRAP_OWNER_EMAIL -ErrorAction SilentlyContinue
    Remove-Item Env:APP_BOOTSTRAP_OWNER_PASSWORD -ErrorAction SilentlyContinue
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($passwordBuffer)
}
