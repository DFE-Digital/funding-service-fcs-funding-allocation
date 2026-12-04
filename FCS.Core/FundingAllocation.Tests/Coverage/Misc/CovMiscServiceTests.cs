namespace FundingAllocation.Tests.Coverage.Misc
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using AutoFixture;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Dto;
    using FundingAllocation.Endpoints.CheckForReadComplete;
    using FundingAllocation.Endpoints.CreateProvidersIfNecessaryReply.Services;
    using FundingAllocation.Endpoints.EnrichProviderFunding.Repositories;
    using FundingAllocation.Endpoints.EnrichProviderFunding.Services;
    using FundingAllocation.Endpoints.IgnoreItemsOfNoInterest;
    using FundingAllocation.Repositories;
    using FundingAllocation.Services;
    using FundingAllocation.Slack;
    using FundingAllocation.Tests.Coverage.Handlers;
    using Microsoft.Extensions.Configuration;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using NServiceBus.Testing;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Dtos;
    using SFA.FCT.Framework.Logging.Interfaces;
    using EndpointReleaseGroupService = global::FundingAllocation.Endpoints.ReleaseGroup.Services.ReleaseGroupService;
    using ICrmReleaseGroupRepository = global::FundingAllocation.Endpoints.ReleaseGroup.Repositories.ICrmReleaseGroupRepository;
    using IReleaseGroupRepository = global::FundingAllocation.Endpoints.ReleaseGroup.Repositories.IReleaseGroupRepository;
    using ISlackNotificationService = global::FundingAllocation.Endpoints.ReleaseGroup.Services.ISlackNotificationService;

    internal static class CovMiscConfig
    {
        public static IConfigurationRoot Build(string shouldSend, string suffix = null)
        {
            var values = new Dictionary<string, string> { { "Slack:ShouldSend", shouldSend } };
            if (suffix != null)
            {
                values["StorageTableSuffix"] = suffix;
            }

            return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        }
    }

    [TestClass]
    public class CovMiscCheckForReadCompleteNotificationServiceTests
    {
        private readonly Mock<ISlackMessageSender> _slack = new Mock<ISlackMessageSender>();
        private readonly Mock<ICheckForReadCompleteFundingAllocationRepository> _repository = new Mock<ICheckForReadCompleteFundingAllocationRepository>();
        private readonly ILogger _logger = Mock.Of<ILogger>();

        private CheckForReadCompleteNotificationService Sut(IConfigurationRoot config) =>
            new CheckForReadCompleteNotificationService(_slack.Object, _repository.Object, _logger, config);

        [TestMethod, TestCategory("UnitTest")]
        public async Task Notify_SlackEnabledAndParkedItems_SendsCountWithEnvironmentToCfsReadChannel()
        {
            _repository.Setup(r => r.GetNumParkedNotAwaitingOutcome(42)).ReturnsAsync(3);

            await Sut(CovMiscConfig.Build("true", "Test")).NotifySlackRegardingParkedFundingAllocations(42);

            _slack.Verify(s => s.SendMessage("Number Parked That Are Not Awaiting Outcome: 3 (Test)", _logger, SlackChannel.CfsRead), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Notify_SlackEnabledButNothingParked_DoesNotSend()
        {
            _repository.Setup(r => r.GetNumParkedNotAwaitingOutcome(It.IsAny<int>())).ReturnsAsync(0);

            await Sut(CovMiscConfig.Build("true")).NotifySlackRegardingParkedFundingAllocations(1);

            _repository.Verify(r => r.GetNumParkedNotAwaitingOutcome(1), Times.Once);
            _slack.Verify(s => s.SendMessage(It.IsAny<string>(), It.IsAny<ILogger>(), It.IsAny<SlackChannel>()), Times.Never);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Notify_SlackDisabled_DoesNotQueryOrSend()
        {
            await Sut(CovMiscConfig.Build("false")).NotifySlackRegardingParkedFundingAllocations(1);

            _repository.VerifyNoOtherCalls();
            _slack.VerifyNoOtherCalls();
        }
    }

    [TestClass]
    public class CovMiscCreateProvidersIfNecessaryNotificationServiceTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task Notify_SlackEnabledWithoutSuffix_SendsMessageMentioningLive()
        {
            var slack = new Mock<ISlackMessageSender>();
            var logger = Mock.Of<ILogger>();
            var sut = new CreateProvidersIfNecessaryNotificationService(slack.Object, logger, CovMiscConfig.Build("true"));

            await sut.NotifySlackRegardingProviderNotFoundChangedToConfigFailure("FUND-9");

            slack.Verify(s => s.SendMessage("FundingId: FUND-9 has changed from Provider Not Found to Config Failure (Live)", logger, SlackChannel.CfsRead), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Notify_SlackDisabled_DoesNotSend()
        {
            var slack = new Mock<ISlackMessageSender>();
            var sut = new CreateProvidersIfNecessaryNotificationService(slack.Object, Mock.Of<ILogger>(), CovMiscConfig.Build(null));

            await sut.NotifySlackRegardingProviderNotFoundChangedToConfigFailure("FUND-9");

            slack.VerifyNoOtherCalls();
        }
    }

    [TestClass]
    public class CovMiscProviderServiceTests
    {
        private readonly Mock<IFundingNotificationApi> _api = new Mock<IFundingNotificationApi>();
        private readonly Mock<IProviderFundingAllocationRepository> _pfaRepository = new Mock<IProviderFundingAllocationRepository>();
        private readonly Mock<IProviderFundingRepository> _pfRepository = new Mock<IProviderFundingRepository>();

        private ProviderService Sut() => new ProviderService(_api.Object, _pfaRepository.Object, _pfRepository.Object);

        [TestMethod, TestCategory("UnitTest")]
        public async Task Create_ProviderFundingNotInDb_FetchesStoresValidLinesAndLinksAllocation()
        {
            _pfRepository.Setup(r => r.IsProviderFundingInDb("PF-1")).ReturnsAsync(false);
            _api.Setup(a => a.GetProviderFundingAllocation("PF-1")).ReturnsAsync(new ProviderFundingAllocationApiDto
            {
                ProviderFundingId = "PF-1",
                DeliveryUkprn = 10001234,
                ProviderType = "PT",
                ProviderSubType = "PST",
                FundingAllocationLines = new[]
                {
                    new FundingAllocationLineApiDto
                    {
                        FundingLineCode = "VALID",
                        Type = "Payment",
                        Value = "100",
                        FundingAllocationProfilePeriods = new[]
                        {
                            new FundingAllocationProfilePeriodApiDto { Month = "March", Year = 2021, PlannedValue = 10m }
                        }
                    },
                    new FundingAllocationLineApiDto { FundingLineCode = "INFO", Type = "Information", Value = "5", FundingAllocationProfilePeriods = new FundingAllocationProfilePeriodApiDto[0] },
                    new FundingAllocationLineApiDto { FundingLineCode = "NOVALUE", Type = "Payment", Value = null, FundingAllocationProfilePeriods = new FundingAllocationProfilePeriodApiDto[0] }
                }
            });
            ProviderFunding stored = null;
            _pfRepository.Setup(r => r.Create(It.IsAny<ProviderFunding>())).Callback<ProviderFunding>(pf => stored = pf).Returns(Task.CompletedTask);
            ProviderFundingAllocation link = null;
            _pfaRepository.Setup(r => r.Create(It.IsAny<ProviderFundingAllocation>())).Callback<ProviderFundingAllocation>(p => link = p).Returns(Task.CompletedTask);

            await Sut().CreateProviderFundingAllocation("FUND-1", "PF-1");

            stored.Should().NotBeNull();
            stored.ProviderFundingId.Should().Be("PF-1");
            stored.DeliveryUkprn.Should().Be(10001234);
            stored.FundingAllocationLines.Select(l => l.FundingLineCode).Should().Equal("VALID");
            stored.FundingAllocationLines.Single().FundingAllocationProfilePeriods.Single().PlannedValue.Should().Be(10m);
            link.ProviderFundingId.Should().Be("PF-1");
            link.FundingId.Should().Be("FUND-1");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Create_ProviderFundingAlreadyInDb_OnlyLinksAllocation()
        {
            _pfRepository.Setup(r => r.IsProviderFundingInDb("PF-2")).ReturnsAsync(true);

            await Sut().CreateProviderFundingAllocation("FUND-2", "PF-2");

            _api.VerifyNoOtherCalls();
            _pfRepository.Verify(r => r.Create(It.IsAny<ProviderFunding>()), Times.Never);
            _pfaRepository.Verify(r => r.Create(It.Is<ProviderFundingAllocation>(p => p.ProviderFundingId == "PF-2" && p.FundingId == "FUND-2")), Times.Once);
        }
    }

    [TestClass]
    public class CovMiscIgnoreItemsOfNoInterestHandlerTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task Handle_MixedAllocations_SendsCrmCommandForInterestingAndDiscardsTheRest()
        {
            var interesting = CovHandlersTestHelper.EntityWithProvider("FUND-A");
            interesting.ProviderFundingAllocations.Single().ProviderFunding.FundingAllocationLines.Add(new FundingAllocationLine("PF-FUND-A", "LINE1"));
            var boring = CovHandlersTestHelper.EntityWithProvider("FUND-B");
            boring.ProviderFundingAllocations.Single().ProviderFunding.FundingAllocationLines.Add(new FundingAllocationLine("PF-FUND-B", "LINE2") { IsOfNoInterest = true });

            var repository = new Mock<IFundingAllocationRepository>();
            repository.Setup(r => r.GetFundingAllocations(It.IsAny<IEnumerable<string>>()))
                .ReturnsAsync(new List<DataStore.Model.FundingAllocation> { interesting, boring });
            var mapping = new Fixture().Create<ContractItemsMappingResult>();
            var mappingService = new Mock<ICfsToFcsCodeMappingService>();
            mappingService.Setup(m => m.GetContractItemsMappingResult(It.IsAny<ContractItemsMappingInput>())).ReturnsAsync(mapping);
            var filter = new Mock<IFundingLineFilterService>();

            var sut = new IgnoreItemsOfNoInterestHandler(Mock.Of<ILogger>(), filter.Object, mappingService.Object, repository.Object);
            var context = new TestableMessageHandlerContext();

            await sut.Handle(new IgnoreItemsOfNoInterestCommand(), context);

            filter.Verify(f => f.FilterOutZeroValuedOfNoInterestLines(It.IsAny<DataStore.Model.FundingAllocation>()), Times.Exactly(2));
            var crmCommand = context.Sent<CreateFundingAllocationInCrmCommand>().Should().ContainSingle().Subject;
            crmCommand.FundingAllocation.FundingId.Should().Be("FUND-A");
            crmCommand.FundingAllocation.ContractType.Should().Be(mapping.ContractType);
            crmCommand.FundingAllocation.FundingType.Should().Be(mapping.FundingTypeCode);
            crmCommand.ReadId.Should().Be(interesting.ReadId);
            context.Sent<CheckForJobCompleteCommand>().Should().BeEmpty();
            repository.Verify(r => r.SetFundingAllocationStatusSubStatus(
                It.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "FUND-B" })),
                FundingAllocationStatus.Discarded, FundingAllocationSubStatus.NonMaterial), Times.Once);
            repository.Verify(r => r.InsertOrUpdateParkingInfoLastDiscarded(
                It.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "FUND-B" })), It.IsAny<DateTime>()), Times.Once);
        }
    }

    [TestClass]
    public class CovMiscEndpointReleaseGroupServiceTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task ResetToAwaitingRelease_UpdatesDbCrmAndNotifiesSlack()
        {
            var names = new[] { "RG1", "RG2" };
            var releaseGroupRepository = new Mock<IReleaseGroupRepository>();
            releaseGroupRepository.Setup(r => r.GetCrmEntityIds(names)).ReturnsAsync(new[] { "crm-1", "crm-2" });
            var crmRepository = new Mock<ICrmReleaseGroupRepository>();
            crmRepository.Setup(r => r.SetToAwaitingRelease(It.IsAny<string>())).Returns(Task.CompletedTask);
            var slack = new Mock<ISlackNotificationService>();

            var sut = new EndpointReleaseGroupService(crmRepository.Object, releaseGroupRepository.Object, slack.Object);

            await sut.ResetToAwaitingReleaseAndSendSlackMessage(names);

            releaseGroupRepository.Verify(r => r.UpdateStatus(names, ReleaseGroupStatus.AwaitingRelease), Times.Once);
            crmRepository.Verify(r => r.SetToAwaitingRelease("crm-1"), Times.Once);
            crmRepository.Verify(r => r.SetToAwaitingRelease("crm-2"), Times.Once);
            slack.Verify(s => s.ReleaseOfReleaseGroupsPreventedDueToBulkImportBeingInProgress(names), Times.Once);
        }
    }
}
