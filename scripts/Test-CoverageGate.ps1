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
    @{ Name = 'DifferentSourceRootsAreMerged'; Hits = 50; Complement = $true; DifferentRoots = $true; Expected = 0 },
    @{ Name = 'VirtualGeneratedSourceIsIgnored'; Hits = 81; GeneratedSource = $true; SourceInSrc = $true; Expected = 0 },
    @{ Name = 'EmittedGeneratedSourceIsIgnored'; Hits = 81; GeneratedSource = $true; EmitGenerated = $true; Expected = 0 },
    @{ Name = 'MissingRealSourceFails'; Hits = 100; MissingSource = $true; Expected = 1; ErrorText = 'Coverage source cannot be resolved uniquely: src/MegaMaintenance.Api/Missing.g.cs' },
    @{ Name = 'AmbiguousRealSourceFails'; Hits = 100; AmbiguousSource = $true; Expected = 1; ErrorText = 'Coverage source cannot be resolved uniquely: src/MegaMaintenance.Api/Example.cs' }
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
        $sourceInSrc = $case.SourceInSrc -or ($case.DifferentRoots -and $reportIndex -eq 1)
        if ($sourceInSrc) { $source = Join-Path $root 'src' }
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
            if ($sourceInSrc) { $filename = "MegaMaintenance.$layer/Example.cs" }
            $classes = "<class filename='$filename'><lines>$($lines -join '')</lines></class>"
            if ($layer -eq 'Api' -and $case.GeneratedSource) {
                $generated = 'MegaMaintenance.Api/obj/Release/net10.0/Microsoft.Extensions.Logging.Generators/Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator/LoggerMessage.g.cs'
                if ($case.EmitGenerated) { $generated = 'MegaMaintenance.Api/obj/Emitted.g.cs' }
                if (!$sourceInSrc) { $generated = "src/$generated" }
                if ($case.EmitGenerated) {
                    $generatedFile = Join-Path $source $generated
                    New-Item -ItemType Directory -Path (Split-Path -Parent $generatedFile) -Force | Out-Null
                    Set-Content -LiteralPath $generatedFile -Value '// Synthetic generated coverage fixture'
                }
                $classes += "<class filename='$generated'><lines><line number='1' hits='0' /></lines></class>"
            }
            if ($layer -eq 'Api' -and $case.MissingSource) {
                $classes += "<class filename='src/MegaMaintenance.Api/Missing.g.cs'><lines><line number='1' hits='1' /></lines></class>"
            }
            $packages += "<package name='MegaMaintenance.$layer'><classes>$classes</classes></package>"
        }
        if (!$case.NoReport) {
            $sources = "<source>$source</source>"
            if ($case.AmbiguousSource) {
                $other = Join-Path $root 'other'
                $otherApi = Join-Path $other 'src/MegaMaintenance.Api'
                New-Item -ItemType Directory -Path $otherApi -Force | Out-Null
                Set-Content -LiteralPath (Join-Path $otherApi 'Example.cs') -Value '// A second matching file'
                $sources += "<source>$other</source>"
            }
            $reportDirectory = Join-Path $results $reportIndex
            New-Item -ItemType Directory -Path $reportDirectory -Force | Out-Null
            Set-Content -LiteralPath (Join-Path $reportDirectory 'coverage.cobertura.xml') -Value (
                "<coverage><sources>$sources</sources><packages>$($packages -join '')</packages></coverage>")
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
    if ($case.ErrorText) {
        # Check the exception before PowerShell formats it for the terminal.
        $message = try {
            & $checker -ResultsDirectory $results -SourceRoot $root | Out-Null
        }
        catch {
            $_.Exception.Message
        }
        if ($message -cne $case.ErrorText) {
            throw "Coverage gate regression $($case.Name). Expected '$($case.ErrorText)', received '$message'."
        }
    }
    Write-Output "PASS $($case.Name) (exit $actual)"
}
Write-Output "Coverage gate regression tests passed: $($cases.Count)"
