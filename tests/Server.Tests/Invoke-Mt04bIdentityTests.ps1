#Requires -Version 7.4
[CmdletBinding(DefaultParameterSetName='Test')]
param(
    [Parameter(ParameterSetName='Test')]
    [switch]$Browser,
    [Parameter(Mandatory, ParameterSetName='Clean')]
    [ValidatePattern('^[a-f0-9]{32}$')]
    [string]$RecoverManifest
)

$ErrorActionPreference = 'Stop'
if (!$RecoverManifest) {
    $scenario = if ($Browser) { 'IdentityBrowser' } else { 'Identity' }
    & (Join-Path $PSScriptRoot 'Invoke-Mt05aAcceptance.ps1') -Scenario $scenario
    return
}

# Recovery is only for a manifest left by the historical shared-cluster driver.
. (Join-Path $PSScriptRoot '../../deploy/LocalCompose.ps1')
$mt = Get-MtComposeArgs Local
Assert-MtLocalDatabase $mt
$operations = Join-Path $MtRoot 'deploy/Invoke-Mt04aPerformanceOperations.ps1'
$directory = Join-Path $MtRoot '.local/mt/mt04a-p'
if ((Test-Path -LiteralPath $directory) -and
    ((Get-Item -LiteralPath $directory).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'MT04B fixture dizini yönlendirilemez.'
}
[void][IO.Directory]::CreateDirectory($directory)
$run = $RecoverManifest
$manifest = Join-Path $directory "$run.identity.json"
$runParent = [IO.Path]::GetFullPath((Join-Path $MtRoot '.local/mt/mt04b/runs'))
$runDirectory = Join-Path $runParent $run

function Assert-PrivatePath([string]$Path) {
    for ($item = [IO.DirectoryInfo]::new($Path); $item; $item = $item.Parent) {
        if ($item.LinkTarget -or ($item.Exists -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint))) {
            throw 'MT04B geçici dizini yönlendirilemez.'
        }
    }
}

function Clear-IdentityFiles {
    if (!(Test-Path -LiteralPath $runDirectory)) { return }
    Assert-PrivatePath $runDirectory
    $target = Get-Item -LiteralPath $runDirectory
    if ($target.Parent.FullName -cne $runParent -or $target.Name -cne $run) { throw 'Geçici dizin kimliği eşleşmedi.' }
    $pending = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push($target)
    while ($pending.Count) {
        $current = $pending.Pop()
        foreach ($item in Get-ChildItem -LiteralPath $current.FullName -Force) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Geçici dosya yönlendirilmiş.' }
            if ($item -is [IO.DirectoryInfo]) { $pending.Push($item) }
        }
    }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}

function Clear-IdentityFixtures([string[]]$FixtureIds) {
    if ($FixtureIds.Count -ne 2 -or $FixtureIds[0] -ceq $FixtureIds[1] -or
        @($FixtureIds | Where-Object { $_ -cnotmatch '^[0-9a-f]{12}$' }).Count) {
        throw 'MT04B manifest kimlikleri geçersiz.'
    }
    foreach ($id in $FixtureIds) {
        pwsh -NoProfile -File $operations -RunId $id -CleanOnly
        if ($LASTEXITCODE) { throw "MT04B temizliği kesildi. Manifest $run korunuyor." }
    }
    Clear-IdentityFiles
    Remove-Item -LiteralPath $manifest
}

if ((Get-Item -LiteralPath $manifest).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Manifest yönlendirilemez.' }
Clear-IdentityFixtures @(Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json)
