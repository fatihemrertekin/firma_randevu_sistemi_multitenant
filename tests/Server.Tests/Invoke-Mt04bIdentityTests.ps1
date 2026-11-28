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
$run = if ($RecoverManifest) { $RecoverManifest } else { [Guid]::NewGuid().ToString('N') }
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

if ($RecoverManifest) {
    if ((Get-Item -LiteralPath $manifest).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Manifest yönlendirilemez.' }
    Clear-IdentityFixtures @(Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json)
    return
}

Set-Location $MtRoot
$ids = @(1..2 | ForEach-Object { [Guid]::NewGuid().ToString('N').Substring(0,12) })
ConvertTo-Json -InputObject $ids -Compress | Set-Content -LiteralPath $manifest -Encoding UTF8
"MT04B fixture manifesti $run"
$exitCode = 1
$previous = $env:FIRMA_MT04B_FIXTURES
try {
    if ($Browser) {
        Assert-PrivatePath $runDirectory
        Push-Location (Join-Path $MtRoot 'src/Web')
        try {
            & '.\node_modules\.bin\vite.cmd' build --outDir (Join-Path $runDirectory 'web')
            if ($LASTEXITCODE) { throw 'MT04B tarayıcı derlemesi başarısız.' }
        } finally { Pop-Location }
    }
    foreach ($id in $ids) {
        $null = pwsh -NoProfile -File $operations -RunId $id -ProvisionOnly -IdentityFixture
        if ($LASTEXITCODE) { throw 'Geçici kimlik fixture kurulumu başarısız.' }
    }
    $env:FIRMA_MT04B_FIXTURES = $run
    $tests = @('-noColor','-maxThreads','2','-result-xml',(Join-Path $directory "$run.identity.xml"))
    if ($Browser) { $tests += @('-explicit','only','-method','Server.Tests.TenantIdentityTests.Browser') }
    else { $tests += @('-explicit','on','-class','Server.Tests.TenantIdentityTests','-method-','Server.Tests.TenantIdentityTests.Browser') }
    & (Join-Path $PSScriptRoot 'Invoke-MtBackendTests.ps1') -Configuration Release -TestArguments $tests
    $exitCode = $LASTEXITCODE
} finally {
    $env:FIRMA_MT04B_FIXTURES = $previous
    Clear-IdentityFixtures $ids
}
exit $exitCode
