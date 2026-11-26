param(
    [string]$PostgresBin = 'C:/Program Files/PostgreSQL/18/bin',
    [string]$Filter = (
        'FullyQualifiedName~RealSchemaAuthorizationSpikeTests',
        'FullyQualifiedName~RealGrantIngressRejects',
        'FullyQualifiedName~MissingSourceCannotBeConverted',
        'FullyQualifiedName~TransactionActorRevalidatesActualA2State',
        'FullyQualifiedName~IdleExpiryIsExactAndPollingCannotExtendIt',
        'FullyQualifiedName~RealA2DeactivationAndMutationSerialize',
        'FullyQualifiedName~AuditFailureRollsBackPendingMutation',
        'FullyQualifiedName~ActualDeadlockRollsBackVictimAudit',
        'FullyQualifiedName~PostgresResourceResolverTests',
        'FullyQualifiedName~ScopedInventoryQueryTests',
        'FullyQualifiedName~AssetInstallationRaceTests',
        'FullyQualifiedName~FunctionalPositionRaceTests',
        'FullyQualifiedName~LocationHistoryRaceTests',
        'FullyQualifiedName~BusinessAuthorizationTests'
    ) -join '|'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. (Join-Path $PSScriptRoot '../Shared/SpikePostgres.ps1')

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$admin = 'mega_history_test_admin'
$db = 'mega_c1_c1c_tests'
$previous = Save-SpikeEnvironment @('MEGA_TEST_POSTGRES_CONNECTION', 'MEGA_TEST_HISTORY_ADMIN_CONNECTION', 'MEGA_TEST_HISTORY_ISOLATED_CLUSTER')
Assert-SpikePostgres18 $PostgresBin
$run = New-SpikePostgresRun -Profile 'c1-c1c' -PostgresBin $PostgresBin
try {
    # The existing test fixture uses separate passwordless principals on a fresh, loopback-only cluster.
    Invoke-Checked (Join-Path $PostgresBin 'initdb.exe') @(
        '-D', $run.Data, '-U', $admin, '--auth=trust', '--encoding=UTF8', '--locale=C', '--no-instructions')
    Start-SpikePostgres $run -MaxConnections 100 -SuppressErrorStatements
    Initialize-SpikePostgresDatabase $run $admin $db 'SELECT version();'
    $env:MEGA_TEST_POSTGRES_CONNECTION = "Host=127.0.0.1;Port=$($run.Port);Database=$db;Username=mega_tests;SSL Mode=Disable"
    $env:MEGA_TEST_HISTORY_ADMIN_CONNECTION = "Host=127.0.0.1;Port=$($run.Port);Database=$db;Username=$admin;SSL Mode=Disable"
    $env:MEGA_TEST_HISTORY_ISOLATED_CLUSTER = 'location-history-synthetic-only'

    Write-Output "Isolated PostgreSQL 18 loopback test database. Artifacts: $($run.Directory)"
    Invoke-Checked 'dotnet' @('test', (Join-Path $root 'tests/MegaMaintenance.IntegrationTests'), '-c', 'Release',
        '--filter', $Filter, '--results-directory', (Join-Path $run.Directory 'results'),
        '--logger', 'trx;LogFileName=spike.trx', '--logger', 'console;verbosity=detailed')
} finally {
    Restore-SpikeEnvironment $previous
    Stop-SpikePostgres $run -TimeoutSeconds 180
}
