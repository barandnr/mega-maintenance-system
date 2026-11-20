param([string]$PostgresBin = 'C:/Program Files/PostgreSQL/18/bin')

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Invoke-Checked([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path -Leaf $Program) exited $LASTEXITCODE." }
}

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$runId = [Guid]::NewGuid().ToString('N')
$run = Join-Path $root "artifacts/c1-c1b-$runId"
$data = Join-Path $run 'data'
$log = Join-Path $run 'postgres.log'
$passwordFile = Join-Path $run 'init-password.txt'
$fixtureRevision = '388d1be490629d6e76730dc18c540698c7291ec2'
$fixtureSpec = "${fixtureRevision}:tests/PostgresTrustBoundarySpike/Fixture.sql"
$admin = 'spike_test_admin'
$db = 'mega_c1_c1a_spike_tests'
$started = $false
$previousPassword = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')
$previousAdmin = [Environment]::GetEnvironmentVariable('MEGA_C1_C1A_ADMIN', 'Process')
$previousIsolation = [Environment]::GetEnvironmentVariable('MEGA_C1_C1A_ISOLATION', 'Process')

$postgres = Join-Path $PostgresBin 'postgres.exe'
$version = & $postgres --version
if ($LASTEXITCODE -ne 0 -or "$version" -notmatch '\) 18\.') { throw 'A PostgreSQL 18 installation is required.' }

$random = [byte[]]::new(32)
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
try { $rng.GetBytes($random) } finally { $rng.Dispose() }
$password = [BitConverter]::ToString($random).Replace('-', '')
[Array]::Clear($random, 0, $random.Length)

$fixtureObject = $fixtureSpec | & git -C $root cat-file --batch-check
if ($LASTEXITCODE -ne 0) { throw 'Unable to inspect the pinned C1-C.1a fixture.' }
if ($fixtureObject -like '* missing') {
    Invoke-Checked 'git' @('-C', $root, 'fetch', 'origin', 'refs/heads/spike/c1-c1a-postgres-trust-boundary')
}
$fixtureLines = @(& git -C $root show $fixtureSpec)
if ($LASTEXITCODE -ne 0 -or $fixtureLines.Count -lt 1) { throw 'Pinned C1-C.1a fixture unavailable.' }
New-Item -ItemType Directory -Path $run | Out-Null
$fixturePath = Join-Path $run 'Fixture.sql'
[IO.File]::WriteAllLines($fixturePath, [string[]]$fixtureLines, [Text.UTF8Encoding]::new($false))
try {
    Set-Content -LiteralPath $passwordFile -Value $password -Encoding ASCII
    try {
        Invoke-Checked (Join-Path $PostgresBin 'initdb.exe') @(
            '-D', $data, '-U', $admin, '--auth=scram-sha-256', '--encoding=UTF8', '--locale=C',
            "--pwfile=$passwordFile", '--no-instructions')
    } finally {
        Remove-Item -LiteralPath $passwordFile
    }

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
max_connections=16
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

    $env:PGPASSWORD = $password
    Invoke-Checked (Join-Path $PostgresBin 'createdb.exe') @('-h', '127.0.0.1', '-p', "$port", '-U', $admin, $db)
    Invoke-Checked (Join-Path $PostgresBin 'psql.exe') @(
        '-X', '-v', 'ON_ERROR_STOP=1', '-h', '127.0.0.1', '-p', "$port", '-U', $admin, '-d', $db,
        '-c', "COMMENT ON DATABASE $db IS 'synthetic-c1-c1a-$runId'")
    $env:PGPASSWORD = $previousPassword
    $env:MEGA_C1_C1A_ADMIN = "Host=127.0.0.1;Port=$port;Database=$db;Username=$admin;Password=$password;Pooling=false;SSL Mode=Disable;Command Timeout=12"
    $env:MEGA_C1_C1A_ISOLATION = $runId

    Write-Output "Isolated PostgreSQL 18 loopback database with separate SCRAM logins. Artifacts: $run"
    Invoke-Checked 'dotnet' @('run', '--project', (Join-Path $PSScriptRoot 'TrustedCommitSpike.csproj'), '--', $fixturePath, $log)
} finally {
    $env:PGPASSWORD = $previousPassword
    $env:MEGA_C1_C1A_ADMIN = $previousAdmin
    $env:MEGA_C1_C1A_ISOLATION = $previousIsolation
    if ($started) {
        Invoke-Checked (Join-Path $PostgresBin 'pg_ctl.exe') @('-D', $data, '-m', 'fast', '-w', 'stop')
    }
}
