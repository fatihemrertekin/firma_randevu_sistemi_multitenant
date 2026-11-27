#!/usr/bin/env bash
# CI-only disposable production-template acceptance; never a workstation/VPS target.
set -euo pipefail
set +x
[[ "${GITHUB_ACTIONS:-}" == true && "${RUNNER_OS:-}" == Linux ]]
cd "$(dirname "$0")/../.."
umask 077
export INSTANCE_ID="fr-pilot-ci-${GITHUB_RUN_ID:?}-${GITHUB_RUN_ATTEMPT:?}"
export APP_HOST=pilot.example.test APP_IMAGE=fixture.invalid/app
export APP_IMAGE_SHA256="$(printf 'a%.0s' {1..64})" POSTGRES_IMAGE_SHA256="$(printf 'b%.0s' {1..64})"
export POSTGRES_PASSWORD="$(openssl rand -hex 32)" APP_DB_PASSWORD="$(openssl rand -hex 32)"
fixture="$PWD/.local/$INSTANCE_ID"
mkdir -p "$fixture/tls"
export DB_TLS_DIRECTORY="$fixture/tls" DB_CA_FILE="$fixture/tls/ca.crt"
printf '{"services":{"app":{"image":"firma-randevu-mt:local"},"db":{"image":"postgres:18.6-trixie"}}}\n' > "$fixture/images.json"
dc() { docker compose --project-name "$INSTANCE_ID" --env-file /dev/null -f deploy/compose.production.yaml -f "$fixture/images.json" "$@"; }
cleanup() {
    dc down >/dev/null 2>&1 || true
    docker rm -f "$INSTANCE_ID-proxy" >/dev/null 2>&1 || true
    # External volumes and private fixture files stay for inspection until runner retirement.
}
export TRUSTED_PROXY_IP=192.0.2.2
trap cleanup EXIT
docker volume create "$INSTANCE_ID-db" >/dev/null
docker volume create "$INSTANCE_ID-keys" >/dev/null
docker network create --internal "$INSTANCE_ID-database" >/dev/null
docker network create "$INSTANCE_ID-ingress" >/dev/null
docker run -d --name "$INSTANCE_ID-proxy" --network "$INSTANCE_ID-ingress" \
    --entrypoint /bin/sleep firma-randevu-mt:local infinity >/dev/null
TRUSTED_PROXY_IP="$(docker inspect "$INSTANCE_ID-proxy" --format '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}')"
export TRUSTED_PROXY_IP
openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj /CN=fixture-ca \
    -keyout "$fixture/ca.key" -out "$DB_CA_FILE" >/dev/null 2>&1
openssl req -new -newkey rsa:2048 -nodes -subj /CN=db \
    -keyout "$fixture/tls/server.key" -out "$fixture/server.csr" >/dev/null 2>&1
printf 'subjectAltName=DNS:db\nextendedKeyUsage=serverAuth\n' > "$fixture/server.ext"
openssl x509 -req -days 1 -in "$fixture/server.csr" -CA "$DB_CA_FILE" -CAkey "$fixture/ca.key" \
    -CAcreateserial -extfile "$fixture/server.ext" -out "$fixture/tls/server.crt" >/dev/null 2>&1
cp deploy/production-pg_hba.conf "$fixture/tls/pg_hba.conf"
pg_group="$(docker run --rm --entrypoint id postgres:18.6-trixie -g postgres)"
sudo chown "root:$pg_group" "$fixture/tls/server.key"
sudo chmod 640 "$fixture/tls/server.key"
chmod 755 "$fixture" "$fixture/tls"
chmod 644 "$DB_CA_FILE" "$fixture/tls/server.crt" "$fixture/tls/pg_hba.conf"
dc config --quiet
dc up -d --wait db
dc exec -T db psql -X -q -U postgres -d firma_randevu -v ON_ERROR_STOP=1 < deploy/production-provision.sql
if dc exec -T db psql -X -q -U postgres -d firma_randevu -v ON_ERROR_STOP=1 < deploy/production-provision.sql > "$fixture/repeat.log" 2>&1; then
    echo 'Repeated provisioning must fail'; exit 1
fi
ASPNETCORE_ENVIRONMENT=Development dotnet tool run dotnet-ef migrations script --idempotent --no-build \
    --project src/Server --startup-project src/Server --output "$fixture/migrations.sql" > "$fixture/ef.log"
for attempt in 1 2; do
    dc exec -T -e PGOPTIONS='-c role=migration_owner -c lock_timeout=5s -c statement_timeout=120s' db \
        psql -X -q -U postgres -d firma_randevu -v ON_ERROR_STOP=1 < "$fixture/migrations.sql" > "$fixture/migration-$attempt.log" 2>&1
done
dc exec -T db psql -X -q -U postgres -d firma_randevu -v ON_ERROR_STOP=1 < deploy/app-user-grants.sql
test "$(dc exec -T db /bin/bash -ec 'export PGPASSWORD="$APP_DB_PASSWORD" PGSSLMODE=verify-full PGSSLROOTCERT=/run/db-tls/ca.crt; psql -X -h db -U app_user -d firma_randevu -Atc "SELECT has_schema_privilege(current_user, '\''public'\'', '\''CREATE'\'');"')" = f
if dc exec -T db /bin/bash -ec 'export PGPASSWORD="$APP_DB_PASSWORD" PGSSLMODE=verify-full PGSSLROOTCERT=/run/db-tls/ca.crt; psql -X -h 127.0.0.1 -U app_user -d firma_randevu -Atc "SELECT 1"' > "$fixture/wrong-host.log" 2>&1; then
    echo 'Wrong TLS hostname must fail'; exit 1
fi
export APP_BOOTSTRAP_OWNER_EMAIL=owner@example.test APP_BOOTSTRAP_OWNER_PASSWORD='Synthetic!Owner12345'
dc run --rm --no-deps --label traefik.enable=false -e APP_BOOTSTRAP_OWNER_EMAIL -e APP_BOOTSTRAP_OWNER_PASSWORD app bootstrap-owner
if dc run --rm --no-deps --label traefik.enable=false -e APP_BOOTSTRAP_OWNER_EMAIL -e APP_BOOTSTRAP_OWNER_PASSWORD app bootstrap-owner > "$fixture/owner-repeat.log" 2>&1; then
    echo 'Repeated Owner bootstrap must fail'; exit 1
fi
unset APP_BOOTSTRAP_OWNER_EMAIL APP_BOOTSTRAP_OWNER_PASSWORD
dc up -d --wait app
test "$(docker network inspect "$INSTANCE_ID-database" --format '{{.Internal}}')" = true
test "$(docker inspect "$(dc ps -q db)" --format '{{len .NetworkSettings.Networks}}')" = 1
# The helper is the configured single proxy IP; no host port or real DNS/TLS deployment.
docker exec "$INSTANCE_ID-proxy" /bin/bash -ec \
    'exec 3<>/dev/tcp/app/8080; printf "GET /health/ready HTTP/1.1\r\nHost: pilot.example.test\r\nX-Forwarded-For: 198.51.100.7\r\nX-Forwarded-Proto: https\r\nConnection: close\r\n\r\n" >&3; head -n 1 <&3 | grep -q " 200 "'
dc restart db app
dc up -d --wait app
echo 'Production template: provisioning, two migrations, TLS/role denial, Owner repeat rejection, readiness and restart passed.'
