[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PostgresBin,
    [Parameter(Mandatory)][string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Invoke-Native([string]$Program, [string[]]$Arguments) {
    $ErrorActionPreference = 'Continue'
    $output = & $Program @Arguments 2>&1 | ForEach-Object {
        if ($_ -is [Management.Automation.ErrorRecord]) { $_.Exception.Message } else { "$_" }
    }
    if ($LASTEXITCODE -ne 0) {
        throw "$([IO.Path]::GetFileName($Program)) exited $LASTEXITCODE.`n$($output -join "`n")"
    }
    $output
}

function Assert-RegularDirectory([string]$Path) {
    $directory = Get-Item -LiteralPath $Path -Force
    if (-not $directory.PSIsContainer -or ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Expected a directory without a reparse point at $Path."
    }
}

function Assert-X64Image([string]$Dumpbin, [string]$Image) {
    $headers = (Invoke-Native $Dumpbin @('/nologo', '/headers', $Image)) -join "`n"
    if ($headers -notmatch '(?m)^\s*8664 machine \(x64\)\s*$') {
        throw "Expected an x64 PE image at $Image."
    }
}

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$artifacts = Join-Path $root 'artifacts'
$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$runDirectory = Split-Path -Parent $outputPath
if ((Split-Path -Leaf $outputPath) -cne 'native' -or
    (Split-Path -Leaf $runDirectory) -cnotmatch '^c1-c3a2b-[0-9a-f]{32}$' -or
    (Split-Path -Parent $runDirectory) -ne $artifacts) {
    throw 'Use the native subdirectory of the disposable worktree artifacts run.'
}
Assert-RegularDirectory $root
Assert-RegularDirectory $artifacts
Assert-RegularDirectory $runDirectory
if (-not (Test-Path -LiteralPath $outputPath)) {
    New-Item -ItemType Directory -Path $outputPath | Out-Null
}
Assert-RegularDirectory $outputPath
if (Get-ChildItem -LiteralPath $outputPath -Force | Select-Object -First 1) {
    throw 'Use an empty native output directory.'
}

$postgresBinPath = (Resolve-Path -LiteralPath $PostgresBin).Path
$postgresRoot = Split-Path -Parent $postgresBinPath
$postgres = Join-Path $postgresBinPath 'postgres.exe'
$pgConfig = Join-Path $postgresBinPath 'pg_config.exe'
$postgresInclude = Join-Path $postgresRoot 'include/server'
$include = Join-Path $postgresRoot 'include'
$postgresImport = Join-Path $postgresRoot 'lib/postgres.lib'
$cryptoImport = Join-Path $postgresRoot 'lib/libcrypto.lib'
$cryptoDllName = 'libcrypto-3-x64.dll'
$cryptoRuntime = Join-Path $postgresBinPath $cryptoDllName
$postgresVersion = Invoke-Native $postgres @('--version')
$postgresCompiler = Invoke-Native $pgConfig @('--cc')
$postgresConfigHeader = Get-Content -Raw -LiteralPath (Join-Path $postgresInclude 'pg_config.h')
if ($postgresVersion -ne 'postgres (PostgreSQL) 18.7' -or $postgresCompiler -ne 'cl' -or
    $postgresConfigHeader -notmatch '(?m)^\s*#\s*define\s+PG_VERSION_NUM\s+180007\s*$') {
    throw 'PostgreSQL 18.7 built with MSVC and its matching server headers are required.'
}
$cryptoVersionHeader = Get-Content -Raw -LiteralPath (Join-Path $include 'openssl/opensslv.h')
$cryptoHeaderVersion = [regex]::Match($cryptoVersionHeader, '#\s*define\s+OPENSSL_FULL_VERSION_STR\s+"([^"]+)"').Groups[1].Value
$cryptoVersion = (Get-Item -LiteralPath $cryptoRuntime).VersionInfo.ProductVersion
if ($cryptoHeaderVersion -ne $cryptoVersion -or $cryptoVersion -notmatch '^3\.') {
    throw 'Matching OpenSSL 3 headers and runtime from PostgreSQL are required.'
}
foreach ($required in @($postgresImport, $cryptoImport, (Join-Path $include 'openssl/crypto.h'))) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Missing PostgreSQL build input $required."
    }
}

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vsRoot = Invoke-Native $vswhere @('-latest', '-products', '*', '-requires',
    'Microsoft.VisualStudio.Component.VC.Tools.x86.x64', '-property', 'installationPath')
if (-not $vsRoot) { throw 'An installed Visual Studio x64 C toolchain is required.' }
$vcvars = (Get-Item -LiteralPath (Join-Path $vsRoot 'VC/Auxiliary/Build/vcvars64.bat')).FullName
if ($vcvars -match '["%]') { throw 'The Visual Studio toolchain path cannot be passed to cmd.exe.' }
$compilerEnvironment = @{}
$environmentCommand = 'call "' + $vcvars + '" >nul && set VCToolsInstallDir && set INCLUDE && set LIB && set PATH'
$environmentLines = Invoke-Native $env:ComSpec @('/d', '/c', $environmentCommand)
foreach ($line in $environmentLines) {
    if ($line -match '^(VCToolsInstallDir|INCLUDE|LIB|LIBPATH|PATH)=(.+)$') {
        $compilerEnvironment[$Matches[1]] = $Matches[2]
    }
}
foreach ($name in @('VCToolsInstallDir', 'INCLUDE', 'LIB', 'LIBPATH', 'PATH')) {
    if (-not $compilerEnvironment.ContainsKey($name)) { throw "MSVC did not initialize $name." }
}
$tools = Join-Path $compilerEnvironment['VCToolsInstallDir'] 'bin/Hostx64/x64'
$cl = Join-Path $tools 'cl.exe'
$dumpbin = Join-Path $tools 'dumpbin.exe'
$dll = Join-Path $outputPath 'mega_c3a2b_compare.dll'
$source = Join-Path $PSScriptRoot 'tag_compare.c'
$object = Join-Path $outputPath 'tag_compare.obj'
$importLibrary = Join-Path $outputPath 'mega_c3a2b_compare.lib'

Assert-X64Image $dumpbin $postgres
Assert-X64Image $dumpbin $cryptoRuntime
$runtimeExports = (Invoke-Native $dumpbin @('/nologo', '/exports', $cryptoRuntime)) -join "`n"
$postgresDependencies = (Invoke-Native $dumpbin @('/nologo', '/dependents', $postgres)) -join "`n"
$cryptoDllPattern = '(?m)^\s*' + [regex]::Escape($cryptoDllName) + '\s*$'
if ($runtimeExports -notmatch '(?m)\bCRYPTO_memcmp\s*$' -or $postgresDependencies -notmatch $cryptoDllPattern) {
    throw 'PostgreSQL and the OpenSSL runtime do not expose the expected crypto ABI.'
}

$previousEnvironment = @{}
Push-Location -LiteralPath $outputPath
try {
    foreach ($name in @('INCLUDE', 'LIB', 'LIBPATH', 'PATH', 'CL', '_CL_', 'LINK', '_LINK_', 'TMP', 'TEMP')) {
        $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        $value = $compilerEnvironment[$name]
        if ($name -in @('TMP', 'TEMP')) { $value = $outputPath }
        [Environment]::SetEnvironmentVariable($name, $value, 'Process')
    }
    $buildLog = Invoke-Native $cl @('/nologo', '/Bv', '/LD', '/MD', '/O2', '/W3', '/WX', '/guard:cf',
        "/I$postgresInclude", "/I$postgresInclude/port/win32", "/I$postgresInclude/port/win32_msvc", "/I$include",
        "/Fo$object", "/Fe$dll", $source, '/link', '/MACHINE:X64', '/DYNAMICBASE',
        '/NXCOMPAT', '/HIGHENTROPYVA', '/GUARD:CF', '/WX', "/IMPLIB:$importLibrary", $postgresImport, $cryptoImport)
    $buildLog | ForEach-Object { Write-Host $_ }
} finally {
    foreach ($name in $previousEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process')
    }
    Pop-Location
}

Assert-X64Image $dumpbin $dll
$moduleExports = (Invoke-Native $dumpbin @('/nologo', '/exports', $dll)) -join "`n"
foreach ($symbol in @('Pg_magic_func', 'pg_finfo_c3a2b_equal_tag', 'c3a2b_equal_tag')) {
    if ($moduleExports -notmatch "(?m)\s$symbol\s*$") { throw "DLL export $symbol is missing." }
}
$moduleDependencies = (Invoke-Native $dumpbin @('/nologo', '/dependents', $dll)) -join "`n"
$cryptoImports = (Invoke-Native $dumpbin @('/nologo', "/imports:$cryptoDllName", $dll)) -join "`n"
if ($moduleDependencies -notmatch '(?m)^\s*postgres\.exe\s*$' -or
    $cryptoImports -notmatch $cryptoDllPattern -or $cryptoImports -notmatch '(?m)\bCRYPTO_memcmp\s*$') {
    throw 'DLL does not import postgres.exe and OpenSSL CRYPTO_memcmp as expected.'
}

Write-Host "$postgresVersion, OpenSSL $cryptoVersion, x64 PE"
Write-Host 'Verified exports Pg_magic_func, pg_finfo_c3a2b_equal_tag, c3a2b_equal_tag'
Write-Host "Verified imports postgres.exe and $cryptoDllName!CRYPTO_memcmp"
Write-Host "OpenSSL runtime SHA256 $((Get-FileHash -LiteralPath $cryptoRuntime -Algorithm SHA256).Hash)"
Write-Host "Native comparator SHA256 $((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash)"
