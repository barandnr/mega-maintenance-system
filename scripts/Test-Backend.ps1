$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$results = Join-Path 'artifacts' ("test-runs/" + [guid]::NewGuid())

dotnet restore MegaMaintenance.sln --locked-mode
if ($LASTEXITCODE -ne 0) { throw 'Restore failed.' }
dotnet build MegaMaintenance.sln --no-restore --configuration Release
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
dotnet format MegaMaintenance.sln --verify-no-changes --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Formatting failed.' }
& (Join-Path $PSScriptRoot 'Test-CoverageGate.ps1')

dotnet test tests/MegaMaintenance.UnitTests --no-build --configuration Release `
    --settings coverage.runsettings --collect 'XPlat Code Coverage' `
    --results-directory "$results/unit" --logger 'trx;LogFileName=unit.trx'
if ($LASTEXITCODE -ne 0) { throw 'Unit tests failed.' }
dotnet test tests/MegaMaintenance.IntegrationTests --no-build --configuration Release `
    --settings coverage.runsettings --collect 'XPlat Code Coverage' `
    --results-directory "$results/integration" --logger 'trx;LogFileName=integration.trx'
if ($LASTEXITCODE -ne 0) { throw 'Integration tests failed.' }

& (Join-Path $PSScriptRoot 'Assert-Coverage.ps1') -ResultsDirectory $results |
    Tee-Object -FilePath (Join-Path $results 'coverage-summary.txt')
Write-Output "Test artifacts: $results"
