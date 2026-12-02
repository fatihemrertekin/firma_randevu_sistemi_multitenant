#Requires -Version 7.4
param(
    [Parameter(Mandatory)][guid]$TenantId,
    [Parameter(Mandatory)][string]$Database,
    [Parameter(Mandatory)][int]$AppPort,
    [Parameter(Mandatory)][string]$Slug
)

$ErrorActionPreference = 'Stop'
throw 'Eski MT08A restore kabul sürücüsü için doğrulanmış geçici kaynak bağdaştırıcısı gerekli.'

. (Join-Path $PSScriptRoot '../../../deploy/LocalCompose.ps1')
$tool = Join-Path $MtRoot 'deploy/Invoke-Mt08aBackup.ps1'
$root = Join-Path $MtRoot '.local/mt/mt08a'
$compose = Get-MtComposeArgs Local
$backup = [guid]::NewGuid()
$key = [guid]::NewGuid()
$otherKey = [guid]::NewGuid()
$package = Join-Path $root "packages/$($backup.ToString('N')).frbk"
$report = Join-Path $root "reports/$($backup.ToString('N')).json"

function Expect-Rejection([scriptblock]$Operation, [string]$Label) {
    $before = @(docker --context desktop-linux ps -aq --filter label=tr.firmarandevu.mt08a-run)
    if ($LASTEXITCODE) { throw 'Restore envanteri okunamadı.' }
    $rejected = $false
    try { $null = & $Operation 2>$null } catch { $rejected = $true }
    if (!$rejected) { throw "MT08A beklenen ret olmadı ($Label)." }
    $after = @(docker --context desktop-linux ps -aq --filter label=tr.firmarandevu.mt08a-run)
    if ($LASTEXITCODE -or ($before -join ',') -cne ($after -join ',')) { throw "Ret işleminde kaynak kaldı ($Label)." }
}

function Invoke-TenantSql([string]$Sql) {
    $result = $Sql | docker @compose exec -T db psql -X -qAt -U postgres -d $Database -v ON_ERROR_STOP=1 2>$null
    if ($LASTEXITCODE) { throw 'MT08A sentetik DB SQL adımı durdu.' }
    $result
}

if ($Database -cne "firma_randevu_mt_tenant_$($TenantId.ToString('N'))" -or $Slug -notmatch '^mt07-test-[a-f0-9]{32}$') {
    throw 'MT08A yalnız MT07 kabul koşusunun oluşturduğu sentetik tenant ile yazma testi yapabilir.'
}
if ((Invoke-TenantSql "SELECT count(*) FROM pg_db_role_setting WHERE setdatabase=(SELECT oid FROM pg_database WHERE datname=current_database()) AND setrole=0 AND 'app.tenant_id=$TenantId'=ANY(setconfig);") -cne '1') {
    throw 'Sentetik tenant marker uyuşmuyor.'
}
$seed = Get-Content -LiteralPath (Join-Path $MtRoot 'deploy/mt04a-performance-seed.sql') -Raw
$null = Invoke-TenantSql ($seed.Replace('generate_series(0,2999)', 'generate_series(0,4)'))
if ((Invoke-TenantSql 'SELECT (SELECT count(*) FROM "Appointments"), (SELECT count(*) FROM "StaffMembers");') -cne '5|5') {
    throw 'Temsili randevu ve personel verisi eksik.'
}

try {
    $null = & $tool -Action NewKey -KeyId $key
    $null = & $tool -Action NewKey -KeyId $otherKey
    $plan = & $tool -Action Plan -TenantId $TenantId | ConvertFrom-Json
    if ($plan.result -cne 'validated') { throw 'Yedekleme planı doğrulanamadı.' }
    $backedUp = & $tool -Action Backup -TenantId $TenantId -KeyId $key -BackupId $backup | ConvertFrom-Json
    $verified = & $tool -Action Verify -TenantId $TenantId -KeyId $key -BackupId $backup | ConvertFrom-Json
    if ($verified.result -cne 'integrity-verified') { throw 'Yedek bütünlüğü doğrulanamadı.' }

    $null = Invoke-TenantSql "ALTER DATABASE $Database SET app.tenant_id='$([guid]::NewGuid())';"
    try {
        Expect-Rejection { & $tool -Action Plan -TenantId $TenantId } 'yanlış kalıcı DB marker'
    } finally {
        $null = Invoke-TenantSql "ALTER DATABASE $Database SET app.tenant_id='$TenantId';"
    }
    $owner = "mt07_owner_$($TenantId.ToString('N'))"
    $runtime = "mt07_runtime_$($TenantId.ToString('N'))"
    $null = Invoke-TenantSql "SET ROLE $owner; REVOKE CONNECT ON DATABASE $Database FROM $runtime;"
    try {
        Expect-Rejection { & $tool -Action Plan -TenantId $TenantId } 'eksik rol ACL'
    } finally {
        $null = Invoke-TenantSql "SET ROLE $owner; GRANT CONNECT ON DATABASE $Database TO $runtime;"
    }

    Expect-Rejection { & $tool -Action Restore -TenantId $TenantId -KeyId $otherKey -BackupId $backup } 'yanlış AES anahtarı'
    Expect-Rejection { & $tool -Action Restore -TenantId ([guid]::NewGuid()) -KeyId $key -BackupId $backup } 'yanlış tenant'
    $bytes = [IO.File]::ReadAllBytes($package)
    try {
        $bytes[-1] = $bytes[-1] -bxor 1
        [IO.File]::WriteAllBytes($package, $bytes)
        Expect-Rejection { & $tool -Action Restore -TenantId $TenantId -KeyId $key -BackupId $backup } 'değiştirilmiş AES paketi'
    } finally {
        $bytes[-1] = $bytes[-1] -bxor 1
        [IO.File]::WriteAllBytes($package, $bytes)
    }
    Expect-Rejection { & $tool -Action Restore -TenantId $TenantId -KeyId $key -BackupId ([guid]::NewGuid()) } 'eksik paket'
    & python -B (Join-Path $MtRoot 'tests/Deployment/test_mt08a_backup.py') --interrupt-local $TenantId $backup $key
    if ($LASTEXITCODE) { throw 'Kesilen pg_restore rollback ve temizlik doğrulaması başarısız.' }
    $restore = & $tool -Action Restore -TenantId $TenantId -KeyId $key -BackupId $backup | ConvertFrom-Json
    if ($restore.result -cne 'verified-quarantined-removed') { throw 'İzole restore doğrulanamadı.' }
    $restoredReport = & $tool -Action Report -BackupId $backup | ConvertFrom-Json
    if ($restoredReport.run -cne $restore.run) { throw 'Restore raporu kimliği uyuşmuyor.' }

    # The existing app must still reach the original tenant after the same-named isolated DB was restored.
    $original = Invoke-WebRequest -NoProxy -Uri "http://127.0.0.1:$AppPort/isletme/$Slug/api/auth/csrf" -Headers @{ Host = "panel.firma.test:$AppPort" } -SkipHttpErrorCheck -MaximumRedirection 0
    if ($original.StatusCode -ne 200 -or !$original.Headers['Set-Cookie']) { throw 'Orijinal sentetik tenant rotası kayboldu.' }
    [pscustomobject]@{ Backup=$backedUp; Restore=$restore; NegativeCases=7; InterruptedRollback=$true; SourceRoute=200 } | ConvertTo-Json -Depth 8
} finally {
    foreach ($file in @($package,$report,(Join-Path $root "keys/$($key.ToString('N')).key"),
                         (Join-Path $root "keys/$($otherKey.ToString('N')).key"))) {
        $item = Get-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue
        if ($item -and !$item.PSIsContainer -and !($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $item.FullName
        }
    }
}
