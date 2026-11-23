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

function Invoke-Checked([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path -Leaf $Program) exited $LASTEXITCODE." }
}

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$runId = [Guid]::NewGuid().ToString('N')
$run = Join-Path $root "artifacts/c1-c1c-$runId"
$data = Join-Path $run 'data'
$log = Join-Path $run 'postgres.log'
$admin = 'mega_history_test_admin'
$db = 'mega_c1_c1c_tests'
$started = $false
$previous = @{}
$names = @('MEGA_TEST_POSTGRES_CONNECTION', 'MEGA_TEST_HISTORY_ADMIN_CONNECTION', 'MEGA_TEST_HISTORY_ISOLATED_CLUSTER')
foreach ($name in $names) { $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }

$postgres = Join-Path $PostgresBin 'postgres.exe'
$version = & $postgres --version
if ($LASTEXITCODE -ne 0 -or "$version" -notmatch '\) 18\.') { throw 'A PostgreSQL 18 installation is required.' }

New-Item -ItemType Directory -Path $run | Out-Null
try {
    # The existing test fixture uses separate passwordless principals on a fresh, loopback-only cluster.
    Invoke-Checked (Join-Path $PostgresBin 'initdb.exe') @(
        '-D', $data, '-U', $admin, '--auth=trust', '--encoding=UTF8', '--locale=C', '--no-instructions')

    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    try {
        $listener.Start()
        $port = $listener.LocalEndpoint.Port
    } finally {
        $listener.Stop()
    }
    Add-Content -LiteralPath (Join-Path $data 'postgresql.conf') -Encoding ASCII -Value @"

listen_addresses='127.0.0.1'
port=$port
max_connections=100
log_statement='none'
log_min_error_statement='panic'
log_parameter_max_length=0
log_parameter_max_length_on_error=0
"@

    $pgCtl = Join-Path $PostgresBin 'pg_ctl.exe'
    $startArgs = @('-D', ('"{0}"' -f $data), '-l', ('"{0}"' -f $log), '-w', 'start')
    $start = Start-Process -FilePath $pgCtl -ArgumentList $startArgs -WindowStyle Hidden -PassThru
    $start.WaitForExit()
    if ($start.ExitCode -ne 0) { throw "Isolated PostgreSQL startup failed. See $log." }
    $started = $true

    Invoke-Checked (Join-Path $PostgresBin 'createdb.exe') @('-h', '127.0.0.1', '-p', "$port", '-U', $admin, $db)
    Invoke-Checked (Join-Path $PostgresBin 'psql.exe') @(
        '-X', '-v', 'ON_ERROR_STOP=1', '-h', '127.0.0.1', '-p', "$port", '-U', $admin, '-d', $db,
        '-c', 'SELECT version();')
    $env:MEGA_TEST_POSTGRES_CONNECTION = "Host=127.0.0.1;Port=$port;Database=$db;Username=mega_tests;SSL Mode=Disable"
    $env:MEGA_TEST_HISTORY_ADMIN_CONNECTION = "Host=127.0.0.1;Port=$port;Database=$db;Username=$admin;SSL Mode=Disable"
    $env:MEGA_TEST_HISTORY_ISOLATED_CLUSTER = 'location-history-synthetic-only'

    Write-Output "Isolated PostgreSQL 18 loopback test database. Artifacts: $run"
    Invoke-Checked 'dotnet' @('test', (Join-Path $root 'tests/MegaMaintenance.IntegrationTests'), '-c', 'Release',
        '--filter', $Filter, '--results-directory', (Join-Path $run 'results'),
        '--logger', 'trx;LogFileName=spike.trx', '--logger', 'console;verbosity=detailed')
} finally {
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process') }
    if ($started) {
        Invoke-Checked (Join-Path $PostgresBin 'pg_ctl.exe') @('-D', $data, '-m', 'fast', '-w', '-t', '180', 'stop')
    }
}
