$ErrorActionPreference = 'Stop'
$fixtureRoot = Join-Path ([IO.Path]::GetTempPath()) ("mega-coverage-tests-" + [guid]::NewGuid())
$shell = (Get-Process -Id $PID).Path
$checker = Join-Path $PSScriptRoot 'Assert-Coverage.ps1'
$cases = @(
    @{ Name = 'Exactly81Passes'; Hits = 81; Expected = 0 },
    @{ Name = 'EightyFails'; Hits = 80; Expected = 1 },
    @{ Name = 'MissingReportFails'; Hits = 100; NoReport = $true; Expected = 1 },
    @{ Name = 'UnmeasuredNewDomainFails'; Hits = 100; NewDomain = $true; Expected = 1 },
    @{ Name = 'DomainBelow81Fails'; Hits = 100; DomainHits = 80; Expected = 1 },
    @{ Name = 'ApplicationBelow81Fails'; Hits = 100; ApplicationHits = 80; Expected = 1 },
    @{ Name = 'ComplementaryReportsAreMerged'; Hits = 50; Complement = $true; Expected = 0 },
    @{ Name = 'DuplicateReportsDoNotInflateCoverage'; Hits = 80; Duplicate = $true; Expected = 1 },
    @{ Name = 'DifferentSourceRootsAreMerged'; Hits = 50; Complement = $true; DifferentRoots = $true; Expected = 0 }
)

foreach ($case in $cases) {
    $root = Join-Path $fixtureRoot $case.Name
    $results = Join-Path $root 'results'
    New-Item -ItemType Directory -Path $results -Force | Out-Null
    foreach ($layer in @('Domain', 'Application', 'Infrastructure', 'Api')) {
        $directory = Join-Path $root "src/MegaMaintenance.$layer"
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
        if ($layer -in @('Infrastructure', 'Api') -or $case.ContainsKey("${layer}Hits") -or
            ($layer -eq 'Domain' -and $case.NewDomain)) {
            Set-Content -LiteralPath (Join-Path $directory 'Example.cs') -Value '// Synthetic coverage fixture'
        }
    }

    $reportCount = 1
    if ($case.Complement -or $case.Duplicate) { $reportCount = 2 }
    for ($reportIndex = 0; $reportIndex -lt $reportCount; $reportIndex++) {
        $packages = @()
        $source = $root
        foreach ($layer in @('Infrastructure', 'Api', 'Domain', 'Application')) {
            if ($layer -in @('Domain', 'Application') -and !$case.ContainsKey("${layer}Hits")) { continue }
            $hitCount = $case.Hits
            if ($case.ContainsKey("${layer}Hits")) { $hitCount = $case["${layer}Hits"] }
            $lines = foreach ($number in 1..100) {
                $hit = [int] ($number -le $hitCount)
                if ($case.Complement -and $reportIndex -eq 1) { $hit = 1 - $hit }
                "<line number='$number' hits='$hit' />"
            }
            $filename = "src/MegaMaintenance.$layer/Example.cs"
            if ($case.DifferentRoots -and $reportIndex -eq 1) {
                $source = Join-Path $root 'src'
                $filename = "MegaMaintenance.$layer/Example.cs"
            }
            $packages += "<package name='MegaMaintenance.$layer'><classes><class filename='$filename'><lines>$($lines -join '')</lines></class></classes></package>"
        }
        if (!$case.NoReport) {
            $reportDirectory = Join-Path $results $reportIndex
            New-Item -ItemType Directory -Path $reportDirectory -Force | Out-Null
            Set-Content -LiteralPath (Join-Path $reportDirectory 'coverage.cobertura.xml') -Value (
                "<coverage><sources><source>$source</source></sources><packages>$($packages -join '')</packages></coverage>")
        }
    }

    # Expected failing fixtures are subprocesses so they exercise the real CLI exit status.
    $ErrorActionPreference = 'Continue'
    $output = & $shell -NoProfile -ExecutionPolicy Bypass -File $checker -ResultsDirectory $results -SourceRoot $root 2>&1
    $actual = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if (($actual -eq 0) -ne ($case.Expected -eq 0)) {
        throw "Coverage gate regression $($case.Name). Exit $actual. $output"
    }
    Write-Output "PASS $($case.Name) (exit $actual)"
}
Write-Output "Coverage gate regression tests passed: $($cases.Count)"
