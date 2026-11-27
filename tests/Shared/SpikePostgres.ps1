function Invoke-Checked([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path -Leaf $Program) exited $LASTEXITCODE." }
}

function Assert-SpikePostgres18([string]$PostgresBin) {
    $version = & (Join-Path $PostgresBin 'postgres.exe') --version
    if ($LASTEXITCODE -ne 0 -or "$version" -notmatch '\) 18\.') { throw 'A PostgreSQL 18 installation is required.' }
}

function New-SpikePostgresRun {
    param(
        [ValidateSet('c1-c1a', 'c1-c1b', 'c1-c1c', 'c1-c3a2a', 'c1-c3a2b')][string]$Profile,
        [string]$PostgresBin
    )

    $root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
    $id = [Guid]::NewGuid().ToString('N')
    $directory = Join-Path $root "artifacts/$Profile-$id"
    New-Item -ItemType Directory -Path $directory | Out-Null
    [pscustomobject]@{
        Id = $id
        Directory = $directory
        Data = Join-Path $directory 'data'
        Log = Join-Path $directory 'postgres.log'
        Bin = $PostgresBin
        Port = 0
        Started = $false
    }
}

function Initialize-SpikeTrustBoundaryPostgres($Run, [switch]$SuppressErrorStatements) {
    $admin = 'spike_test_admin'
    $database = 'mega_c1_c1a_spike_tests'
    $random = [byte[]]::new(32)
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($random)
        $password = [BitConverter]::ToString($random).Replace('-', '')
    } finally {
        [Array]::Clear($random, 0, $random.Length)
        $rng.Dispose()
    }

    $passwordFile = Join-Path $Run.Directory 'init-password.txt'
    try {
        Set-Content -LiteralPath $passwordFile -Value $password -Encoding ASCII
        Invoke-Checked (Join-Path $Run.Bin 'initdb.exe') @(
            '-D', $Run.Data, '-U', $admin, '--auth=scram-sha-256', '--encoding=UTF8', '--locale=C',
            "--pwfile=$passwordFile", '--no-instructions')
    } finally {
        if (Test-Path -LiteralPath $passwordFile) { Remove-Item -LiteralPath $passwordFile }
    }

    Start-SpikePostgres $Run -MaxConnections 16 -SuppressErrorStatements:$SuppressErrorStatements
    $previousPassword = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')
    try {
        $env:PGPASSWORD = $password
        Initialize-SpikePostgresDatabase $Run $admin $database "COMMENT ON DATABASE $database IS 'synthetic-c1-c1a-$($Run.Id)'"
    } finally {
        $env:PGPASSWORD = $previousPassword
    }
    $env:MEGA_C1_C1A_ADMIN = "Host=127.0.0.1;Port=$($Run.Port);Database=$database;Username=$admin;Password=$password;Pooling=false;SSL Mode=Disable;Command Timeout=12"
    $env:MEGA_C1_C1A_ISOLATION = $Run.Id
}

function Start-SpikePostgres($Run, [int]$MaxConnections, [switch]$SuppressErrorStatements) {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    try {
        $listener.Start()
        $Run.Port = $listener.LocalEndpoint.Port
    } finally {
        $listener.Stop()
    }

    $settings = @(
        '',
        "listen_addresses='127.0.0.1'",
        "port=$($Run.Port)",
        "max_connections=$MaxConnections",
        "log_statement='none'",
        'log_parameter_max_length=0',
        'log_parameter_max_length_on_error=0'
    )
    if ($SuppressErrorStatements) { $settings += "log_min_error_statement='panic'" }
    Add-Content -LiteralPath (Join-Path $Run.Data 'postgresql.conf') -Encoding ASCII -Value $settings

    $startArgs = @('-D', ('"{0}"' -f $Run.Data), '-l', ('"{0}"' -f $Run.Log), '-w', 'start')
    $start = Start-Process -FilePath (Join-Path $Run.Bin 'pg_ctl.exe') -ArgumentList $startArgs -WindowStyle Hidden -PassThru
    $start.WaitForExit()
    if ($start.ExitCode -ne 0) { throw "Isolated PostgreSQL startup failed. See $($Run.Log)." }
    $Run.Started = $true
}

function Initialize-SpikePostgresDatabase($Run, [string]$Admin, [string]$Database, [string]$Command) {
    $target = @('-h', '127.0.0.1', '-p', "$($Run.Port)", '-U', $Admin)
    $previous = Save-SpikeEnvironment @('PGHOSTADDR', 'PGSERVICE')
    try {
        # libpq can use a host address from the process environment or a service profile.
        $env:PGHOSTADDR = '127.0.0.1'
        $env:PGSERVICE = $null
        Invoke-Checked (Join-Path $Run.Bin 'createdb.exe') ($target + $Database)
        Invoke-Checked (Join-Path $Run.Bin 'psql.exe') (
            @('-X', '-v', 'ON_ERROR_STOP=1') + $target + @('-d', $Database, '-c', $Command))
    } finally {
        Restore-SpikeEnvironment $previous
    }
}

function Stop-SpikePostgres($Run, [int]$TimeoutSeconds) {
    if ($Run.Started) {
        $arguments = @('-D', $Run.Data, '-m', 'fast', '-w')
        if ($TimeoutSeconds) { $arguments += @('-t', "$TimeoutSeconds") }
        Invoke-Checked (Join-Path $Run.Bin 'pg_ctl.exe') ($arguments + 'stop')
        $Run.Started = $false
    }
}

function Save-SpikeEnvironment([string[]]$Names) {
    $previous = @{}
    foreach ($name in $Names) { $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
    $previous
}

function Restore-SpikeEnvironment([hashtable]$Previous) {
    foreach ($name in $Previous.Keys) { [Environment]::SetEnvironmentVariable($name, $Previous[$name], 'Process') }
}
