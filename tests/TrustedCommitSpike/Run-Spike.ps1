param([string]$PostgresBin = 'C:/Program Files/PostgreSQL/18/bin')

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. (Join-Path $PSScriptRoot '../Shared/SpikePostgres.ps1')

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$fixtureRevision = '388d1be490629d6e76730dc18c540698c7291ec2'
$fixtureSpec = "${fixtureRevision}:tests/PostgresTrustBoundarySpike/Fixture.sql"
$previous = Save-SpikeEnvironment @('PGPASSWORD', 'MEGA_C1_C1A_ADMIN', 'MEGA_C1_C1A_ISOLATION')
Assert-SpikePostgres18 $PostgresBin

$fixtureObject = $fixtureSpec | & git -C $root cat-file --batch-check
if ($LASTEXITCODE -ne 0) { throw 'Unable to inspect the pinned C1-C.1a fixture.' }
if ($fixtureObject -like '* missing') {
    Invoke-Checked 'git' @('-C', $root, 'fetch', 'origin', 'refs/heads/spike/c1-c1a-postgres-trust-boundary')
}
$fixtureLines = @(& git -C $root show $fixtureSpec)
if ($LASTEXITCODE -ne 0 -or $fixtureLines.Count -lt 1) { throw 'Pinned C1-C.1a fixture unavailable.' }
$run = New-SpikePostgresRun -Profile 'c1-c1b' -PostgresBin $PostgresBin
$fixturePath = Join-Path $run.Directory 'Fixture.sql'
[IO.File]::WriteAllLines($fixturePath, [string[]]$fixtureLines, [Text.UTF8Encoding]::new($false))
try {
    Initialize-SpikeTrustBoundaryPostgres $run -SuppressErrorStatements
    Write-Output "Isolated PostgreSQL 18 loopback database with separate SCRAM logins. Artifacts: $($run.Directory)"
    Invoke-Checked 'dotnet' @('run', '--project', (Join-Path $PSScriptRoot 'TrustedCommitSpike.csproj'), '--', $fixturePath, $run.Log)
} finally {
    Restore-SpikeEnvironment $previous
    Stop-SpikePostgres $run
}
