#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Plan','NewKey','Backup','Verify','Restore','Report','Migration')][string]$Action,
    [guid]$TenantId = [guid]::Empty,
    [guid]$KeyId = [guid]::Empty,
    [guid]$BackupId = [guid]::Empty,
    [ValidateSet('Plan','Prepare','Prove','Apply','Resume','Status','Finalize')][string]$MigrationAction,
    [guid]$OperationId = [guid]::Empty,
    [guid]$PilotOperationId = [guid]::Empty,
    [ValidateRange(0,65535)][int]$ApplicationPort
)

$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'MT08A yalnız Windows sentetik MT ortamında çalışır.' }
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')
if ((git -C $MtRoot remote get-url origin) -cne 'https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant.git') {
    throw 'MT08A depo kimliği doğrulanamadı.'
}
$identity = [Security.Principal.WindowsIdentity]::GetCurrent().User

function Assert-Mt08aPath([string]$Path, [switch]$Private) {
    for ($item = Get-Item -LiteralPath $Path -Force; $item;
         $item = if ($item -is [IO.FileInfo]) { $item.Directory } else { $item.Parent }) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'MT08A yolu yönlendirilemez.' }
    }
    if ($Private) {
        $acl = Get-Acl -LiteralPath $Path
        if (!$identity.Equals($acl.GetOwner([Security.Principal.SecurityIdentifier])) -or
            @($acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) | Where-Object {
                $_.AccessControlType -eq 'Allow' -and !$identity.Equals($_.IdentityReference)
            }).Count) { throw 'MT08A erişimi yalnız yerel çalıştıran kullanıcıya ait olmalıdır.' }
    }
}

$root = Join-Path $MtRoot '.local/mt/mt08a'
Assert-Mt08aPath (Split-Path -Parent $root)
if (!(Test-Path -LiteralPath $root)) {
    $null = [IO.Directory]::CreateDirectory($root)
    $acl = [Security.AccessControl.DirectorySecurity]::new()
    $acl.SetOwner($identity)
    $acl.SetAccessRuleProtection($true, $false)
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
        $identity, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
    Set-Acl -LiteralPath $root -AclObject $acl
}
Assert-Mt08aPath $root -Private
foreach ($name in 'keys','packages','reports') {
    $directory = Join-Path $root $name
    if (!(Test-Path -LiteralPath $directory)) { $null = [IO.Directory]::CreateDirectory($directory) }
    Assert-Mt08aPath $directory -Private
}

if ($Action -in 'Backup','Verify','Restore') {
    if ($KeyId -eq [guid]::Empty) { throw 'Ayrı saklanan KeyId gerekli.' }
    Assert-Mt08aPath (Join-Path $root "keys/$($KeyId.ToString('N')).key") -Private
}
if ($Action -eq 'Migration') {
    if (!$MigrationAction -or $TenantId -eq [guid]::Empty -or $OperationId -eq [guid]::Empty) {
        throw 'Migration adımı, TenantId ve OperationId gerekli.'
    }
    $operations = Join-Path $root 'migrations'
    if (!(Test-Path -LiteralPath $operations)) { $null = [IO.Directory]::CreateDirectory($operations) }
    Assert-Mt08aPath $operations -Private
    if ($KeyId -ne [guid]::Empty) {
        Assert-Mt08aPath (Join-Path $root "keys/$($KeyId.ToString('N')).key") -Private
    }
}
if ($Action -in 'Verify','Restore','Report' -and $BackupId -eq [guid]::Empty) { throw 'BackupId gerekli.' }
if ($Action -in 'Verify','Restore') { Assert-Mt08aPath (Join-Path $root "packages/$($BackupId.ToString('N')).frbk") -Private }
if ($Action -eq 'Report') { Assert-Mt08aPath (Join-Path $root "reports/$($BackupId.ToString('N')).json") -Private }

$source = @()
$lease = $null
$previousLocal = $env:FIRMA_MT08A_LOCAL
try {
    if ($Action -in 'Plan','Backup','Restore' -or ($Action -eq 'Migration' -and $MigrationAction -notin 'Plan','Status')) {
        $budget = & (Join-Path $PSScriptRoot 'Test-Mt04aPerformanceBudget.ps1') -ExpectedGrowthBytes 1000000000 -UseAvailableCapacity | ConvertFrom-Json
        if (!$budget.Allowed) { throw 'MT08A fiziksel disk bütçesi doğrulanamadı.' }
    }
    if ($Action -in 'Plan','Backup','Migration') {
        if ($TenantId -eq [guid]::Empty) { throw 'MT07 TenantId gerekli.' }
        $local = Get-MtComposeArgs Local
        $operator = Get-MtComposeArgs Operator
        Assert-MtLocalDatabase $local
        $lock = Join-Path $MtRoot '.local/mt/mt07/provision.lock'
        Assert-Mt08aPath $lock -Private
        if ($Action -ne 'Migration') { $lease = [IO.File]::Open($lock, 'Open', 'Read', 'None') }
        $credential = Join-Path $MtRoot ".local/mt/mt07/credentials/$($TenantId.ToString('N')).json"
        Assert-Mt08aPath $credential -Private
        $tenantKeys = Join-Path $MtRoot ".local/mt/mt04b/keys/tenants/$($TenantId.ToString('N'))"
        Assert-Mt08aPath $tenantKeys -Private
        $panelKeys = Join-Path $MtRoot '.local/mt/mt04b/keys/panel'
        Assert-Mt08aPath $panelKeys
        $db = @(docker @local ps -q db)
        $identityDb = @(docker @operator ps -q identity-db)
        $app = @(docker @operator ps -q operator)
        foreach ($id in @($db + $identityDb + $app)) {
            if ($id -cnotmatch '^[0-9a-f]{64}$') { throw 'MT Compose container kimliği doğrulanamadı.' }
        }
        if ($db.Count -ne 1 -or $identityDb.Count -ne 1 -or $app.Count -ne 1) { throw 'Üç MT Compose servisi gerekli.' }
        $source = @('--sources', $db[0], $identityDb[0], $app[0])
    }
    $env:FIRMA_MT08A_LOCAL = '1'
    if ($Action -eq 'Migration') {
        & python -B (Join-Path $PSScriptRoot 'mt08b_migration.py') $MigrationAction.ToLowerInvariant() `
            --tenant $TenantId.ToString('D') --key $KeyId.ToString('N') --operation $OperationId.ToString('D') `
            --pilot $PilotOperationId.ToString('D') --port $ApplicationPort @source
    } else {
        & python -B (Join-Path $PSScriptRoot 'mt08a_backup.py') $Action.ToLowerInvariant() `
            --tenant $TenantId.ToString('D') --key $KeyId.ToString('N') --backup $BackupId.ToString('N') @source
    }
    if ($LASTEXITCODE) { throw 'MT08A işlemi başarısız.' }
} finally {
    $env:FIRMA_MT08A_LOCAL = $previousLocal
    if ($lease) { $lease.Dispose() }
}
