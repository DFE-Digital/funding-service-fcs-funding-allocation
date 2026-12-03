# Repository Separation: funding-service-fcs-funding-allocation

## Overview
FCS.Core was separated from funding-service-fcs (copy, not move; remove originals after validation). No dependency .csproj files are carried over: only the source files FCS.Core actually uses were copied into the FundingAllocation project.

## Source
- Repo: https://github.com/DFE-Digital/funding-service-fcs (branch main)

## Folder layout
- FCS.Core/ : FundingAllocation, FundingAllocation.Tests, FundingAllocation.Azure.WebJobsHostSite, FeedReader, PullFundingAllocations, FCS.Core.sln
- FCS.Core/FundingAllocation/Shared/ : dependency source files only (no csproj), grouped by original project: CrossDomain.Integration.Common, .Entities, .Events, .Messages; ContractCreateDomain.Common.Messages; FCS.Worker.Entities (was FCS.Worker.Common); Framework.Logging
- .githooks/ : git hooks copied from the source repo (pre-commit)
- doc/ : separation documentation

## How the dependency files were selected
1. Removed the 7 ProjectReference entries from FundingAllocation.csproj.
2. Built repeatedly. For every unresolved type, copied the file that defines it (only files listed in the original Compile items) until no more were needed.
3. Copied a few whole folders needed implicitly: Entities/Extensions, Messages/Extensions, Framework.Logging Bespoke and NullObjects, Entities/FSCDeliverableStructure.
4. Result: 138 source files instead of about 1,100.

## Code and project changes
- FundingAllocation.csproj: ProjectReferences removed; added PackageReference Newtonsoft.Json 13.0.3, Microsoft.CrmSdk.CoreAssemblies 9.0.2.42, MoreLinq 3.3.2.
- Shared/CrossDomain.Integration.Messages: relative using Extensions now points to SFA.FCT.CrossDomain.Integration.Messages.Extensions; Entities files use SFA.FCT.CrossDomain.Integration.Entities.Extensions.
- Shared/Framework.Logging/Bespoke/AzureTableStore.cs: table.Execute replaced by ExecuteAsync().GetAwaiter().GetResult() (WindowsAzure.Storage 9.x on .NET 6 has no sync Execute).
- CrossDomain.Integration.Common AsA_FctEndpoint.cs and Storage/ not copied: NServiceBus 5 types, unused by FCS.Core, and a duplicate AzureTableStore.
- PullFundingAllocations (net48): ProjectReference removed; Commands/PullFundingAllocationsCommand.cs copied in with the same namespace and type name, so the message type name is unchanged.
- FeedReader.csproj: Newtonsoft.Json 12.0.1 raised to 13.0.3 (avoids a package downgrade error and removes the NU1903 vulnerability warning).
- FundingAllocation.Tests: sfa_FundingAllocationStatus and sfa_FundingAllocationSubStatus enums added under Shared/CrossDomain.Integration.Entities/Xrm/OptionSets (previously reachable only via the old Entities reference).
- FCS.Core.sln: the 7 dependency projects removed.

## Git hooks
Enable with: git config core.hooksPath .githooks

## Build
msbuild FCS.Core\FCS.Core.sln -t:Restore,Build -p:RestorePackagesConfig=true
Result: succeeds, warnings only (for example CS0618 obsolete NServiceBus API in Bootstrapper.cs). PullFundingAllocations (net48, packages.config) needs the msbuild restore; dotnet build alone cannot restore it.

## Tests
FundingAllocation.Tests: 416 total, 309 passed, 107 failed. Sampled failures were environmental: SQL foreign-key errors against a database, CRM 401 Unauthorized, null connection strings. Not compared with a baseline run in the original repo, so confirm there.

## Risks
- The shared source is now duplicated here and in the original repo and can drift. Remove it from the original or republish as a NuGet package.
- Shared code written for .NET Framework 4.8 now compiles as net6.0 inside FundingAllocation. It builds, but behaviour should be verified.
- Do not commit appsettings files containing secrets. A CI appsettings file with live credentials was found outside the repo and should be rotated.

## Follow-ups
1. Create the remote DFE-Digital/funding-service-fcs-funding-allocation and push.
2. Create a CI pipeline (root azure-pipelines.yml was not copied).
3. Run FundingAllocation.Tests with proper configuration and compare with the original repo.
4. Remove FCS.Core from the original repo once validated.
