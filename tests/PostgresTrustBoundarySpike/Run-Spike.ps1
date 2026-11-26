param([string]$PostgresBin = 'C:/Program Files/PostgreSQL/18/bin')

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. (Join-Path $PSScriptRoot '../Shared/SpikePostgres.ps1')

$previous = Save-SpikeEnvironment @('PGPASSWORD', 'MEGA_C1_C1A_ADMIN', 'MEGA_C1_C1A_ISOLATION')
Assert-SpikePostgres18 $PostgresBin
$run = New-SpikePostgresRun -Profile 'c1-c1a' -PostgresBin $PostgresBin
try {
    Initialize-SpikeTrustBoundaryPostgres $run
    Write-Output "Isolated PostgreSQL 18 loopback database with separate SCRAM logins. Artifacts: $($run.Directory)"
    Invoke-Checked 'dotnet' @('run', '--file', (Join-Path $PSScriptRoot 'Run.cs'), '--', (Join-Path $PSScriptRoot 'Fixture.sql'))
} finally {
    Restore-SpikeEnvironment $previous
    Stop-SpikePostgres $run
}
