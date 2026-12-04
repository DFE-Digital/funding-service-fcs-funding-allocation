namespace FundingAllocation.Tests.Coverage.Handlers
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Dto;
    using FundingAllocation.Endpoints.CheckForReadComplete;
    using FundingAllocation.Endpoints.CreateFundingAllocationInCrm;
    using FundingAllocation.Endpoints.EnrichProviderFunding;
    using FundingAllocation.Endpoints.GetFundingAllocationsPage;
    using FundingAllocation.Endpoints.PullFundingAllocation;
    using FundingAllocation.Endpoints.UnParkFundingAllocation;
    using FundingAllocation.Repositories;
    using FundingAllocation.Services;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using NServiceBus;
    using NServiceBus.Testing;
    using SFA.FCT.ContractCreateDomain.Common.Messages.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Dtos;
    using SFA.FCT.Framework.Logging.Interfaces;
    using FundingAllocationEntity = FundingAllocation.DataStore.Model.FundingAllocation;
    using IReleaseGroupService = FundingAllocation.Services.IReleaseGroupService;

    internal static class CovAtom
    {
        public static AtomItem Item(string id, params string[] providerFundingIds) => new AtomItem
        {
            FundingId = id,
            FundingVersion = "1_0",
            Period = "AY-2021",
            AllocationFundingStream = "AEB",
            Ukprn = "10000001",
            Value = 10m,
            PageNumber = 1,
            PositionInPage = 1,
            ProviderFundingIds = providerFundingIds
        };
    }

    [TestClass]
    public class CovCheckForReadCompleteHandlerTests
    {
        private Mock<IFeedReadRepository> _readRepository;
        private Mock<IFundingIdService> _fundingIdService;
        private Mock<IFundingAllocationRepository> _repository;
        private Mock<IValidationOrchestrator> _orchestrator;
        private CheckForReadCompleteHandler _handler;

        [TestInitialize]
        public void Setup()
        {
            _readRepository = new Mock<IFeedReadRepository>();
            _fundingIdService = new Mock<IFundingIdService>();
            _repository = new Mock<IFundingAllocationRepository>();
            _orchestrator = new Mock<IValidationOrchestrator>();
            _handler = new CheckForReadCompleteHandler(Mock.Of<ILogger>(), _readRepository.Object, _fundingIdService.Object,
                _repository.Object, _orchestrator.Object);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_ReadComplete_ValidatesDiscardsSupersededAndChecksJob()
        {
            IReadOnlyCollection<string> latest = new[] { "FA-1-2_0" };
            IReadOnlyCollection<string> superseded = new[] { "FA-1-1_0" };
            var createProviders = new CreateProvidersIfNecessaryCommand("FA-1-2_0", new[] { 1 }, true, 7, false, null);
            var discard = new SetBatchToDiscardedCommand(new[] { "FA-9" }, 7);
            _readRepository.Setup(r => r.IsReadComplete("FA-1-2_0")).ReturnsAsync(new CheckForReadCompleteResult(true, 7));
            _readRepository.Setup(r => r.SetToCompleteIfNotAlready(7)).ReturnsAsync(true);
            _fundingIdService.Setup(s => s.GetFundingIdsForLatestVersions(7)).ReturnsAsync((latest, superseded));
            _orchestrator.Setup(o => o.ValidateAndProcess(latest, 7))
                .ReturnsAsync((new[] { createProviders }, new[] { discard }));
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new CheckForReadCompleteCommand { FundingAllocationId = "FA-1-2_0" }, context);

            var sentCreate = context.SentMessages.Single(m => m.Message is CreateProvidersIfNecessaryCommand);
            sentCreate.Message.Should().BeSameAs(createProviders);
            sentCreate.Options.GetReplyToRoute().Should().Be("FundingAllocation.CreateProvidersIfNecessaryReply");
            _repository.Verify(r => r.SetFundingAllocationStatusSubStatus(superseded, FundingAllocationStatus.Discarded, FundingAllocationSubStatus.Superseded), Times.Once);
            _repository.Verify(r => r.InsertOrUpdateParkingInfoLastDiscarded(superseded, It.IsAny<DateTime>()), Times.Once);
            context.SentLocal<SetBatchToDiscardedCommand>().Single().Should().BeSameAs(discard);
            context.Sent<CheckForJobCompleteCommand>().Single().ReadId.Should().Be(7);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_ReadNotComplete_DoesNothing()
        {
            _readRepository.Setup(r => r.IsReadComplete(It.IsAny<string>())).ReturnsAsync(new CheckForReadCompleteResult(false, 7));
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new CheckForReadCompleteCommand { FundingAllocationId = "FA-1-2_0" }, context);

            _readRepository.Verify(r => r.SetToCompleteIfNotAlready(It.IsAny<int>()), Times.Never);
            context.SentMessages.Should().BeEmpty();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_ReadAlreadyCompleted_DoesNotProcessAgain()
        {
            _readRepository.Setup(r => r.IsReadComplete(It.IsAny<string>())).ReturnsAsync(new CheckForReadCompleteResult(true, 7));
            _readRepository.Setup(r => r.SetToCompleteIfNotAlready(7)).ReturnsAsync(false);
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new CheckForReadCompleteCommand { FundingAllocationId = "FA-1-2_0" }, context);

            _fundingIdService.VerifyNoOtherCalls();
            context.SentMessages.Should().BeEmpty();
        }
    }

    [TestClass]
    public class CovPullFundingAllocationsHandlerTests
    {
        private Mock<IFundingAllocationPageControlRepository> _pageControlRepository;
        private Mock<IFundingNotificationApi> _api;
        private Mock<IFeedReadRepository> _feedReadRepository;
        private Mock<IJobCompleteRepository> _jobCompleteRepository;
        private PullFundingAllocationsHandler _handler;

        [TestInitialize]
        public void Setup()
        {
            _pageControlRepository = new Mock<IFundingAllocationPageControlRepository>();
            _api = new Mock<IFundingNotificationApi>();
            _feedReadRepository = new Mock<IFeedReadRepository>();
            _jobCompleteRepository = new Mock<IJobCompleteRepository>();
            _handler = new PullFundingAllocationsHandler(Mock.Of<ILogger>(), _pageControlRepository.Object, _api.Object,
                _feedReadRepository.Object, _jobCompleteRepository.Object);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_LastJobNotCompleted_ReturnsWithoutReading()
        {
            _feedReadRepository.Setup(r => r.HasLastJobCompleted()).ReturnsAsync(false);
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new PullFundingAllocationsCommand(), context);

            _feedReadRepository.Verify(r => r.CreateRead(), Times.Never);
            _api.VerifyNoOtherCalls();
            context.SentMessages.Should().BeEmpty();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_NewData_SendsPageCommandsFromLastPageToLatest()
        {
            var latestItems = new[] { CovAtom.Item("FA-5-1_0", "PF-1") };
            _feedReadRepository.Setup(r => r.HasLastJobCompleted()).ReturnsAsync(true);
            _feedReadRepository.Setup(r => r.CreateRead()).ReturnsAsync(11);
            _pageControlRepository.Setup(r => r.GetLatest()).ReturnsAsync(new FundingAllocationPageControl(10, 3));
            _api.Setup(a => a.GetLatestPageData()).ReturnsAsync(new CfsLatestPageData(latestItems, 5));
            _pageControlRepository.Setup(r => r.IsThereAnyNewDataToConsume(It.Is<IReadOnlyCollection<string>>(ids => ids.Single() == "FA-5-1_0"), 5))
                .ReturnsAsync(true);
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new PullFundingAllocationsCommand(), context);

            var sent = context.Sent<GetFundingAllocationsPageCommand>().ToList();
            sent.Select(s => s.PageNumber).Should().Equal(3, 4, 5);
            sent.Should().OnlyContain(s => s.ReadId == 11);
            sent.Single(s => s.PageNumber == 5).AtomItems.Should().BeSameAs(latestItems);
            sent.Where(s => s.PageNumber != 5).Should().OnlyContain(s => !s.AtomItems.Any());
            _pageControlRepository.Verify(r => r.InsertPage(11, It.IsAny<int>()), Times.Exactly(3));
            _jobCompleteRepository.Verify(r => r.SetCfsReadComplete(It.IsAny<int>()), Times.Never);
            context.Sent<JobCompletedCommand>().Should().BeEmpty();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_NoPreviousPageAndNoNewData_CompletesJob()
        {
            _feedReadRepository.Setup(r => r.HasLastJobCompleted()).ReturnsAsync(true);
            _feedReadRepository.Setup(r => r.CreateRead()).ReturnsAsync(12);
            _pageControlRepository.Setup(r => r.GetLatest()).ReturnsAsync((FundingAllocationPageControl)null);
            _api.Setup(a => a.GetLatestPageData()).ReturnsAsync(new CfsLatestPageData(new[] { CovAtom.Item("FA-1-1_0") }, 2));
            _pageControlRepository.Setup(r => r.IsThereAnyNewDataToConsume(It.IsAny<IReadOnlyCollection<string>>(), 2)).ReturnsAsync(false);
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new PullFundingAllocationsCommand(), context);

            context.Sent<GetFundingAllocationsPageCommand>().Select(s => s.PageNumber).Should().Equal(1, 2);
            _jobCompleteRepository.Verify(r => r.SetCfsReadComplete(12), Times.Once);
            context.Sent<JobCompletedCommand>().Single().ReadId.Should().Be(12);
        }
    }

    [TestClass]
    public class CovGetFundingAllocationsPageHandlerTests
    {
        private Mock<IFundingNotificationApi> _api;
        private Mock<IFundingAllocationRepository> _repository;
        private Mock<IFundingAllocationPageControlRepository> _pageControlRepository;
        private GetFundingAllocationsPageHandler _handler;

        [TestInitialize]
        public void Setup()
        {
            _api = new Mock<IFundingNotificationApi>();
            _repository = new Mock<IFundingAllocationRepository>();
            _pageControlRepository = new Mock<IFundingAllocationPageControlRepository>();
            _handler = new GetFundingAllocationsPageHandler(Mock.Of<ILogger>(), _api.Object, _repository.Object, _pageControlRepository.Object);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_WithSuppliedItems_CreatesOnlyNewFundingAllocationsAndSetsBookmark()
        {
            var items = new[] { CovAtom.Item("FA-1-1_0", "PF-1"), CovAtom.Item("FA-2-1_0", "PF-2", "PF-3") };
            _repository.Setup(r => r.GetExistingIdsForPage(It.IsAny<IReadOnlyCollection<string>>())).ReturnsAsync(new[] { "FA-1-1_0" });
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new GetFundingAllocationsPageCommand { ReadId = 4, PageNumber = 2, AtomItems = items }, context);

            _api.Verify(a => a.GetPage(It.IsAny<int>()), Times.Never);
            _repository.Verify(r => r.CreateFundingAllocations(It.Is<IEnumerable<FundingAllocationEntity>>(f =>
                f.Single().FundingId == "FA-2-1_0" && f.Single().ReadId == 4)), Times.Once);
            var enrich = context.Sent<EnrichFundingAllocationCommand>().Single();
            enrich.FundingAllocation.FundingId.Should().Be("FA-2-1_0");
            enrich.FundingAllocation.ProviderFundingIds.Should().Equal("PF-2", "PF-3");
            _pageControlRepository.Verify(r => r.SetLatestBookmark(4, 2, "FA-2-1_0"), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_WithoutItems_FetchesPageFromApi()
        {
            _api.Setup(a => a.GetPage(3)).ReturnsAsync(new[] { CovAtom.Item("FA-7-1_0", "PF-7") });
            _repository.Setup(r => r.GetExistingIdsForPage(It.IsAny<IReadOnlyCollection<string>>())).ReturnsAsync(new string[0]);
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new GetFundingAllocationsPageCommand { ReadId = 4, PageNumber = 3, AtomItems = new AtomItem[0] }, context);

            context.Sent<EnrichFundingAllocationCommand>().Single().FundingAllocation.FundingId.Should().Be("FA-7-1_0");
            _pageControlRepository.Verify(r => r.SetLatestBookmark(4, 3, "FA-7-1_0"), Times.Once);
        }
    }

    [TestClass]
    public class CovCreateFundingAllocationInCrmHandlerTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_CreatesInCrmAndLinksReleaseGroup()
        {
            var crmRepository = new Mock<ICrmFundingAllocationRepository>();
            var repository = new Mock<IFundingAllocationRepository>();
            var processedRepository = new Mock<IProcessedMessageRepository>();
            var releaseGroupService = new Mock<IReleaseGroupService>();
            var dto = new FundingAllocationDto { FundingId = "FA-1-1_0", FundingType = "FT", Period = "AY2021", FSPGroup = "FSP", ContractType = "CT" };
            var fks = new CrmFundingAllocationFks("ft", "p", "prov", "ct", "fsp");
            var rgCrmId = Guid.NewGuid();
            var crmEntityId = Guid.NewGuid();
            CrmFundingAllocationFks fksFromFunc = null;

            crmRepository.Setup(r => r.GetForeignKeys(dto)).ReturnsAsync(fks);
            releaseGroupService.Setup(s => s.GetOrCreateReleaseGroup("FT", "AY2021", "FSP", "CT", It.IsAny<Func<Task<CrmFundingAllocationFks>>>()))
                .Returns<string, string, string, string, Func<Task<CrmFundingAllocationFks>>>(async (a, b, c, d, f) =>
                {
                    fksFromFunc = await f();
                    return new ReleaseGroupId(3, rgCrmId);
                });
            crmRepository.Setup(r => r.AddFundingAllocation(dto, fks)).ReturnsAsync(crmEntityId);

            var handler = new CreateFundingAllocationInCrmHandler(Mock.Of<ILogger>(), crmRepository.Object, repository.Object,
                processedRepository.Object, releaseGroupService.Object);
            var context = new TestableMessageHandlerContext();

            await handler.Handle(new CreateFundingAllocationInCrmCommand { FundingAllocation = dto, ReadId = 21 }, context);

            processedRepository.Verify(r => r.Deduplicate(context.MessageId, "FundingAllocation.CreateFundingAllocationInCrm",
                nameof(CreateFundingAllocationInCrmCommand), "FA-1-1_0"), Times.Once);
            fksFromFunc.Should().BeSameAs(fks);
            fks.ReleaseGroupId.Should().Be(rgCrmId.ToString());
            repository.Verify(r => r.AddCrmEntityIdToFundingAllocation("FA-1-1_0", crmEntityId), Times.Once);
            var update = context.Sent<UpdateFundingAllocationWithReleaseGroupCommand>().Single();
            update.FundingId.Should().Be("FA-1-1_0");
            update.ReleaseGroupId.Should().Be(3);
            context.Sent<CheckForJobCompleteCommand>().Single().ReadId.Should().Be(21);
        }
    }

    [TestClass]
    public class CovEnrichFundingAllocationHandlerTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_SendsEnrichCommandPerProviderFunding()
        {
            var context = new TestableMessageHandlerContext();

            await new EnrichFundingAllocationHandler(Mock.Of<ILogger>()).Handle(new EnrichFundingAllocationCommand
            {
                FundingAllocation = new FundingAllocationDto { FundingId = "FA-1-1_0", ProviderFundingIds = new List<string> { "PF-1", "PF-2" } }
            }, context);

            var sent = context.SentLocal<EnrichProviderFundingCommand>().ToList();
            sent.Select(s => s.ProviderFundingId).Should().Equal("PF-1", "PF-2");
            sent.Should().OnlyContain(s => s.FundingId == "FA-1-1_0");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Handle_NoProviderFundings_Throws()
        {
            Func<Task> act = () => new EnrichFundingAllocationHandler(Mock.Of<ILogger>()).Handle(new EnrichFundingAllocationCommand
            {
                FundingAllocation = new FundingAllocationDto { FundingId = "FA-1-1_0" }
            }, new TestableMessageHandlerContext());

            act.Should().Throw<InvalidOperationException>().WithMessage("*no Provider Fundings*");
        }
    }

    [TestClass]
    public class CovUnParkFundingAllocationsHandlerTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_ReParksAndSendsContractControlAndExtractCommands()
        {
            var service = new Mock<IPreContractControlService>();
            var parkResult = CovHandlersTestHelper.ParkResult(
                forContractControl: new[] { CovHandlersTestHelper.Entity("FA-1-1_0") },
                parkingAwaitingOutcome: new[] { "FA-2-1_0" });
            service.Setup(s => s.GetParkCheckResult(It.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { "FA-1-1_0", "FA-2-1_0" })), -1))
                .ReturnsAsync(parkResult);
            var context = new TestableMessageHandlerContext();

            await new UnParkFundingAllocationsHandler(service.Object, Mock.Of<ILogger>())
                .Handle(new UnParkFundingAllocationsCommand { FundingAllocationIds = new[] { "FA-1-1_0", "FA-2-1_0" } }, context);

            context.Sent<IgnoreItemsOfNoInterestCommand>().Single().FundingAllocationIds.Should().BeEquivalentTo(new[] { "FA-1-1_0" });
            service.Verify(s => s.SetStatuses(parkResult.FundingIdsForParkingAwaitingOutcome, parkResult.FundingIdsForDiscardingNonMaterialUpdate,
                parkResult.FundingIdsAwaitingContractTypeConfig, parkResult.FundingIdsAwaitingFundingAllocationConfig,
                parkResult.FundingIdsAwaitingFundingLineConfig,
                It.Is<IReadOnlyCollection<string>>(ids => ids.Single() == "FA-1-1_0"),
                parkResult.MutualExclusiveForAdultFilterCheckResult), Times.Once);
            context.Sent<CreateFundingAllocationExtractCommand>().Should().ContainSingle();
        }
    }
}
