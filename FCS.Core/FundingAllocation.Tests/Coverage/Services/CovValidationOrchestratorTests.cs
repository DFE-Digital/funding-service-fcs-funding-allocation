namespace FundingAllocation.Tests.Coverage.Services
{
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Dto;
    using FundingAllocation.Endpoints.CheckForReadComplete;
    using FundingAllocation.Services;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using SFA.FCT.Framework.Logging.Interfaces;

    [TestClass]
    public class CovValidationOrchestratorTests
    {
        private Mock<IPreContractControlService> _preContractControlService;
        private Mock<ICheckForReadCompleteNotificationService> _notificationService;
        private ValidationOrchestrator _sut;

        [TestInitialize]
        public void Setup()
        {
            _preContractControlService = new Mock<IPreContractControlService>();
            _notificationService = new Mock<ICheckForReadCompleteNotificationService>();
            _sut = new ValidationOrchestrator(_preContractControlService.Object, _notificationService.Object, Mock.Of<ILogger>());
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ValidateAndProcess_BuildsCommandsSetsStatusesNotifiesAndBatchesDiscards()
        {
            var valid = Allocation("PSG-AY-2122-1001-2_0", "10001", 10001, 20002);
            var invalid = Allocation("PSG-AY-2122-1002-1_0", "30003", 40004);
            var parking = Enumerable.Range(1, 150).Select(i => $"PSG-P{i}-1_0").ToList();
            var parkResult = new PreContractControlParkCheckResult(
                new[] { valid }, parking, new[] { "NM-1_0" }, new[] { "FA-1_0" }, new[] { "CT-1_0" }, new[] { "LINE-1_0" },
                new[] { valid, invalid }, new[] { "MX-1_0" });
            var fundingIds = new List<string> { valid.FundingId, invalid.FundingId };
            _preContractControlService.Setup(s => s.GetParkCheckResult(fundingIds, 7)).ReturnsAsync(parkResult);

            var (createCommands, discardCommands) = await _sut.ValidateAndProcess(fundingIds, 7);

            createCommands.Should().HaveCount(2);
            var first = createCommands.First();
            first.FundingId.Should().Be(valid.FundingId);
            first.Ukprns.Should().BeEquivalentTo(new[] { 10001, 20002 });
            first.PassedConfigValidation.Should().BeTrue();
            first.ReadId.Should().Be(3);
            first.IsPostReadProviderNotFoundCheck.Should().BeFalse();
            first.ParkedConfigSubStatus.Should().BeEmpty();
            var second = createCommands.Last();
            second.Ukprns.Should().BeEquivalentTo(new[] { 40004, 30003 });
            second.PassedConfigValidation.Should().BeFalse();

            _preContractControlService.Verify(s => s.SetStatuses(
                parkResult.FundingIdsForParkingAwaitingOutcome,
                parkResult.FundingIdsForDiscardingNonMaterialUpdate,
                parkResult.FundingIdsAwaitingContractTypeConfig,
                parkResult.FundingIdsAwaitingFundingAllocationConfig,
                parkResult.FundingIdsAwaitingFundingLineConfig,
                It.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { valid.FundingId })),
                parkResult.MutualExclusiveForAdultFilterCheckResult), Times.Once);
            _notificationService.Verify(n => n.NotifySlackRegardingParkedFundingAllocations(7), Times.Once);

            discardCommands.Select(c => c.FundingNamesForDiscarding.Count).Should().Equal(100, 55);
            discardCommands.Should().OnlyContain(c => c.ReadIdToIgnore == 7);
            discardCommands.SelectMany(c => c.FundingNamesForDiscarding).Should()
                .StartWith("PSG-P1").And.EndWith("PSG-AY-2122-1001").And.Contain(new[] { "NM", "FA", "CT", "LINE" });
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ValidateAndProcess_WhenNothingToProcess_ReturnsNoCommandsButStillNotifies()
        {
            var empty = new List<string>();
            var parkResult = new PreContractControlParkCheckResult(
                new List<FundingAllocation>(), empty, empty, empty, empty, empty, new List<FundingAllocation>(), empty);
            _preContractControlService.Setup(s => s.GetParkCheckResult(It.IsAny<IReadOnlyCollection<string>>(), 1)).ReturnsAsync(parkResult);

            var (createCommands, discardCommands) = await _sut.ValidateAndProcess(empty, 1);

            createCommands.Should().BeEmpty();
            discardCommands.Should().BeEmpty();
            _notificationService.Verify(n => n.NotifySlackRegardingParkedFundingAllocations(1), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ValidateAndProcessProviderNotFound_UsesReadIdNotInSystemAndReportsParkedSubStatus()
        {
            var valid = Allocation("V-1_0", "1", 1);
            var faConfig = Allocation("FA-1_0", "2", 2);
            var ctConfig = Allocation("CT-1_0", "3", 3);
            var lineConfig = Allocation("LINE-1_0", "4", 4);
            var empty = new List<string>();
            var parkResult = new PreContractControlParkCheckResult(
                new[] { valid }, empty, empty, new[] { faConfig.FundingId }, new[] { ctConfig.FundingId }, new[] { lineConfig.FundingId },
                new[] { valid, faConfig, ctConfig, lineConfig }, empty);
            var ids = new List<string> { "V-1_0" };
            _preContractControlService.Setup(s => s.GetParkCheckResult(ids, -1)).ReturnsAsync(parkResult);

            var commands = await _sut.ValidateAndProcessProviderNotFound(ids);

            commands.Select(c => c.ParkedConfigSubStatus).Should().Equal(
                "",
                nameof(FundingAllocationSubStatus.AwaitingFundingAllocationConfig),
                nameof(FundingAllocationSubStatus.AwaitingContractTypeConfig),
                nameof(FundingAllocationSubStatus.AwaitingFundingLineConfig));
            commands.Should().OnlyContain(c => c.IsPostReadProviderNotFoundCheck);
            commands.Select(c => c.PassedConfigValidation).Should().Equal(true, false, false, false);
            commands.Last().Ukprns.Should().Equal(4);
            _preContractControlService.Verify(s => s.SetStatuses(
                empty, empty, parkResult.FundingIdsAwaitingContractTypeConfig, parkResult.FundingIdsAwaitingFundingAllocationConfig,
                parkResult.FundingIdsAwaitingFundingLineConfig, It.IsAny<IReadOnlyCollection<string>>(), empty), Times.Once);
            _notificationService.VerifyNoOtherCalls();
        }

        private static FundingAllocation Allocation(string fundingId, string ukprn, params int[] deliveryUkprns)
        {
            var fa = new FundingAllocation(fundingId, "1_0", "AY-2122", "PSG", ukprn, 0, 0, 0, deliveryUkprns.Length, 3);
            foreach (var deliveryUkprn in deliveryUkprns)
            {
                fa.ProviderFundingAllocations.Add(new ProviderFundingAllocation($"PF-{deliveryUkprn}", fundingId)
                {
                    ProviderFunding = new ProviderFunding($"PF-{deliveryUkprn}", deliveryUkprn, "Academy", "Sub")
                });
            }

            return fa;
        }
    }
}
