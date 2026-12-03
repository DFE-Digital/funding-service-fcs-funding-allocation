# Separation Steps

1. Computed the transitive ProjectReference closure for FCS.Core projects (13 projects).
2. Created the new repo folder and copied FCS.Core plus .githooks, .gitignore and .gitattributes.
3. Removed the dependency ProjectReferences from FundingAllocation.csproj.
4. Iteratively copied only the source files FundingAllocation needs into FCS.Core/FundingAllocation/Shared.
5. Fixed namespace, API and package issues (see SEPARATION.md).
6. Embedded PullFundingAllocationsCommand into PullFundingAllocations.
7. Removed the dependency projects from FCS.Core.sln and deleted the intermediate Shared folder.
8. Built with msbuild (succeeded) and ran FundingAllocation.Tests.
9. Committed.
