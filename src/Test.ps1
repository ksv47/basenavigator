# Branch threshold 90% again (decision 09.12.2026, plan item 19): the generated RegexGenerator.g.cs is excluded from the count
# (coverage.runsettings), the remaining gaps are platform-only arms (Linux code measured on Windows) and unreachable guards.
# The headless UI tests run here too on Windows, so this one command is the full local check; elsewhere they are skipped.
param([double]$MinimumLineCoverage = 90, [double]$MinimumBranchCoverage = 90, [switch]$SkipUiTests)
$ErrorActionPreference = 'Stop'
$runDirectory = Join-Path $PSScriptRoot ('TestResults/' + [Guid]::NewGuid().ToString('N'))
dotnet test (Join-Path $PSScriptRoot 'StartManager.Tests') -c Release '--collect:XPlat Code Coverage' --settings (Join-Path $PSScriptRoot 'coverage.runsettings') --results-directory $runDirectory --nologo
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
$report = Get-ChildItem -LiteralPath $runDirectory -Recurse -Filter coverage.cobertura.xml | Select-Object -First 1
if (!$report) { throw 'Coverage report not found.' }
[xml]$coverage = Get-Content -LiteralPath $report.FullName
$culture = [Globalization.CultureInfo]::InvariantCulture
$lines = [double]::Parse($coverage.coverage.'line-rate', $culture) * 100
$branches = [double]::Parse($coverage.coverage.'branch-rate', $culture) * 100
Write-Host ('Core coverage: lines {0:N2}%, branches {1:N2}%' -f $lines, $branches)
Write-Host $report.FullName
if ($lines -lt $MinimumLineCoverage -or $branches -lt $MinimumBranchCoverage) { throw 'Coverage below configured threshold.' }
if ($SkipUiTests -or $env:OS -ne 'Windows_NT') {
    Write-Host 'Headless UI tests: skipped (they run on Windows only).'
    return
}
dotnet test (Join-Path $PSScriptRoot 'StartManager.UiTests') -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'UI tests failed.' }
