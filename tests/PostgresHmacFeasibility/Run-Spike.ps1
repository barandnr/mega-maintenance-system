param([string]$PostgresBin = 'C:/Program Files/PostgreSQL/18/bin')

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. (Join-Path $PSScriptRoot '../Shared/SpikePostgres.ps1')

function Stop-FeasibilityPostgres($Run) {
    $normalizedData = $Run.Data.Replace('\', '/')
    $dataArgument = '(?i)(?:^|\s)-D\s+"?' + [regex]::Escape($normalizedData) + '(?:"?\s|"?$)'
    # Startup may time out before Start-SpikePostgres records success.
    $owned = @(Get-CimInstance Win32_Process -Filter "Name='postgres.exe'" |
        Where-Object { $_.CommandLine -and $_.CommandLine.Replace('\', '/') -match $dataArgument })
    if ($owned.Count -eq 0) {
        $null = & (Join-Path $Run.Bin 'pg_ctl.exe') -D $Run.Data status
        if ($LASTEXITCODE -eq 3) { return }
        throw 'PostgreSQL status could not be reconciled with the disposable process.'
    }
    if ($owned.Count -ne 1) { throw 'Multiple PostgreSQL processes match the disposable data directory.' }

    $pidFile = Join-Path $Run.Data 'postmaster.pid'
    for ($attempt = 0; $attempt -lt 20 -and -not (Test-Path -LiteralPath $pidFile); $attempt++) {
        Start-Sleep -Milliseconds 250
    }
    if ((-not (Test-Path -LiteralPath $pidFile)) -or
        (Get-Content -LiteralPath $pidFile -TotalCount 1) -ne "$($owned[0].ProcessId)") {
        throw 'Could not confirm the disposable PostgreSQL process from its PID file.'
    }
    $Run.Started = $true
    Stop-SpikePostgres $Run -TimeoutSeconds 180
    $null = & (Join-Path $Run.Bin 'pg_ctl.exe') -D $Run.Data status
    if ($LASTEXITCODE -ne 3) { throw 'The disposable PostgreSQL server did not stop.' }
}

$PostgresBin = (Resolve-Path -LiteralPath $PostgresBin).Path
$version = & (Join-Path $PostgresBin 'postgres.exe') --version
if ($LASTEXITCODE -ne 0 -or "$version" -notmatch '\(PostgreSQL\) 18\.7(?:\s|$)') {
    throw 'The feasibility harness requires PostgreSQL 18.7.'
}

$project = Join-Path $PSScriptRoot 'PostgresHmacFeasibility.csproj'
Invoke-Checked 'dotnet' @('restore', $project, '--locked-mode')
Invoke-Checked 'dotnet' @('build', $project, '--configuration', 'Release', '--no-restore')

# initdb needs a bootstrap SCRAM password. This is separate from the in-memory HMAC keys.
$run = New-SpikePostgresRun -Profile 'c1-c3a2a' -PostgresBin $PostgresBin
$passwordFile = Join-Path $run.Directory 'init-password.txt'
$secrets = [byte[]]::new(32)
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
$startAttempted = $false
$workerInvoked = $false
$workerCompleted = $false
try {
    $rng.GetBytes($secrets)
    $password = [BitConverter]::ToString($secrets).Replace('-', '')
    try {
        New-Item -ItemType File -Path $passwordFile | Out-Null
        $acl = [Security.AccessControl.FileSecurity]::new()
        $acl.SetAccessRuleProtection($true, $false)
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
        try {
            $rule = [Security.AccessControl.FileSystemAccessRule]::new($identity.User, 'FullControl', 'Allow')
            $acl.AddAccessRule($rule)
            Set-Acl -LiteralPath $passwordFile -AclObject $acl
        } finally {
            $identity.Dispose()
        }
        Set-Content -LiteralPath $passwordFile -Value $password -Encoding ASCII
        Invoke-Checked (Join-Path $PostgresBin 'initdb.exe') @(
            '-D', $run.Data, '-U', 'c3a2a_bootstrap', '--auth=scram-sha-256',
            '--encoding=UTF8', '--locale=C', "--pwfile=$passwordFile", '--no-instructions')
    } finally {
        if (Test-Path -LiteralPath $passwordFile) { Remove-Item -LiteralPath $passwordFile }
    }

    Add-Content -LiteralPath (Join-Path $run.Data 'postgresql.conf') -Encoding ASCII -Value @(
        "log_min_messages='panic'", "log_min_duration_statement=-1", "log_duration=off")
    $startAttempted = $true
    Start-SpikePostgres $run -MaxConnections 16 -SuppressErrorStatements

    $assembly = Join-Path $PSScriptRoot 'bin/Release/net10.0/PostgresHmacFeasibility.dll'
    $workerInvoked = $true
    $password | & dotnet $assembly "$($run.Port)" $run.Id $run.Data
    if ($LASTEXITCODE -ne 0) { throw 'The isolated feasibility checks failed.' }
    $workerCompleted = $true
} finally {
    $password = $null
    [Array]::Clear($secrets, 0, $secrets.Length)
    $rng.Dispose()
    try {
        if ($startAttempted) { Stop-FeasibilityPostgres $run }
    } finally {
        # A failed or interrupted worker cannot attest that the retained log is safe.
        if ($workerInvoked -and -not $workerCompleted -and (Test-Path -LiteralPath $run.Log)) {
            Remove-Item -LiteralPath $run.Log -Force
        }
    }
}

Write-Output 'PASS ISOLATED HMAC INTEROPERABILITY'
