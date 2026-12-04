namespace FundingAllocation.Tests.Coverage.Repositories
{
    using System;
    using System.Linq;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Repositories;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    [TestClass]
    public class CovEfFundingAllocationRepositoryTests
    {
        private const string Fa1 = "AS-AY2223-10000001-1_0";
        private const string Fa2 = "AS-AY2223-10000002-1_0";
        private const string Fa3 = "AS-AY2223-10000003-1_0";

        private CovEfDatabase _db;

        [TestInitialize]
        public void Setup() => _db = new CovEfDatabase();

        private FundingAllocationRepository Repo(out DataStore.FundingAllocationContext context)
        {
            context = _db.NewContext();
            return new FundingAllocationRepository(context);
        }

        private void SeedWithGraph()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa(Fa1));
                c.FundingAllocations.Add(CovEfData.Fa(Fa2));
                CovEfData.AddProviderGraph(c, Fa1, "PF-1-1_0", ("L1", false, 10m), ("L2", true, 5m));
            });
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetExistingIdsForPage_ReturnsOnlyIdsAlreadyStored()
        {
            _db.Seed(c => c.FundingAllocations.Add(CovEfData.Fa(Fa1)));
            var repo = Repo(out _);

            var result = await repo.GetExistingIdsForPage(new[] { Fa1, Fa2 });

            result.Should().BeEquivalentTo(Fa1);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingAllocation_LoadsFullGraph()
        {
            SeedWithGraph();
            var repo = Repo(out _);

            var fa = await repo.GetFundingAllocation(Fa1);

            fa.FundingAllocationName.Should().Be("AS-AY2223-10000001");
            fa.ProviderFundingAllocations.Should().ContainSingle();
            var lines = fa.ProviderFundingAllocations.Single().ProviderFunding.FundingAllocationLines;
            lines.Select(l => l.FundingLineCode).Should().BeEquivalentTo("L1", "L2");
            lines.SelectMany(l => l.FundingAllocationProfilePeriods).Sum(p => p.PlannedValue).Should().Be(15m);
            fa.GetTotalPlannedValue().Should().Be(15m);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingAllocation_WhenMissing_Throws()
        {
            var repo = Repo(out _);

            Func<Task> act = () => repo.GetFundingAllocation("missing-1_0");

            await act.Should().ThrowAsync<InvalidOperationException>();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingAllocations_FiltersByIdsAndIncludesPeriods()
        {
            SeedWithGraph();
            var repo = Repo(out _);

            var result = await repo.GetFundingAllocations(new[] { Fa1, Fa3 });

            result.Should().ContainSingle().Which.FundingId.Should().Be(Fa1);
            result.Single().GetFundingAllocationLines().SelectMany(l => l.FundingAllocationProfilePeriods).Should().HaveCount(2);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingAllocationsIncludingProvidersAndLines_IncludesLinesButNotPeriods()
        {
            SeedWithGraph();
            var repo = Repo(out _);

            var result = await repo.GetFundingAllocationsIncludingProvidersAndLines(new[] { Fa1, Fa2 });

            result.Should().HaveCount(2);
            var withGraph = result.Single(fa => fa.FundingId == Fa1);
            withGraph.GetFundingAllocationLines().Should().HaveCount(2);
            withGraph.GetFundingAllocationLines().SelectMany(l => l.FundingAllocationProfilePeriods).Should().BeEmpty();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingAllocationIncludingProviders_IncludesProviderFundingOnly()
        {
            SeedWithGraph();
            var repo = Repo(out _);

            var fa = await repo.GetFundingAllocationIncludingProviders(Fa1);

            var providerFunding = fa.ProviderFundingAllocations.Single().ProviderFunding;
            providerFunding.ProviderType.Should().Be("Academy");
            providerFunding.FundingAllocationLines.Should().BeEmpty();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingAllocationsIncludingProviders_ReturnsMatchingWithProviders()
        {
            SeedWithGraph();
            var repo = Repo(out _);

            var result = await repo.GetFundingAllocationsIncludingProviders(new[] { Fa1 });

            result.Should().ContainSingle().Which.ProviderFundingAllocations.Single().ProviderFunding.ProviderSubType.Should().Be("FreeSchool");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingAllocationCrmId_ReturnsStoredValueOrNull()
        {
            var crmId = Guid.NewGuid();
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa(Fa1, crmEntityId: crmId));
                c.FundingAllocations.Add(CovEfData.Fa(Fa2));
            });
            var repo = Repo(out _);

            (await repo.GetFundingAllocationCrmId(Fa1)).Should().Be(crmId);
            (await repo.GetFundingAllocationCrmId(Fa2)).Should().BeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task UpdateReleaseGroupOnFundingAllocation_UpdatesExistingAndIgnoresMissing()
        {
            _db.Seed(c => c.FundingAllocations.Add(CovEfData.Fa(Fa1)));
            var repo = Repo(out _);

            await repo.UpdateReleaseGroupOnFundingAllocation(Fa1, 42);
            await repo.UpdateReleaseGroupOnFundingAllocation("missing-1_0", 7);

            _db.Query(c => c.FundingAllocations.Single().ReleaseGroupId).Should().Be(42);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task AddCrmEntityIdToFundingAllocation_PersistsCrmId()
        {
            _db.Seed(c => c.FundingAllocations.Add(CovEfData.Fa(Fa1)));
            var crmId = Guid.NewGuid();
            var repo = Repo(out _);

            await repo.AddCrmEntityIdToFundingAllocation(Fa1, crmId);

            _db.Query(c => c.FundingAllocations.Single().CrmEntityId).Should().Be(crmId);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingIdsForReadId_ReturnsIdsForThatReadOnly()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa(Fa1, readId: 5));
                c.FundingAllocations.Add(CovEfData.Fa(Fa2, readId: 5));
                c.FundingAllocations.Add(CovEfData.Fa(Fa3, readId: 6));
            });
            var repo = Repo(out _);

            (await repo.GetFundingIdsForReadId(5)).Should().BeEquivalentTo(Fa1, Fa2);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingIdsWithStatusAndSubStatus_MatchesBoth()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa(Fa1, status: "Parked", subStatus: "AwaitingProvider"));
                c.FundingAllocations.Add(CovEfData.Fa(Fa2, status: "Parked", subStatus: "AwaitingOutcome"));
                c.FundingAllocations.Add(CovEfData.Fa(Fa3, status: "Discarded", subStatus: "AwaitingProvider"));
            });
            var repo = Repo(out _);

            var result = await repo.GetFundingIdsWithStatusAndSubStatus(FundingAllocationStatus.Parked, FundingAllocationSubStatus.AwaitingProvider);

            result.Should().BeEquivalentTo(Fa1);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetToReturnedToScheduling_ClearsContractAndReleaseGroup()
        {
            _db.Seed(c => c.FundingAllocations.Add(CovEfData.Fa(Fa1, contractId: 3, releaseGroupId: 4)));
            var repo = Repo(out _);

            await repo.SetToReturnedToScheduling(Fa1);
            await repo.SetToReturnedToScheduling("missing-1_0");

            var stored = _db.Query(c => c.FundingAllocations.Single());
            stored.ContractId.Should().BeNull();
            stored.ReleaseGroupId.Should().BeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task RemoveContractFromFundingAllocations_ClearsOnlyRequested()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa(Fa1, contractId: 9));
                c.FundingAllocations.Add(CovEfData.Fa(Fa2, contractId: 9));
            });
            var repo = Repo(out _);

            await repo.RemoveContractFromFundingAllocations(new[] { Fa1 });

            _db.Query(c => c.FundingAllocations.OrderBy(f => f.FundingId).Select(f => f.ContractId).ToList())
                .Should().Equal(null, 9);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetContractId_SetsOnlyRequested()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa(Fa1));
                c.FundingAllocations.Add(CovEfData.Fa(Fa2));
            });
            var repo = Repo(out _);

            await repo.SetContractId(new[] { Fa2 }, 77);

            _db.Query(c => c.FundingAllocations.OrderBy(f => f.FundingId).Select(f => f.ContractId).ToList())
                .Should().Equal(null, 77);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetFundingAllocationsParkedSubStatus_ParksAndCreatesOrUpdatesParkingInfo()
        {
            var previouslyParked = new DateTime(2020, 1, 1);
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa(Fa1));
                var withInfo = CovEfData.Fa(Fa2, status: "Parked", subStatus: "AwaitingOutcome");
                withInfo.ParkingAndDiscardedInfo = new ParkingAndDiscardedInfo { FundingAllocationId = Fa2, LastParked = previouslyParked };
                c.FundingAllocations.Add(withInfo);
                c.FundingAllocations.Add(CovEfData.Fa(Fa3, status: "Parked", subStatus: "AwaitingProvider"));
            });
            var repo = Repo(out _);

            await repo.SetFundingAllocationsParkedSubStatus(new[] { Fa1, Fa2, Fa3 }, FundingAllocationSubStatus.AwaitingProvider);

            var stored = _db.Query(c => c.FundingAllocations.Include(f => f.ParkingAndDiscardedInfo).OrderBy(f => f.FundingId).ToList());
            stored[0].Status.Should().Be("Parked");
            stored[0].SubStatus.Should().Be("AwaitingProvider");
            stored[0].ParkingAndDiscardedInfo.LastParked.Should().NotBeNull();
            stored[1].SubStatus.Should().Be("AwaitingProvider");
            stored[1].ParkingAndDiscardedInfo.LastParked.Should().BeAfter(previouslyParked);
            stored[2].ParkingAndDiscardedInfo.Should().BeNull("it already had the requested sub status so was not touched");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetAllParkedFundingIdsWithSubStatuses_FiltersOnParkedAndSubStatuses()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa(Fa1, status: "Parked", subStatus: "AwaitingProvider"));
                c.FundingAllocations.Add(CovEfData.Fa(Fa2, status: "Parked", subStatus: "AwaitingOutcome"));
                c.FundingAllocations.Add(CovEfData.Fa(Fa3, status: "Discarded", subStatus: "AwaitingProvider"));
            });
            var repo = Repo(out _);

            var result = await repo.GetAllParkedFundingIdsWithSubStatuses(FundingAllocationSubStatus.AwaitingProvider, FundingAllocationSubStatus.AwaitingOutcome);

            result.Should().BeEquivalentTo(Fa1, Fa2);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetAllFundingIdsAwaitingProviderNotInCurrentRead_ExcludesCurrentRead()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa(Fa1, readId: 1, status: "Parked", subStatus: "AwaitingProvider"));
                c.FundingAllocations.Add(CovEfData.Fa(Fa2, readId: 2, status: "Parked", subStatus: "AwaitingProvider"));
                c.FundingAllocations.Add(CovEfData.Fa(Fa3, readId: 1, status: "Parked", subStatus: "AwaitingOutcome"));
            });
            var repo = Repo(out _);

            (await repo.GetAllFundingIdsAwaitingProviderNotInCurrentRead(2)).Should().BeEquivalentTo(Fa1);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetFundingAllocationsToPublished_SetsFlagForRequested()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa(Fa1));
                c.FundingAllocations.Add(CovEfData.Fa(Fa2));
            });
            var repo = Repo(out _);

            await repo.SetFundingAllocationsToPublished(new[] { Fa1 });

            _db.Query(c => c.FundingAllocations.OrderBy(f => f.FundingId).Select(f => f.IsPublished).ToList())
                .Should().Equal(true, false);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingLinePlannedValueForFundingAllocationIds_SwallowsErrorsAndReturnsNull()
        {
            // The raw SQL query cannot run against a non-relational provider; the method swallows the failure.
            var repo = Repo(out _);

            (await repo.GetFundingLinePlannedValueForFundingAllocationIds(new[] { Fa1 })).Should().BeNull();
        }
    }
}
