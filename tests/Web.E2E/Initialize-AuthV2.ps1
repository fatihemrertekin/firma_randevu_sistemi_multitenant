$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../deploy/LocalCompose.ps1')
Set-Location $MtRoot
$compose = Get-MtComposeArgs Auth
docker @compose up -d db --wait *> .local/mt/auth-initialize.log
if ($LASTEXITCODE -ne 0) { throw 'Isolated database startup failed' }
$count = docker @compose exec -T db psql -U postgres -d auth_design -At -c "SELECT count(*) FROM information_schema.tables WHERE table_schema='public';"
if ($LASTEXITCODE -ne 0 -or $count.Trim() -ne '0') { throw 'Fixture is not empty; no automatic reset is allowed' }
$previousConnection = $env:ConnectionStrings__AppDatabase
try {
    $env:ConnectionStrings__AppDatabase = 'Host=127.0.0.1;Port=1;Database=ef_offline;Username=ef_offline;Timeout=1'
    $schema = dotnet tool run dotnet-ef migrations script --idempotent --no-build --project src/Server --startup-project src/Server
    if ($LASTEXITCODE -ne 0) { throw 'Existing migration script generation failed' }
    $schema | docker @compose exec -T db psql -U postgres -d auth_design -v ON_ERROR_STOP=1 >> .local/mt/auth-initialize.log
    if ($LASTEXITCODE -ne 0) { throw 'Isolated schema application failed' }
    "CREATE ROLE app_user LOGIN PASSWORD 'Synthetic!App123'; GRANT CONNECT ON DATABASE auth_design TO app_user; GRANT USAGE ON SCHEMA public TO app_user;" | docker @compose exec -T db psql -U postgres -d auth_design -v ON_ERROR_STOP=1 >> .local/mt/auth-initialize.log
    if ($LASTEXITCODE -ne 0) { throw 'Fixture role creation failed' }
    Get-Content deploy/app-user-grants.sql -Raw | docker @compose exec -T db psql -U postgres -d auth_design -v ON_ERROR_STOP=1 >> .local/mt/auth-initialize.log
    if ($LASTEXITCODE -ne 0) { throw 'Fixture grants failed' }
} finally { $env:ConnectionStrings__AppDatabase = $previousConnection }
$previousEmail = $env:APP_BOOTSTRAP_OWNER_EMAIL
$previousPassword = $env:APP_BOOTSTRAP_OWNER_PASSWORD
try {
    $env:APP_BOOTSTRAP_OWNER_EMAIL = 'owner@example.test'
    $env:APP_BOOTSTRAP_OWNER_PASSWORD = 'Synthetic!Owner123'
    docker @compose run --rm --no-deps -e APP_BOOTSTRAP_OWNER_EMAIL -e APP_BOOTSTRAP_OWNER_PASSWORD app bootstrap-owner >> .local/mt/auth-initialize.log
    if ($LASTEXITCODE -ne 0) { throw 'Synthetic bootstrap failed' }
} finally { $env:APP_BOOTSTRAP_OWNER_EMAIL = $previousEmail; $env:APP_BOOTSTRAP_OWNER_PASSWORD = $previousPassword }
docker @compose up -d app --wait >> .local/mt/auth-initialize.log
if ($LASTEXITCODE -ne 0) { throw 'Isolated API startup failed' }
Write-Output 'MT Auth E2E API 9104 hazır.'
