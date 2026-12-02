#Requires -Version 7.4
[CmdletBinding()]
param([switch]$CleanStart, [switch]$Interruptions, [switch]$BackupRestore, [switch]$Migration, [switch]$HttpMaintenance)

$ErrorActionPreference = 'Stop'
throw 'Eski MT07/MT08 kabul sürücüsü kalıcı Compose hedefini kullanıyor. Geçici fixture uyarlanana kadar bu giriş kapalıdır. MT06 ürün kabulü için Invoke-Mt05aAcceptance.ps1 -Scenario Integrated kullanın.'

# Historical acceptance implementation kept for the future disposable target adapter.
. (Join-Path $PSScriptRoot '../../deploy/LocalCompose.ps1')
$compose = Get-MtComposeArgs Local
Assert-MtLocalDatabase $compose
$platform = 'firma_randevu_mt_platform'
$server = [guid]'3d010824-71b6-4d35-9258-eb166eca4e2a'
$operation = [guid]::NewGuid()
$slug = "mt07-test-$($operation.ToString('N'))"
$run = Join-Path $MtRoot ".local/mt/mt07/operations/$($operation.ToString('D')).json"
$tool = Join-Path $MtRoot 'deploy/Initialize-Mt07Tenant.ps1'
$password = 'Aa!7' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
$safePassword = ConvertTo-SecureString $password -AsPlainText -Force
$email = "owner-$($operation.ToString('N'))@example.test"
$tenant = $null
$previousPlacement = $null
$changedPlacement = $null
$active = $null
$sideFixtures = @()
if (@($CleanStart,$Interruptions,$BackupRestore,$Migration,$HttpMaintenance).Where({ $_ }).Count -gt 1) { throw 'Tek MT07 kabul modu seçin.' }
if ($BackupRestore) { $CleanStart = $true }

function Read-Sql([string]$Database, [string]$Command, [string]$Role = 'postgres') {
    $out = $Command | docker @compose exec -T db psql -X -qAt -v ON_ERROR_STOP=1 -U $Role -d $Database 2>$null
    if ($LASTEXITCODE) { throw 'MT07 kabulü SQL adımı durdu.' }
    $out
}
function Assert-Equals($Actual, $Expected, [string]$Label) {
    if ($Actual -cne $Expected) { throw "MT07 kabulü başarısız ($Label, beklenen $Expected, gözlenen $Actual)." }
}
function Invoke-Panel([string]$TenantSlug, [string]$Path, $Session, $Body, [string]$Csrf, [switch]$Product) {
    $headers = @{ Host="panel.firma.test:$port" }
    if ($Csrf) { $headers['X-CSRF-TOKEN'] = $Csrf }
    $apiPath = if ($Product) { $Path } else { "auth/$Path" }
    $request = @{ Uri="http://127.0.0.1:$port/isletme/$TenantSlug/api/$apiPath"; Headers=$headers; WebSession=$Session
        NoProxy=$true; SkipHttpErrorCheck=$true; TimeoutSec=12; MaximumRedirection=0 }
    if ($null -ne $Body) {
        $request['Method']='POST'
        $request['Body']=$Body | ConvertTo-Json -Compress
        $request['ContentType']='application/json'
    }
    Invoke-WebRequest @request
}
function Read-Csrf([string]$TenantSlug, $Session) {
    $response = Invoke-Panel $TenantSlug 'csrf' $Session
    Assert-Equals ([int]$response.StatusCode) 200 'CSRF rota'
    ($response.Content | ConvertFrom-Json).token
}
function Get-AuthenticatorCode([string]$Secret) {
    $alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'
    $bytes = [Collections.Generic.List[byte]]::new()
    $bits = 0
    $value = 0
    foreach ($character in $Secret.TrimEnd('=').ToUpperInvariant().ToCharArray()) {
        $digit = $alphabet.IndexOf($character)
        if ($digit -lt 0) { throw 'MT07 sentetik MFA anahtarı geçersiz.' }
        $value = ($value -shl 5) -bor $digit
        $bits += 5
        if ($bits -ge 8) {
            $bits -= 8
            $bytes.Add([byte](($value -shr $bits) -band 255))
        }
    }
    $time = [Net.IPAddress]::HostToNetworkOrder([long][Math]::Floor([DateTimeOffset]::UtcNow.ToUnixTimeSeconds()/30))
    $digest = [Security.Cryptography.HMACSHA1]::HashData($bytes.ToArray(), [BitConverter]::GetBytes($time))
    $offset = $digest[-1] -band 15
    $value = (([int]$digest[$offset] -band 127) -shl 24) -bor
        ([int]$digest[$offset+1] -shl 16) -bor ([int]$digest[$offset+2] -shl 8) -bor [int]$digest[$offset+3]
    ($value % 1000000).ToString('D6')
}
function Read-Placement {
    Read-Sql $platform "SELECT `"EnabledForProvisioning`",`"Version`",extract(epoch FROM `"UpdatedAt`") FROM control.`"Servers`" WHERE `"Id`"='$server' AND `"PostgresEndpointReference`"='mt-local';"
}
function Read-AcceptedTenantFingerprint([string]$Key) {
    if ($Key -cnotin @('a','b')) { throw 'Fixture anahtarı geçersiz.' }
    Read-Sql "firma_randevu_mt_tenant_$Key" @'
SELECT (SELECT count(*) FROM "__EFMigrationsHistory"),
 (SELECT md5(COALESCE(string_agg(row_to_json(u)::text,',' ORDER BY u."Id"),'')) FROM "AspNetUsers" u),
 (SELECT md5(row_to_json(p)::text) FROM "BusinessProfiles" p WHERE p."Id"=1),
 (SELECT count(*) FROM "Appointments");
'@
}

function New-Mt07Arguments([guid]$Id, [string]$Name, [string]$Email, [securestring]$Password) {
    @{OperationId=$Id;ServerId=$server;Slug=$Name;DisplayName="MT07 sentetik salon $($Id.ToString('N'))"
      OwnerEmail=$Email;ApplicationPort=$port;OwnerPassword=$Password}
}

function Complete-OwnerMfa($Session, [string]$TenantSlug, [string]$Email, [string]$Password) {
    Assert-Equals ([int](Invoke-Panel $TenantSlug 'login' $Session @{email=$Email;password=$Password} (Read-Csrf $TenantSlug $Session)).StatusCode) 204 'ilk Owner girişi'
    $beforeMfa = Invoke-Panel $TenantSlug 'me' $Session
    if (($beforeMfa.Content | ConvertFrom-Json).ownerAccess) { throw 'MFA öncesi Owner yetkisi açıldı.' }
    $setup = Invoke-Panel $TenantSlug 'mfa/setup' $Session @{password=$Password} (Read-Csrf $TenantSlug $Session)
    Assert-Equals ([int]$setup.StatusCode) 200 'MFA setup'
    $secret = ($setup.Content | ConvertFrom-Json).key
    Assert-Equals ([int](Invoke-Panel $TenantSlug 'mfa/enable' $Session @{password=$Password;code=(Get-AuthenticatorCode $secret)} (Read-Csrf $TenantSlug $Session)).StatusCode) 200 'MFA enable'
    Assert-Equals ([int](Invoke-Panel $TenantSlug 'login' $Session @{email=$Email;password=$Password} (Read-Csrf $TenantSlug $Session)).StatusCode) 202 'MFA challenge'
    Assert-Equals ([int](Invoke-Panel $TenantSlug 'mfa/login' $Session @{code=(Get-AuthenticatorCode $secret)} (Read-Csrf $TenantSlug $Session)).StatusCode) 204 'MFA tamamlandı'
    Assert-Equals (($((Invoke-Panel $TenantSlug 'me' $Session).Content) | ConvertFrom-Json).ownerAccess) $true 'MFA Owner yetkisi'
}

function Get-OwnerFingerprint([guid]$Id) {
    Read-Sql "firma_randevu_mt_tenant_$($Id.ToString('N'))" @'
SELECT count(*),md5(COALESCE(string_agg(row_to_json(u)::text,',' ORDER BY u."Id"),'')),
 (SELECT md5(COALESCE(string_agg(row_to_json(r)::text,',' ORDER BY r."UserId",r."RoleId"),'')) FROM "AspNetUserRoles" r),
 has_table_privilege((SELECT 'mt07_runtime_'||replace(split_part(item,'=',2),'-','')
    FROM pg_db_role_setting s,unnest(s.setconfig) item
    WHERE s.setdatabase=(SELECT oid FROM pg_database WHERE datname=current_database()) AND s.setrole=0
      AND item LIKE 'app.tenant_id=%'),'"AspNetUsers"','SELECT')
FROM "AspNetUsers" u;
'@
}

function Assert-LiveSideFixtures {
    foreach ($fixture in $sideFixtures) {
        $account = Invoke-Panel $fixture.Slug 'me' $fixture.Session
        Assert-Equals ([int]$account.StatusCode) 200 'açık A/B hesabı'
        $details = $account.Content | ConvertFrom-Json
        Assert-Equals $details.email $fixture.Email 'A/B mevcut hesap'
        Assert-Equals $details.ownerAccess $true 'A/B mevcut MFA yetkisi'
        Assert-Equals ([int](Invoke-Panel $fixture.Slug 'mfa/recovery-codes' $fixture.Session).StatusCode) 200 'A/B izinli MFA okuması'
        $cookieHashes = @(Get-SessionHashes $fixture.Session)
        if (Compare-Object $fixture.CookieHashes $cookieHashes -SyncWindow 0) { throw 'A/B cookie değeri değişti.' }
        Assert-Equals (Get-OwnerFingerprint $fixture.Tenant) $fixture.Fingerprint 'A/B SecurityStamp ve izinler'
        $keyHashes = @(Get-RunKeyHashes $fixture.Tenant)
        if (Compare-Object $fixture.KeyHashes $keyHashes -SyncWindow 0) { throw 'A/B key ring değişti.' }
    }
}

function Get-SessionHashes($Session) {
    $Session.Cookies.GetAllCookies() | Where-Object Name -Like 'FirmaRandevu.MT04B.*' | Sort-Object Name |
        ForEach-Object { $_.Name + ':' + [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($_.Value))) }
}

function Get-RunKeyHashes([guid]$Id) {
    Get-ChildItem -File -LiteralPath (Join-Path $MtRoot ".local/mt/mt04b/keys/tenants/$($Id.ToString('N'))") |
        Sort-Object Name | ForEach-Object { $_.Name + ':' + (Get-FileHash -LiteralPath $_.FullName).Hash }
}

function Read-FixtureState([guid]$Id) {
    Read-Sql $platform @"
SELECT i."Status",i."RoutingRevision",count(a."Id") FILTER (WHERE a."Outcome"='Verified')
FROM control."Installations" i LEFT JOIN control."OperationAuditLogs" a ON a."InstallationId"=i."Id" AND a."CorrelationId"='$operation'
WHERE i."Id"='$Id' AND i."Code"='$slug' GROUP BY i."Id";
"@
}

function Find-CheckpointBackend([string]$Database,[string]$Role) {
    Read-Sql $platform @"
SELECT pid FROM pg_stat_activity
WHERE application_name='$slug' AND datname='$Database' AND usename='$Role'
 AND state='active' AND wait_event='PgSleep' AND query='SELECT pg_sleep(30);';
"@
}

function Stop-CheckpointBackend([string]$Database,[string]$Role) {
    Read-Sql $platform @"
SELECT pg_terminate_backend(pid,1000) FROM pg_stat_activity
WHERE application_name='$slug' AND datname='$Database' AND usename='$Role'
 AND state='active' AND wait_event='PgSleep' AND query='SELECT pg_sleep(30);';
"@
}

function Start-InterruptedProvision([string]$Checkpoint) {
    $childStart = [Diagnostics.ProcessStartInfo]::new((Join-Path $PSHOME 'pwsh.exe'))
    $childStart.UseShellExecute = $false
    $childStart.CreateNoWindow = $true
    $childStart.RedirectStandardInput = $true
    $childStart.RedirectStandardOutput = $true
    $childStart.RedirectStandardError = $true
    $childStart.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
    $childStart.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
    $childStart.StandardErrorEncoding = [Text.UTF8Encoding]::new($false)
    $childStart.WorkingDirectory = $MtRoot
    foreach ($argument in @('-NoProfile','-NonInteractive','-File',(Join-Path $PSScriptRoot 'Support/Invoke-Mt07InterruptedProvision.ps1'),
        '-Checkpoint',$Checkpoint,'-OperationId',$operation.ToString('D'),'-Port',$port.ToString())) {
        $childStart.ArgumentList.Add($argument)
    }
    $child = [Diagnostics.Process]::Start($childStart)
    $child.StandardInput.WriteLine($password)
    $child.StandardInput.Close()
    $child
}

function Assert-NoSuccessfulProvision($Child, $Output) {
    if (!$Child.WaitForExit(12000)) { throw 'Kesilen CLI sonlanmadı.' }
    if (!$Child.ExitCode -or $Output.GetAwaiter().GetResult() -match '"Status"\s*:\s*"Active"') {
        throw 'Kesilen CLI başarılı sonuç üretti.'
    }
}

function Wait-Checkpoint([string]$Checkpoint,$Child) {
    $deadline = [DateTime]::UtcNow.AddSeconds(28)
    while ([DateTime]::UtcNow -lt $deadline -and !$Child.HasExited) {
        if (Test-Path -LiteralPath $run) {
            $intent = Get-Content -LiteralPath $run -Raw | ConvertFrom-Json
            $id = [guid]$intent.TenantId
            if ($intent.OperationId -cne $operation.ToString('D') -or $intent.Slug -cne $slug -or $id -eq [guid]::Empty) {
                throw 'Beklenen kesinti işlemi uyuşmuyor.'
            }
            $suffix = $id.ToString('N')
            if ($Checkpoint -ceq 'ActivationAfterCommit') {
                $signal = [IO.Path]::ChangeExtension($run,'activation-checkpoint')
                if ((Test-Path -LiteralPath $signal) -and (Read-FixtureState $id) -cmatch '^Active\|[1-9][0-9]*\|0$') { return $id }
            } else {
                $database = if ($Checkpoint -ceq 'Migration') { "firma_randevu_mt_tenant_$suffix" } else { $platform }
                $role = if ($Checkpoint -ceq 'Migration') { "mt07_migrator_$suffix" } else { 'operator_control_migrator' }
                if ((Find-CheckpointBackend $database $role) -cmatch '^[0-9]+$') { return $id }
            }
        }
        Start-Sleep -Milliseconds 250
    }
    throw "Gerçek PostgreSQL kesinti noktası görülmedi ($Checkpoint)."
}

function Invoke-ProvisioningInterruptions($parameters) {
    $measurements = [ordered]@{}
    foreach ($checkpoint in @('Migration','ActivationBeforeCommit','ActivationAfterCommit')) {
        $child = Start-InterruptedProvision $checkpoint
        $id = $null
        try {
            $stdout = $child.StandardOutput.ReadToEndAsync()
            $stderr = $child.StandardError.ReadToEndAsync()
            try { $id = Wait-Checkpoint $checkpoint $child } catch {
                if ($child.HasExited) {
                    $diagnostics = $stderr.GetAwaiter().GetResult()
                    $safe = [regex]::Matches($diagnostics,'MT07 fixture: [a-z ]+|MT07 kurulumu durdu \([^\r\n)]*\)|MT07 [^\r\n]* doğrulanamadı\.')
                    foreach ($line in $safe) { Write-Host $line.Value }
                    if (!(Test-Path -LiteralPath $run)) {
                        Write-Host 'Kesinti CLI işlem manifesti oluşmadı.'
                        $reason = ($diagnostics -replace '\x1b\[[\d;]*m','') -split '\r?\n' |
                            Where-Object { $_ -match 'Exception|MT07|doğrulana|match|script|process' -and $_ -notmatch 'Password|parola|secret|credential' } |
                            Select-Object -First 5
                        foreach ($line in $reason) { Write-Host $line.Replace($password,'[gizli]') }
                    }
                    Write-Host "Kesinti CLI çıkış kodu: $($child.ExitCode)"
                }
                throw
            }
            $suffix = $id.ToString('N')
            $db = "firma_randevu_mt_tenant_$suffix"
            $migrator = "mt07_migrator_$suffix"
            $resourceIds = Read-Sql $db @"
SELECT d.oid,string_agg(r.oid::text,',' ORDER BY r.rolname) FROM pg_database d CROSS JOIN pg_roles r
WHERE d.datname='$db' AND r.rolname IN ('mt07_owner_$suffix','$migrator','mt07_runtime_$suffix') GROUP BY d.oid;
"@
            if ($resourceIds -cnotmatch '^\d+\|\d+,\d+,\d+$') { throw 'DB ve rol OID kanıtı eksik.' }
            if ($firstResourceIds -and $resourceIds -cne $firstResourceIds) { throw 'Güvenli devam DB veya rollerin kimliğini değiştirdi.' }
            $firstResourceIds = $resourceIds
            Assert-LiveSideFixtures
            if ($checkpoint -ceq 'Migration') {
                $history = Read-Sql $db 'SELECT count(*) FROM public."__EFMigrationsHistory";'
                if ($history -cnotmatch '^[1-9][0-9]?$' -or [int]$history -ge 43) { throw 'Migration gerçekten yarıda değil.' }
                Assert-Equals ([int](Invoke-Panel $slug 'me' $new).StatusCode) 404 'yarım migration kimlik rotası'
                Assert-Equals ([int](Invoke-Panel $slug 'appointments' $new -Product).StatusCode) 404 'yarım migration ürün rotası'
                Assert-Equals (Read-Sql $db 'SELECT count(*) FROM public."AspNetUsers";') '0' 'yarım migration Owner sayısı'
                $child.Kill()
                Assert-Equals (Stop-CheckpointBackend $db $migrator) 't' 'yalnız gerçek migration oturumu kesildi'
                Assert-NoSuccessfulProvision $child $stdout
                Assert-Equals (Read-Sql $db 'SELECT count(*) FROM public."__EFMigrationsHistory";') $history 'yarım transaction geri alındı'
                if ((Read-FixtureState $id) -cnotmatch '^Provisioning\|[1-9][0-9]*\|0$') { throw 'Kesilen migration yönlendirmeye kapalı Provisioning durumunda kalmadı.' }
                $measurements['CommittedMigrationsAtInterruption'] = [int]$history
            } elseif ($checkpoint -ceq 'ActivationBeforeCommit') {
                if ((Read-FixtureState $id) -cnotmatch '^Provisioning\|[1-9][0-9]*\|0$') { throw 'Aktivasyon commit öncesi görünür oldu.' }
                Assert-Equals ([int](Invoke-Panel $slug 'me' $new).StatusCode) 404 'commit edilmemiş aktivasyon'
                Assert-Equals (Stop-CheckpointBackend $platform 'operator_control_migrator') 't' 'yalnız aktivasyon bağlantısı kesildi'
                Assert-NoSuccessfulProvision $child $stdout
                if ((Read-FixtureState $id) -cnotmatch '^Failed\|[1-9][0-9]*\|0$') { throw 'Commit öncesi kesinti Failed olarak kaydedilmedi.' }
                $measurements['BeforeCommitHttp'] = [int](Invoke-Panel $slug 'me' $new).StatusCode
                Assert-Equals $measurements['BeforeCommitHttp'] 404 'rollback rotası'
                $ownerBeforeRetry = Get-OwnerFingerprint $id
                if ($ownerBeforeRetry -cnotmatch '^1\|') { throw 'Tek hazırlanmış Owner bulunamadı.' }
            } else {
                $child.Kill($true)
                Assert-NoSuccessfulProvision $child $stdout
                if ($stderr.GetAwaiter().GetResult() -notmatch 'MT07 fixture: activation committed') { throw 'Commit sonrası yanıt sınırı görülmedi.' }
                if ((Read-FixtureState $id) -cnotmatch '^Active\|[1-9][0-9]*\|0$') { throw 'Belirsiz Active ve Verified durumu ölçülemedi.' }
                Assert-Equals (Get-OwnerFingerprint $id) $ownerBeforeRetry 'kesintiler arasında aynı Owner ve parola hash'
                $measurements['UnverifiedCsrfHttp'] = [int](Invoke-Panel $slug 'csrf' $new).StatusCode
                $measurements['UnverifiedAnonymousMeHttp'] = [int](Invoke-Panel $slug 'me' $new).StatusCode
                Assert-Equals $measurements['UnverifiedCsrfHttp'] 200 'hazır ancak Verified kaydı bulunmayan aktif rota'
                Assert-Equals $measurements['UnverifiedAnonymousMeHttp'] 401 'Verified bekleyen anonim hesap'
                $beforeVerified = [Microsoft.PowerShell.Commands.WebRequestSession]::new()
                $login = Invoke-Panel $slug 'login' $beforeVerified @{email=$email;password=$password} (Read-Csrf $slug $beforeVerified)
                $measurements['UnverifiedLoginHttp'] = [int]$login.StatusCode
                Assert-Equals $measurements['UnverifiedLoginHttp'] 204 'tam hazırlanmış Owner giriş yüzeyi'
                Assert-Equals (($((Invoke-Panel $slug 'me' $beforeVerified).Content) | ConvertFrom-Json).ownerAccess) $false 'MFA tamamlanmadan Owner yetkisi'
                Assert-Equals ([int](Invoke-Panel $slug 'appointments' $beforeVerified -Product).StatusCode) 404 'Verified bekleyen ürün rotası'
            }
            $marker = Read-Sql $db "SELECT s.setconfig @> ARRAY['app.tenant_id=$id','app.mt07_operation_id=$operation'] FROM pg_db_role_setting s WHERE s.setdatabase=(SELECT oid FROM pg_database WHERE datname=current_database()) AND s.setrole=0;"
            Assert-Equals $marker 't' 'kalıcı tenant ve operation marker'
            Assert-Equals (Read-Sql $db "SELECT count(*) FROM pg_roles WHERE rolname IN ('mt07_owner_$suffix','mt07_migrator_$suffix','mt07_runtime_$suffix') AND shobj_description(oid,'pg_authid')='mt07:$operation';") '3' 'aynı roller'
        } finally {
            if (!$child.HasExited) { $child.Kill($true); $child.WaitForExit() }
            if (!$id -and (Test-Path -LiteralPath $run)) {
                $intent = Get-Content -LiteralPath $run -Raw | ConvertFrom-Json
                if ($intent.OperationId -ceq $operation.ToString('D') -and $intent.Slug -ceq $slug) {
                    $id = [guid]$intent.TenantId
                }
            }
            if ($id -and $id -ne [guid]::Empty -and $checkpoint -ceq 'Migration') {
                $fixtureSuffix = $id.ToString('N')
                $null = Stop-CheckpointBackend "firma_randevu_mt_tenant_$fixtureSuffix" "mt07_migrator_$fixtureSuffix"
            }
            if ($id -and $checkpoint -ceq 'ActivationBeforeCommit') { $null = Stop-CheckpointBackend $platform 'operator_control_migrator' }
            $child.Dispose()
        }
        Write-Host "MT07 kesinti kanıtı kaydedildi: $checkpoint"
    }

    $published = Join-Path $MtRoot ".local/mt/mt07/credentials/$suffix.json"
    $aside = "$published.checkpoint"
    [IO.File]::Move($published,$aside)
    try {
        $foreignFile = Join-Path $MtRoot ".local/mt/mt07/credentials/$($sideFixtures[0].Tenant.ToString('N')).json"
        [IO.File]::WriteAllBytes($published,[IO.File]::ReadAllBytes($foreignFile))
        Assert-Equals ([int](Invoke-Panel $slug 'csrf' $new).StatusCode) 503 'yayınlanan credential A tenantına ait'
        $rejected = $false
        try { $null = & $tool @parameters } catch { $rejected = $true }
        if (!$rejected -or (Read-FixtureState $id) -cnotmatch '^Failed\|[1-9][0-9]*\|0$') {
            throw 'Son HTTP kontrolü başarısızken telafi kaydı yok.'
        }
        Assert-Equals ([int](Invoke-Panel $slug 'me' $new).StatusCode) 404 'telafi sonrası rota'
        Assert-Equals (Get-OwnerFingerprint $id) $ownerBeforeRetry 'telafi sonrası Owner ve parola hash'
    } finally { [IO.File]::Move($aside,$published,$true) }
    $resumed = & $tool @parameters | ConvertFrom-Json
    $measurements['ResumedMs'] = $resumed.ElapsedMs
    Assert-Equals $resumed.TenantId $id.ToString('D') 'aynı OperationId ve TenantId'
    $expectedHistory = @(Get-ChildItem -File -LiteralPath (Join-Path $MtRoot 'src/Server/Infrastructure/Migrations') |
        Where-Object Name -CMatch '^[0-9]{14}_[A-Za-z0-9_]+\.cs$' | Sort-Object Name | ForEach-Object BaseName)
    $actualHistory = @(Read-Sql $db 'SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C";')
    if ($expectedHistory.Count -ne 43 -or (($actualHistory -join ',') -cne ($expectedHistory -join ','))) {
        throw 'Tam migration zinciri ve sırası uyuşmuyor.'
    }
    if ((Read-FixtureState $id) -cnotmatch '^Active\|[1-9][0-9]*\|1$') { throw 'Doğrulanmış aktivasyon kaydı eksik.' }
    Assert-Equals (Get-OwnerFingerprint $id) $ownerBeforeRetry 'güvenli devam sonrası aynı Owner'
    $retryParameters = $parameters.Clone()
    $retryParameters['OwnerPassword'] = ConvertTo-SecureString ('Aa!7' + [guid]::NewGuid().ToString('N')) -AsPlainText -Force
    $retry = & $tool @retryParameters | ConvertFrom-Json
    $measurements['RetryMs'] = $retry.ElapsedMs
    Assert-Equals $retry.TenantId $id.ToString('D') 'tekrar tenant kimliği'
    Assert-Equals (Get-OwnerFingerprint $id) $ownerBeforeRetry 'farklı parola ile tekrar güncelleme yapmadı'
    Complete-OwnerMfa $new $slug $email $password
    foreach ($side in $sideFixtures) {
        Assert-Equals ([int](Invoke-Panel $side.Slug 'me' $new).StatusCode) 401 'C oturumu A/B rotasında'
        Assert-Equals ([int](Invoke-Panel $slug 'me' $side.Session).StatusCode) 401 'A/B oturumu C rotasında'
    }
    Assert-LiveSideFixtures
    $measurements
}

function Clear-RunFixture([guid]$operation,[string]$slug) {
    $run = Join-Path $MtRoot ".local/mt/mt07/operations/$($operation.ToString('D')).json"
    if (!(Test-Path -LiteralPath $run)) { return }
    if ((Get-Item -LiteralPath $run).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Koşu manifesti yönlendiriliyor.' }
    $intent = Get-Content -LiteralPath $run -Raw | ConvertFrom-Json
    if ($intent.OperationId -cne $operation.ToString('D') -or $intent.Slug -cne $slug) { throw 'Temizlik manifesti uyuşmuyor.' }
    $tenant = [guid]$intent.TenantId
    if ($tenant -and $tenant -ne [guid]::Empty) {
        $suffix = $tenant.ToString('N')
        $db = "firma_randevu_mt_tenant_$suffix"
        $roleNames = "'mt07_owner_$suffix','mt07_migrator_$suffix','mt07_runtime_$suffix'"
        $ownership = Read-Sql $platform @"
SELECT (SELECT count(*) FROM control."Installations" WHERE "Id"='$tenant'
  AND "Code"='$slug' AND "DatabaseName"='$db' AND "RuntimeSecretReference"='mt07-$suffix'),
 (SELECT count(*) FROM control."OperationAuditLogs" WHERE "InstallationId"='$tenant' AND "CorrelationId"='$operation'),
 (SELECT count(*) FROM pg_database d WHERE datname='$db' AND pg_get_userbyid(datdba)='mt07_owner_$suffix'
   AND EXISTS (SELECT FROM pg_db_role_setting s WHERE s.setdatabase=d.oid AND s.setrole=0
     AND 'app.tenant_id=$tenant'=ANY(s.setconfig) AND 'app.mt07_operation_id=$operation'=ANY(s.setconfig))),
 (SELECT count(*) FROM pg_roles WHERE rolname IN ($roleNames) AND shobj_description(oid,'pg_authid')='mt07:$operation');
"@
        if ($ownership -match '^1\|[1-9][0-9]*\|1\|3$') {
            $null = Read-Sql $platform @"
BEGIN;
DELETE FROM control."OperationAuditLogs" WHERE "InstallationId"='$tenant' AND "CorrelationId"='$operation';
DELETE FROM control."Installations" WHERE "Id"='$tenant' AND "Code"='$slug' AND "DatabaseName"='$db';
COMMIT;
DROP DATABASE $db;
DROP ROLE mt07_migrator_$suffix, mt07_runtime_$suffix, mt07_owner_$suffix;
"@
        } elseif ($ownership -cne '0|0|0|0') { throw 'Temizlik sahipliği kanıtlanamadı; koşu kaydı inceleme için korundu.' }
        foreach ($path in @($run,[IO.Path]::ChangeExtension($run,'activation-checkpoint'),(Join-Path $MtRoot ".local/mt/mt07/pending/$suffix.json"),
                (Join-Path $MtRoot ".local/mt/mt07/credentials/$suffix.json"))) {
            if (!(Test-Path -LiteralPath $path)) { continue }
            $item = Get-Item -LiteralPath $path -Force
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Koşu dosyası yönlendiriliyor.' }
            Remove-Item -LiteralPath $item.FullName
        }
        $keyRoot = [IO.Path]::GetFullPath((Join-Path $MtRoot '.local/mt/mt04b/keys/tenants'))
        $keyDir = Get-Item -LiteralPath (Join-Path $keyRoot $suffix) -ErrorAction SilentlyContinue
        if ($keyDir) {
            if ($keyDir.Parent.FullName -cne $keyRoot -or $keyDir.Name -cne $suffix -or
                $keyDir.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Koşu anahtar yolu doğrulanamadı.' }
            foreach ($key in Get-ChildItem -LiteralPath $keyDir.FullName -Force) {
                if ($key -isnot [IO.FileInfo] -or $key.Name -cnotmatch '^key-[a-f0-9-]{36}\.xml$' -or
                    $key.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Beklenmeyen koşu anahtar dosyası.' }
                Remove-Item -LiteralPath $key.FullName
            }
            Remove-Item -LiteralPath $keyDir.FullName
        }
    }
}

$start = [Diagnostics.ProcessStartInfo]::new('dotnet')
$start.WorkingDirectory = Join-Path $MtRoot 'src/Server'
$start.ArgumentList.Add((Join-Path $start.WorkingDirectory 'bin/Release/net10.0/Server.dll'))
$start.Environment['ASPNETCORE_ENVIRONMENT'] = 'Development'
$start.Environment['DOTNET_ENVIRONMENT'] = 'Development'
$start.Environment['TenantRouting__Mode'] = 'SyntheticIdentity'
$null = $start.Environment.Remove('ConnectionStrings__AppDatabase')
$start.UseShellExecute = $false
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$app = [Diagnostics.Process]::Start($start)
try {
    $appErrors = $app.StandardError.ReadToEndAsync()
    $deadline = [Threading.CancellationTokenSource]::new([timespan]::FromSeconds(30))
    try {
        while (!$app.HasExited) {
            $line = $app.StandardOutput.ReadLineAsync($deadline.Token).AsTask().GetAwaiter().GetResult()
            if ($null -eq $line) { break }
            if ($line -match 'Now listening on: http://127\.0\.0\.1:(\d+)$') { $port = [int]$Matches[1]; break }
        }
    } finally { $deadline.Dispose() }
    if (!$port -or $app.HasExited) { throw 'İzole Kestrel başlatılamadı.' }
    $appOutput = $app.StandardOutput.ReadToEndAsync()
    $before = @((Read-AcceptedTenantFingerprint 'a'), (Read-AcceptedTenantFingerprint 'b'))
    $a = [Microsoft.PowerShell.Commands.WebRequestSession]::new()
    $b = [Microsoft.PowerShell.Commands.WebRequestSession]::new()
    $new = [Microsoft.PowerShell.Commands.WebRequestSession]::new()
    $csrfA = Read-Csrf 'ahmet-kuafor' $a
    $csrfB = Read-Csrf 'mehmet-berber' $b
    Assert-Equals ([int](Invoke-Panel $slug 'csrf' $new).StatusCode) 404 'kurulum öncesi'
    $previousPlacement = Read-Placement
    if ($previousPlacement -notmatch '^([tf])\|([0-9a-f-]{36})\|([0-9]+\.[0-9]+)$') { throw 'Yerel placement kimliği geçersiz.' }
    if ($Matches[1] -ceq 'f') {
        & $tool -EnableVerifiedLocalServer
        $changedPlacement = Read-Placement
    }
    if ($Migration) {
        . (Join-Path $PSScriptRoot 'Support/Invoke-Mt08bMigrationTests.ps1')
        $proof = Invoke-Mt08bMigrationAcceptance
        $after = @((Read-AcceptedTenantFingerprint 'a'), (Read-AcceptedTenantFingerprint 'b'))
        if (Compare-Object $before $after -SyncWindow 0) { throw 'Kalıcı A/B fixture verisi değişti.' }
        $proof | ConvertTo-Json -Depth 8
        return
    }
    if ($HttpMaintenance) {
        . (Join-Path $PSScriptRoot 'Support/Invoke-Mt08bHttpMaintenance.ps1')
        Invoke-Mt08bHttpMaintenance
        $after = @((Read-AcceptedTenantFingerprint 'a'), (Read-AcceptedTenantFingerprint 'b'))
        if (Compare-Object $before $after -SyncWindow 0) { throw 'Kalıcı A/B fixture verisi değişti.' }
        Write-Output 'Kalıcı A/B parmak izleri korundu.'
        return
    }
    $args = New-Mt07Arguments $operation $slug $email $safePassword
    if ($Interruptions) {
        foreach ($key in @('a','b')) {
            $sideOperation = [guid]::NewGuid()
            $sideSlug = "mt07-test-$($sideOperation.ToString('N'))"
            $side = @{
                Operation=$sideOperation; Slug=$sideSlug
                Email="fixture-$key-$($sideOperation.ToString('N'))@example.test"
                Session=[Microsoft.PowerShell.Commands.WebRequestSession]::new()
            }
            $sideFixtures += $side
            $sidePassword = 'Aa!7' + [guid]::NewGuid().ToString('N')
            $sideParameters = New-Mt07Arguments $sideOperation $sideSlug $side.Email (ConvertTo-SecureString $sidePassword -AsPlainText -Force)
            $provisioned = & $tool @sideParameters | ConvertFrom-Json
            $side['Tenant'] = [guid]$provisioned.TenantId
            Complete-OwnerMfa $side.Session $sideSlug $side.Email $sidePassword
            $sidePassword = $null
            $side['CookieHashes'] = @(Get-SessionHashes $side.Session)
            if ($side.CookieHashes.Count -lt 2) { throw 'A/B oturum cookie kanıtı eksik.' }
            $side['Fingerprint'] = Get-OwnerFingerprint $side.Tenant
            $side['KeyHashes'] = @(Get-RunKeyHashes $side.Tenant)
            if (!$side.KeyHashes.Count) { throw 'A/B key ring kanıtı eksik.' }
        }
        Assert-LiveSideFixtures
        $evidence = Invoke-ProvisioningInterruptions $args
        Assert-Equals $app.HasExited $false 'Kestrel aynı süreçte'
        $after = @((Read-AcceptedTenantFingerprint 'a'), (Read-AcceptedTenantFingerprint 'b'))
        if (Compare-Object $before $after -SyncWindow 0) { throw 'Kalıcı A/B fixture verisi değişti.' }
        [pscustomobject]@{Passed=$true;Pid=$app.Id;Evidence=$evidence;EstablishedSideSessions=2} | ConvertTo-Json -Depth 4
        return
    }

    function Expect-Rejection($Parameters, [string]$Label) {
        try { $null = & $tool @Parameters } catch { return }
        throw "MT07 beklenen ret olmadı ($Label)."
    }
    $invalid = $args.Clone()
    $invalid['Slug'] = 'operator'
    Expect-Rejection $invalid 'ayrılmış slug'
    $invalid = $args.Clone()
    $invalid['ServerId'] = [guid]::NewGuid()
    Expect-Rejection $invalid 'izinli olmayan ServerId'
    $invalid = $args.Clone()
    $invalid['OwnerPassword'] = ConvertTo-SecureString 'short' -AsPlainText -Force
    if ($CleanStart) {
        $active = & $tool @args | ConvertFrom-Json
    } else {
        Expect-Rejection $invalid 'Identity parola kuralı ve Failed durumu'
    }

    $intent = Get-Content -LiteralPath $run -Raw | ConvertFrom-Json
    $tenant = [guid]$intent.TenantId
    if ($tenant -eq [guid]::Empty -or $intent.OperationId -cne $operation.ToString('D') -or $intent.Slug -cne $slug) { throw 'Koşu kimliği uyuşmuyor.' }
    $suffix = $tenant.ToString('N')
    $db = "firma_randevu_mt_tenant_$suffix"
    $r = "mt07_runtime_$suffix"
    $m = "mt07_migrator_$suffix"
    $o = "mt07_owner_$suffix"
    if (!$CleanStart) {
        Assert-Equals (Read-Sql $platform "SELECT `"Status`" FROM control.`"Installations`" WHERE `"Id`"='$tenant';") 'Failed' 'yanlış parola sonrası durum'
        Assert-Equals (Read-Sql $db 'SELECT count(*) FROM "AspNetUsers";') '0' 'yarım bootstrap hesabı'
        Assert-Equals ([int](Invoke-Panel $slug 'csrf' $new).StatusCode) 404 'Failed rotası'
        $null = Read-Sql $db "ALTER ROLE $r CREATEDB;"
        try { Expect-Rejection $args 'beklenmeyen runtime rolü' }
        finally { $null = Read-Sql $db "ALTER ROLE $r NOCREATEDB;" }

        $historyTest = '20200101000000_MT07TemporaryIncompatibleHistory'
        $null = Read-Sql $db "INSERT INTO public.`"__EFMigrationsHistory`" VALUES ('$historyTest','mt07-test');"
        try { Expect-Rejection $args 'uyumsuz migration zinciri' }
        finally { $null = Read-Sql $db "DELETE FROM public.`"__EFMigrationsHistory`" WHERE `"MigrationId`"='$historyTest' AND `"ProductVersion`"='mt07-test';" }

        $pendingFile = Join-Path $MtRoot ".local/mt/mt07/pending/$suffix.json"
        $original = [IO.File]::ReadAllBytes($pendingFile)
        try {
            [IO.File]::WriteAllText($pendingFile, '{"invalid":true}')
            Expect-Rejection $args 'bozuk bekleyen credential'
        } finally {
            [IO.File]::WriteAllBytes($pendingFile,$original)
            [Array]::Clear($original)
        }

        $keyDirectory = Join-Path $MtRoot ".local/mt/mt04b/keys/tenants/$suffix"
        $keyAside = "$keyDirectory.probe"
        [IO.Directory]::Move($keyDirectory,$keyAside)
        try {
            [IO.File]::WriteAllText($keyDirectory,'fixture')
            Expect-Rejection $args 'anahtar dizini yerine dosya'
        } finally {
            [IO.File]::Delete($keyDirectory)
            [IO.Directory]::Move($keyAside,$keyDirectory)
        }
        Assert-Equals (Read-Sql $db 'SELECT count(*) FROM "AspNetUsers";') '0' 'hata enjeksiyonlarından sonra Owner yazılmadı'
        Assert-Equals ([int](Invoke-Panel $slug 'csrf' $new).StatusCode) 404 'hatalardan sonra rota kapalı'

        $active = & $tool @args | ConvertFrom-Json
    }
    Assert-Equals ($active.TenantId) ($tenant.ToString('D')) 'güvenli devam tenant'
    Assert-Equals ($active.Status) 'Active' 'aktivasyon'
    $times = [ordered]@{}
    $times[$(if ($CleanStart) { 'CleanStartMs' } else { 'ResumedMs' })] = $active.ElapsedMs
    $baseline = Read-Sql $db 'SELECT count(*), count(DISTINCT "SecurityStamp") FROM "AspNetUsers";'
    Assert-Equals $baseline '1|1' 'tek Owner'
    $history = Read-Sql $db 'SELECT count(*) FROM "__EFMigrationsHistory";'
    Assert-Equals $history '43' 'migration geçmişi'
    if ($BackupRestore) {
        $proof = & (Join-Path $PSScriptRoot 'Support/Invoke-Mt08aRestoreTests.ps1') -TenantId $tenant -Database $db -AppPort $port -Slug $slug
        $after = @((Read-AcceptedTenantFingerprint 'a'), (Read-AcceptedTenantFingerprint 'b'))
        if (Compare-Object $before $after -SyncWindow 0) { throw 'Kalıcı A/B fixture verisi değişti.' }
        $proof
        return
    }
    $privileges = Read-Sql $db @"
SELECT has_database_privilege('$r','firma_randevu_mt_tenant_a','CONNECT'),
 has_database_privilege('$r','firma_randevu_mt_tenant_b','CONNECT'),
 has_database_privilege('mt04_runtime_a',current_database(),'CONNECT'),
 has_database_privilege('mt04_runtime_b',current_database(),'CONNECT'),
 has_database_privilege('operator_control_router',current_database(),'CONNECT'),
 has_database_privilege('$r',current_database(),'TEMP'),
 has_schema_privilege('$r','public','CREATE'),
 has_table_privilege('$r','"SubscriptionPayments"','INSERT');
"@
    Assert-Equals $privileges 'f|f|f|f|f|f|f|f' 'tenant ve DDL/finans izinleri'
    Assert-Equals (Read-Sql $platform "SELECT has_table_privilege('operator_control_user','control.`"Installations`"','UPDATE');") 'f' 'operatör aktivasyon yetkisi'

    $null = Read-Sql $db "ALTER DATABASE $db SET app.tenant_id='$([guid]::NewGuid())';"
    try { Assert-Equals ([int](Invoke-Panel $slug 'csrf' $new).StatusCode) 503 'yanlış kalıcı marker' }
    finally { $null = Read-Sql $db "ALTER DATABASE $db SET app.tenant_id='$tenant';" }
    $null = Read-Sql $db "GRANT TEMP ON DATABASE $db TO PUBLIC;"
    try { Assert-Equals ([int](Invoke-Panel $slug 'csrf' $new).StatusCode) 503 'PUBLIC izin reddi' }
    finally { $null = Read-Sql $db "REVOKE TEMP ON DATABASE $db FROM PUBLIC;" }

    $published = Join-Path $MtRoot ".local/mt/mt07/credentials/$suffix.json"
    $privateCopy = "$published.probe"
    try {
        [IO.File]::Move($published,$privateCopy)
        Assert-Equals ([int](Invoke-Panel $slug 'csrf' $new).StatusCode) 503 'runtime credential eksik'
        $other = (Get-Content -LiteralPath (Join-Path $MtRoot '.local/mt/mt04a/routing.json') -Raw | ConvertFrom-Json).Credentials.'mt04a-tenant-a'
        [IO.File]::WriteAllText($published,($other | ConvertTo-Json -Compress))
        Assert-Equals ([int](Invoke-Panel $slug 'csrf' $new).StatusCode) 503 'başka tenant credential'
        Assert-Equals (Read-Sql $db 'SELECT count(*) FROM "AspNetUsers";') '1' 'geçersiz rota Owner verisi'
    } finally {
        if (Test-Path -LiteralPath $privateCopy) { [IO.File]::Move($privateCopy,$published,$true) }
    }

    $retry = & $tool @invalid | ConvertFrom-Json
    Assert-Equals $retry.TenantId $active.TenantId 'aktif işlem tekrarında aynı kimlik'
    $duplicate = $args.Clone()
    $duplicate['OperationId'] = [guid]::NewGuid()
    $parallelRetry = Start-ThreadJob -ArgumentList $tool,$args -ScriptBlock {
        param($command,$parameters)
        try { & $command @parameters } catch { 'busy' }
    }
    try {
        Expect-Rejection $duplicate 'aynı slug eşzamanlı yeni işlem'
        $race = Receive-Job -Job $parallelRetry -Wait
        if ($race -cne 'busy') {
            Assert-Equals ($race | ConvertFrom-Json).TenantId $active.TenantId 'eşzamanlı aynı işlem tekrarında tenant'
        }
        Expect-Rejection $duplicate 'aynı slug yeni işlem'
    } finally {
        Remove-Job -Job $parallelRetry -Force
        $duplicateFile = Join-Path $MtRoot ".local/mt/mt07/operations/$($duplicate.OperationId).json"
        if (Test-Path -LiteralPath $duplicateFile) { Remove-Item -LiteralPath $duplicateFile }
    }
    $times['RetryMs'] = $retry.ElapsedMs
    Complete-OwnerMfa $new $slug $email $password
    Assert-Equals ([int](Invoke-Panel 'ahmet-kuafor' 'me' $new).StatusCode) 401 'yeni oturum A yüzeyinde'
    Assert-Equals ([int](Invoke-Panel 'mehmet-berber' 'me' $new).StatusCode) 401 'yeni oturum B yüzeyinde'
    Assert-Equals ([int](Invoke-Panel $slug 'me' $a).StatusCode) 401 'A tarayıcısı yeni tenant yüzeyinde'
    Assert-Equals ([int](Invoke-Panel $slug 'me' $b).StatusCode) 401 'B tarayıcısı yeni tenant yüzeyinde'
    Assert-Equals $app.HasExited $false 'Kestrel aynı süreçte'
    $after = @((Read-AcceptedTenantFingerprint 'a'), (Read-AcceptedTenantFingerprint 'b'))
    if (Compare-Object $before $after -SyncWindow 0) { throw 'Kalıcı A/B fixture verisi değişti.' }
    $audit = Read-Sql $platform "SELECT string_agg(`"Outcome`",',' ORDER BY `"OccurredAt`") FROM control.`"OperationAuditLogs`" WHERE `"InstallationId`"='$tenant' AND `"CorrelationId`"='$operation';"
    $expectedAudit = if ($CleanStart) { 'Draft,Provisioning,ReadyForActivation,Active,Verified' }
    else { 'Draft,Provisioning,Failed,' + ('Provisioning,Failed,' * 4) + 'Provisioning,ReadyForActivation,Active,Verified' }
    Assert-Equals $audit $expectedAudit 'audit zinciri'
    [pscustomobject]@{Passed=$true;Pid=$app.Id;Elapsed=$times;Checks='Failed → güvenli devam, MFA, ACL, aynı süreç, A/B parmak izi, audit'} | ConvertTo-Json -Depth 4
} finally {
    if (!$app.HasExited) { $app.Kill($true); $app.WaitForExit() }
    $app.Dispose()
    $cleanupErrors = @()
    foreach ($fixture in @(@{Operation=$operation;Slug=$slug}) + $sideFixtures) {
        try { Clear-RunFixture $fixture.Operation $fixture.Slug }
        catch { $cleanupErrors += $_ }
    }
    if ($changedPlacement -match '^t\|([0-9a-f-]{36})\|[0-9]+\.[0-9]+$') {
        $changedVersion=$Matches[1]
        if ($previousPlacement -notmatch '^f\|([0-9a-f-]{36})\|([0-9]+\.[0-9]+)$') { throw 'Önceki placement doğrulanamadı.' }
        $oldVersion=$Matches[1]
        $oldTime=$Matches[2]
        $restored = Read-Sql $platform @"
UPDATE control."Servers" SET "EnabledForProvisioning"=false, "Version"='$oldVersion',"UpdatedAt"=to_timestamp($oldTime)
 WHERE "Id"='$server' AND "Code"='mt-local' AND "PostgresEndpointReference"='mt-local' AND "Version"='$changedVersion'
 RETURNING "Id";
"@
        Assert-Equals $restored ($server.ToString('D')) 'yerel placement geri alındı'
    }
    if ($cleanupErrors.Count) { throw $cleanupErrors[0] }
}
