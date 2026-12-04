namespace FundingAllocation.Tests.Coverage.Handlers
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Dto;
    using FundingAllocation.Endpoints.CreateFundingAllocationInCrm;
    using FundingAllocation.Endpoints.UpdateFundingAllocation;
    using FundingAllocation.Endpoints.UpdateFundingAllocation.Handlers;
    using FundingAllocation.Repositories;
    using FundingAllocation.Services;
    using LanguageExt;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using NServiceBus.Testing;
    using SFA.FCT.CrossDomain.Integration.Entities.Xrm.OptionSets;
    using SFA.FCT.CrossDomain.Integration.Messages.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Dtos;
    using SFA.FCT.Framework.Logging.Interfaces;
    using ICrmReleaseGroupRepository = FundingAllocation.Repositories.ICrmReleaseGroupRepository;
    using IReleaseGroupRepository = FundingAllocation.Repositories.IReleaseGroupRepository;
    using IReleaseGroupService = FundingAllocation.Services.IReleaseGroupService;

    [TestClass]
    public class CovUnHoldFundingAllocationHandlerTests
    {
        private Mock<IReleaseGroupRepository> _releaseGroupRepository;
        private Mock<IFundingAllocationRepository> _fundingAllocationRepository;
        private Mock<ICfsToFcsCodeMappingService> _mappingService;
        private Mock<ICrmReleaseGroupRepository> _crmReleaseGroupRepository;
        private Mock<ICrmFundingAllocationRepository> _crmFundingAllocationRepository;
        private UnHoldFundingAllocationHandler _handler;
        private readonly Guid _crmFundingId = Guid.NewGuid();

        [TestInitialize]
        public void Setup()
        {
            _releaseGroupRepository = new Mock<IReleaseGroupRepository>();
            _fundingAllocationRepository = new Mock<IFundingAllocationRepository>();
            _mappingService = new Mock<ICfsToFcsCodeMappingService>();
            _crmReleaseGroupRepository = new Mock<ICrmReleaseGroupRepository>();
            _crmFundingAllocationRepository = new Mock<ICrmFundingAllocationRepository>();

            _fundingAllocationRepository.Setup(r => r.GetFundingAllocationIncludingProviders("FA-1-1_0"))
                .ReturnsAsync(CovHandlersTestHelper.EntityWithProvider("FA-1-1_0", _crmFundingId));
            _mappingService.Setup(s => s.GetContractItemsMappingResult(It.Is<ContractItemsMappingInput>(i =>
                    i.AllocationFundingStreamCode == "AEB" && i.ProviderType == "ProvType" && i.ContractingUkprn == "10000001")))
                .ReturnsAsync(new ContractItemsMappingResult("FT", "AY2021", "FSP", "CT"));

            _handler = new UnHoldFundingAllocationHandler(Mock.Of<ILogger>(), _releaseGroupRepository.Object,
                _fundingAllocationRepository.Object, _mappingService.Object, _crmReleaseGroupRepository.Object,
                _crmFundingAllocationRepository.Object);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_ExistingAwaitingReleaseGroup_UsesItAndSendsUpdates()
        {
            var rgCrmId = Guid.NewGuid();
            _releaseGroupRepository.Setup(r => r.GetAwaitingReleaseGroup("FT", "AY2021", "FSP", "CT"))
                .ReturnsAsync(Option<ReleaseGroupId>.Some(new ReleaseGroupId(42, rgCrmId)));
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new UnHoldFundingAllocationCommand { FundingId = "FA-1-1_0" }, context);

            _releaseGroupRepository.Verify(r => r.CreateReleaseGroup(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
            _crmReleaseGroupRepository.VerifyNoOtherCalls();

            var paas = context.SentLocal<UpdateFundingAllocationWithReleaseGroupCommand>().Single();
            paas.FundingId.Should().Be("FA-1-1_0");
            paas.ReleaseGroupId.Should().Be(42);
            var crm = context.SentLocal<UpdateFundingAllocationWithReleaseGrpInCrmCommand>().Single();
            crm.CrmFundingId.Should().Be(_crmFundingId.ToString());
            crm.CrmReleaseGrpId.Should().Be(rgCrmId.ToString());
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_NoAwaitingReleaseGroup_CreatesReleaseGroupInPaaSAndCrm()
        {
            _releaseGroupRepository.Setup(r => r.GetAwaitingReleaseGroup("FT", "AY2021", "FSP", "CT"))
                .ReturnsAsync(Option<ReleaseGroupId>.None);
            _releaseGroupRepository.Setup(r => r.GetNextReleaseGroupName()).ReturnsAsync("RG-100");
            Guid createdCrmId = Guid.Empty;
            _releaseGroupRepository.Setup(r => r.CreateReleaseGroup("FT", "AY2021", "FSP", "CT", It.IsAny<Guid>(), "RG-100"))
                .Callback<string, string, string, string, Guid, string>((a, b, c, d, crmId, f) => createdCrmId = crmId)
                .ReturnsAsync(77);
            _crmFundingAllocationRepository.Setup(r => r.GetForeignKeys(It.Is<FundingAllocationDto>(d => d.FundingId == "FA-1-1_0" && d.FundingType == "FT")))
                .ReturnsAsync(new CrmFundingAllocationFks("ftId", "periodId", "provId", "ctId", "fspId"));
            var context = new TestableMessageHandlerContext();

            await _handler.Handle(new UnHoldFundingAllocationCommand { FundingId = "FA-1-1_0" }, context);

            createdCrmId.Should().NotBe(Guid.Empty);
            _crmReleaseGroupRepository.Verify(r => r.CreateReleaseGroup("RG-100", "ftId", "periodId", "fspId", "ctId", createdCrmId.ToString()), Times.Once);
            context.SentLocal<UpdateFundingAllocationWithReleaseGroupCommand>().Single().ReleaseGroupId.Should().Be(77);
            context.SentLocal<UpdateFundingAllocationWithReleaseGrpInCrmCommand>().Single().CrmReleaseGrpId.Should().Be(createdCrmId.ToString());
        }
    }

    [TestClass]
    public class CovWithdrawFundingAllocationHandlerTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_WithdrawsAndUnParksDependentFundingAllocations()
        {
            var repository = new Mock<IFundingAllocationRepository>();
            var preContractControlService = new Mock<IPreContractControlService>();
            var parkResult = CovHandlersTestHelper.ParkResult(
                forContractControl: new[] { CovHandlersTestHelper.Entity("FA-1-2_0") },
                parkingAwaitingOutcome: new[] { "FA-2-1_0" });
            preContractControlService.Setup(s => s.GetFundingIdsToBeUnParkedOnApproval(
                    It.Is<IReadOnlyCollection<string>>(ids => ids.Single() == "FA-1-1_0")))
                .ReturnsAsync(parkResult);
            var handler = new WithdrawFundingAllocationHandler(repository.Object, Mock.Of<ILogger>(), preContractControlService.Object);
            var context = new TestableMessageHandlerContext();

            await handler.Handle(new WithdrawFundingAllocationCommand { FundingId = "FA-1-1_0" }, context);

            repository.Verify(r => r.UpdateReleaseGroupOnFundingAllocation("FA-1-1_0", null), Times.Once);
            repository.Verify(r => r.SetFundingAllocationStatusSubStatus(
                It.Is<IEnumerable<string>>(ids => ids.Single() == "FA-1-1_0"),
                FundingAllocationStatus.Withdrawn, FundingAllocationSubStatus.Withdrawn), Times.Once);

            var crmCommand = context.SentLocal<UpdateFundingAllocationInCrmCommand>().Single();
            crmCommand.FundingId.Should().Be("FA-1-1_0");
            crmCommand.ReleaseGroupId.Should().BeNull();
            crmCommand.ServiceResponse.Should().Be(sfa_FundingAllocationServiceResponse.Withdrawn);

            context.Sent<IgnoreItemsOfNoInterestCommand>().Single().FundingAllocationIds.Should().BeEquivalentTo(new[] { "FA-1-2_0" });
            preContractControlService.Verify(s => s.SetStatuses(
                parkResult.FundingIdsForParkingAwaitingOutcome,
                parkResult.FundingIdsForDiscardingNonMaterialUpdate,
                parkResult.FundingIdsAwaitingContractTypeConfig,
                parkResult.FundingIdsAwaitingFundingAllocationConfig,
                parkResult.FundingIdsAwaitingFundingLineConfig,
                It.Is<IReadOnlyCollection<string>>(ids => ids.Single() == "FA-1-2_0"),
                parkResult.MutualExclusiveForAdultFilterCheckResult), Times.Once);
        }
    }

    [TestClass]
    public class CovReinstateFundingAllocationHandlerTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_GetsOrCreatesReleaseGroupAndSendsReinstateToCrm()
        {
            var crmFundingId = Guid.NewGuid();
            var rgCrmId = Guid.NewGuid();
            var repository = new Mock<IFundingAllocationRepository>();
            var mappingService = new Mock<ICfsToFcsCodeMappingService>();
            var releaseGroupService = new Mock<IReleaseGroupService>();
            var crmRepository = new Mock<ICrmFundingAllocationRepository>();
            var fks = new CrmFundingAllocationFks("ft", "p", "prov", "ct", "fsp");

            repository.Setup(r => r.GetFundingAllocationIncludingProviders("FA-1-1_0"))
                .ReturnsAsync(CovHandlersTestHelper.EntityWithProvider("FA-1-1_0", crmFundingId));
            mappingService.Setup(s => s.GetContractItemsMappingResult(It.IsAny<ContractItemsMappingInput>()))
                .ReturnsAsync(new ContractItemsMappingResult("FT", "AY2021", "FSP", "CT"));
            crmRepository.Setup(r => r.GetForeignKeys(It.IsAny<FundingAllocationDto>())).ReturnsAsync(fks);

            CrmFundingAllocationFks resolvedFks = null;
            releaseGroupService.Setup(s => s.GetOrCreateReleaseGroup("FT", "AY2021", "FSP", "CT", It.IsAny<Func<Task<CrmFundingAllocationFks>>>()))
                .Returns<string, string, string, string, Func<Task<CrmFundingAllocationFks>>>(async (a, b, c, d, getFks) =>
                {
                    resolvedFks = await getFks();
                    return new ReleaseGroupId(5, rgCrmId);
                });

            var handler = new ReinstateFundingAllocationHandler(Mock.Of<ILogger>(), repository.Object, mappingService.Object,
                releaseGroupService.Object, crmRepository.Object);
            var context = new TestableMessageHandlerContext();

            await handler.Handle(new ReinstateFundingAllocationCommand("FA-1-1_0"), context);

            resolvedFks.Should().BeSameAs(fks);
            repository.Verify(r => r.UpdateReleaseGroupOnFundingAllocation("FA-1-1_0", 5), Times.Once);
            var sent = context.SentLocal<ReinstateFundingAllocationInCrmCommand>().Single();
            sent.FundingAllocationCrmEntityId.Should().Be(crmFundingId.ToString());
            sent.ReleaseGroupCrmEntityId.Should().Be(rgCrmId.ToString());
        }
    }

    [TestClass]
    public class CovSimpleUpdateFundingAllocationHandlersTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task HoldHandler_ClearsReleaseGroupAndSendsHoldToCrm()
        {
            var repository = new Mock<IFundingAllocationRepository>();
            var context = new TestableMessageHandlerContext();

            await new HoldFundingAllocationHandler(repository.Object, Mock.Of<ILogger>())
                .Handle(new HoldFundingAllocationCommand { FundingId = "FA-1-1_0" }, context);

            repository.Verify(r => r.UpdateReleaseGroupOnFundingAllocation("FA-1-1_0", null), Times.Once);
            var sent = context.SentLocal<UpdateFundingAllocationInCrmCommand>().Single();
            sent.FundingId.Should().Be("FA-1-1_0");
            sent.ReleaseGroupId.Should().BeNull();
            sent.ServiceResponse.Should().Be(sfa_FundingAllocationServiceResponse.Hold);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ReinstateInCrmHandler_UpdatesCrmWithReinstateAwaitingRelease()
        {
            var crmRepository = new Mock<ICrmFundingAllocationRepository>();

            await new ReinstateFundingAllocationInCrmHandler(Mock.Of<ILogger>(), crmRepository.Object)
                .Handle(new ReinstateFundingAllocationInCrmCommand("crm-fa", "crm-rg"), new TestableMessageHandlerContext());

            crmRepository.Verify(r => r.Update("crm-fa", "crm-rg", sfa_FundingAllocationServiceResponse.ReinstateAwaitingRelease), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ReturnToSchedulingHandler_WhenInReleaseGroup_ReturnsAndSendsCrmCommand()
        {
            var repository = new Mock<IFundingAllocationRepository>();
            repository.Setup(r => r.IsFundingAllocationInReleaseGroup("FA-1-1_0")).ReturnsAsync(true);
            var context = new TestableMessageHandlerContext();

            await new ReturnToSchedulingFundingAllocationHandler(Mock.Of<ILogger>(), repository.Object)
                .Handle(new ReturnToSchedulingFundingAllocationCommand("FA-1-1_0", "crm-1", sfa_FundingAllocationServiceResponse.Hold), context);

            repository.Verify(r => r.SetToReturnedToScheduling("FA-1-1_0"), Times.Once);
            var sent = context.SentLocal<ReturnToSchedulingInCrmCommand>().Single();
            sent.CrmEntityId.Should().Be("crm-1");
            sent.ServiceResponse.Should().Be(sfa_FundingAllocationServiceResponse.Hold);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ReturnToSchedulingHandler_WhenNotInReleaseGroup_DoesNothing()
        {
            var repository = new Mock<IFundingAllocationRepository>();
            repository.Setup(r => r.IsFundingAllocationInReleaseGroup("FA-1-1_0")).ReturnsAsync(false);
            var context = new TestableMessageHandlerContext();

            await new ReturnToSchedulingFundingAllocationHandler(Mock.Of<ILogger>(), repository.Object)
                .Handle(new ReturnToSchedulingFundingAllocationCommand("FA-1-1_0", "crm-1", sfa_FundingAllocationServiceResponse.Hold), context);

            repository.Verify(r => r.SetToReturnedToScheduling(It.IsAny<string>()), Times.Never);
            context.SentMessages.Should().BeEmpty();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ReturnToSchedulingInCrmHandler_CallsCrmRepository()
        {
            var crmRepository = new Mock<ICrmUpdateFundingAllocationRepository>();

            await new ReturnToSchedulingInCrmHandler(Mock.Of<ILogger>(), crmRepository.Object)
                .Handle(new ReturnToSchedulingInCrmCommand("crm-1", sfa_FundingAllocationServiceResponse.Withdrawn), new TestableMessageHandlerContext());

            crmRepository.Verify(r => r.ReturnToScheduling("crm-1", sfa_FundingAllocationServiceResponse.Withdrawn), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task UpdateFundingAllocationInCrmHandler_LooksUpCrmIdAndUpdates()
        {
            var crmId = Guid.NewGuid();
            var repository = new Mock<IFundingAllocationRepository>();
            var crmRepository = new Mock<ICrmFundingAllocationRepository>();
            repository.Setup(r => r.GetFundingAllocationCrmId("FA-1-1_0")).ReturnsAsync(crmId);

            await new UpdateFundingAllocationInCrmHandler(Mock.Of<ILogger>(), crmRepository.Object, repository.Object)
                .Handle(new UpdateFundingAllocationInCrmCommand("FA-1-1_0", "rg-1", sfa_FundingAllocationServiceResponse.Hold),
                    new TestableMessageHandlerContext());

            crmRepository.Verify(r => r.Update(crmId.ToString(), "rg-1", sfa_FundingAllocationServiceResponse.Hold), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task UpdateFundingAllocationWithReleaseGroupHandler_UpdatesRepository()
        {
            var repository = new Mock<IFundingAllocationRepository>();

            await new UpdateFundingAllocationWithReleaseGroupHandler(repository.Object, Mock.Of<ILogger>())
                .Handle(new UpdateFundingAllocationWithReleaseGroupCommand { FundingId = "FA-1-1_0", ReleaseGroupId = 9 },
                    new TestableMessageHandlerContext());

            repository.Verify(r => r.UpdateReleaseGroupOnFundingAllocation("FA-1-1_0", 9), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task UpdateFundingAllocationWithReleaseGrpInCrmHandler_UpdatesCrmWithReleaseFromHold()
        {
            var crmRepository = new Mock<ICrmFundingAllocationRepository>();

            await new UpdateFundingAllocationWithReleaseGrpInCrmHandler(Mock.Of<ILogger>(), crmRepository.Object)
                .Handle(new UpdateFundingAllocationWithReleaseGrpInCrmCommand { CrmFundingId = "fa", CrmReleaseGrpId = "rg" },
                    new TestableMessageHandlerContext());

            crmRepository.Verify(r => r.Update("fa", "rg", sfa_FundingAllocationServiceResponse.ReleasefromHold), Times.Once);
        }
    }
}
