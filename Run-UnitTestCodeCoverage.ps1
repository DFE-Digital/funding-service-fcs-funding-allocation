<#
.SYNOPSIS
Runs the unit tests of FCS.Core.sln and collects Cobertura code coverage, optionally as an HTML report.

.DESCRIPTION
Reads the solution (FCS.Core\FCS.Core.sln by default), selects the test projects (project names ending in
Test/Tests), locates their built assemblies for the chosen configuration and runs them with dotnet-coverage and
vstest.console using CodeCoverage.runsettings next to the solution.

By default only tests marked [TestCategory("UnitTest")] are run, because the IntegrationTest, TechnicalExploration,
Exploratory and Tooling tests need CI environment keys. Reports are written to <repository root>\TestResults\UnitTestCoverage
unless -OutputDirectory is given. At the end the script prints a summary of the test case counts (from the TRX results),
in-repository production line and branch coverage (excluding test, generated and migration sources), the raw Cobertura
percentage and the path and link to the HTML report. See doc\UNIT-TEST-COVERAGE.md.

The repository root is temporarily mapped to a spare drive letter (subst) while building and testing, so deep clone
or worktree paths stay under the Windows 260-character path limit.

Prerequisites: Visual Studio 2022 (MSBuild and vstest.console), and the global tools
  dotnet tool install --global dotnet-coverage
  dotnet tool install --global dotnet-reportgenerator-globaltool   (only for -Html)

.EXAMPLE
.\Run-UnitTestCodeCoverage.ps1 -Build -Html -Open
Builds the test project, runs the unit tests with coverage, writes an HTML report and opens it in the browser.

.EXAMPLE
.\Run-UnitTestCodeCoverage.ps1 -Html
Uses the existing Debug build output.

.EXAMPLE
.\Run-UnitTestCodeCoverage.ps1 -ListOnly
Lists the test assemblies that would be run.

.EXAMPLE
.\Run-UnitTestCodeCoverage.ps1 -Build -Html -ExcludeInfrastructureTests
Runs every test except the categories that need live infrastructure (also includes uncategorised tests).
#>
[CmdletBinding()]
param(
    # Path to the .sln whose test projects should be run. Defaults to FCS.Core\FCS.Core.sln.
    [string]$Solution,
    [string]$Configuration = "Debug",
    # Defaults to <repository root>\TestResults\UnitTestCoverage.
    [string]$OutputDirectory,
    [switch]$ListOnly,
    # Clean and build the test projects with Visual Studio MSBuild before running tests.
    [switch]$Build,
    # Generate an HTML report (production assemblies only) with ReportGenerator.
    [switch]$Html,
    # Open the HTML report in the default browser when it has been generated (implies -Html).
    [switch]$Open,
    # Run all tests except categories that need live infrastructure, instead of only TestCategory=UnitTest.
    [switch]$ExcludeInfrastructureTests,
    [string]$TestFilter = "TestCategory=UnitTest"
)

$ErrorActionPreference = "Stop"

$repositoryRoot = (Split-Path -Parent $MyInvocation.MyCommand.Path) -replace '^\\\\\?\\', ''
if (-not $Solution) {
    $Solution = Join-Path $repositoryRoot "FCS.Core\FCS.Core.sln"
}
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repositoryRoot "TestResults\UnitTestCoverage"
}
if ($Open) {
    $Html = $true
}

if (-not (Test-Path -LiteralPath $Solution -PathType Leaf)) {
    throw "Solution file was not found: '$Solution'."
}

$solutionPath = (Resolve-Path -LiteralPath $Solution).Path -replace '^\\\\\?\\', ''
$solutionRoot = Split-Path -Parent $solutionPath
$settingsPath = Join-Path $solutionRoot "CodeCoverage.runsettings"
if (-not (Test-Path $settingsPath)) {
    $settingsPath = Join-Path $repositoryRoot "FCS.Core\CodeCoverage.runsettings"
}

$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)

if ($ExcludeInfrastructureTests) {
    $excludedCategories = @("IntegrationTest", "TechnicalExploration", "Exploratory", "Tooling", "EndToEndHelper")
    $TestFilter = ($excludedCategories | ForEach-Object { "TestCategory!=$_" }) -join "&"
}

$testProjects = @(
    Select-String -Path $solutionPath -Pattern '^Project\("\{[^}]+\}"\)\s*=\s*"[^"]*",\s*"([^"]+\.csproj)"' |
        ForEach-Object { [System.IO.Path]::GetFullPath((Join-Path $solutionRoot $_.Matches[0].Groups[1].Value)) } |
        Where-Object { (Split-Path -Leaf $_) -match '(?i)Tests?\.csproj$' -and (Test-Path $_) } |
        Sort-Object -Unique
)

if ($testProjects.Count -eq 0) {
    throw "No test projects (*Test.csproj / *Tests.csproj) were found in '$solutionPath'."
}

function Find-TestAssemblies {
    foreach ($projectFile in $testProjects) {
        $projectDirectory = Split-Path -Parent $projectFile
        $assemblyName = ([xml](Get-Content -LiteralPath $projectFile)).Project.PropertyGroup.AssemblyName |
            Where-Object { $_ } | Select-Object -First 1
        if (-not $assemblyName) {
            $assemblyName = [System.IO.Path]::GetFileNameWithoutExtension($projectFile)
        }

        $outputPath = Join-Path $projectDirectory "bin\$Configuration"
        $assembly = Get-ChildItem -Path $outputPath -File -Filter "$assemblyName.dll" -Recurse -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 1
        if ($assembly) {
            $assembly
        }
        else {
            Write-Warning "Built assembly not found for $(Split-Path -Leaf $projectFile) under '$outputPath'. Build it first (or use -Build)."
        }
    }
}

if ($ListOnly) {
    $assemblies = @(Find-TestAssemblies)
    Write-Host "Found $($assemblies.Count) test assemblies:"
    $assemblies | ForEach-Object { Write-Host "  $($_.FullName)" }
    Write-Host "Test filter: $TestFilter"
    return
}

$coverageCommand = Get-Command "dotnet-coverage" -ErrorAction SilentlyContinue
if (-not $coverageCommand) {
    throw "dotnet-coverage was not found. Install it with: dotnet tool install --global dotnet-coverage"
}

$vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
$vstestPath = Get-Command "vstest.console.exe" -ErrorAction SilentlyContinue |
    Select-Object -First 1 -ExpandProperty Source
if (-not $vstestPath -and (Test-Path $vswhere)) {
    $vstestPath = & $vswhere -latest -products * -find "Common7\IDE\CommonExtensions\Microsoft\TestWindow\vstest.console.exe" |
        Select-Object -First 1
}
if (-not $vstestPath) {
    throw "vstest.console.exe was not found. Install Visual Studio 2022 with the .NET desktop build tools and test platform."
}

if (-not (Test-Path $settingsPath)) {
    throw "Coverage settings file was not found: '$settingsPath'."
}

if ($Build) {
    $msbuild = if (Test-Path $vswhere) {
        # Prefer Visual Studio 2022 (17.x), which the README lists as the supported version.
        $found = & $vswhere -latest -version "[17.0,18.0)" -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
        if (-not $found) {
            $found = & $vswhere -latest -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
        }
        $found
    }
    if (-not $msbuild) {
        throw "MSBuild.exe was not found (vswhere). Install Visual Studio 2022 with MSBuild."
    }
}

New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$reportPath = Join-Path $OutputDirectory "unit-test-coverage.cobertura.xml"
$logPath = Join-Path $OutputDirectory "dotnet-coverage.log"
$resultsPath = Join-Path $OutputDirectory "TestResults"
$htmlPath = Join-Path $OutputDirectory "html"
$trxFileName = "unit-tests.trx"
$trxPath = Join-Path $resultsPath $trxFileName
New-Item -ItemType Directory -Path $resultsPath -Force | Out-Null
Remove-Item -LiteralPath $reportPath -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $trxPath -Force -ErrorAction SilentlyContinue

# Map the repository root to a temporary drive letter so deep clone/worktree paths stay under the Windows path limit.
$usedDriveNames = @(Get-PSDrive -PSProvider FileSystem | ForEach-Object { $_.Name })
$mappedDrive = $null
foreach ($candidateDrive in @("Z", "Y", "X", "W", "V", "U", "T", "S", "R", "Q", "P", "O", "N")) {
    if ($usedDriveNames -contains $candidateDrive) {
        continue
    }

    $driveName = "$candidateDrive`:"
    & subst.exe $driveName $repositoryRoot
    if ($LASTEXITCODE -eq 0 -and (Test-Path "$driveName\")) {
        $mappedDrive = $driveName
        break
    }
}

if (-not $mappedDrive) {
    throw "Could not create a temporary short drive mapping for '$repositoryRoot'. Free a drive letter from Z: through N: and try again."
}

$mappedDrivePrefix = "$mappedDrive\"
function ConvertTo-ShortPath([string]$path) {
    if ($path.StartsWith($repositoryRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        return Join-Path $mappedDrivePrefix $path.Substring($repositoryRoot.Length).TrimStart("\")
    }
    return $path
}

Push-Location $mappedDrivePrefix
try {
    if ($Build) {
        # Only the test projects (and their references) are built, so the .NET Framework PullFundingAllocations
        # console app (packages.config) is not needed to collect coverage. PathMap keeps the real repository
        # path in the PDBs so the coverage report points at the real source files.
        Write-Host "Cleaning and building $($testProjects.Count) test project(s) from $solutionPath ($Configuration)..."
        $pathMap = "/p:PathMap=$mappedDrivePrefix=$($repositoryRoot.TrimEnd('\'))\"
        foreach ($testProject in $testProjects) {
            & $msbuild (ConvertTo-ShortPath $testProject) /restore /t:Clean /m /v:q /nologo "/p:Configuration=$Configuration"
            if ($LASTEXITCODE -ne 0) { throw "MSBuild clean failed for $testProject with exit code $LASTEXITCODE." }
        }
        foreach ($testProject in $testProjects) {
            & $msbuild (ConvertTo-ShortPath $testProject) /restore /t:Build /m /v:q /nologo "/p:Configuration=$Configuration" $pathMap
            if ($LASTEXITCODE -ne 0) { throw "MSBuild build failed for $testProject with exit code $LASTEXITCODE." }
        }
    }

    $assemblies = @(Find-TestAssemblies)
    if ($assemblies.Count -eq 0) {
        throw "No built test assemblies were found for '$solutionPath' (configuration '$Configuration'). Build the solution first or use -Build."
    }

    Write-Host "Found $($assemblies.Count) test assemblies:"
    $assemblies | ForEach-Object { Write-Host "  $($_.FullName)" }
    Write-Host "Test filter: $TestFilter"

    $vstestArguments = @(
        $assemblies | ForEach-Object { ConvertTo-ShortPath $_.FullName }
        "/TestCaseFilter:$TestFilter"
        "/ResultsDirectory:$resultsPath"
        "/Logger:Console;Verbosity=normal"
        "/Logger:trx;LogFileName=$trxFileName"
    )

    & $coverageCommand.Source collect `
        --settings (ConvertTo-ShortPath $settingsPath) `
        --output $reportPath `
        --output-format cobertura `
        --log-file $logPath `
        --log-level Info `
        $vstestPath @vstestArguments

    $testExitCode = $LASTEXITCODE
    if (-not (Test-Path $reportPath)) {
        throw "Coverage collection did not produce a report. See '$logPath'."
    }

    if ($Html) {
        $reportGeneratorArguments = @(
            "-reports:$reportPath"
            "-targetdir:$htmlPath"
            "-reporttypes:Html;MarkdownSummaryGithub;TextSummary"
            "-assemblyfilters:-*Tests;-FluentAssertions*;-NServiceBus.*;-AutoFixture*;-Moq;-Castle.Core;-Polly;-Dapper"
            "-classfilters:-*.Migrations.*;-*.Migrations"
            "-filefilters:-*.Designer.cs;-*.g.cs;-*.generated.cs;-*Tests\*;-*Migrations\*"
        )

        # Prefer running the global tool's DLL through dotnet: the reportgenerator.exe shim in the user profile
        # can be blocked by application control policies.
        $reportGeneratorDll = Get-ChildItem -Path (Join-Path $env:USERPROFILE ".dotnet\tools\.store\dotnet-reportgenerator-globaltool") -Recurse -Filter "ReportGenerator.dll" -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match "\\net\d+\.\d+\\" } |
            Sort-Object { $_.FullName -notmatch "\\net8\.0\\" }, FullName |
            Select-Object -First 1

        if ($reportGeneratorDll) {
            & dotnet $reportGeneratorDll.FullName @reportGeneratorArguments
            if ($LASTEXITCODE -ne 0) { throw "ReportGenerator failed with exit code $LASTEXITCODE." }
        }
        elseif (Get-Command "reportgenerator" -ErrorAction SilentlyContinue) {
            & reportgenerator @reportGeneratorArguments
            if ($LASTEXITCODE -ne 0) { throw "ReportGenerator failed with exit code $LASTEXITCODE." }
        }
        else {
            Write-Warning "ReportGenerator not found; skipping HTML. Install: dotnet tool install --global dotnet-reportgenerator-globaltool"
            $Html = $false
        }
    }
}
finally {
    Pop-Location
    & subst.exe $mappedDrive /d
}

$coverageXml = New-Object System.Xml.XmlDocument
$coverageXml.Load($reportPath)
$repositoryRootPrefix = [System.IO.Path]::GetFullPath($repositoryRoot).TrimEnd("\") + "\"
$lineHitsByFile = @{}
$branchesByFile = @{}

foreach ($class in $coverageXml.SelectNodes("//class")) {
    $sourceFile = $class.GetAttribute("filename")
    if ([string]::IsNullOrWhiteSpace($sourceFile)) {
        continue
    }

    if ([System.IO.Path]::IsPathRooted($sourceFile)) {
        $sourcePath = [System.IO.Path]::GetFullPath($sourceFile)
        if ($sourcePath.StartsWith($mappedDrivePrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            $sourcePath = Join-Path $repositoryRoot $sourcePath.Substring($mappedDrivePrefix.Length)
        }
    }
    else {
        $sourcePath = [System.IO.Path]::GetFullPath((Join-Path $repositoryRoot $sourceFile))
    }

    $sourcePath = $sourcePath.Replace("/", "\")
    if (-not $sourcePath.StartsWith($repositoryRootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        continue
    }

    $relativeSourcePath = $sourcePath.Substring($repositoryRootPrefix.Length)
    if ($relativeSourcePath -match "(?i)(^|\\)[^\\]*(?:Tests?|Migrations?)(\\|$)|\.Designer\.cs$|\.g\.cs$|\.generated\.cs$") {
        continue
    }

    if (-not $lineHitsByFile.ContainsKey($sourcePath)) {
        $lineHitsByFile[$sourcePath] = @{}
    }

    if (-not $branchesByFile.ContainsKey($sourcePath)) {
        $branchesByFile[$sourcePath] = @{}
    }

    $fileLineHits = $lineHitsByFile[$sourcePath]
    $fileBranches = $branchesByFile[$sourcePath]
    foreach ($line in $class.SelectNodes("./lines/line")) {
        $lineNumber = 0
        $hits = 0
        if (-not [int]::TryParse($line.GetAttribute("number"), [ref]$lineNumber)) {
            continue
        }
        [void][int]::TryParse($line.GetAttribute("hits"), [ref]$hits)

        if (-not $fileLineHits.ContainsKey($lineNumber) -or $hits -gt $fileLineHits[$lineNumber]) {
            $fileLineHits[$lineNumber] = $hits
        }

        # condition-coverage looks like "50% (1/2)".
        $conditionMatch = [regex]::Match($line.GetAttribute("condition-coverage"), "\((\d+)/(\d+)\)")
        if ($conditionMatch.Success) {
            $branchCovered = [int]$conditionMatch.Groups[1].Value
            $branchTotal = [int]$conditionMatch.Groups[2].Value
            if (-not $fileBranches.ContainsKey($lineNumber) -or $branchCovered -gt $fileBranches[$lineNumber][0]) {
                $fileBranches[$lineNumber] = @($branchCovered, $branchTotal)
            }
        }
    }
}

$coveredProductionLines = 0
$totalProductionLines = 0
foreach ($fileLineHits in $lineHitsByFile.Values) {
    foreach ($hits in $fileLineHits.Values) {
        $totalProductionLines++
        if ($hits -gt 0) {
            $coveredProductionLines++
        }
    }
}

if ($totalProductionLines -eq 0) {
    throw "No in-repository production source lines were found in '$reportPath'."
}

$coveredProductionBranches = 0
$totalProductionBranches = 0
foreach ($fileBranches in $branchesByFile.Values) {
    foreach ($branch in $fileBranches.Values) {
        $coveredProductionBranches += $branch[0]
        $totalProductionBranches += $branch[1]
    }
}

$productionLineCoverage = 100.0 * $coveredProductionLines / $totalProductionLines
$productionBranchCoverage = if ($totalProductionBranches -gt 0) { 100.0 * $coveredProductionBranches / $totalProductionBranches } else { 0.0 }
$rawLineCoverage = 100.0 * [double]$coverageXml.DocumentElement.GetAttribute("line-rate")

# Test outcome counts come from the TRX written by VSTest.
$testCounts = $null
if (Test-Path -LiteralPath $trxPath) {
    $trxXml = New-Object System.Xml.XmlDocument
    $trxXml.Load($trxPath)
    $counters = $trxXml.GetElementsByTagName("Counters") | Select-Object -First 1
    if ($counters) {
        $total = [int]$counters.GetAttribute("total")
        $executed = [int]$counters.GetAttribute("executed")
        $testCounts = [pscustomobject]@{
            Total   = $total
            Passed  = [int]$counters.GetAttribute("passed")
            Failed  = [int]$counters.GetAttribute("failed") + [int]$counters.GetAttribute("error") + [int]$counters.GetAttribute("timeout") + [int]$counters.GetAttribute("aborted")
            Skipped = [Math]::Max(0, $total - $executed) + [int]$counters.GetAttribute("notExecuted")
        }
    }
}

$htmlIndex = Join-Path $htmlPath "index.html"
$separator = "=" * 78
$summaryColour = if ($testExitCode -eq 0) { "Green" } else { "Red" }
Write-Host ""
Write-Host $separator -ForegroundColor $summaryColour
Write-Host " UNIT TEST COVERAGE SUMMARY - $(Split-Path -Leaf $solutionPath)" -ForegroundColor $summaryColour
Write-Host $separator -ForegroundColor $summaryColour
Write-Host (" Test filter        : {0}" -f $TestFilter)
if ($testCounts) {
    Write-Host (" Test cases         : {0:N0} total | {1:N0} passed | {2:N0} failed | {3:N0} skipped" -f $testCounts.Total, $testCounts.Passed, $testCounts.Failed, $testCounts.Skipped) -ForegroundColor $summaryColour
}
else {
    Write-Host " Test cases         : (TRX results not found)" -ForegroundColor Yellow
}
Write-Host (" Line coverage      : {0:N2}% ({1:N0} of {2:N0} production lines)" -f $productionLineCoverage, $coveredProductionLines, $totalProductionLines) -ForegroundColor Cyan
Write-Host (" Branch coverage    : {0:N2}% ({1:N0} of {2:N0} production branches)" -f $productionBranchCoverage, $coveredProductionBranches, $totalProductionBranches) -ForegroundColor Cyan
Write-Host (" Raw line coverage  : {0:N2}% (all instrumented sources)" -f $rawLineCoverage)
Write-Host (" Cobertura report   : {0}" -f $reportPath)
Write-Host (" Test results (TRX) : {0}" -f $trxPath)
if ($Html) {
    Write-Host (" HTML report        : {0}" -f $htmlIndex) -ForegroundColor Cyan
    Write-Host (" HTML report (link) : {0}" -f ([System.Uri]$htmlIndex).AbsoluteUri)
}
else {
    Write-Host " HTML report        : not generated (re-run with -Html, add -Open to launch it)"
}
Write-Host " Production lines exclude test projects, generated files and EF migrations."
Write-Host $separator -ForegroundColor $summaryColour

if ($Html -and $Open) {
    Invoke-Item -LiteralPath $htmlIndex
}

if ($testExitCode -ne 0) {
    throw "VSTest returned exit code $testExitCode. The coverage report was generated, but one or more tests failed. See '$logPath'."
}
