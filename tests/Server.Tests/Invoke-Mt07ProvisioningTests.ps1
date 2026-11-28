#Requires -Version 7.4
[CmdletBinding()]
param([switch]$CleanStart)

$ErrorActionPreference = 'Stop'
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

function Read-Sql([string]$Database, [string]$Command, [string]$Role = 'postgres') {
    $out = $Command | docker @compose exec -T db psql -X -qAt -v ON_ERROR_STOP=1 -U $Role -d $Database 2>$null
    if ($LASTEXITCODE) { throw 'MT07 kabulü SQL adımı durdu.' }
    $out
}
function Assert-Equals($Actual, $Expected, [string]$Label) {
    if ($Actual -cne $Expected) { throw "MT07 kabulü başarısız ($Label, beklenen $Expected, gözlenen $Actual)." }
}
function Invoke-Panel([string]$TenantSlug, [string]$Path, $Session, $Body, [string]$Csrf) {
    $headers = @{ Host="panel.firma.test:$port" }
    if ($Csrf) { $headers['X-CSRF-TOKEN'] = $Csrf }
    $request = @{ Uri="http://127.0.0.1:$port/isletme/$TenantSlug/api/auth/$Path"; Headers=$headers; WebSession=$Session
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
    $args = @{OperationId=$operation;ServerId=$server;Slug=$slug;DisplayName="MT07 sentetik salon $($operation.ToString('N'))"
        OwnerEmail=$email;ApplicationPort=$port;OwnerPassword=$safePassword}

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
    Assert-Equals ([int](Invoke-Panel $slug 'login' $new @{ email=$email; password=$password } (Read-Csrf $slug $new)).StatusCode) 204 'ilk Owner girişi'
    $beforeMfa = Invoke-Panel $slug 'me' $new
    if (($beforeMfa.Content | ConvertFrom-Json).ownerAccess) { throw 'MFA öncesi Owner yetkisi açıldı.' }
    $setup = Invoke-Panel $slug 'mfa/setup' $new @{ password=$password } (Read-Csrf $slug $new)
    Assert-Equals ([int]$setup.StatusCode) 200 'MFA setup'
    $authenticatorKey = ($setup.Content | ConvertFrom-Json).key
    $code = Get-AuthenticatorCode $authenticatorKey
    Assert-Equals ([int](Invoke-Panel $slug 'mfa/enable' $new @{password=$password;code=$code} (Read-Csrf $slug $new)).StatusCode) 200 'MFA enable'
    Assert-Equals ([int](Invoke-Panel $slug 'login' $new @{email=$email;password=$password} (Read-Csrf $slug $new)).StatusCode) 202 'MFA challenge'
    Assert-Equals ([int](Invoke-Panel $slug 'mfa/login' $new @{code=(Get-AuthenticatorCode $authenticatorKey)} (Read-Csrf $slug $new)).StatusCode) 204 'MFA tamamlandı'
    if (!(($((Invoke-Panel $slug 'me' $new).Content) | ConvertFrom-Json).ownerAccess)) { throw 'MFA sonrası Owner yetkisi yok.' }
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
    if (!$tenant -and (Test-Path -LiteralPath $run)) {
        $intent = Get-Content -LiteralPath $run -Raw | ConvertFrom-Json
        if ($intent.OperationId -ceq $operation.ToString('D') -and $intent.Slug -ceq $slug) { $tenant = [guid]$intent.TenantId }
    }
    if ($tenant) {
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
        foreach ($path in @($run,(Join-Path $MtRoot ".local/mt/mt07/pending/$suffix.json"),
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
}
