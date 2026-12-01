#Requires -Version 7.4
param(
    [Parameter(Mandatory)][ValidateSet('Migration','ActivationBeforeCommit','ActivationAfterCommit')][string]$Checkpoint,
    [Parameter(Mandatory)][guid]$OperationId,
    [Parameter(Mandatory)][ValidateRange(1024,65535)][int]$Port
)

$ErrorActionPreference = 'Stop'
throw 'Eski MT07 kesinti sürücüsü için doğrulanmış geçici hedef bağdaştırıcısı gerekli.'

[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
[Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
$OutputEncoding = [Console]::OutputEncoding
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$realDocker = (Get-Command docker.exe -CommandType Application | Select-Object -First 1).Source
$operation = $OperationId.ToString('D')
$slug = "mt07-test-$($OperationId.ToString('N'))"
$base = Join-Path $root '.local/mt/mt07'
$application = "mt07-test-$($OperationId.ToString('N'))"
$manifest = Join-Path $base "operations/$operation.json"
$commitSignal = Join-Path $base "operations/$operation.activation-checkpoint"

function docker {
    $invocation = $args
    if (!$MyInvocation.ExpectingInput) {
        & $realDocker @invocation
        return
    }
    $sql = $input -join "`n"
    $captureCommit = $false
    if ((Test-Path -LiteralPath $manifest) -and
        ($invocation -contains 'psql') -and ($invocation -contains 'desktop-linux') -and
        ($invocation -contains 'firma-randevu-mt-local') -and ($invocation -contains 'db')) {
        $intent = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
        $fixture = [guid]$intent.TenantId
        if ($intent.OperationId -cne $operation -or $intent.Slug -cne $slug -or $fixture -eq [guid]::Empty) {
            throw 'Kesinti fixture kimliği doğrulanamadı.'
        }
        $suffix = $fixture.ToString('N')
        $sleep = "SELECT pg_sleep(30);"
        if ($Checkpoint -ceq 'Migration' -and $invocation -contains "firma_randevu_mt_tenant_$suffix" -and
            $invocation -contains "mt07_migrator_$suffix" -and $sql.Contains("app.mt07_operation_id=$operation") -and
            $sql.Contains('CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory"')) {
            $commits = [regex]::Matches($sql, '(?m)^COMMIT;\r?$')
            if ($commits.Count -lt 3) { throw 'Migration transaction sınırları bulunamadı.' }
            # The first migration is durably applied. Hold the next transaction before its own COMMIT.
            $sql = "SET application_name='$application';`n" +
                $sql.Insert($commits[1].Index, "$sleep`n")
            [Console]::Error.WriteLine('MT07 fixture: migration checkpoint armed')
        }
        if ($Checkpoint -clike 'Activation*' -and $invocation -contains 'firma_randevu_mt_platform' -and
            $invocation -contains 'operator_control_migrator' -and $sql.Contains('"Status"=''Active''') -and
            $sql.Contains("'$fixture'") -and $sql.Contains("'$operation'") -and $sql.Contains('RETURNING "Id","Version"')) {
            if ($Checkpoint -ceq 'ActivationBeforeCommit') {
                $commit = [regex]::Match($sql, '(?m)^COMMIT;\r?$')
                if (!$commit.Success) { throw 'Aktivasyon transaction sınırı bulunamadı.' }
                $sql = "SET application_name='$application';`n" + $sql.Insert($commit.Index, "$sleep`n")
                [Console]::Error.WriteLine('MT07 fixture: activation checkpoint armed')
            } else { $captureCommit = $true }
        }
    }
    if ($captureCommit) {
        $result = $sql | & $realDocker @invocation
        if ($LASTEXITCODE -ne 0) { return $result }
        # PostgreSQL and psql finished. The CLI has not yet received the reply.
        [Console]::Error.WriteLine('MT07 fixture: activation committed')
        $signal = [IO.File]::Open($commitSignal,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
        $signal.Dispose()
        Start-Sleep -Seconds 30
        return $result
    }
    $sql | & $realDocker @invocation
}

$password = ConvertTo-SecureString ([Console]::ReadLine()) -AsPlainText -Force
$command = Join-Path $root 'deploy/Initialize-Mt07Tenant.ps1'
& $command -OperationId $OperationId -ServerId '3d010824-71b6-4d35-9258-eb166eca4e2a' -Slug $slug `
    -DisplayName "MT07 sentetik salon $($OperationId.ToString('N'))" -OwnerEmail "owner-$($OperationId.ToString('N'))@example.test" `
    -ApplicationPort $Port -OwnerPassword $password
