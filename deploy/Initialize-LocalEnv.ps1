$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LocalCompose.ps1')

if (Test-Path -LiteralPath $MtEnvFile) {
    $null = Get-MtLocalSecrets
    Write-Output 'MT yerel ortam dosyası zaten var.'
    exit 0
}
$directory = Split-Path $MtEnvFile -Parent
foreach ($path in @((Split-Path $directory -Parent), $directory)) {
    if (-not (Test-Path -LiteralPath $path)) { [void][IO.Directory]::CreateDirectory($path) }
    if ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'MT yerel sır dizini başka bir konuma yönlendirilemez.'
    }
}
$acl = [Security.AccessControl.DirectorySecurity]::new()
$acl.SetAccessRuleProtection($true, $false)
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
$acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
Set-Acl -LiteralPath $directory -AclObject $acl
$random = [Security.Cryptography.RandomNumberGenerator]::Create()
$stream = [IO.File]::Open($MtEnvFile, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
$writer = [IO.StreamWriter]::new($stream, [Text.UTF8Encoding]::new($false))
try {
    foreach ($name in $MtSecretNames) {
        $bytes = New-Object byte[] 32
        $random.GetBytes($bytes)
        $writer.WriteLine("$name=" + ([BitConverter]::ToString($bytes)).Replace('-', '').ToLowerInvariant())
    }
} finally {
    $writer.Dispose()
    $random.Dispose()
}
Write-Output 'MT ortam dosyası oluşturuldu.'
