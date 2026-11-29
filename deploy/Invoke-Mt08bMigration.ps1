#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Plan','Prepare','Prove','Apply','Resume','Status','Finalize')][string]$Action,
    [Parameter(Mandatory)][guid]$TenantId,
    [Parameter(Mandatory)][guid]$OperationId,
    [guid]$KeyId = [guid]::Empty,
    [guid]$PilotOperationId = [guid]::Empty,
    [ValidateRange(0,65535)][int]$ApplicationPort
)

$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Invoke-Mt08aBackup.ps1') -Action Migration -MigrationAction $Action -TenantId $TenantId -OperationId $OperationId -KeyId $KeyId -PilotOperationId $PilotOperationId -ApplicationPort $ApplicationPort
