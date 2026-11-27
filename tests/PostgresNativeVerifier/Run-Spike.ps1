param(
    [string]$PostgresBin = 'C:/Program Files/PostgreSQL/18/bin',
    [switch]$IncludeHttpsA2
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. (Join-Path $PSScriptRoot '../Shared/SpikePostgres.ps1')

function Stop-VerifiedScratchPostgres([string]$Data, [string]$Bin) {
    if (-not (Test-Path -LiteralPath $Data)) { return }
    $normalized = $Data.Replace('\', '/')
    $argument = '(?i)(?:^|\s)-D\s+"?' + [regex]::Escape($normalized) + '(?:"?\s|"?$)'
    $image = (Join-Path $Bin 'postgres.exe').Replace('\', '/')
    $processes = @(Get-CimInstance Win32_Process -Filter "Name='postgres.exe'" |
        Where-Object { $_.CommandLine -and $_.CommandLine.Replace('\', '/') -match $argument })
    if ($processes.Count -eq 0) {
        $null = & (Join-Path $Bin 'pg_ctl.exe') -D $Data status
        if ($LASTEXITCODE -eq 3) { return }
        throw 'Scratch PostgreSQL status does not match the process inventory.'
    }
    if ($processes.Count -ne 1 -or -not $processes[0].ExecutablePath -or
        $processes[0].ExecutablePath.Replace('\', '/') -ne $image) {
        throw 'Scratch PostgreSQL executable or process identity is ambiguous.'
    }
    $pidFile = Join-Path $Data 'postmaster.pid'
    for ($attempt = 0; $attempt -lt 20 -and -not (Test-Path -LiteralPath $pidFile); $attempt++) {
        Start-Sleep -Milliseconds 250
    }
    if ((-not (Test-Path -LiteralPath $pidFile)) -or
        (Get-Content -LiteralPath $pidFile -TotalCount 1) -ne "$($processes[0].ProcessId)") {
        throw 'Scratch PostgreSQL PID file does not match the process inventory.'
    }
    Stop-SpikePostgres ([pscustomobject]@{ Data = $Data; Bin = $Bin; Started = $true }) -TimeoutSeconds 180
    $null = & (Join-Path $Bin 'pg_ctl.exe') -D $Data status
    if ($LASTEXITCODE -ne 3) { throw 'Scratch PostgreSQL did not stop.' }
}

function Protect-ScratchRoot([string]$Directory) {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    try {
        $security = [Security.AccessControl.DirectorySecurity]::new()
        $security.SetAccessRuleProtection($true, $false)
        $system = [Security.Principal.SecurityIdentifier]::new('S-1-5-18')
        foreach ($principal in @($identity.User, $system)) {
            $rule = [Security.AccessControl.FileSystemAccessRule]::new(
                $principal, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')
            $security.AddAccessRule($rule)
        }
        Set-Acl -LiteralPath $Directory -AclObject $security
        $allowed = @($identity.User.Value, $system.Value)
        $actual = Get-Acl -LiteralPath $Directory
        if (-not $actual.AreAccessRulesProtected) { throw 'Scratch root still inherits workspace access.' }
        Assert-ScratchAcl $Directory $allowed
        $allowed
    } finally {
        $identity.Dispose()
    }
}

function Assert-ScratchAcl([string]$Directory, [string[]]$Allowed) {
    $rules = @((Get-Acl -LiteralPath $Directory).Access)
    if ($rules.Count -eq 0) { throw 'Scratch ACL has no approved identities.' }
    foreach ($rule in $rules) {
        $sid = $rule.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value
        if ($sid -notin $Allowed -or $rule.AccessControlType -ne 'Allow') {
            throw 'Scratch ACL has an unexpected identity or access rule.'
        }
    }
}

function Remove-ScratchDirectory([string]$Directory, [string]$Expected) {
    if (-not (Test-Path -LiteralPath $Directory)) { return }
    $resolved = (Resolve-Path -LiteralPath $Directory).Path
    if ($resolved -ne $Expected) { throw 'Refusing cleanup outside the owned scratch path.' }
    $item = Get-Item -LiteralPath $resolved -Force
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        @(Get-ChildItem -LiteralPath $resolved -Force -Recurse -Attributes ReparsePoint).Count -ne 0) {
        throw 'Refusing cleanup of a reparse point in the owned scratch path.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}

$PostgresBin = (Resolve-Path -LiteralPath $PostgresBin).Path
$version = & (Join-Path $PostgresBin 'postgres.exe') --version
if ($LASTEXITCODE -ne 0 -or "$version" -notmatch '\(PostgreSQL\) 18\.7(?:\s|$)') {
    throw 'The native verifier harness requires PostgreSQL 18.7.'
}

$project = Join-Path $PSScriptRoot 'PostgresNativeVerifier.csproj'
if ($IncludeHttpsA2) {
    Invoke-Checked 'dotnet' @('dev-certs', 'https', '--check', '--trust')
}
Invoke-Checked 'dotnet' @('restore', $project, '--locked-mode')
Invoke-Checked 'dotnet' @('build', $project, '--configuration', 'Release', '--no-restore')

$run = New-SpikePostgresRun -Profile 'c1-c3a2b' -PostgresBin $PostgresBin
$runRoot = (Resolve-Path -LiteralPath $run.Directory).Path
$primaryData = Join-Path $runRoot 'data'
$cloneRoot = Join-Path $runRoot 'clone'
$cloneData = Join-Path $cloneRoot 'data'
$nativeRoot = Join-Path $runRoot 'native'
$passwordFile = Join-Path $runRoot 'init-password.txt'
$secret = [byte[]]::new(32)
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
$workerCompleted = $false
try {
    $approvedSids = @(Protect-ScratchRoot $runRoot)
    & (Join-Path $PSScriptRoot 'native/Build-Native.ps1') -PostgresBin $PostgresBin -OutputDirectory $nativeRoot
    if (-not (Test-Path -LiteralPath (Join-Path $nativeRoot 'mega_c3a2b_compare.dll') -PathType Leaf)) {
        throw 'The scratch native comparator binary is absent.'
    }
    $rng.GetBytes($secret)
    $password = [BitConverter]::ToString($secret).Replace('-', '')
    try {
        New-Item -ItemType File -Path $passwordFile | Out-Null
        $acl = [Security.AccessControl.FileSecurity]::new()
        $acl.SetAccessRuleProtection($true, $false)
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
        try {
            $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($identity.User, 'FullControl', 'Allow'))
            Set-Acl -LiteralPath $passwordFile -AclObject $acl
        } finally {
            $identity.Dispose()
        }
        Set-Content -LiteralPath $passwordFile -Value $password -Encoding ASCII
        Invoke-Checked (Join-Path $PostgresBin 'initdb.exe') @(
            '-D', $primaryData, '-U', 'c3a2b_bootstrap', '--auth=scram-sha-256',
            '--encoding=UTF8', '--locale=C', "--pwfile=$passwordFile", '--no-instructions')
    } finally {
        if (Test-Path -LiteralPath $passwordFile) { Remove-Item -LiteralPath $passwordFile -Force }
    }
    Add-Content -LiteralPath (Join-Path $primaryData 'postgresql.conf') -Encoding ASCII -Value @(
        "log_min_messages='panic'", "log_min_duration_statement=-1", "log_duration=off")
    Assert-ScratchAcl $nativeRoot $approvedSids
    Assert-ScratchAcl $primaryData $approvedSids
    Write-Output 'PASS scratch ACL excludes inherited workspace identities'
    Start-SpikePostgres $run -MaxConnections 24 -SuppressErrorStatements

    $assembly = Join-Path $PSScriptRoot 'bin/Release/net10.0/PostgresNativeVerifier.dll'
    $workerArgs = @($assembly, $PostgresBin, $runRoot, $run.Id, "$($run.Port)")
    if ($IncludeHttpsA2) { $workerArgs += '--https-a2' }
    $password | & dotnet @workerArgs
    if ($LASTEXITCODE -ne 0) { throw 'The isolated native verifier checks failed.' }
    $workerCompleted = $true
} finally {
    $password = $null
    [Array]::Clear($secret, 0, $secret.Length)
    $rng.Dispose()
    # Do not remove data or binaries until both PostgreSQL processes are proven stopped.
    try {
        Stop-VerifiedScratchPostgres $cloneData $PostgresBin
    } finally {
        Stop-VerifiedScratchPostgres $primaryData $PostgresBin
    }
    Remove-ScratchDirectory $primaryData (Join-Path $runRoot 'data')
    Remove-ScratchDirectory $cloneData (Join-Path $runRoot 'clone\data')
    Remove-ScratchDirectory $nativeRoot (Join-Path $runRoot 'native')
    if (-not $workerCompleted) {
        foreach ($log in @($run.Log, (Join-Path $cloneRoot 'postgres.log'))) {
            if (Test-Path -LiteralPath $log -PathType Leaf) { Remove-Item -LiteralPath $log -Force }
        }
    }
}

Write-Output 'PASS ISOLATED NATIVE VERIFIER'
