# Unit test coverage report

This guide explains how to run the unit tests for `FCS.Core\FCS.Core.sln` with code coverage on your own machine and how to view the HTML coverage report.

**View the report:** [TestResults/UnitTestCoverage/html/index.html](../TestResults/UnitTestCoverage/html/index.html). The report is generated locally and is git-ignored, so the link only works after you have run the script with `-Html`.

## What the script does

[`Run-UnitTestCodeCoverage.ps1`](../Run-UnitTestCodeCoverage.ps1) is in the repository root. It does the following:

1. Maps the repository root to a temporary drive letter (`subst`, Z: down to N:) so that deep clone or worktree paths stay under the Windows path limit. The mapping is removed when the script finishes.
2. With `-Build`, cleans and builds the test projects (`*Test.csproj` and `*Tests.csproj`) in the solution.
3. Runs the tests with `vstest.console.exe` under `dotnet-coverage`, using the settings in [`FCS.Core/CodeCoverage.runsettings`](../FCS.Core/CodeCoverage.runsettings).
4. With `-Html`, creates an HTML report with ReportGenerator.
5. Prints a summary of the test case counts and the coverage at the command line.

By default only tests marked `[TestCategory("UnitTest")]` are run. These tests need no CI keys, databases or Azure resources. The integration tests (`TestCategory("IntegrationTest")`) are not run.

## Prerequisites

- Windows with Visual Studio 2022. It provides MSBuild and `vstest.console.exe`, which the script finds with `vswhere`.
- The .NET 8 SDK.
- Two .NET global tools:

```powershell
dotnet tool install --global dotnet-coverage
dotnet tool install --global dotnet-reportgenerator-globaltool
```

Make sure `%USERPROFILE%\.dotnet\tools` is on your `PATH`.

## Run the report

Run this from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File .\Run-UnitTestCodeCoverage.ps1 -Build -Html -Open
```

`-ExecutionPolicy Bypass` is only needed if your execution policy blocks unsigned local scripts. A full run with `-Build` takes about 3 to 5 minutes.

### Options

| Option | Description |
| ------ | ----------- |
| `-Build` | Cleans and builds the test projects first. Leave it out to use an existing build. |
| `-Html` | Creates the HTML report in `TestResults\UnitTestCoverage\html`. |
| `-Open` | Opens the HTML report in your default browser. It turns on `-Html` automatically. |
| `-Configuration <name>` | The build configuration. The default is `Debug`. |
| `-Solution <path>` | The solution to use. The default is `FCS.Core\FCS.Core.sln`. |
| `-OutputDirectory <path>` | Where the output is written. The default is `TestResults\UnitTestCoverage`. |
| `-TestFilter <filter>` | A VSTest `/TestCaseFilter` expression. The default is `TestCategory=UnitTest`. |
| `-ExcludeInfrastructureTests` | Runs every test except the IntegrationTest, TechnicalExploration, Exploratory, Tooling and EndToEndHelper categories. |
| `-ListOnly` | Lists the test assemblies and the filter without running anything. |

## Command-line summary

At the end of each run, the script prints a summary like this one:

```text
==============================================================================
 UNIT TEST COVERAGE SUMMARY - FCS.Core.sln
==============================================================================
 Test filter        : TestCategory=UnitTest
 Test cases         : 677 total | 677 passed | 0 failed | 0 skipped
 Line coverage      : 89.23% (7,768 of 8,706 production lines)
 Branch coverage    : 84.50% (1,347 of 1,594 production branches)
 Raw line coverage  : 89.10% (all instrumented sources)
 Cobertura report   : <repo>\TestResults\UnitTestCoverage\unit-test-coverage.cobertura.xml
 Test results (TRX) : <repo>\TestResults\UnitTestCoverage\TestResults\unit-tests.trx
 HTML report        : <repo>\TestResults\UnitTestCoverage\html\index.html
 HTML report (link) : file:///<repo>/TestResults/UnitTestCoverage/html/index.html
 Production lines exclude test projects, generated files and EF migrations.
==============================================================================
```

- **Test cases** come from the TRX results file that VSTest writes.
- **Line coverage** and **branch coverage** count only production source files in this repository. Test projects, generated files (`*.Designer.cs`, `*.g.cs`, `*.generated.cs`) and EF migrations are excluded.
- **Raw line coverage** is the Cobertura figure for every instrumented source file.
- In most terminals you can Ctrl+click the **HTML report (link)** line to open it.

The banner is green when all tests pass and red when any test fails. If a test fails, the reports are still generated, but the script ends with an error and a non-zero exit code.

## Output files

All output is written to `TestResults\UnitTestCoverage`, which is git-ignored:

| File | Contents |
| ---- | -------- |
| [`html/index.html`](../TestResults/UnitTestCoverage/html/index.html) | The HTML coverage report, with per-class and per-line coverage. |
| `html/Summary.txt`, `html/SummaryGithub.md` | Text and Markdown coverage summaries. |
| `unit-test-coverage.cobertura.xml` | Cobertura coverage data, which you can use with other tools such as the VS Code Coverage Gutters extension. |
| `TestResults/unit-tests.trx` | The VSTest results for the run. |
| `dotnet-coverage.log` | The coverage collector log. |

## Current coverage

Measured with `-Build -Html` on the `TestCategory=UnitTest` tests:

| Measure | Result |
| ------- | ------ |
| Unit test cases | 677 (all passing) |
| Production line coverage | 89.23% (7,768 of 8,706 lines) |
| Production branch coverage | 84.50% (1,347 of 1,594 branches) |

Coverage started at 36.17% with 216 unit tests. The unit tests in `FCS.Core\FundingAllocation.Tests\Coverage` raised it without changing any production code. The EF Core repositories are tested with the EF Core InMemory provider (`Microsoft.EntityFrameworkCore.InMemory`, a test-only package).

### Code that is not covered by unit tests

Some production code can only be tested against real infrastructure. It is covered by the integration tests or is not covered at all:

- Repositories, or individual repository methods, that use Dapper, `SqlBulkCopy`, table-valued parameters or raw SQL through `GetDbConnection()`. These need a real SQL Server. Their pure EF Core LINQ methods are unit tested with the InMemory provider.
- Azure Storage classes: `ContractStorage`, `LargeMessageStorageService`, `AzureStorageRepository` and `AzureStorageTable`.
- `OAuthAccessTokenFactory` and `CrmAccessTokenFactory`, which use a static `HttpClient` to call the token endpoint.
- `Program.cs` and `Bootstrapper.cs`, which start the NServiceBus host.
- `FundingNotificationApiTestImpl` and the Azure parts of `LoggerFactory`.
- `internal` members (for example `IsNewAmendment`), because the production project has no `InternalsVisibleTo` for the test project.

## Writing unit tests that count towards coverage

- Put tests in `FCS.Core\FundingAllocation.Tests`. The coverage tests are in the `Coverage` folder, grouped by area.
- Mark each test with `[TestMethod, TestCategory("UnitTest")]`. Tests without this category are not run by the script.
- Unit tests must not need CI keys, network access, SQL Server or Azure. Use Moq, `NServiceBus.Testing` (`TestableMessageHandlerContext`), a fake `HttpMessageHandler` and the EF Core InMemory provider.

## Troubleshooting

| Problem | Solution |
| ------- | -------- |
| "running scripts is disabled on this system" | Run the script with `powershell -ExecutionPolicy Bypass -File ...`. |
| `dotnet-coverage` is not found | Install the tool (see [Prerequisites](#prerequisites)) and add `%USERPROFILE%\.dotnet\tools` to `PATH`. |
| `reportgenerator.exe` reports "Access is denied" | The script runs `ReportGenerator.dll` through `dotnet` to avoid this. Make sure the global tool is installed. |
| "Could not create a temporary short drive mapping" | Free a drive letter from Z: to N:, or remove an old mapping with `subst <letter>: /d`. |
| "No built test assemblies were found" | Run the script with `-Build`. |
| The HTML link does not open | Run the script with `-Html` first. The report is generated locally and is not committed. |
