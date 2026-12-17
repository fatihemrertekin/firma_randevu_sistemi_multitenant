#Requires -Version 7.4
[CmdletBinding()]
param(
    [ValidateRange(0, 5000000000)]
    [long]$ExpectedGrowthBytes = 5000000000,
    [switch]$UseAvailableCapacity,
    [switch]$DisposableFixture
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')
if ($DisposableFixture) {
    $null = Get-MtDockerContext
} else {
    $compose = Get-MtComposeArgs Local
    Assert-MtLocalDatabase $compose
}

$settingsPath = Join-Path $env:APPDATA 'Docker/settings-store.json'
$settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
$vhdx = Join-Path $env:LOCALAPPDATA 'Docker/wsl/disk/docker_data.vhdx'
if ($settings.PSObject.Properties['dataFolder'] -and $settings.dataFolder) {
    $candidates = @(Get-ChildItem -LiteralPath $settings.dataFolder -Filter 'docker_data.vhdx' -File -Recurse)
    if ($candidates.Count -ne 1) { throw 'Docker veri diski tek bir VHDX dosyası olarak doğrulanamadı.' }
    $vhdx = $candidates[0].FullName
}
$file = Get-Item -LiteralPath $vhdx
for ($entry = $file; $entry; $entry = if ($entry -is [IO.FileInfo]) { $entry.Directory } else { $entry.Parent }) {
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Docker veri diskinin fiziksel yolu doğrulanamadı.'
    }
}
$roots = @([IO.Path]::GetPathRoot($MtRoot), [IO.Path]::GetPathRoot($file.FullName)) | Select-Object -Unique
$storage = foreach ($root in $roots) {
    $drive = [IO.DriveInfo]::new($root)
    [pscustomobject]@{
        Scope = $root
        TotalBytes = $drive.TotalSize
        FreeBytes = $drive.AvailableFreeSpace
    }
}

# The Linux filesystem's virtual headroom does not replace the Windows backing-volume check.
if (!$DisposableFixture) {
    $filesystem = @(docker @compose exec -T db df -Pk /var/lib/postgresql)
    if ($LASTEXITCODE -ne 0 -or $filesystem.Count -ne 2 -or
        $filesystem[1] -notmatch '^\S+\s+(\d+)\s+\d+\s+(\d+)\s+\d+%\s+\S+$') {
        throw 'MT PostgreSQL dosya sistemi boş alanı ölçülemedi.'
    }
    $storage = @($storage) + [pscustomobject]@{
        Scope = 'MT PostgreSQL Linux dosya sistemi'
        TotalBytes = [long]$Matches[1] * 1024
        FreeBytes = [long]$Matches[2] * 1024
    }
}

$storage = $storage | ForEach-Object {
    $required = if ($UseAvailableCapacity) { 0L } else { [long][math]::Ceiling($_.TotalBytes / 5.0) }
    [pscustomobject]@{
        Scope = $_.Scope
        TotalBytes = $_.TotalBytes
        FreeBytes = $_.FreeBytes
        FreePercent = [math]::Round(100.0 * $_.FreeBytes / $_.TotalBytes, 2)
        BytesShort = [math]::Max(0L, $required + $ExpectedGrowthBytes - $_.FreeBytes)
    }
}

$allowed = @($storage | Where-Object { $_.BytesShort -gt 0 }).Count -eq 0
[pscustomobject]@{
    Allowed = $allowed
    ExpectedGrowthBytes = $ExpectedGrowthBytes
    DockerVhdxBytes = $file.Length
    Storage = $storage
} | ConvertTo-Json -Depth 3
if (!$allowed) { exit 2 }
