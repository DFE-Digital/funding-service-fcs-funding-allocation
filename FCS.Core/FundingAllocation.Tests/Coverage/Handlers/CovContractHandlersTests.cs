namespace FundingAllocation.Tests.Coverage.Handlers
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Dto;
    using FundingAllocation.Endpoints.ContractApproved;
    using FundingAllocation.Endpoints.ContractPublished;
    using FundingAllocation.Endpoints.DocumentGenerationComplete;
    using FundingAllocation.Repositories;
    using FundingAllocation.Services;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using NServiceBus.Testing;
    using SFA.FCT.ContractCreateDomain.Common.Messages.Messages;
    using SFA.FCT.CrossDomain.Integration.Entities;
    using SFA.FCT.CrossDomain.Integration.Entities.CorporateContract;
    using SFA.FCT.CrossDomain.Integration.Entities.Xrm.OptionSets;
    using SFA.FCT.CrossDomain.Integration.Events;
    using SFA.FCT.CrossDomain.Integration.Messages.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Commands;
    using SFA.FCT.Framework.Logging.Interfaces;
    using ApprovedCrmRepo = FundingAllocation.Endpoints.ContractApproved.Repositories.ICrmFundingAllocationCommandRepository;
    using DocGenContractRepo = FundingAllocation.Endpoints.DocumentGenerationComplete.Repositories.IContractRepository;
    using DocGenCrmRepo = FundingAllocation.Endpoints.DocumentGenerationComplete.Repositories.ICrmFundingAllocationCommandRepository;
    using FundingAllocationEntity = FundingAllocation.DataStore.Model.FundingAllocation;

    [TestClass]
    public class CovContractApprovedHandlerTests
    {
        private Mock<IContractRepository> _contractRepository;
        private Mock<ApprovedCrmRepo> _crmRepository;
        private Mock<IFundingAllocationRepository> _fundingAllocationRepository;
        private Mock<IPreContractControlService> _preContractControlService;
        private ContractApprovedHandler _handler;

        [TestInitialize]
        public void Setup()
        {
            _contractRepository = new Mock<IContractRepository>();
            _crmRepository = new Mock<ApprovedCrmRepo>();
            _fundingAllocationRepository = new Mock<IFundingAllocationRepository>();
            _preContractControlService = new Mock<IPreContractControlService>();
            _handler = new ContractApprovedHandler(Mock.Of<ILogger>(), _contractRepository.Object, _crmRepository.Object,
                _fundingAllocationRepository.Object, _preContractControlService.Object);
        }

        private static ContractApprovedEvent CreateEvent(params (string number, int version, int subVersion)[] children)
        {
            return new ContractApprovedEvent
            {
                CorporateContract = new contract
                {
                    contracts = children.Select(c => new contractType
                    {
                        contractNumber = c.number,
                        contractVersionNumber = c.version,
                        contractSubVersionNumber = c.subVersion
                    }).ToList()
                }
            };
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_WithFundingInfos_UpdatesStatusesUnParksAndSendsReleaseCommand()
        {
            var crmId1 = Guid.NewGuid();
            var crmId2 = Guid.NewGuid();
            var message = CreateEvent(("C-1", 2, 0), ("C-2", 3, 1));

            _contractRepository.Setup(r => r.GetFundingAllocationInfosInContractControl("C-1", 2))
                .ReturnsAsync(new List<FundingAllocationInfo>
                {
                    new FundingAllocationInfo("FA-1-1_0", crmId1.ToString()),
                    new FundingAllocationInfo("FA-2-1_0", crmId2.ToString())
                });
            _contractRepository.Setup(r => r.GetFundingAllocationInfosInContractControl("C-2", 3))
                .ReturnsAsync(new List<FundingAllocationInfo>());

            var parkResult = CovHandlersTestHelper.ParkResult(
                forContractControl: new[] { CovHandlersTestHelper.Entity("FA-9-2_0") },
                parkingAwaitingOutcome: new[] { "FA-3-1_0" },
                discardingNonMaterial: new[] { "FA-4-1_0" },
                awaitingFundingAllocationConfig: new[] { "FA-5-1_0" },
                awaitingContractTypeConfig: new[] { "FA-6-1_0" },
                awaitingFundingLineConfig: new[] { "FA-7-1_0" },
                mutualExclusive: new[] { "FA-8-1_0" });
            _preContractControlService
                .Setup(s => s.GetFundingIdsToBeUnParkedOnApproval(It.Is<IReadOnlyCollection<string>>(ids =>
                    ids.SequenceEqual(new[] { "FA-1-1_0", "FA-2-1_0" }))))
                .ReturnsAsync(parkResult);

            var context = new TestableMessageHandlerContext();

            await _handler.Handle(message, context);

            _fundingAllocationRepository.Verify(r => r.SetFundingAllocationStatusSubStatus(
                It.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "FA-1-1_0", "FA-2-1_0" })),
                FundingAllocationStatus.ContractApproved, FundingAllocationSubStatus.ContractApproved), Times.Once);
            _fundingAllocationRepository.Verify(r => r.SetFundingAllocationStatusSubStatus(
                It.IsAny<IEnumerable<string>>(), It.IsAny<FundingAllocationStatus>(), It.IsAny<FundingAllocationSubStatus>()), Times.Once);
            _crmRepository.Verify(r => r.SetStatusToContractApproved(crmId1), Times.Once);
            _crmRepository.Verify(r => r.SetStatusToContractApproved(crmId2), Times.Once);
            _preContractControlService.Verify(s => s.SetStatuses(
                parkResult.FundingIdsForParkingAwaitingOutcome,
                parkResult.FundingIdsForDiscardingNonMaterialUpdate,
                parkResult.FundingIdsAwaitingContractTypeConfig,
                parkResult.FundingIdsAwaitingFundingAllocationConfig,
                parkResult.FundingIdsAwaitingFundingLineConfig,
                It.Is<IReadOnlyCollection<string>>(ids => ids.Single() == "FA-9-2_0"),
                parkResult.MutualExclusiveForAdultFilterCheckResult), Times.Once);
            _fundingAllocationRepository.Verify(r => r.SetFundingAllocationsToPublished(
                It.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "FA-1-1_0", "FA-2-1_0" }))), Times.Once);

            context.Sent<IgnoreItemsOfNoInterestCommand>().Single().FundingAllocationIds
                .Should().BeEquivalentTo(new[] { "FA-9-2_0" });

            var release = context.Sent<ReleaseQueuedFundingAllocationsForContractsCommand>().Single();
            release.ContractIdentities.Select(c => (c.ContractNumber, c.VersionNumber, c.SubVersionNumber))
                .Should().BeEquivalentTo(new[] { ("C-1", 2, 0), ("C-2", 3, 1) });
            release.OverrideStatuses.Should().HaveCount(2);
            release.OverrideStatuses.Should().OnlyContain(s => s.Status == "Approved" && s.SubStatus == "Approved");
            release.OverrideStatuses.Select(s => s.ContractIdentity.ContractNumber).Should().BeEquivalentTo("C-1", "C-2");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_WithNoFundingInfos_OnlySendsReleaseCommand()
        {
            var message = CreateEvent(("C-1", 1, 0));
            _contractRepository.Setup(r => r.GetFundingAllocationInfosInContractControl("C-1", 1))
                .ReturnsAsync(new List<FundingAllocationInfo>());
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(message, context);

            _fundingAllocationRepository.VerifyNoOtherCalls();
            _crmRepository.VerifyNoOtherCalls();
            _preContractControlService.VerifyNoOtherCalls();
            context.SentMessages.Should().HaveCount(1);
            context.Sent<ReleaseQueuedFundingAllocationsForContractsCommand>().Single()
                .ContractIdentities.Single().ContractNumber.Should().Be("C-1");
        }
    }

    [TestClass]
    public class CovContractPublishedHandlerTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_SetsPublishedOnlyForContractsWithFundingInfos()
        {
            var contractRepository = new Mock<IContractRepository>();
            var fundingAllocationRepository = new Mock<IFundingAllocationRepository>();
            contractRepository.Setup(r => r.GetFundingAllocationInfosInContractControl("C-1", 1))
                .ReturnsAsync(new List<FundingAllocationInfo> { new FundingAllocationInfo("FA-1-1_0", Guid.NewGuid().ToString()) });
            contractRepository.Setup(r => r.GetFundingAllocationInfosInContractControl("C-2", 4))
                .ReturnsAsync(new List<FundingAllocationInfo>());

            var handler = new ContractPublishedHandler(Mock.Of<ILogger>(), contractRepository.Object, fundingAllocationRepository.Object);
            var message = new ContractPublishedEvent(
                new List<ContractIdentity> { new ContractIdentity("C-1", 1, 0), new ContractIdentity("C-2", 4, 0) }, "MASTER-1");

            await handler.Handle(message, new TestableMessageHandlerContext());

            fundingAllocationRepository.Verify(r => r.SetFundingAllocationsToPublished(
                It.Is<IEnumerable<string>>(ids => ids.Single() == "FA-1-1_0")), Times.Once);
            fundingAllocationRepository.VerifyNoOtherCalls();
            contractRepository.Verify(r => r.GetFundingAllocationInfosInContractControl(It.IsAny<string>(), It.IsAny<int>()), Times.Exactly(2));
        }
    }

    [TestClass]
    public class CovCrmContractCreatedHandlerTests
    {
        private Mock<DocGenCrmRepo> _crmRepository;
        private Mock<DocGenContractRepo> _contractRepository;
        private Mock<IFundingAllocationRepository> _fundingAllocationRepository;
        private CrmContractCreatedHandler _handler;

        [TestInitialize]
        public void Setup()
        {
            _crmRepository = new Mock<DocGenCrmRepo>();
            _contractRepository = new Mock<DocGenContractRepo>();
            _fundingAllocationRepository = new Mock<IFundingAllocationRepository>();
            _handler = new CrmContractCreatedHandler(Mock.Of<ILogger>(), _crmRepository.Object, _contractRepository.Object,
                _fundingAllocationRepository.Object);
        }

        private void VerifyProcessed(string number, int version, int subVersion, string[] ids, TestableMessageHandlerContext context)
        {
            _contractRepository.Verify(r => r.SetContractCreatedInCrmFlag(number, version, subVersion), Times.Once);
            _fundingAllocationRepository.Verify(r => r.SetFundingAllocationStatusSubStatus(
                It.Is<IEnumerable<string>>(x => x.SequenceEqual(ids)),
                FundingAllocationStatus.NotSet, FundingAllocationSubStatus.NotSet), Times.Once);
            foreach (var id in ids)
            {
                _crmRepository.Verify(r => r.UpdateFundingAllocation(id, number, version,
                    sfa_FundingAllocationServiceResponse.Released), Times.Once);
            }

            var sent = context.Sent<CheckReleaseGroupsCanBeReleasedCommand>().Single();
            sent.FundingAllocationIds.Should().BeEquivalentTo(ids);
            sent.ReleaseGroupId.Should().BeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_NewContractCreated_ReleasesFundingAllocationsForChildContract()
        {
            var ids = new[] { "FA-1-1_0", "FA-2-1_0" };
            _contractRepository.Setup(r => r.GetFundingAllocationIdsForContract("CHILD-1", 2, 1)).ReturnsAsync(ids);
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new NewContractCreated
            {
                ChildContractNumber = "CHILD-1",
                ChildContractVersionNumber = 2,
                ChildContractSubVersionNumber = 1,
                CrmMasterContractId = Guid.NewGuid()
            }, context);

            VerifyProcessed("CHILD-1", 2, 1, ids, context);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_ContractAmended_ReleasesFundingAllocationsForAmendedContract()
        {
            var ids = new[] { "FA-3-1_0" };
            _contractRepository.Setup(r => r.GetFundingAllocationIdsForContract("AMD-1", 5, 0)).ReturnsAsync(ids);
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new ContractAmended
            {
                ContractNumber = "AMD-1",
                ContractVersionNumber = 5,
                ContractSubVersionNumber = 0,
                MasterContractNumber = "M-1",
                AmendmentType = "Variation"
            }, context);

            VerifyProcessed("AMD-1", 5, 0, ids, context);
        }
    }
}
