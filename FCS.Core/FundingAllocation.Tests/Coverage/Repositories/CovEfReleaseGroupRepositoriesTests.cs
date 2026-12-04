namespace FundingAllocation.Tests.Coverage.Repositories
{
    using System;
    using System.Linq;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Dto;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using EndpointReleaseGroupRepository = global::FundingAllocation.Endpoints.ReleaseGroup.Repositories.ReleaseGroupRepository;
    using ReleaseGroupFundingAllocationRepository = global::FundingAllocation.Endpoints.ReleaseGroup.Repositories.ReleaseGroupFundingAllocationRepository;
    using SetToReleasedReleaseGroupRepository = global::FundingAllocation.Endpoints.ReleaseGroupSetToReleased.Repositories.ReleaseGroupRepository;
    using SharedReleaseGroupRepository = global::FundingAllocation.Repositories.ReleaseGroupRepository;

    internal static class CovEfReleaseGroupSeeding
    {
        public static int SeedRg(this CovEfDatabase db, ReleaseGroup releaseGroup)
        {
            db.Seed(c => c.ReleaseGroups.Add(releaseGroup));
            return releaseGroup.Id;
        }
    }

    [TestClass]
    public class CovEfReleaseGroupFundingAllocationRepositoryTests
    {
        private CovEfDatabase _db;

        [TestInitialize]
        public void Setup() => _db = new CovEfDatabase();

        private ReleaseGroupFundingAllocationRepository Repo() => new ReleaseGroupFundingAllocationRepository(_db.NewContext());

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingAllocationForId_LoadsGraph()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0"));
                CovEfData.AddProviderGraph(c, "A-1-1_0", "PF-1-1_0", ("L1", false, 3m), ("L2", true, 4m));
            });

            var fa = await Repo().GetFundingAllocationForId("A-1-1_0");

            fa.GetFundingAllocationLines().Should().HaveCount(2);
            fa.GetTotalPlannedValue().Should().Be(7m);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingAllocationsWithOfInterestLinesForIds_RemovesLinesOfNoInterest()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0"));
                c.FundingAllocations.Add(CovEfData.Fa("A-2-1_0"));
                CovEfData.AddProviderGraph(c, "A-1-1_0", "PF-1-1_0", ("L1", false, 3m), ("L2", true, 4m));
            });

            var result = await Repo().GetFundingAllocationsWithOfInterestLinesForIds(new[] { "A-1-1_0" });

            result.Should().ContainSingle();
            result[0].GetFundingAllocationLines().Select(l => l.FundingLineCode).Should().Equal("L1");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task UpdateFundingAllocationsWithContractId_SetsContractForRequestedIds()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0"));
                c.FundingAllocations.Add(CovEfData.Fa("A-2-1_0"));
            });

            await Repo().UpdateFundingAllocationsWithContractId(new[] { "A-2-1_0" }, 12);

            _db.Query(c => c.FundingAllocations.OrderBy(f => f.FundingId).Select(f => f.ContractId).ToList()).Should().Equal(null, 12);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingAllocationGroupingInfos_JoinsProviderFundingDetails()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0"));
                c.FundingAllocations.Add(CovEfData.Fa("A-2-1_0"));
                CovEfData.AddProviderGraph(c, "A-1-1_0", "PF-1-1_0", ("L1", false, 1m));
            });

            var result = await Repo().GetFundingAllocationGroupingInfos(new[] { "A-1-1_0", "A-2-1_0" });

            var info = result.Should().ContainSingle().Subject;
            info.FundingId.Should().Be("A-1-1_0");
            info.AllocationFundingStreamCode.Should().Be("AS");
            info.AllocationPeriodId.Should().Be("AY-2223");
            info.ContractingUkprn.Should().Be("10000001");
            info.ProviderType.Should().Be("Academy");
            info.ProviderSubType.Should().Be("FreeSchool");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetReleaseGroupIds_ReturnsDistinctIds()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0", releaseGroupId: 5));
                c.FundingAllocations.Add(CovEfData.Fa("A-2-1_0", releaseGroupId: 5));
                c.FundingAllocations.Add(CovEfData.Fa("A-3-1_0", releaseGroupId: 6));
                c.FundingAllocations.Add(CovEfData.Fa("A-4-1_0", releaseGroupId: 7));
            });

            (await Repo().GetReleaseGroupIds(new[] { "A-1-1_0", "A-2-1_0", "A-3-1_0" })).Should().BeEquivalentTo(5, 6);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetMatchingLastApprovedFundingIds_ReturnsHighestApprovedVersionPerName()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0", status: "ContractApproved", subStatus: "ContractApproved"));
                c.FundingAllocations.Add(CovEfData.Fa("A-1-2_0", status: "ContractApproved", subStatus: "ContractApproved"));
                c.FundingAllocations.Add(CovEfData.Fa("A-1-3_0", status: "Parked", subStatus: "AwaitingOutcome"));
                c.FundingAllocations.Add(CovEfData.Fa("B-1-1_5", status: "ContractApproved", subStatus: "ContractApproved"));
                c.FundingAllocations.Add(CovEfData.Fa("C-1-9_0", status: "ContractApproved", subStatus: "ContractApproved"));
            });

            var result = await Repo().GetMatchingLastApprovedFundingIds(new[] { "A-1", "B-1" });

            result.Should().BeEquivalentTo("A-1-2_0", "B-1-1_5");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingAllocationCrmIds_ReturnsCrmIdsOfRequested()
        {
            var crm1 = Guid.NewGuid();
            var crm2 = Guid.NewGuid();
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0", crmEntityId: crm1));
                c.FundingAllocations.Add(CovEfData.Fa("A-2-1_0", crmEntityId: crm2));
            });

            (await Repo().GetFundingAllocationCrmIds(new[] { "A-2-1_0" })).Should().Equal(crm2);
        }
    }

    [TestClass]
    public class CovEfEndpointReleaseGroupRepositoryTests
    {
        private CovEfDatabase _db;

        [TestInitialize]
        public void Setup() => _db = new CovEfDatabase();

        private EndpointReleaseGroupRepository Repo() => new EndpointReleaseGroupRepository(_db.NewContext());

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingIds_ReturnsAllocationsInNamedGroups()
        {
            var rg1 = _db.SeedRg(CovEfData.Rg("RG1"));
            var rg2 = _db.SeedRg(CovEfData.Rg("RG2"));
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0", releaseGroupId: rg1));
                c.FundingAllocations.Add(CovEfData.Fa("A-2-1_0", releaseGroupId: rg1));
                c.FundingAllocations.Add(CovEfData.Fa("A-3-1_0", releaseGroupId: rg2));
                c.FundingAllocations.Add(CovEfData.Fa("A-4-1_0"));
            });

            (await Repo().GetFundingIds(new[] { "RG1" })).Should().BeEquivalentTo("A-1-1_0", "A-2-1_0");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetReleaseInProgressReleaseGroup_ReturnsMatchingInProgressGroupId()
        {
            _db.SeedRg(CovEfData.Rg("RG1", status: "AwaitingRelease"));
            var inProgress = _db.SeedRg(CovEfData.Rg("RG2", status: "ReleaseInProgress"));
            _db.SeedRg(CovEfData.Rg("RG3", status: "ReleaseInProgress", contractType: "OTHER"));

            var result = await Repo().GetReleaseInProgressReleaseGroup("FT", "FP", "FSPG", "CT");

            result.IfNone(-1).Should().Be(inProgress);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetReleaseGroupInfos_AndNameFundingTypeFundingPeriodInfos_ProjectNamedGroups()
        {
            var id1 = _db.SeedRg(CovEfData.Rg("RG1", fundingTypeCode: "FT1", fundingPeriodCode: "FP1"));
            _db.SeedRg(CovEfData.Rg("RG2", fundingTypeCode: "FT2", fundingPeriodCode: "FP2"));

            var infos = await Repo().GetReleaseGroupInfos(new[] { "RG1" });
            var nameInfos = await Repo().GetReleaseGroupNameFundingTypeFundingPeriodInfos(new[] { "RG2" });

            var info = infos.Should().ContainSingle().Subject;
            info.ReleaseGroupId.Should().Be(id1);
            info.FundingTypeCode.Should().Be("FT1");
            info.FundingPeriodCode.Should().Be("FP1");
            var nameInfo = nameInfos.Should().ContainSingle().Subject;
            nameInfo.ReleaseGroupName.Should().Be("RG2");
            nameInfo.FundingTypeCode.Should().Be("FT2");
            nameInfo.FundingPeriodCode.Should().Be("FP2");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task InsertReleaseGroupGroups_PersistsAll()
        {
            await Repo().InsertReleaseGroupGroups(new[] { new ReleaseGroupGroup(1, 10), new ReleaseGroupGroup(1, 11) });

            _db.Query(c => c.ReleaseGroupGroups.Select(g => g.ReleaseGroupId).ToList()).Should().BeEquivalentTo(10, 11);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetReleaseGroupNameValidationResult_SeparatesGroupsWithBulkUploadInProgress()
        {
            _db.SeedRg(CovEfData.Rg("RG1", fundingTypeCode: "FT1", fundingPeriodCode: "FP1"));
            _db.SeedRg(CovEfData.Rg("RG2", fundingTypeCode: "FT2", fundingPeriodCode: "FP2"));
            _db.SeedRg(CovEfData.Rg("RG3", fundingTypeCode: "FT3", fundingPeriodCode: "FP3"));
            _db.Seed(c =>
            {
                c.BulkUploadStatuses.Add(new BulkUploadStatus(Guid.NewGuid(), "FT1", "FP1", "InProgress"));
                c.BulkUploadStatuses.Add(new BulkUploadStatus(Guid.NewGuid(), "FT2", "FP2", "Loaded"));
            });

            var result = await Repo().GetReleaseGroupNameValidationResult(new[] { "RG1", "RG2", "RG3" });

            result.ReleaseGroupNamesWithFundingInfoBulkUploadedInProgress.Should().BeEquivalentTo("RG1");
            result.ValidReleaseGroupNames.Should().BeEquivalentTo("RG2", "RG3");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task UpdateStatus_UpdatesOnlyNamedGroups()
        {
            _db.SeedRg(CovEfData.Rg("RG1"));
            _db.SeedRg(CovEfData.Rg("RG2"));

            await Repo().UpdateStatus(new[] { "RG1" }, ReleaseGroupStatus.ReleaseInProgress);

            _db.Query(c => c.ReleaseGroups.OrderBy(r => r.ReleaseGroupName).Select(r => r.Status).ToList())
                .Should().Equal("ReleaseInProgress", "AwaitingRelease");
        }
    }

    [TestClass]
    public class CovEfSetToReleasedReleaseGroupRepositoryTests
    {
        private CovEfDatabase _db;

        [TestInitialize]
        public void Setup() => _db = new CovEfDatabase();

        private SetToReleasedReleaseGroupRepository Repo() => new SetToReleasedReleaseGroupRepository(_db.NewContext());

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetCrmEntityId_ReturnsStringisedGuid()
        {
            var crmId = Guid.NewGuid();
            _db.SeedRg(CovEfData.Rg("RG1", crmEntityId: crmId));

            (await Repo().GetCrmEntityId("RG1")).Should().Be(crmId.ToString());
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetToReleasedIfNotAlready_TrueOnlyOnFirstRelease()
        {
            _db.SeedRg(CovEfData.Rg("RG1"));

            (await Repo().SetToReleasedIfNotAlready("RG1")).Should().BeTrue();
            (await Repo().SetToReleasedIfNotAlready("RG1")).Should().BeFalse();

            var stored = _db.Query(c => c.ReleaseGroups.Single());
            stored.Status.Should().Be("Released");
            stored.ReleasedDate.Should().NotBeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingTypeFundingPeriod_ReturnsGroupCodes()
        {
            _db.SeedRg(CovEfData.Rg("RG1", fundingTypeCode: "FT9", fundingPeriodCode: "FP9"));

            (await Repo().GetFundingTypeFundingPeriod("RG1")).Should().Be(new FundingTypeFundingPeriod("FT9", "FP9"));
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetReleaseGroupGroupId_ReturnsGroupIdOrZero()
        {
            var rg1 = _db.SeedRg(CovEfData.Rg("RG1"));
            _db.SeedRg(CovEfData.Rg("RG2"));
            _db.Seed(c => c.ReleaseGroupGroups.Add(new ReleaseGroupGroup(55, rg1)));

            (await Repo().GetReleaseGroupGroupId("RG1")).Should().Be(55);
            (await Repo().GetReleaseGroupGroupId("RG2")).Should().Be(0);
        }
    }

    [TestClass]
    public class CovEfSharedReleaseGroupRepositoryTests
    {
        private CovEfDatabase _db;

        [TestInitialize]
        public void Setup() => _db = new CovEfDatabase();

        [TestMethod, TestCategory("UnitTest")]
        public async Task CreateReleaseGroup_ThenGetAwaitingReleaseGroup_FindsIt()
        {
            var crmId = Guid.NewGuid();
            var id = await new SharedReleaseGroupRepository(_db.NewContext()).CreateReleaseGroup("FT", "FP", "FSPG", "CT", crmId, "RG1");

            var result = await new SharedReleaseGroupRepository(_db.NewContext()).GetAwaitingReleaseGroup("FT", "FP", "FSPG", "CT");

            var found = result.IfNone(() => throw new AssertFailedException("expected a release group"));
            found.PaaSId.Should().Be(id);
            found.CrmId.Should().Be(crmId);
            _db.Query(c => c.ReleaseGroups.Single().Status).Should().Be("AwaitingRelease");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetAwaitingReleaseGroup_IgnoresGroupsNotAwaitingRelease()
        {
            _db.SeedRg(CovEfData.Rg("RG1", status: "Released"));

            var result = await new SharedReleaseGroupRepository(_db.NewContext()).GetAwaitingReleaseGroup("FT", "FP", "FSPG", "CT");

            result.IsNone.Should().BeTrue();
        }
    }
}
