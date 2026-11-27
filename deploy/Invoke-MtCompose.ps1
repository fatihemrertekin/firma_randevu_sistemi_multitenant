param(
    [Parameter(Mandatory)][ValidateSet('Local','Operator','Auth')][string]$Stack,
    [Parameter(Mandatory)][ValidateSet('Config','Up','Db','Build','Down','Stop','Ps')][string]$Operation
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')
$compose = Get-MtComposeArgs $Stack
switch ($Operation) {
    Config { docker @compose config --quiet }
    Up { docker @compose up -d --no-build --wait }
    Db {
        if ($Stack -eq 'Local') { docker @compose up -d --no-build --wait db }
        elseif ($Stack -eq 'Operator') { docker @compose up -d --no-build --wait identity-db }
        else { throw 'Auth E2E veritabanı Initialize-AuthV2.ps1 ile başlatılır.' }
    }
    Build { docker @compose build }
    Down { docker @compose down }
    Stop { docker @compose stop }
    Ps { docker @compose ps }
}
if ($LASTEXITCODE -ne 0) { throw "MT Compose başarısız: $Stack $Operation" }
