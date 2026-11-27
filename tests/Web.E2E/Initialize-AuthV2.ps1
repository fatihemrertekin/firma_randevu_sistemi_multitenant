$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '../..')
$fixture = 'tests/Web.E2E/auth-v2-compose.yaml'
if (!(docker context inspect --format '{{.Endpoints.docker.Host}}').StartsWith('npipe:')) { throw 'Only local Docker Desktop is supported' }
if ((Get-Content $fixture -Raw) -notmatch '^name: firma-randevu-auth-v2-test') { throw 'Fixture scope mismatch' }
New-Item -ItemType Directory -Force .local/auth-v2 | Out-Null
docker compose -f $fixture up -d db --wait *> .local/auth-v2/initialize.log
if ($LASTEXITCODE -ne 0) { throw 'Isolated database startup failed' }
$count = docker compose -f $fixture exec -T db psql -U postgres -d auth_design -At -c "SELECT count(*) FROM information_schema.tables WHERE table_schema='public';"
if ($LASTEXITCODE -ne 0 -or $count.Trim() -ne '0') { throw 'Fixture is not empty; no automatic reset is allowed' }
$previousEnvironment = $env:ASPNETCORE_ENVIRONMENT
try {
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $schema = dotnet tool run dotnet-ef migrations script --idempotent --no-build --project src/Server --startup-project src/Server
    if ($LASTEXITCODE -ne 0) { throw 'Existing migration script generation failed' }
    $schema | docker compose -f $fixture exec -T db psql -U postgres -d auth_design -v ON_ERROR_STOP=1 >> .local/auth-v2/initialize.log
    if ($LASTEXITCODE -ne 0) { throw 'Isolated schema application failed' }
    "CREATE ROLE app_user LOGIN PASSWORD 'Synthetic!App123'; GRANT CONNECT ON DATABASE auth_design TO app_user; GRANT USAGE ON SCHEMA public TO app_user;" | docker compose -f $fixture exec -T db psql -U postgres -d auth_design -v ON_ERROR_STOP=1 >> .local/auth-v2/initialize.log
    if ($LASTEXITCODE -ne 0) { throw 'Fixture role creation failed' }
    Get-Content deploy/app-user-grants.sql -Raw | docker compose -f $fixture exec -T db psql -U postgres -d auth_design -v ON_ERROR_STOP=1 >> .local/auth-v2/initialize.log
    if ($LASTEXITCODE -ne 0) { throw 'Fixture grants failed' }
} finally { $env:ASPNETCORE_ENVIRONMENT = $previousEnvironment }
$previousEmail = $env:APP_BOOTSTRAP_OWNER_EMAIL
$previousPassword = $env:APP_BOOTSTRAP_OWNER_PASSWORD
try {
    $env:APP_BOOTSTRAP_OWNER_EMAIL = 'owner@example.test'
    $env:APP_BOOTSTRAP_OWNER_PASSWORD = 'Synthetic!Owner123'
    docker compose -f $fixture run --rm --no-deps -e APP_BOOTSTRAP_OWNER_EMAIL -e APP_BOOTSTRAP_OWNER_PASSWORD app bootstrap-owner >> .local/auth-v2/initialize.log
    if ($LASTEXITCODE -ne 0) { throw 'Synthetic bootstrap failed' }
} finally { $env:APP_BOOTSTRAP_OWNER_EMAIL = $previousEmail; $env:APP_BOOTSTRAP_OWNER_PASSWORD = $previousPassword }
docker compose -f $fixture up -d app --wait >> .local/auth-v2/initialize.log
if ($LASTEXITCODE -ne 0) { throw 'Isolated API startup failed' }
Write-Output 'Only the isolated auth-v2-test API8104 was initialized. Main8080 was not updated.'
