namespace FundingAllocation.Tests.Coverage.Handlers
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Dto;
    using FundingAllocation.Endpoints.BulkUpload;
    using FundingAllocation.Endpoints.CheckForJobComplete;
    using FundingAllocation.Endpoints.CheckForMissingProvidersComplete.Repositories;
    using FundingAllocation.Endpoints.CheckForMissingProvidersPostReadComplete;
    using FundingAllocation.Endpoints.CheckForReadComplete;
    using FundingAllocation.Endpoints.EnrichProviderFunding;
    using FundingAllocation.Endpoints.EnrichProviderFunding.Services;
    using FundingAllocation.Endpoints.ReleaseGroup.Services;
    using FundingAllocation.Endpoints.ReleaseGroupSetToReleased;
    using FundingAllocation.Endpoints.UnParkFundingAllocation;
    using FundingAllocation.Repositories;
    using FundingAllocation.Slack;
    using Microsoft.Extensions.Configuration;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using NServiceBus.Testing;
    using SFA.FCT.CrossDomain.Integration.Events;
    using SFA.FCT.CrossDomain.Integration.Messages.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Dtos;
    using SFA.FCT.Framework.Logging.Interfaces;
    using RgRepository = FundingAllocation.Endpoints.ReleaseGroup.Repositories.IReleaseGroupRepository;
    using SetToReleasedCrmRepository = FundingAllocation.Endpoints.ReleaseGroupSetToReleased.Repositories.ICrmReleaseGroupRepository;
    using SetToReleasedRepository = FundingAllocation.Endpoints.ReleaseGroupSetToReleased.Repositories.IReleaseGroupRepository;

    [TestClass]
    public class CovSmallHandlersTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task BulkUploadCompleteHandler_SetsBatchToLoaded()
        {
            var repository = new Mock<IBulkUploadStatusRepository>();

            await new BulkUploadCompleteHandler(Mock.Of<ILogger>(), repository.Object)
                .Handle(new BulkUploadCompleteEvent("batch-1"), new TestableMessageHandlerContext());

            repository.Verify(r => r.SetToLoaded("batch-1"), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task BulkUploadInProgressHandler_SetsBatchToInProgress()
        {
            var repository = new Mock<IBulkUploadStatusRepository>();
            var batchId = Guid.NewGuid();

            await new BulkUploadInProgressHandler(Mock.Of<ILogger>(), repository.Object)
                .Handle(new BulkUploadInProgressEvent("FT", "AY2021", batchId.ToString()), new TestableMessageHandlerContext());

            repository.Verify(r => r.SetToInProgress(batchId, "FT", "AY2021"), Times.Once);
        }

        [DataTestMethod, TestCategory("UnitTest")]
        [DataRow(true, 1)]
        [DataRow(false, 0)]
        public async Task CheckForJobCompleteHandler_SendsJobCompletedOnlyWhenComplete(bool isComplete, int expectedSent)
        {
            var repository = new Mock<IJobCompleteRepository>();
            repository.Setup(r => r.IsJobComplete(5)).ReturnsAsync(isComplete);
            var context = new TestableMessageHandlerContext();

            await new CheckForJobCompleteHandler(repository.Object, Mock.Of<ILogger>())
                .Handle(new CheckForJobCompleteCommand { ReadId = 5 }, context);

            context.Sent<JobCompletedCommand>().Should().HaveCount(expectedSent);
            context.Sent<JobCompletedCommand>().Should().NotContain(c => c.ReadId != 5);
        }

        [DataTestMethod, TestCategory("UnitTest")]
        [DataRow(true, 1)]
        [DataRow(false, 0)]
        public async Task CheckForMissingProvidersPostReadCompleteHandler_SendsExtractOnlyWhenComplete(bool isComplete, int expectedSent)
        {
            var repository = new Mock<IPostReadCompleteRepository>();
            repository.Setup(r => r.IsPostReadMissingProviderCheckComplete()).ReturnsAsync(isComplete);
            var context = new TestableMessageHandlerContext();

            await new CheckForMissingProvidersPostReadCompleteHandler(Mock.Of<ILogger>(), repository.Object)
                .Handle(new CheckForMissingProvidersPostReadCompleteCommand(), context);

            context.Sent<CreateFundingAllocationExtractCommand>().Should().HaveCount(expectedSent);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetBatchToDiscardedHandler_DiscardsAndUpdatesParkingInfo()
        {
            var repository = new Mock<ICheckForReadCompleteFundingAllocationRepository>();
            var names = new[] { "FA-1", "FA-2" };

            await new SetBatchToDiscardedHandler(Mock.Of<ILogger>(), repository.Object)
                .Handle(new SetBatchToDiscardedCommand(names, 9), new TestableMessageHandlerContext());

            repository.Verify(r => r.SetToDiscardedSupersededWhereParked(names, 9), Times.Once);
            repository.Verify(r => r.UpdateParkingInfoForDiscarded(names, 9, It.IsAny<DateTime>()), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task EnrichProviderFundingHandler_CreatesProviderFundingAndChecksReadComplete()
        {
            var providerService = new Mock<IProviderService>();
            var context = new TestableMessageHandlerContext();

            await new EnrichProviderFundingHandler(Mock.Of<ILogger>(), providerService.Object)
                .Handle(new EnrichProviderFundingCommand { FundingId = "FA-1-1_0", ProviderFundingId = "PF-1" }, context);

            providerService.Verify(s => s.CreateProviderFundingAllocation("FA-1-1_0", "PF-1"), Times.Once);
            context.Sent<CheckForReadCompleteCommand>().Single().FundingAllocationId.Should().Be("FA-1-1_0");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task StartUnParkHandler_SendsUnParkForParkedAwaitingConfigFundingIds()
        {
            var repository = new Mock<IFundingAllocationRepository>();
            repository.Setup(r => r.GetAllParkedFundingIdsWithSubStatuses(
                    FundingAllocationSubStatus.AwaitingContractTypeConfig,
                    FundingAllocationSubStatus.AwaitingFundingAllocationConfig,
                    FundingAllocationSubStatus.AwaitingFundingLineConfig))
                .ReturnsAsync(new[] { "FA-1-1_0", "FA-2-1_0" });
            var context = new TestableMessageHandlerContext();

            await new StartUnParkFundingAllocationsEventHandler(repository.Object, Mock.Of<ILogger>())
                .Handle(new StartUnParkFundingAllocationsCommand(), context);

            context.SentLocal<UnParkFundingAllocationsCommand>().Single().FundingAllocationIds.Should().Equal("FA-1-1_0", "FA-2-1_0");
        }
    }

    [TestClass]
    public class CovReleaseGroupSetToReleasedHandlersTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task CheckReleaseGroupsCanBeReleased_SendsSetToReleasedPerReleaseGroup()
        {
            var repository = new Mock<IFundingAllocationRepository>();
            var ids = new[] { "FA-1-1_0" };
            repository.Setup(r => r.GetReleaseGroupsThatCanNowBeSetToReleased(ids, null)).ReturnsAsync(new[] { "RG1", "RG2" });
            var context = new TestableMessageHandlerContext();

            await new CheckReleaseGroupsCanBeReleasedHandler(Mock.Of<ILogger>(), repository.Object)
                .Handle(CheckReleaseGroupsCanBeReleasedCommand.Create(ids), context);

            context.SentLocal<ReleaseGroupSetToReleasedCommand>().Select(c => c.ReleaseGroupName).Should().BeEquivalentTo(new[] { "RG1", "RG2" });
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ReleaseGroupSetToReleased_WhenNewlyReleased_UpdatesCrmAndChecksGroup()
        {
            var repository = new Mock<SetToReleasedRepository>();
            var crmRepository = new Mock<SetToReleasedCrmRepository>();
            repository.Setup(r => r.SetToReleasedIfNotAlready("RG1")).ReturnsAsync(true);
            repository.Setup(r => r.GetCrmEntityId("RG1")).ReturnsAsync("crm-rg");
            var context = new TestableMessageHandlerContext();

            await new ReleaseGroupSetToReleasedHandler(Mock.Of<ILogger>(), repository.Object, crmRepository.Object)
                .Handle(new ReleaseGroupSetToReleasedCommand("RG1"), context);

            crmRepository.Verify(r => r.SetToReleased("crm-rg"), Times.Once);
            context.SentLocal<CheckForReleaseGroupGroupReleased>().Single().ReleaseGroupName.Should().Be("RG1");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ReleaseGroupSetToReleased_WhenAlreadyReleased_DoesNothing()
        {
            var repository = new Mock<SetToReleasedRepository>();
            var crmRepository = new Mock<SetToReleasedCrmRepository>();
            repository.Setup(r => r.SetToReleasedIfNotAlready("RG1")).ReturnsAsync(false);
            var context = new TestableMessageHandlerContext();

            await new ReleaseGroupSetToReleasedHandler(Mock.Of<ILogger>(), repository.Object, crmRepository.Object)
                .Handle(new ReleaseGroupSetToReleasedCommand("RG1"), context);

            crmRepository.VerifyNoOtherCalls();
            context.SentMessages.Should().BeEmpty();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task CheckForReleaseGroupGroupReleased_WhenReleased_PublishesEvent()
        {
            var repository = new Mock<SetToReleasedRepository>();
            repository.Setup(r => r.IsReleaseGroupGroupReleased("RG1")).ReturnsAsync(true);
            repository.Setup(r => r.GetReleaseGroupGroupId("RG1")).ReturnsAsync(77);
            var context = new TestableMessageHandlerContext();

            await new CheckForReleaseGroupGroupReleasedHandler(Mock.Of<ILogger>(), repository.Object)
                .Handle(new CheckForReleaseGroupGroupReleased("RG1"), context);

            context.PublishedMessages.Select(m => m.Message).OfType<FundingAllocationReleaseGroupGroupReleasedEvent>()
                .Single().ReleaseGroupGroupId.Should().Be(77);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task CheckForReleaseGroupGroupReleased_WhenNotReleased_PublishesNothing()
        {
            var repository = new Mock<SetToReleasedRepository>();
            repository.Setup(r => r.IsReleaseGroupGroupReleased("RG1")).ReturnsAsync(false);
            var context = new TestableMessageHandlerContext();

            await new CheckForReleaseGroupGroupReleasedHandler(Mock.Of<ILogger>(), repository.Object)
                .Handle(new CheckForReleaseGroupGroupReleased("RG1"), context);

            context.PublishedMessages.Should().BeEmpty();
            repository.Verify(r => r.GetReleaseGroupGroupId(It.IsAny<string>()), Times.Never);
        }
    }

    [TestClass]
    public class CovSlackNotificationServiceTests
    {
        private Mock<ISlackMessageSender> _sender;
        private Mock<IConfigurationRoot> _configuration;
        private Mock<RgRepository> _repository;
        private SlackNotificationService _service;

        [TestInitialize]
        public void Setup()
        {
            _sender = new Mock<ISlackMessageSender>();
            _configuration = new Mock<IConfigurationRoot>();
            _repository = new Mock<RgRepository>();
            _service = new SlackNotificationService(_sender.Object, Mock.Of<ILogger>(), _configuration.Object, _repository.Object);
        }

        [DataTestMethod, TestCategory("UnitTest")]
        [DataRow("", "Live")]
        [DataRow("Test", "Test")]
        public async Task Send_WhenEnabled_SendsMessageListingReleaseGroups(string suffix, string expectedEnvironment)
        {
            var names = new[] { "RG1", "RG2" };
            _configuration.Setup(c => c["Slack:ShouldSend"]).Returns("true");
            _configuration.Setup(c => c["StorageTableSuffix"]).Returns(suffix);
            _repository.Setup(r => r.GetReleaseGroupNameFundingTypeFundingPeriodInfos(names)).ReturnsAsync(new[]
            {
                new ReleaseGroupNameFundingTypeFundingPeriodInfo("RG1", "FT1", "FP1"),
                new ReleaseGroupNameFundingTypeFundingPeriodInfo("RG2", "FT2", "FP2")
            });
            string sentMessage = null;
            _sender.Setup(s => s.SendMessage(It.IsAny<string>(), It.IsAny<ILogger>(), SlackChannel.CfsRead))
                .Callback<string, ILogger, SlackChannel>((m, l, c) => sentMessage = m)
                .Returns(Task.CompletedTask);

            await _service.ReleaseOfReleaseGroupsPreventedDueToBulkImportBeingInProgress(names);

            sentMessage.Should().Contain($"({expectedEnvironment})").And.Contain("RG1, FT1, FP1").And.Contain("RG2, FT2, FP2");
        }

        [DataTestMethod, TestCategory("UnitTest")]
        [DataRow("false", 1)]
        [DataRow("true", 0)]
        public async Task Send_WhenDisabledOrNoNames_SendsNothing(string shouldSend, int nameCount)
        {
            _configuration.Setup(c => c["Slack:ShouldSend"]).Returns(shouldSend);

            await _service.ReleaseOfReleaseGroupsPreventedDueToBulkImportBeingInProgress(Enumerable.Repeat("RG", nameCount).ToList());

            _sender.VerifyNoOtherCalls();
            _repository.VerifyNoOtherCalls();
        }
    }

    [TestClass]
    public class CovHandlerDtoTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public void ParkCheckResult_ExposesNamesSubStatusesAndValidity()
        {
            var forControl = CovHandlersTestHelper.Entity("FA-9-1_0");
            var result = CovHandlersTestHelper.ParkResult(
                forContractControl: new[] { forControl },
                parkingAwaitingOutcome: new[] { "FA-1-1_0" },
                discardingNonMaterial: new[] { "FA-2-1_0" },
                awaitingFundingAllocationConfig: new[] { "FA-3-1_0" },
                awaitingContractTypeConfig: new[] { "FA-4-1_0" },
                awaitingFundingLineConfig: new[] { "FA-5-1_0" },
                mutualExclusive: new[] { "FA-6-1_0" });

            result.GetFundingAllocationNames().Should().Equal("FA-1", "FA-2", "FA-3", "FA-4", "FA-5", forControl.FundingAllocationName);
            result.GetParkedAwaitingConfigSubStatus("FA-3-1_0").Should().Be(FundingAllocationSubStatus.AwaitingFundingAllocationConfig.ToString());
            result.GetParkedAwaitingConfigSubStatus("FA-4-1_0").Should().Be(FundingAllocationSubStatus.AwaitingContractTypeConfig.ToString());
            result.GetParkedAwaitingConfigSubStatus("FA-5-1_0").Should().Be(FundingAllocationSubStatus.AwaitingFundingLineConfig.ToString());
            result.GetParkedAwaitingConfigSubStatus("FA-1-1_0").Should().BeEmpty();
            result.IsValid(forControl.FundingId).Should().BeTrue();
            result.IsValid("FA-1-1_0").Should().BeFalse();
            result.FundingIdsForContractControl.Should().Equal(forControl.FundingId);
            result.ToString().Should().Contain("FundingIdsForContractControl: 1").And.Contain("MutualExclusiveForAdultFilterCheckResult: 1");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ContractItemsMappingInput_ImplementsValueEquality()
        {
            var a = new ContractItemsMappingInput("AEB", "AY-2021", "PT", "PST", "1");
            var same = new ContractItemsMappingInput("AEB", "AY-2021", "PT", "PST", "1");
            var different = new ContractItemsMappingInput("AEB", "AY-2021", "PT", "PST", "2");

            a.Equals(same).Should().BeTrue();
            a.Equals((object)a).Should().BeTrue();
            a.GetHashCode().Should().Be(same.GetHashCode());
            a.Equals(different).Should().BeFalse();
            a.Equals(null).Should().BeFalse();
            a.Equals("not a mapping input").Should().BeFalse();
            a.ToString().Should().Be("AllocationFundingStreamCode: AEB, AllocationPeriodId: AY-2021, ProviderType: PT, ProviderSubType: PST, ContractingUkprn: 1");
        }
    }
}
