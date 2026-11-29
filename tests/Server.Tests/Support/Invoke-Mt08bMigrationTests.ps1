# Loaded only by Invoke-Mt07ProvisioningTests.ps1 -Migration.
function Initialize-Mt08bSource($fixture, $package) {
    $id = $fixture.Tenant
    $db = $fixture.Database
    $suffix = $id.ToString('N')
    $operationId = $fixture.Operation
    $owner = "mt07_owner_$suffix"
    $migrator = "mt07_migrator_$suffix"
    $runtime = "mt07_runtime_$suffix"
    Assert-Equals (Read-Sql $db @"
SELECT current_database()='$db' AND EXISTS(SELECT FROM pg_database d JOIN pg_db_role_setting s
 ON d.oid=s.setdatabase WHERE d.datname=current_database() AND d.datdba='$owner'::regrole AND s.setrole=0
 AND 'app.tenant_id=$id'=ANY(s.setconfig) AND 'app.mt07_operation_id=$operationId'=ANY(s.setconfig));
"@) 't' 'MT08B test DB sahipliği'
    Assert-Equals (Read-Sql $platform @"
UPDATE control."Installations" SET "Status"='Maintenance',"Version"=gen_random_uuid(),"RoutingRevision"="RoutingRevision"+1
WHERE "Id"='$id' AND "Code"='$($fixture.Slug)' AND "DatabaseName"='$db' AND "Status"='Active' RETURNING "Id";
"@) $id.ToString('D') 'test hazırlığı kapalı'
    $data = [Collections.Generic.List[string]]::new()
    foreach ($table in 'AspNetRoles','AspNetUsers','AspNetUserRoles','BusinessProfiles') {
        $q = '"' + $table + '"'
        $rows = Read-Sql $db "SELECT COALESCE(jsonb_agg(to_jsonb(t)), '[]'::jsonb) FROM public.$q t;"
        $hex = [Convert]::ToHexString([Text.Encoding]::UTF8.GetBytes($rows))
        $data.Add("DELETE FROM public.$q; INSERT INTO public.$q SELECT * FROM jsonb_populate_recordset(NULL::public.$q,convert_from(decode('$hex','hex'),'UTF8')::jsonb);")
    }
    $grantSql = (Get-Content -LiteralPath (Join-Path $MtRoot 'deploy/app-user-grants.sql') -Raw) -creplace '\bapp_user\b',$runtime
    $prefix = @"
SET ROLE $owner;
DROP SCHEMA public CASCADE;
CREATE SCHEMA public AUTHORIZATION pg_database_owner;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO $runtime;
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
"@
    $sourceSql = @($prefix,$package.SourceSql,'BEGIN;') + $data.ToArray() + @($grantSql,'COMMIT;')
    $null = Read-Sql $db ($sourceSql -join [Environment]::NewLine) $migrator
    $seed = Get-Content -LiteralPath (Join-Path $MtRoot 'deploy/mt04a-performance-seed.sql') -Raw
    $null = Read-Sql $db ($seed.Replace('generate_series(0,2999)', 'generate_series(0,4)'))
    Assert-Equals (Read-Sql $db 'SELECT count(*) FROM public."__EFMigrationsHistory";') '42' 'kaynak şema'
    Assert-Equals (Read-Sql $platform @"
UPDATE control."Installations" SET "ObservedSchemaVersion"='$($package.Migrations[-2])',
 "Status"='Active',"RoutingRevision"="RoutingRevision"+1,"Version"=gen_random_uuid()
WHERE "Id"='$id' AND "Code"='$($fixture.Slug)' AND "DatabaseName"='$db' AND "Status"='Maintenance'
RETURNING "Id";
"@) $id.ToString('D') 'sentetik eski şema hazır'
}

function Invoke-Mt08bMigrationAcceptance {
    $migration = Join-Path $MtRoot 'deploy/Invoke-Mt08bMigration.ps1'
    $backupTool = Join-Path $MtRoot 'deploy/Invoke-Mt08aBackup.ps1'
    $migrationRoot = Join-Path $MtRoot '.local/mt/mt08a'
    $key = [guid]::NewGuid()
    $work = [Collections.Generic.List[hashtable]]::new()
    $packageProcess = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $packageProcess.UseShellExecute = $false
    $packageProcess.RedirectStandardOutput = $true
    $packageProcess.RedirectStandardError = $true
    $packageProcess.ArgumentList.Add((Join-Path $MtRoot 'src/Server/bin/Release/net10.0/Server.dll'))
    $packageProcess.ArgumentList.Add('mt08b-package')
    $packageProcess.Environment['FIRMA_MT07_LOCAL'] = '1'
    $packageProcess.Environment['ASPNETCORE_ENVIRONMENT'] = 'Development'
    $packageProcess.Environment['DOTNET_ENVIRONMENT'] = 'Development'
    $child = [Diagnostics.Process]::Start($packageProcess)
    try {
        $packageOut = $child.StandardOutput.ReadToEndAsync()
        $packageErr = $child.StandardError.ReadToEndAsync()
        if (!$child.WaitForExit(25000)) { $child.Kill($true); throw 'Çevrimdışı EF paket süresi aşıldı.' }
        $null = $packageErr.GetAwaiter().GetResult()
        if ($child.ExitCode) { throw 'Çevrimdışı EF paketi hazırlanamadı.' }
        $package = $packageOut.GetAwaiter().GetResult() | ConvertFrom-Json
    } finally { $child.Dispose() }

    function Run-Migration([string]$Action, $Fixture, [guid]$Pilot = [guid]::Empty, [int]$AppPort = $port) {
        $arguments = @{Action=$Action;TenantId=$Fixture.Tenant;OperationId=$Fixture.Migration
            PilotOperationId=$Pilot;KeyId=$key;ApplicationPort=$AppPort}
        & $migration @arguments | ConvertFrom-Json
    }
    function Denied([scriptblock]$Check, [string]$Label) {
        try { $null = & $Check 2>$null } catch { return }
        throw "MT08B beklenen ret olmadı ($Label)."
    }

    try {
        $null = & $backupTool -Action NewKey -KeyId $key
        foreach ($index in 0..2) {
            $fixtureId = [guid]::NewGuid()
            $fixtureSlug = "mt07-test-$($fixtureId.ToString('N'))"
            $fixture = @{Operation=$fixtureId; Slug=$fixtureSlug; Migration=[guid]::NewGuid()}
            $work.Add($fixture)
            $parameters = New-Mt07Arguments $fixtureId $fixtureSlug "migration-$($fixtureId.ToString('N'))@example.test" $safePassword
            $provisioned = & $tool @parameters | ConvertFrom-Json
            $fixture.Tenant = [guid]$provisioned.TenantId
            $fixture.Database = "firma_randevu_mt_tenant_$($fixture.Tenant.ToString('N'))"
            Initialize-Mt08bSource $fixture $package
            Assert-Equals (Invoke-Panel $fixture.Slug 'csrf' ([Microsoft.PowerShell.Commands.WebRequestSession]::new())).StatusCode 503 '42 şemada 43 uygulama reddi'
        }
        $evidence = @()
        $pilot = $work[0]
        $null = Run-Migration Plan $pilot
        $null = Run-Migration Prepare $pilot
        Denied { Run-Migration Apply $pilot } 'yedek ve prova olmadan Apply'
        $proof = Run-Migration Prove $pilot
        $applied = Run-Migration Apply $pilot
        $final = Run-Migration Finalize $pilot
        Assert-Equals $final.result 'active' 'pilot aktif'
        $evidence += @{Tenant='pilot'; Backup=$proof.backupResult; Rehearsal=$proof.restoreResult.restoreTotalSeconds; Apply=$applied; Final=$final}

        $second = $work[1]
        $third = $work[2]
        $null = Run-Migration Prepare $second $pilot.Migration
        $proof = Run-Migration Prove $second $pilot.Migration
        Denied { Run-Migration Prepare $third $pilot.Migration } 'önceki tenant tamamlanmadan dalga'
        $source = Read-Sql $second.Database 'SELECT count(*) FROM public."__EFMigrationsHistory";'
        Assert-Equals $source '42' 'reddedilen dalgada DDL yok'
        Assert-Equals (Run-Migration Status $second $pilot.Migration).state.status 'Maintenance' 'hatalı tenant bakımda'
        $applied = Run-Migration Resume $second $pilot.Migration
        Denied { Run-Migration Finalize $second $pilot.Migration 9092 } 'hedef olmayan uygulama'
        $final = Run-Migration Resume $second $pilot.Migration
        Assert-Equals $final.result 'active' 'ikinci tenant devam'
        $evidence += @{Tenant='second'; Backup=$proof.backupResult; Rehearsal=$proof.restoreResult.restoreTotalSeconds; Apply=$applied; Final=$final}

        $null = Run-Migration Prepare $third $pilot.Migration
        $proof = Run-Migration Prove $third $pilot.Migration
        $applied = Run-Migration Apply $third $pilot.Migration
        $final = Run-Migration Finalize $third $pilot.Migration
        Assert-Equals $final.result 'active' 'sonraki dalga açıldı'
        $evidence += @{Tenant='third'; Backup=$proof.backupResult; Rehearsal=$proof.restoreResult.restoreTotalSeconds; Apply=$applied; Final=$final}
        return @{Passed=$true; Tenants=$evidence}
    } finally {
        $cleanupErrors = @()
        foreach ($fixture in $work) {
            try {
                if ($fixture.Tenant) {
                    $null = Read-Sql $platform @"
DELETE FROM control."OperationAuditLogs" WHERE "InstallationId"='$($fixture.Tenant)'
 AND "CorrelationId"='$($fixture.Migration)' AND "Operation"='MT08BMigration'
 AND EXISTS(SELECT FROM control."Installations" WHERE "Id"='$($fixture.Tenant)'
     AND "DatabaseName"='$($fixture.Database)' AND "Code"='$($fixture.Slug)');
"@
                }
                Clear-RunFixture $fixture.Operation $fixture.Slug
                $prefix = $fixture.Migration.ToString('N')
                $bindingFile = Join-Path $migrationRoot "migrations/$prefix-binding.json"
                if (Test-Path -LiteralPath $bindingFile) {
                    $binding = Get-Content -LiteralPath $bindingFile -Raw | ConvertFrom-Json
                    if ($binding.tenant -cne $fixture.Tenant.ToString('D') -or $binding.operation -cne $fixture.Migration.ToString('D') -or
                        $binding.backupId -cnotmatch '^[a-f0-9]{32}$') { throw 'Temizlik yedek kimliği uyuşmuyor.' }
                    $archive = Join-Path $migrationRoot "packages/$($binding.backupId).frbk"
                    if (Test-Path -LiteralPath $archive) { Remove-Item -LiteralPath $archive }
                }
                foreach ($step in 'intent','drained','binding','proved','apply','applied','finalized') {
                    $file = Join-Path $migrationRoot "migrations/$prefix-$step.json"
                    if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
                }
            } catch { $cleanupErrors += $_ }
        }
        $keyPath = Join-Path $migrationRoot "keys/$($key.ToString('N')).key"
        if (Test-Path -LiteralPath $keyPath) { Remove-Item -LiteralPath $keyPath }
        if ($cleanupErrors.Count) { throw $cleanupErrors[0] }
    }
}
