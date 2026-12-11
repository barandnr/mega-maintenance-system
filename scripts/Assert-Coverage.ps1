param(
    [Parameter(Mandatory = $true)]
    [string] $ResultsDirectory,
    [string] $SourceRoot,
    [ValidateRange(81, 100)]
    [decimal] $MinimumLineCoverage = 81
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($SourceRoot)) {
    $SourceRoot = Join-Path $PSScriptRoot '..'
}
$layers = @('Domain', 'Application', 'Infrastructure', 'Api')
$reports = @(Get-ChildItem -LiteralPath $ResultsDirectory -Filter 'coverage.cobertura.xml' -Recurse)
if ($reports.Count -eq 0) {
    throw 'No Cobertura reports were found.'
}

# A source line may appear in multiple classes and test runs. Count it once, with OR-ed hits.
$combinedLines = @{}
foreach ($report in $reports) {
    [xml] $coverage = Get-Content -LiteralPath $report.FullName -Raw
    $suiteLines = @{}
    foreach ($package in $coverage.SelectNodes('/coverage/packages/package')) {
        $module = [string] $package.name
        if ($module -notin @($layers | ForEach-Object { "MegaMaintenance.$_" })) {
            throw "Unexpected production module in coverage report: $module"
        }
        $generatedSource = '^(?:src/)?' + [regex]::Escape($module) + '/obj/(?:(?!\.{1,2}/)[^/]+/)*[^/]+\.g(?:\.i)?\.cs$'
        foreach ($class in $package.SelectNodes('classes/class')) {
            $relativeFilename = [string] $class.filename
            # Source generators can report virtual paths under obj even when no file was emitted.
            if ($relativeFilename.Replace('\', '/') -match $generatedSource) { continue }
            $candidates = @($coverage.SelectNodes('/coverage/sources/source') | ForEach-Object {
                $candidate = [IO.Path]::GetFullPath((Join-Path $_.InnerText $relativeFilename))
                if (Test-Path -LiteralPath $candidate -PathType Leaf) { $candidate }
            } | Select-Object -Unique)
            if ($candidates.Count -ne 1) {
                throw "Coverage source cannot be resolved uniquely: $relativeFilename"
            }
            $filename = $candidates[0].Replace('\', '/')
            foreach ($line in $class.SelectNodes('lines/line')) {
                $key = "$module|$filename|$($line.number)"
                $hit = [long] $line.hits -gt 0
                $suiteLines[$key] = $suiteLines[$key] -or $hit
                $combinedLines[$key] = $combinedLines[$key] -or $hit
            }
        }
    }
    $suiteCovered = @($suiteLines.Values | Where-Object { $_ }).Count
    Write-Output "Report $($report.FullName): $suiteCovered / $($suiteLines.Count) lines covered"
}

$failures = @()
foreach ($layer in $layers) {
    $keys = @($combinedLines.Keys | Where-Object { $_.StartsWith("MegaMaintenance.$layer|") })
    if ($keys.Count -eq 0) {
        # Fail closed when a previously empty layer gains source but disappears from reports.
        $projectDirectory = Join-Path $SourceRoot "src/MegaMaintenance.$layer"
        $sourceFiles = @(Get-ChildItem -LiteralPath $projectDirectory -Filter '*.cs' -Recurse |
            Where-Object { $_.FullName -notmatch '[/\\](obj|bin)[/\\]' })
        if ($sourceFiles.Count -gt 0) {
            $failures += "$layer has source files but no measured lines."
        }
        else {
            Write-Output "$layer N/A - no measurable source code yet"
        }
        continue
    }

    $covered = @($keys | Where-Object { $combinedLines[$_] }).Count
    $percentage = 100 * [decimal] $covered / $keys.Count
    Write-Output ("{0} {1:F2}% ({2}/{3})" -f $layer, $percentage, $covered, $keys.Count)
    if ($layer -in @('Domain', 'Application') -and $percentage -lt $MinimumLineCoverage) {
        $failures += "$layer is below $MinimumLineCoverage%."
    }
}

if ($combinedLines.Count -eq 0) {
    throw 'No production lines were measured.'
}
$totalCovered = @($combinedLines.Values | Where-Object { $_ }).Count
$totalPercentage = 100 * [decimal] $totalCovered / $combinedLines.Count
Write-Output ("Backend {0:F2}% ({1}/{2}), minimum {3}%" -f
    $totalPercentage, $totalCovered, $combinedLines.Count, $MinimumLineCoverage)
if ($totalPercentage -lt $MinimumLineCoverage) {
    $failures += "Backend is below $MinimumLineCoverage%."
}
if ($failures.Count -gt 0) {
    throw ($failures -join ' ')
}
Write-Output 'Coverage gate passed.'
