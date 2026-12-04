namespace FundingAllocation.Tests.Coverage.Handlers
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using Azure;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Dto;
    using FundingAllocation.Endpoints.ReleaseGroup;
    using FundingAllocation.Endpoints.ReleaseGroup.Handlers;
    using FundingAllocation.Endpoints.ReleaseGroup.Repositories;
    using FundingAllocation.Endpoints.ReleaseGroup.Services;
    using FundingAllocation.Infrastructure;
    using FundingAllocation.Repositories;
    using FundingAllocation.Services;
    using LanguageExt;
    using Microsoft.Extensions.Configuration;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using NServiceBus.Testing;
    using SFA.FCT.ContractCreateDomain.Common.Messages.Commands;
    using SFA.FCT.CrossDomain.Integration.Entities;
    using SFA.FCT.CrossDomain.Integration.Entities.CorporateContract;
    using SFA.FCT.CrossDomain.Integration.Events;
    using SFA.FCT.CrossDomain.Integration.Messages.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.Dtos;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Dtos;
    using SFA.FCT.Framework.Logging.Interfaces;
    using FundingAllocationEntity = FundingAllocation.DataStore.Model.FundingAllocation;
    using IContractRepository = FundingAllocation.Repositories.IContractRepository;
    using IReleaseGroupRepository = FundingAllocation.Endpoints.ReleaseGroup.Repositories.IReleaseGroupRepository;
    using IReleaseGroupService = FundingAllocation.Endpoints.ReleaseGroup.Services.IReleaseGroupService;

    internal static class CovReleaseGroupData
    {
        public static readonly ContractItemsMappingResult Mappings = new ContractItemsMappingResult("FT", "AY2021", "FSP", "CT");

        public static CrmContractInfo ContractInfo(string amendmentType = "None") =>
            new CrmContractInfo("CON-1", 2, 3, 10000001, "crm-con", "MASTER-1", amendmentType,
                new List<CrmAllocationInfo> { new CrmAllocationInfo("AEB", null, "AEB-7") }, 4);
    }

    [TestClass]
    public class CovUpdateContractWithFundingAllocationsHandlerTests
    {
        private Mock<IReleaseGroupFundingAllocationRepository> _repository;
        private Mock<IContractNumberQueryRepository> _numberRepository;
        private Mock<IFundingAllocationsToContractTransformer> _transformer;
        private Mock<IContractCommandRepository> _commandRepository;
        private Mock<IAmendmentTypeService> _amendmentTypeService;
        private UpdateContractWithFundingAllocationsHandler _handler;
        private Func<(string fundingStream, int deliveryUkprn), int> _allocationNumberFunc;
        private FundingAllocationEntity[] _fundingAllocations;
        private FundingAllocationEntity[] _approvedFundingAllocations;
        private List<ExtendedContractAllocation> _allocations;

        [TestInitialize]
        public void Setup()
        {
            _repository = new Mock<IReleaseGroupFundingAllocationRepository>();
            _numberRepository = new Mock<IContractNumberQueryRepository>();
            _transformer = new Mock<IFundingAllocationsToContractTransformer>();
            _commandRepository = new Mock<IContractCommandRepository>();
            _amendmentTypeService = new Mock<IAmendmentTypeService>();

            _fundingAllocations = new[] { CovHandlersTestHelper.Entity("FA-1-2_0") };
            _approvedFundingAllocations = new[] { CovHandlersTestHelper.Entity("FA-1-1_0") };
            _allocations = new List<ExtendedContractAllocation> { new ExtendedContractAllocation() };

            _repository.Setup(r => r.GetFundingAllocationsWithOfInterestLinesForIds(It.Is<IEnumerable<string>>(ids => ids.Contains("FA-1-2_0"))))
                .ReturnsAsync(_fundingAllocations);
            _repository.Setup(r => r.GetMatchingLastApprovedFundingIds(It.Is<IReadOnlyCollection<string>>(n => n.Single() == "FA-1")))
                .ReturnsAsync(new List<string> { "FA-1-1_0" });
            _repository.Setup(r => r.GetFundingAllocationsWithOfInterestLinesForIds(It.Is<IEnumerable<string>>(ids => ids.Contains("FA-1-1_0"))))
                .ReturnsAsync(_approvedFundingAllocations);
            _transformer.Setup(t => t.CreateAllocationsFrom(10000001, _fundingAllocations, CovReleaseGroupData.Mappings,
                    It.IsAny<Func<(string fundingStream, int deliveryUkprn), int>>()))
                .Callback<int, IReadOnlyCollection<FundingAllocationEntity>, ContractItemsMappingResult, Func<(string fundingStream, int deliveryUkprn), int>>(
                    (u, f, m, func) => _allocationNumberFunc = func)
                .ReturnsAsync(_allocations);
            _amendmentTypeService.Setup(s => s.GetAmendmentType(It.IsAny<GetAmendmentTypeInput>())).ReturnsAsync("Variation");
            _commandRepository.Setup(r => r.AddContract("CON-1", It.IsAny<int>(), It.IsAny<int>())).ReturnsAsync(55);

            _handler = new UpdateContractWithFundingAllocationsHandler(Mock.Of<ILogger>(), _repository.Object, _numberRepository.Object,
                _transformer.Object, _commandRepository.Object, _amendmentTypeService.Object);
        }

        private static UpdateContractWithFundingAllocationsCommand Command(ContractIntent intent) =>
            new UpdateContractWithFundingAllocationsCommand(CovReleaseGroupData.ContractInfo("PrevAmendment"), 10000001, intent,
                CovReleaseGroupData.Mappings, new List<string> { "FA-1-2_0" });

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_UpdateDraft_CreatesNextSubVersionAndSendsUpdateCommand()
        {
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(Command(ContractIntent.UpdateDraft), context);

            _commandRepository.Verify(r => r.AddContract("CON-1", 2, 4), Times.Once);
            _repository.Verify(r => r.UpdateFundingAllocationsWithContractId(
                It.Is<IEnumerable<string>>(ids => ids.SequenceEqual(_fundingAllocations.Select(f => f.FundingId))), 55), Times.Once);
            _amendmentTypeService.Verify(s => s.GetAmendmentType(It.Is<GetAmendmentTypeInput>(i =>
                i.ContractingUkprn == 10000001 && i.FundingTypeCode == "FT" && i.FundingPeriodCode == "AY2021" &&
                i.UpdateFundingAllocations == _fundingAllocations && i.LastApprovedFundingAllocations == _approvedFundingAllocations &&
                i.ContractIntent == ContractIntent.UpdateDraft && i.AmendmentTypeOfLatestContract == "PrevAmendment")), Times.Once);

            var sent = context.Sent<UpdateContractFromFundingCommand>().Single();
            sent.Allocations.Should().BeSameAs(_allocations);
            sent.AmendmentType.Should().Be("Variation");
            sent.ReplyFromDocumentationTo.Should().Be("FundingAllocation.DocumentGenerationComplete");
            sent.CrmExistingContractIdentity.Should().BeEquivalentTo(new CrmContractIdentity("CON-1", 2, 3, "crm-con"));
            sent.LatestOverallVersionNumber.Should().Be(4);
            sent.IsAmendment.Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_Amendment_CreatesNextOverallVersion()
        {
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(Command(ContractIntent.Amendment), context);

            _commandRepository.Verify(r => r.AddContract("CON-1", 5, 0), Times.Once);
            context.Sent<UpdateContractFromFundingCommand>().Single().IsAmendment.Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_AllocationNumberLookup_UsesExistingOrQueriesNext()
        {
            _numberRepository.Setup(r => r.GetNextAllocationNumber("OTHER")).Returns(99);

            await _handler.Handle(Command(ContractIntent.UpdateDraft), new TestableMessageHandlerContext());

            _allocationNumberFunc(("AEB", 10000001)).Should().Be(7);
            _allocationNumberFunc(("OTHER", 10000001)).Should().Be(99);
            _numberRepository.Verify(r => r.GetNextAllocationNumber("AEB"), Times.Never);
        }
    }

    [TestClass]
    public class CovCreateContractForFundingAllocationContractGroupHandlerTests
    {
        [DataTestMethod, TestCategory("UnitTest")]
        [DataRow(ContractIntent.New, false)]
        [DataRow(ContractIntent.NewAmendment, true)]
        public async Task Handle_CreatesStoresAndSendsContractForEnrichment(ContractIntent intent, bool expectedNewAmendment)
        {
            var storage = new Mock<IContractStorage>();
            var transformer = new Mock<IFundingAllocationsToContractTransformer>();
            var repository = new Mock<IReleaseGroupFundingAllocationRepository>();
            var extTransformer = new Mock<IExtendedContractTypeTransformer>();
            var numberRepository = new Mock<IContractNumberQueryRepository>();
            var commandRepository = new Mock<IContractCommandRepository>();
            var numbersService = new Mock<IContractNumbersAndVersionIntentService>();
            var aggregator = new Mock<IContractValueAggregator>();
            var enricher = new Mock<IContractDeliverableEnricher>();

            var fundingIds = new List<string> { "FA-1-1_0", "FA-2-1_0" };
            var fundingAllocations = new[] { CovHandlersTestHelper.Entity("FA-1-1_0") };
            var child = new ExtendedContractType { contractNumber = "CHILD-1", contractSubVersionNumber = 0 };
            var master = new ExtendedContractType { contractNumber = "MASTER-1", contracts = new List<ExtendedContractType> { child } };
            var corpContract = new contract();
            var contractInfoOption = Option<CrmContractInfo>.None;
            Func<(string fundingStream, int deliveryUkprn), int> allocationFunc = null;

            repository.Setup(r => r.GetFundingAllocationsWithOfInterestLinesForIds(fundingIds)).ReturnsAsync(fundingAllocations);
            numbersService.Setup(s => s.GetContractNumberReferencesAndVersion(intent, contractInfoOption, "FT"))
                .ReturnsAsync(("CHILD-1", "MASTER-1", 3));
            transformer.Setup(t => t.CreateContractFrom(fundingAllocations, "CHILD-1", "MASTER-1", CovReleaseGroupData.Mappings, 3,
                    It.IsAny<Func<(string fundingStream, int deliveryUkprn), int>>()))
                .Callback<IReadOnlyCollection<FundingAllocationEntity>, string, string, ContractItemsMappingResult, int, Func<(string fundingStream, int deliveryUkprn), int>>(
                    (a, b, c, d, e, f) => allocationFunc = f)
                .ReturnsAsync(master);
            storage.Setup(s => s.GetKey("CHILD-1", 3, 0)).Returns("key-1");
            storage.Setup(s => s.StoreContract("key-1", It.IsAny<ExtendedContractTypeAndIntent>())).ReturnsAsync(new ETag("e"));
            commandRepository.Setup(r => r.AddContract("CHILD-1", 3, 0)).ReturnsAsync(12);
            extTransformer.Setup(t => t.TransformToCorpContract(child)).Returns(corpContract);
            numberRepository.Setup(r => r.GetNextAllocationNumber("AEB")).Returns(8);

            var handler = new CreateContractForFundingAllocationContractGroupHandler(Mock.Of<ILogger>(), storage.Object, transformer.Object,
                repository.Object, extTransformer.Object, numberRepository.Object, commandRepository.Object, numbersService.Object,
                aggregator.Object, enricher.Object, Mock.Of<IConfigurationRoot>());
            var context = new TestableMessageHandlerContext();

            await handler.Handle(new CreateContractForFundingAllocationContractGroupCommand
            {
                FundingAllocationIds = fundingIds,
                ContractItemsMappings = CovReleaseGroupData.Mappings,
                ContractIntent = intent,
                ContractInfoOption = contractInfoOption
            }, context);

            aggregator.Verify(a => a.Aggregate(master), Times.Once);
            enricher.Verify(e => e.Enrich(master), Times.Once);
            storage.Verify(s => s.StoreContract("key-1", It.Is<ExtendedContractTypeAndIntent>(c => c.Contract == master && c.Intent == intent)), Times.Once);
            repository.Verify(r => r.UpdateFundingAllocationsWithContractId(fundingIds, 12), Times.Once);
            allocationFunc(("AEB", 1)).Should().Be(8);

            var sent = context.Sent<EnrichContractForDocumentationCommand>().Single();
            sent.Contract.Should().BeSameAs(corpContract);
            sent.Contract.IsNewAmendment.Should().Be(expectedNewAmendment);
            sent.MasterContractNumber.Should().Be("MASTER-1");
            sent.ReplyToEndpointName.Should().Be("FundingAllocation.DocumentGenerationComplete");
        }
    }

    [TestClass]
    public class CovQueueFundingAllocationsGroupHandlerTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_QueuesFundingAllocationsAndChecksReleaseGroups()
        {
            var repository = new Mock<IFundingAllocationRepository>();
            var crmRepository = new Mock<ICrmFundingAllocationRepository>();
            var rgRepository = new Mock<IReleaseGroupFundingAllocationRepository>();
            var overrideDateRepository = new Mock<IOverrideDateRepository>();
            var contractRepository = new Mock<IContractRepository>();
            var ids = new[] { "FA-1-1_0", "FA-2-1_0" };
            var crmId1 = Guid.NewGuid();
            var crmId2 = Guid.NewGuid();
            var queuedOn = new DateTime(2021, 5, 1);

            contractRepository.Setup(r => r.CreateContractWithQueuedRelationshipOrReturnExistingId("CON-1", 2, 3)).ReturnsAsync(31);
            overrideDateRepository.Setup(r => r.GetDate()).ReturnsAsync(queuedOn);
            rgRepository.Setup(r => r.GetFundingAllocationCrmIds(ids)).ReturnsAsync(new[] { crmId1, crmId2 });
            rgRepository.Setup(r => r.GetReleaseGroupIds(ids)).ReturnsAsync(new[] { 4, 6 });

            var handler = new QueueFundingAllocationsGroupHandler(repository.Object, crmRepository.Object, Mock.Of<ILogger>(),
                rgRepository.Object, overrideDateRepository.Object, contractRepository.Object);
            var context = new TestableMessageHandlerContext();

            await handler.Handle(new QueueFundingAllocationsGroupCommand
            {
                FundingAllocationIds = ids,
                CrmContractInfo = CovReleaseGroupData.ContractInfo()
            }, context);

            repository.Verify(r => r.SetFundingAllocationStatusSubStatus(ids, FundingAllocationStatus.InRelease, FundingAllocationSubStatus.Queued), Times.Once);
            repository.Verify(r => r.SetContractId(ids, 31), Times.Once);
            crmRepository.Verify(r => r.SetToQueued(crmId1.ToString(), "CON-1", queuedOn), Times.Once);
            crmRepository.Verify(r => r.SetToQueued(crmId2.ToString(), "CON-1", queuedOn), Times.Once);
            context.Sent<CheckReleaseGroupsCanBeReleasedCommand>().Select(c => c.ReleaseGroupId).Should().BeEquivalentTo(new int?[] { 4, 6 });
        }
    }

    [TestClass]
    public class CovReleaseQueuedFundingAllocationsForContractsHandlerTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_WithQueuedReleaseGroups_SendsDistinctReleaseGroupCommand()
        {
            var repository = new Mock<IFundingAllocationRepository>();
            repository.Setup(r => r.GetReleaseGroupsWithQueuedFundingAllocationsForContract("C1")).ReturnsAsync(new[] { "RG1", "RG2" });
            repository.Setup(r => r.GetReleaseGroupsWithQueuedFundingAllocationsForContract("C2")).ReturnsAsync(new[] { "RG2" });
            var identities = new List<ContractIdentity> { new ContractIdentity("C1", 1, 0), new ContractIdentity("C2", 1, 0) };
            var context = new TestableMessageHandlerContext();

            await new ReleaseQueuedFundingAllocationsForContractsHandler(repository.Object, Mock.Of<ILogger>())
                .Handle(new ReleaseQueuedFundingAllocationsForContractsCommand(identities) { IgnoreContractIdentitiesWhenConsideringIntent = true }, context);

            var sent = context.SentLocal<FundingAllocationReleaseGroupCommand>().Single();
            sent.ReleaseGroupNames.Should().BeEquivalentTo(new[] { "RG1", "RG2" });
            sent.OnlyQueuedFundingAllocations.Should().BeTrue();
            sent.IgnoreContractIdentitiesWhenConsideringIntent.Should().BeTrue();
            sent.EventSourceContractIdentities.Should().BeSameAs(identities);
            sent.OverrideStatuses.Should().BeEmpty();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_NoQueuedReleaseGroups_SendsNothing()
        {
            var repository = new Mock<IFundingAllocationRepository>();
            repository.Setup(r => r.GetReleaseGroupsWithQueuedFundingAllocationsForContract(It.IsAny<string>())).ReturnsAsync(new string[0]);
            var context = new TestableMessageHandlerContext();

            await new ReleaseQueuedFundingAllocationsForContractsHandler(repository.Object, Mock.Of<ILogger>())
                .Handle(new ReleaseQueuedFundingAllocationsForContractsCommand(new List<ContractIdentity> { new ContractIdentity("C1", 1, 0) }), context);

            context.SentMessages.Should().BeEmpty();
        }
    }

    [TestClass]
    public class CovResetReleaseGroupsBackToAwaitingReleaseHandlerTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_DelegatesToReleaseGroupService()
        {
            var service = new Mock<IReleaseGroupService>();
            var names = new List<string> { "RG1" };

            await new ResetReleaseGroupsBackToAwaitingReleaseHandler(Mock.Of<ILogger>(), service.Object)
                .Handle(new ResetReleaseGroupsBackToAwaitingReleaseCommand(names), new TestableMessageHandlerContext());

            service.Verify(s => s.ResetToAwaitingReleaseAndSendSlackMessage(names), Times.Once);
        }
    }

    [TestClass]
    public class CovFundingAllocationReleaseGroupHandlerTests
    {
        private Mock<IFundingAllocationGroupingService> _groupingService;
        private Mock<IReleaseGroupRepository> _releaseGroupRepository;
        private Mock<IIntentService> _intentService;
        private Mock<IReleaseGroupFundingAllocationRepository> _faRepository;
        private Mock<ICrmFundingAllocationRepository> _crmRepository;
        private FundingAllocationReleaseGroupHandler _handler;

        [TestInitialize]
        public void Setup()
        {
            _groupingService = new Mock<IFundingAllocationGroupingService>();
            _releaseGroupRepository = new Mock<IReleaseGroupRepository>();
            _intentService = new Mock<IIntentService>();
            _faRepository = new Mock<IReleaseGroupFundingAllocationRepository>();
            _crmRepository = new Mock<ICrmFundingAllocationRepository>();
            _handler = new FundingAllocationReleaseGroupHandler(Mock.Of<ILogger>(), _groupingService.Object, _releaseGroupRepository.Object,
                _intentService.Object, _faRepository.Object, _crmRepository.Object);
        }

        private static FundingAllocationContractGroup Group(string id) =>
            new FundingAllocationContractGroup(10000001, "FT", "AY2021", new[] { id }, CovReleaseGroupData.Mappings);

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_FullRelease_PublishesInProgressAndSendsCommandPerIntent()
        {
            var names = new[] { "RG1", "RG2" };
            var fundingIds = new[] { "FA-1-1_0", "FA-2-1_0", "FA-3-1_0" };
            _releaseGroupRepository.Setup(r => r.GetReleaseGroupNameValidationResult(It.IsAny<IReadOnlyCollection<string>>()))
                .ReturnsAsync(new ReleaseGroupNameValidationResult(names, new[] { "RG-BULK" }));
            _releaseGroupRepository.Setup(r => r.GetReleaseGroupInfos(names)).ReturnsAsync(new[]
            {
                new ReleaseGroupInfo(1, "FT", "AY2021"), new ReleaseGroupInfo(2, "FT", "AY2021")
            });
            _releaseGroupRepository.Setup(r => r.GetNextReleaseGroupGroupId()).ReturnsAsync(900);
            _releaseGroupRepository.Setup(r => r.GetFundingIds(names)).ReturnsAsync(fundingIds);
            _groupingService.Setup(s => s.GetFundingAllocationContractGroups(fundingIds))
                .ReturnsAsync(new[] { Group("FA-1-1_0"), Group("FA-2-1_0"), Group("FA-3-1_0") });
            var info = CovReleaseGroupData.ContractInfo();
            _intentService.SetupSequence(s => s.GetIntent(10000001, "FT", "AY2021", It.IsAny<IReadOnlyCollection<ContractIdentity>>(),
                    It.IsAny<IReadOnlyCollection<ContractAndStatus>>(), false))
                .ReturnsAsync(new IntentResult(ContractIntent.New, null))
                .ReturnsAsync(new IntentResult(ContractIntent.UpdateDraft, info))
                .ReturnsAsync(new IntentResult(ContractIntent.Queue, info));
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new FundingAllocationReleaseGroupCommand { ReleaseGroupNames = names }, context);

            _releaseGroupRepository.Verify(r => r.UpdateStatus(names, ReleaseGroupStatus.ReleaseInProgress), Times.Once);
            var published = context.PublishedMessages.Select(m => m.Message).OfType<FundingAllocationReleaseInProgressEvent>().Single();
            published.FundingTypeCode.Should().Be("FT");
            published.FundingPeriodName.Should().Be("AY2021");
            published.ReleaseGroupGroupId.Should().Be(900);
            _releaseGroupRepository.Verify(r => r.InsertReleaseGroupGroups(It.Is<IReadOnlyCollection<ReleaseGroupGroup>>(g =>
                g.Count == 2 && g.All(x => x.ReleaseGroupGroupId == 900))), Times.Once);

            var create = context.SentLocal<CreateContractForFundingAllocationContractGroupCommand>().Single();
            create.ContractIntent.Should().Be(ContractIntent.New);
            create.FundingAllocationIds.Should().BeEquivalentTo(new[] { "FA-1-1_0" });
            var update = context.SentLocal<UpdateContractWithFundingAllocationsCommand>().Single();
            update.CrmContractInfo.Should().BeSameAs(info);
            update.FundingIds.Should().BeEquivalentTo(new[] { "FA-2-1_0" });
            var queue = context.SentLocal<QueueFundingAllocationsGroupCommand>().Single();
            queue.CrmContractInfo.Should().BeSameAs(info);
            context.SentLocal<ResetReleaseGroupsBackToAwaitingReleaseCommand>().Single().ReleaseGroupNames.Should().BeEquivalentTo(new[] { "RG-BULK" });
            _faRepository.Verify(r => r.RemoveAnyOrphanedQueuedContracts(), Times.Never);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_OnlyQueued_ClearsQueuedInfoAndUsesEventSourceIdentities()
        {
            var names = new[] { "RG1" };
            var queuedIds = new[] { "FA-1-1_0" };
            var crmId = Guid.NewGuid();
            var identities = new List<ContractIdentity> { new ContractIdentity("C1", 1, 0) };
            _releaseGroupRepository.Setup(r => r.GetReleaseGroupNameValidationResult(It.IsAny<IReadOnlyCollection<string>>()))
                .ReturnsAsync(new ReleaseGroupNameValidationResult(names, new string[0]));
            _releaseGroupRepository.Setup(r => r.GetQueuedFundingIds(names, It.Is<IReadOnlyCollection<string>>(c => c.Single() == "C1")))
                .ReturnsAsync(queuedIds);
            _faRepository.Setup(r => r.GetFundingAllocationCrmIds(queuedIds)).ReturnsAsync(new[] { crmId });
            _groupingService.Setup(s => s.GetFundingAllocationContractGroups(queuedIds)).ReturnsAsync(new[] { Group("FA-1-1_0") });
            _intentService.Setup(s => s.GetIntent(10000001, "FT", "AY2021", identities, It.IsAny<IReadOnlyCollection<ContractAndStatus>>(), true))
                .ReturnsAsync(new IntentResult(ContractIntent.RevisedNew, null));
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new FundingAllocationReleaseGroupCommand
            {
                ReleaseGroupNames = names,
                OnlyQueuedFundingAllocations = true,
                IgnoreContractIdentitiesWhenConsideringIntent = true,
                EventSourceContractIdentities = identities
            }, context);

            _releaseGroupRepository.Verify(r => r.UpdateStatus(It.IsAny<IEnumerable<string>>(), It.IsAny<ReleaseGroupStatus>()), Times.Never);
            _faRepository.Verify(r => r.RemoveQueuedInfoFromQueuedFundingAllocations(queuedIds, It.Is<IEnumerable<string>>(c => c.Single() == "C1")), Times.Once);
            _faRepository.Verify(r => r.RemoveAnyOrphanedQueuedContracts(), Times.Once);
            _crmRepository.Verify(r => r.ClearQueued(crmId.ToString()), Times.Once);
            context.SentLocal<CreateContractForFundingAllocationContractGroupCommand>().Single().ContractIntent.Should().Be(ContractIntent.RevisedNew);
            context.PublishedMessages.Should().BeEmpty();
            context.SentLocal<ResetReleaseGroupsBackToAwaitingReleaseCommand>().Should().BeEmpty();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Handle_UpdateIntentWithoutContractInfo_Throws()
        {
            var names = new[] { "RG1" };
            _releaseGroupRepository.Setup(r => r.GetReleaseGroupNameValidationResult(It.IsAny<IReadOnlyCollection<string>>()))
                .ReturnsAsync(new ReleaseGroupNameValidationResult(names, new string[0]));
            _releaseGroupRepository.Setup(r => r.GetReleaseGroupInfos(names)).ReturnsAsync(new ReleaseGroupInfo[0]);
            _releaseGroupRepository.Setup(r => r.GetFundingIds(names)).ReturnsAsync(new[] { "FA-1-1_0" });
            _groupingService.Setup(s => s.GetFundingAllocationContractGroups(It.IsAny<IEnumerable<string>>())).ReturnsAsync(new[] { Group("FA-1-1_0") });
            _intentService.Setup(s => s.GetIntent(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<ContractIdentity>>(),
                    It.IsAny<IReadOnlyCollection<ContractAndStatus>>(), It.IsAny<bool>()))
                .ReturnsAsync(new IntentResult(ContractIntent.Amendment, null));

            Func<Task> act = () => _handler.Handle(new FundingAllocationReleaseGroupCommand { ReleaseGroupNames = names }, new TestableMessageHandlerContext());

            act.Should().Throw<InvalidOperationException>().WithMessage("*CrmContractInfo is required*");
        }
    }
}
