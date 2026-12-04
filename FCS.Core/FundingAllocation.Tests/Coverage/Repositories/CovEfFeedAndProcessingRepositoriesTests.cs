namespace FundingAllocation.Tests.Coverage.Repositories
{
    using System;
    using System.Linq;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Endpoints.CheckForReadComplete;
    using FundingAllocation.Endpoints.EnrichProviderFunding.Repositories;
    using FundingAllocation.Repositories;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using SFA.FCT.Framework.Logging.Interfaces;

    [TestClass]
    public class CovEfJobCompleteRepositoryTests
    {
        private CovEfDatabase _db;

        [TestInitialize]
        public void Setup() => _db = new CovEfDatabase();

        [TestMethod, TestCategory("UnitTest")]
        public async Task IsJobComplete_TrueWhenAllHaveCrmIdOrArePreContractControlled()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0", readId: 1, crmEntityId: Guid.NewGuid()));
                c.FundingAllocations.Add(CovEfData.Fa("A-2-1_0", readId: 1, status: "Parked"));
                c.FundingAllocations.Add(CovEfData.Fa("A-3-1_0", readId: 1, status: "Discarded"));
                c.FundingAllocations.Add(CovEfData.Fa("A-4-1_0", readId: 2));
            });
            var repo = new JobCompleteRepository(_db.NewContext());

            (await repo.IsJobComplete(1)).Should().BeTrue();
            (await repo.IsJobComplete(2)).Should().BeFalse("read 2 has a funding allocation without a crm id or status");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task IsJobComplete_FalseWhenStatusIsNotPreContractControl()
        {
            _db.Seed(c => c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0", readId: 3, status: "InRelease")));
            var repo = new JobCompleteRepository(_db.NewContext());

            (await repo.IsJobComplete(3)).Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetJobComplete_SetsDateOnlyForIncompleteRead()
        {
            var readId = await new FeedReadRepository(_db.NewContext()).CreateRead();
            var repo = new JobCompleteRepository(_db.NewContext());

            await repo.SetJobComplete(readId);
            var firstDate = _db.Query(c => c.FeedReads.Single().JobCompletedDate);
            await repo.SetJobComplete(readId);
            await repo.SetJobComplete(999);

            firstDate.Should().NotBeNull();
            _db.Query(c => c.FeedReads.Single().JobCompletedDate).Should().Be(firstDate);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetCfsReadComplete_SetsDateWhenJobNotComplete()
        {
            var readId = await new FeedReadRepository(_db.NewContext()).CreateRead();
            var repo = new JobCompleteRepository(_db.NewContext());

            await repo.SetCfsReadComplete(readId);
            await repo.SetCfsReadComplete(999);

            _db.Query(c => c.FeedReads.Single().CfsReadCompletedDate).Should().NotBeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetCfsReadComplete_DoesNothingWhenJobAlreadyComplete()
        {
            var readId = await new FeedReadRepository(_db.NewContext()).CreateRead();
            await new JobCompleteRepository(_db.NewContext()).SetJobComplete(readId);

            await new JobCompleteRepository(_db.NewContext()).SetCfsReadComplete(readId);

            _db.Query(c => c.FeedReads.Single().CfsReadCompletedDate).Should().BeNull();
        }
    }

    [TestClass]
    public class CovEfFeedReadRepositoryTests
    {
        private CovEfDatabase _db;

        [TestInitialize]
        public void Setup() => _db = new CovEfDatabase();

        [TestMethod, TestCategory("UnitTest")]
        public async Task CreateRead_ReturnsNewGeneratedIds()
        {
            var repo = new FeedReadRepository(_db.NewContext());

            var first = await repo.CreateRead();
            var second = await repo.CreateRead();

            second.Should().NotBe(first);
            _db.Query(c => c.FeedReads.Select(r => r.ReadId).ToList()).Should().BeEquivalentTo(new[] { first, second });
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetToCompleteIfNotAlready_OnlyTrueTheFirstTime()
        {
            var readId = await new FeedReadRepository(_db.NewContext()).CreateRead();
            var repo = new FeedReadRepository(_db.NewContext());

            (await repo.SetToCompleteIfNotAlready(readId)).Should().BeTrue();
            (await repo.SetToCompleteIfNotAlready(readId)).Should().BeFalse();
            (await repo.SetToCompleteIfNotAlready(12345)).Should().BeFalse();
            _db.Query(c => c.FeedReads.Single().CfsReadCompletedDate).Should().NotBeNull();
        }
    }

    [TestClass]
    public class CovEfFundingAllocationPageControlRepositoryTests
    {
        private CovEfDatabase _db;

        [TestInitialize]
        public void Setup() => _db = new CovEfDatabase();

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetLatest_ReturnsNullWhenEmpty()
        {
            (await new FundingAllocationPageControlRepository(_db.NewContext()).GetLatest()).Should().BeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task InsertPage_ThenGetLatest_ReturnsHighestReadThenPage()
        {
            var repo = new FundingAllocationPageControlRepository(_db.NewContext());
            await repo.InsertPage(1, 9);
            await repo.InsertPage(2, 1);
            await repo.InsertPage(2, 3);
            await repo.InsertPage(2, 2);

            var latest = await new FundingAllocationPageControlRepository(_db.NewContext()).GetLatest();

            latest.ReadId.Should().Be(2);
            latest.PageNumber.Should().Be(3);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetLatestBookmark_UpdatesStoredPage()
        {
            await new FundingAllocationPageControlRepository(_db.NewContext()).InsertPage(4, 2);

            await new FundingAllocationPageControlRepository(_db.NewContext()).SetLatestBookmark(4, 2, "bookmark-xyz");

            _db.Query(c => c.FundingAllocationPageControls.Single().LatestBookmarkOnPage).Should().Be("bookmark-xyz");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task IsThereAnyNewDataToConsume_TrueOnlyWhenSomeIdsAreNotStored()
        {
            _db.Seed(c => c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0")));
            var repo = new FundingAllocationPageControlRepository(_db.NewContext());

            (await repo.IsThereAnyNewDataToConsume(new[] { "A-1-1_0" }, 1)).Should().BeFalse();
            (await repo.IsThereAnyNewDataToConsume(new[] { "A-1-1_0", "A-2-1_0" }, 1)).Should().BeTrue();
        }
    }

    [TestClass]
    public class CovEfProcessedMessageRepositoryTests
    {
        private CovEfDatabase _db;
        private Mock<ILogger> _logger;

        [TestInitialize]
        public void Setup()
        {
            _db = new CovEfDatabase();
            _logger = new Mock<ILogger>();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Deduplicate_FirstMessage_IsStored()
        {
            var repo = new ProcessedMessageRepository(_logger.Object, _db.NewContext());

            await repo.Deduplicate("m1", "endpoint", "type", "key");

            var stored = _db.Query(c => c.ProcessedMessages.Single());
            stored.MessageId.Should().Be("m1");
            stored.Endpoint.Should().Be("endpoint");
            stored.MessageType.Should().Be("type");
            stored.BusinessKey.Should().Be("key");
            _logger.VerifyNoOtherCalls();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Deduplicate_NonSqlFailure_IsLoggedAndRethrown()
        {
            await new ProcessedMessageRepository(_logger.Object, _db.NewContext()).Deduplicate("m1", "e", "t", "k");
            var repo = new ProcessedMessageRepository(_logger.Object, _db.NewContext());

            Func<Task> act = () => repo.Deduplicate("m1", "e", "t", "k");

            await act.Should().ThrowAsync<Exception>();
            _logger.Verify(l => l.LogError(1, It.Is<string>(s => s.StartsWith("Error in ProcessedMessageRepository::Add")), It.IsAny<object[]>()), Times.Once);
        }
    }

    [TestClass]
    public class CovEfProviderFundingRepositoriesTests
    {
        private CovEfDatabase _db;

        [TestInitialize]
        public void Setup() => _db = new CovEfDatabase();

        [TestMethod, TestCategory("UnitTest")]
        public async Task ProviderFundingRepository_CreateThenIsProviderFundingInDb()
        {
            var repo = new ProviderFundingRepository(_db.NewContext());

            (await repo.IsProviderFundingInDb("PF-1-1_0")).Should().BeFalse();
            await repo.Create(new ProviderFunding("PF-1-1_0", 1234, "Type", "SubType"));

            (await new ProviderFundingRepository(_db.NewContext()).IsProviderFundingInDb("PF-1-1_0")).Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ProviderFundingAllocationRepository_Create_PersistsLink()
        {
            var repo = new ProviderFundingAllocationRepository(_db.NewContext());

            await repo.Create(new ProviderFundingAllocation("PF-1-1_0", "FA-1-1_0"));

            var stored = _db.Query(c => c.ProviderFundingAllocations.Single());
            stored.ProviderFundingId.Should().Be("PF-1-1_0");
            stored.FundingId.Should().Be("FA-1-1_0");
        }
    }

    [TestClass]
    public class CovEfCheckForReadCompleteFundingAllocationRepositoryTests
    {
        private CovEfDatabase _db;

        [TestInitialize]
        public void Setup() => _db = new CovEfDatabase();

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetNumParkedNotAwaitingOutcome_CountsParkedForReadExcludingAwaitingOutcome()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0", readId: 1, status: "Parked", subStatus: "AwaitingProvider"));
                c.FundingAllocations.Add(CovEfData.Fa("A-2-1_0", readId: 1, status: "Parked", subStatus: "AwaitingContractTypeConfig"));
                c.FundingAllocations.Add(CovEfData.Fa("A-3-1_0", readId: 1, status: "Parked", subStatus: "AwaitingOutcome"));
                c.FundingAllocations.Add(CovEfData.Fa("A-4-1_0", readId: 2, status: "Parked", subStatus: "AwaitingProvider"));
                c.FundingAllocations.Add(CovEfData.Fa("A-5-1_0", readId: 1, status: "Discarded", subStatus: "Superseded"));
            });

            (await new CheckForReadCompleteFundingAllocationRepository(_db.NewContext()).GetNumParkedNotAwaitingOutcome(1)).Should().Be(2);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetToDiscardedSupersededWhereParked_DiscardsParkedFromOtherReads()
        {
            _db.Seed(c =>
            {
                c.FundingAllocations.Add(CovEfData.Fa("A-1-1_0", readId: 1, status: "Parked", subStatus: "AwaitingProvider"));
                c.FundingAllocations.Add(CovEfData.Fa("A-1-2_0", readId: 2, status: "Parked", subStatus: "AwaitingProvider"));
                c.FundingAllocations.Add(CovEfData.Fa("B-1-1_0", readId: 1, status: "Parked", subStatus: "AwaitingProvider"));
                c.FundingAllocations.Add(CovEfData.Fa("A-9-1_0", readId: 1, status: "InRelease", subStatus: "Queued"));
            });

            var result = await new CheckForReadCompleteFundingAllocationRepository(_db.NewContext())
                .SetToDiscardedSupersededWhereParked(new[] { "A-1", "A-9" }, 2);

            result.Should().Be(0);
            var stored = _db.Query(c => c.FundingAllocations.ToDictionary(f => f.FundingId, f => (f.Status, f.SubStatus)));
            stored["A-1-1_0"].Should().Be(("Discarded", "Superseded"));
            stored["A-1-2_0"].Should().Be(("Parked", "AwaitingProvider"), "it belongs to the read being ignored");
            stored["B-1-1_0"].Should().Be(("Parked", "AwaitingProvider"), "its name was not requested");
            stored["A-9-1_0"].Should().Be(("InRelease", "Queued"), "it was not parked");
        }
    }
}
