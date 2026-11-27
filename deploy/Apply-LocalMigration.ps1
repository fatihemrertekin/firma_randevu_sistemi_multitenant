$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')
Set-Location $MtRoot
$compose = Get-MtComposeArgs Local
Assert-MtLocalDatabase $compose

$previous = [Environment]::GetEnvironmentVariable('ConnectionStrings__AppDatabase')
try {
    # SQL üretimi hiçbir çalışan veritabanına ihtiyaç duymaz.
    $env:ConnectionStrings__AppDatabase = 'Host=127.0.0.1;Port=1;Database=ef_offline;Username=ef_offline;Timeout=1'
    $migrationSql = dotnet tool run dotnet-ef migrations script --idempotent --no-build --project src/Server --startup-project src/Server
    if ($LASTEXITCODE -ne 0) { throw 'Migration SQL üretilemedi.' }
} finally {
    $env:ConnectionStrings__AppDatabase = $previous
}

$migrationSql | docker @compose exec -T db psql -X -U postgres -d firma_randevu_mt -v ON_ERROR_STOP=1
if ($LASTEXITCODE -ne 0) { throw 'MT migration uygulanamadı.' }

Get-Content -LiteralPath (Join-Path $PSScriptRoot 'app-user-grants.sql') -Raw | docker @compose exec -T db psql -X -U postgres -d firma_randevu_mt -v ON_ERROR_STOP=1
if ($LASTEXITCODE -ne 0) { throw 'MT uygulama rolüne yetki verilemedi.' }
