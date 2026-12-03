# FCS Funding Allocation

> Reads funding allocations from the CFS feed, stores them in SQL and creates or updates contracts and funding allocations in CRM using NServiceBus messaging, for the DfE Funding Service (FCS).

**Status:** Maintenance  
**Owning team:** FCS  
**Service owner:** FCS  
**Repository:** https://github.com/DFE-Digital/funding-service-fcs-funding-allocation  
**Documentation:** [doc/SEPARATION.md](doc/SEPARATION.md)

## Overview

This repository holds the FCS funding allocation code (FCS.Core), separated from [funding-service-fcs](https://github.com/DFE-Digital/funding-service-fcs). It reads allocations from the CFS API feed, persists them, and creates and updates the related contracts and allocations in CRM. [TODO: confirm intended users and what is out of scope.]

### Key capabilities

- Read funding allocations from the CFS feed (FeedReader and handlers)
- Store and release funding allocations and release groups in SQL (EF Core)
- Create, update and amend contracts and funding allocations in CRM through NServiceBus handlers

## Quick start

1. Install the [prerequisites](#prerequisites).
2. Clone the repository and enable the git hooks:
   ```bash
   git clone https://github.com/DFE-Digital/funding-service-fcs-funding-allocation.git
   cd funding-service-fcs-funding-allocation
   git config core.hooksPath .githooks
   ```
3. Set up local configuration as described in [Configuration and secrets](#configuration-and-secrets).
4. Restore and build. MSBuild is needed because PullFundingAllocations uses packages.config:
   ```bash
   msbuild FCS.Core\FCS.Core.sln -t:Restore,Build -p:RestorePackagesConfig=true
   ```
5. Run the tests: `dotnet test FCS.Core\FundingAllocation.Tests\FundingAllocation.Tests.csproj`
6. [TODO: document how to start the WebJobs host locally (FundingAllocation.Azure.WebJobsHostSite) and the expected health check or behaviour.]

## Prerequisites

| Requirement | Supported version | Notes |
| --- | --- | --- |
| Visual Studio / MSBuild | 2022 (17.x) | With .NET Framework 4.8 targeting pack |
| .NET SDK | 6.0 and 8.0 | FundingAllocation is net6.0; tests, FeedReader and the host site are net8.0 |
| SQL Server | 2016 or later (EF Core 6 supported; confirm the minimum with the team), or LocalDB | Database with the FundingAllocation schema (CI database or LocalDB) |
| SQL Server Management Studio (optional) | 18.12.1 | Tool for browsing the database. This is the SSMS version, not the SQL Server version |
| Docker or Podman | Current | Required by the pre-commit secret scan |
| Access | CI environment access | CI keys for SQL, Service Bus, storage, CRM and CFS. Ask the team |

## Configuration and secrets

Names and purposes only. Never commit real values.

| Setting | Purpose | Required | Local example |
| --- | --- | --- | --- |
| `ConnectionStrings:NServiceBus/Persistence` | SQL database for NServiceBus persistence and allocation data | Yes | `Data Source=(localdb)\MSSQLLocalDB;Initial Catalog=fct-database-debug;Integrated Security=True;` |
| `ConnectionStrings:NServiceBus/Transport` | Azure Service Bus transport | CI/deployed | [secret] |
| `ConnectionStrings:NServiceBus/License` | NServiceBus licence | CI/deployed | [secret] |
| `ConnectionStrings:StorageConnectionString` | Azure storage (contracts, logging) | Yes | [secret] |
| `ConnectionStrings:ContractManagementDbContext`, `PaymentGenerationDbContext`, `AllocationDeliveryDBContext` | EF Core database contexts | CI/deployed | [secret] |
| `CRM:AADInstance`, `Tenant`, `ClientId`, `AppKey`, `ResourceId` | Dynamics CRM authentication and endpoint | Yes | `AppKey` is a secret |
| `Cfs:AADInstance`, `Tenant`, `ClientId`, `ClientSecret`, `Scope`, `RootUrl` | CFS API authentication and endpoint | Yes | `ClientSecret` is a secret |
| `ErrorWebhook:Url:General`, `Url:Cfs_Read`, `ShouldSend` | Error notification webhooks | No | empty |
| `StorageTableSuffix`, `ContractManagementServiceUrl` | Environment suffix and service URL | CI/deployed | `CI` |

- Settings files: `FCS.Core/FundingAllocation.Tests/appsettings.json`, `appsettings.CI.json`, `appsettings.DCI.json`, and `appsettings.json` in `FundingAllocation` and `FeedReader`. Committed files hold empty or placeholder values only.
- For local integration tests, put real CI keys in your local `appsettings.CI.json` and `appsettings.json` and do not commit them. Consider `git update-index --skip-worktree <file>` to avoid accidents.
- Obtain secrets from [TODO: approved secret manager / access process].
- Never commit secrets, tokens, connection strings or personal data. The pre-commit hook scans for them.

## Architecture

- **Entry points:** NServiceBus message handlers hosted in an Azure WebJob (FundingAllocation.Azure.WebJobsHostSite); FeedReader; PullFundingAllocations console app, which sends PullFundingAllocationsCommand
- **Core components:** FundingAllocation (handlers in Endpoints, Repositories, Services, DataStore with EF Core and SQL scripts)
- **Data stores:** SQL Server; Azure Table and Blob storage
- **Integrations:** CFS API (feed), Dynamics CRM, Azure Service Bus
- **Authentication and authorization:** Azure AD client credentials for CRM and CFS
- **Architecture diagram and ADRs:** [TODO: add links]
- **Shared code:** `FCS.Core/FundingAllocation/Shared` holds source files copied from other FCS projects (CrossDomain.Integration.*, ContractCreateDomain.Common.Messages, FCS.Worker.Entities, Framework.Logging). There are no separate projects for them. See [doc/SEPARATION.md](doc/SEPARATION.md).

## Repository structure

| Path | Purpose |
| --- | --- |
| `FCS.Core/FundingAllocation` | Main library (net6.0) |
| `FCS.Core/FundingAllocation/Shared` | Copied shared source (no csproj) |
| `FCS.Core/FundingAllocation.Azure.WebJobsHostSite` | Azure WebJobs host (net8.0) |
| `FCS.Core/FeedReader` | CFS feed reader (net8.0) |
| `FCS.Core/PullFundingAllocations` | Console app (.NET Framework 4.8) |
| `FCS.Core/FundingAllocation.Tests` | Unit and integration tests (net8.0) |
| `.githooks` | Pre-commit secret scan |
| `doc` | Separation documentation |

## Development workflow

1. Start from the default branch: `main`.
2. Create a short-lived branch: [TODO: branch naming convention].
3. Make focused changes with tests and documentation updates.
4. Build and run the tests locally. The pre-commit hook scans staged changes for secrets.
5. Open a pull request ([TODO: PR template]) and link the work item.
6. Obtain [TODO: required approvals] and pass required checks before merging.

**Branch protection:** [TODO]  
**Coding conventions:** [TODO]  
**Contribution guide:** [TODO: CONTRIBUTING.md]

## Build and test

Run from the repository root:

```bash
msbuild FCS.Core\FCS.Core.sln -t:Restore,Build -p:RestorePackagesConfig=true
dotnet test FCS.Core\FundingAllocation.Tests\FundingAllocation.Tests.csproj
```

| Test type | Scope | Dependencies | CI requirement |
| --- | --- | --- | --- |
| Unit | Handlers, services, mapping | Mocks | [TODO] |
| Integration | SQL, CRM, CFS and storage boundaries | CI environment keys | [TODO] |

**Current results (416 tests):** without environment settings 309 pass and 107 fail. With CI settings 394 pass and 22 fail. The same 22 tests fail in the original funding-service-fcs repository (mostly 401 Unauthorized and missing data). See [doc/SEPARATION.md](doc/SEPARATION.md).

**Coverage and quality expectations:** [TODO]

## CI/CD and deployment

- **CI workflow:** [TODO: no pipeline in this repository yet. The original repository root azure-pipelines.yml was not copied]
- **Build artefact:** [TODO]
- **Deployment workflow:** [TODO: link and approval process]
- **Promotion strategy:** [TODO]
- **Rollback:** [TODO: link to runbook]

| Environment | Purpose | Deployment trigger | URL / access |
| --- | --- | --- | --- |
| Development | [TODO] | [TODO] | [TODO] |
| CI / Test | Integration testing (CI settings files) | [TODO] | [TODO] |
| Production | [TODO] | [TODO] | [TODO] |

## Operations and monitoring

- **Health checks:** [TODO]
- **Logs and dashboards:** Logs are written through the Framework.Logging code to Azure Table storage. [TODO: dashboards]
- **Alerts:** Error webhooks (see Configuration). [TODO: alert routing and severity]
- **Support hours / on-call:** [TODO]
- **Incident management:** [TODO]
- **Backup and recovery:** [TODO]
- **Service-level objectives:** [TODO]

## Troubleshooting

| Symptom | Likely cause / diagnostic | Resolution |
| --- | --- | --- |
| `dotnet build` fails restoring PullFundingAllocations | packages.config project | Use the msbuild command with `-p:RestorePackagesConfig=true` |
| Many tests fail with `ArgumentNullException` (connectionString) or 401 | Empty settings or missing CI keys | Add local CI keys (not committed) |
| Commit blocked by pre-commit hook | Secret detected, or Docker not running | Remove the secret, or start Docker/Podman |

For unresolved issues, contact [TODO: team channel / issue tracker] and include logs with secrets and personal data removed.

## Security and compliance

- Report vulnerabilities through [TODO: private security reporting process]; do not publish sensitive details in public issues.
- Follow [TODO: DfE secure development and dependency management policy].
- A pre-commit Betterleaks scan (`.githooks/pre-commit`) checks staged changes for secrets. Enable it with `git config core.hooksPath .githooks`.
- Known issue: some NuGet packages are old (for example Newtonsoft.Json was upgraded to 13.0.3 in FeedReader, others may need review). [TODO: dependency scanning]

## Contributing

Follow [TODO: CONTRIBUTING.md / team guidance]. Include a clear problem statement, relevant tests, and any documentation or operational impact in each pull request. Reviewers should check: it builds, tests pass, no secrets, README and docs updated if setup or behaviour changed.

## Ownership and support

| Responsibility | Contact / link |
| --- | --- |
| Owning team | [TODO] |
| Technical contact | [TODO] |
| Product / business contact | [TODO] |
| Issue tracker | [TODO] |
| Support / escalation | [TODO] |

## Related documentation

- [Separation from funding-service-fcs](doc/SEPARATION.md)
- [Separation steps](doc/SEPARATION-STEPS.md)

## Licence and usage

[TODO: confirm with the team. This is an internal DfE repository; do not assume it is open source.]

## Documentation maintenance

**Last reviewed:** 2026-12-03  
**Review owner:** FCS

Update this README whenever setup, architecture, build/test commands, deployment, ownership or support processes change. Verify the Quick start instructions on a clean developer environment.
