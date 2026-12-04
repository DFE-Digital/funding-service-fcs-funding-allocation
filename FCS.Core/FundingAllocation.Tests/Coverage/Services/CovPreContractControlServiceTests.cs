namespace FundingAllocation.Tests.Coverage.Services
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Dto;
    using FundingAllocation.Repositories;
    using FundingAllocation.Services;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;

    [TestClass]
    public class CovPreContractControlServiceTests
    {
        private Mock<IFundingAllocationRepository> _repository;
        private Mock<INonMaterialCheckService> _nonMaterialCheckService;
        private Mock<IConfigValidationService> _configValidationService;
        private PreContractControlService _sut;

        [TestInitialize]
        public void Setup()
        {
            _repository = new Mock<IFundingAllocationRepository>();
            _nonMaterialCheckService = new Mock<INonMaterialCheckService>(MockBehavior.Strict);
            _configValidationService = new Mock<IConfigValidationService>(MockBehavior.Strict);
            _sut = new PreContractControlService(_repository.Object, _nonMaterialCheckService.Object, _configValidationService.Object);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetStatuses_WhenAllListsPopulated_SetsEveryStatusAndRecordsDiscards()
        {
            var parking = Ids("park");
            var nonMaterial = Ids("nm");
            var contractType = Ids("ct");
            var faConfig = Ids("fa");
            var lineConfig = Ids("line");
            var contractControl = Ids("cc");
            var mutualExclusive = Ids("mx");

            await _sut.SetStatuses(parking, nonMaterial, contractType, faConfig, lineConfig, contractControl, mutualExclusive);

            _repository.Verify(r => r.SetFundingAllocationStatusSubStatus(contractControl, FundingAllocationStatus.NotSet, FundingAllocationSubStatus.NotSet), Times.Once);
            _repository.Verify(r => r.SetFundingAllocationsParkedSubStatus(parking, FundingAllocationSubStatus.AwaitingOutcome), Times.Once);
            _repository.Verify(r => r.SetFundingAllocationStatusSubStatus(nonMaterial, FundingAllocationStatus.Discarded, FundingAllocationSubStatus.NonMaterialUpdate), Times.Once);
            _repository.Verify(r => r.InsertOrUpdateParkingInfoLastDiscarded(nonMaterial, It.IsAny<DateTime>()), Times.Once);
            _repository.Verify(r => r.SetFundingAllocationStatusSubStatus(mutualExclusive, FundingAllocationStatus.Discarded, FundingAllocationSubStatus.NonMutualExclusive), Times.Once);
            _repository.Verify(r => r.InsertOrUpdateParkingInfoLastDiscarded(mutualExclusive, It.IsAny<DateTime>()), Times.Once);
            _repository.Verify(r => r.SetFundingAllocationsParkedSubStatus(contractType, FundingAllocationSubStatus.AwaitingContractTypeConfig), Times.Once);
            _repository.Verify(r => r.SetFundingAllocationsParkedSubStatus(faConfig, FundingAllocationSubStatus.AwaitingFundingAllocationConfig), Times.Once);
            _repository.Verify(r => r.SetFundingAllocationsParkedSubStatus(lineConfig, FundingAllocationSubStatus.AwaitingFundingLineConfig), Times.Once);
            _repository.VerifyNoOtherCalls();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetStatuses_WhenOptionalListsEmptyAndMutualExclusiveNull_OnlySetsAwaitingConfigSubStatuses()
        {
            var empty = new List<string>();

            await _sut.SetStatuses(empty, empty, empty, empty, empty, empty);

            _repository.Verify(r => r.SetFundingAllocationStatusSubStatus(It.IsAny<IEnumerable<string>>(), It.IsAny<FundingAllocationStatus>(), It.IsAny<FundingAllocationSubStatus>()), Times.Never);
            _repository.Verify(r => r.InsertOrUpdateParkingInfoLastDiscarded(It.IsAny<IEnumerable<string>>(), It.IsAny<DateTime>()), Times.Never);
            _repository.Verify(r => r.SetFundingAllocationsParkedSubStatus(empty, FundingAllocationSubStatus.AwaitingOutcome), Times.Never);
            _repository.Verify(r => r.SetFundingAllocationsParkedSubStatus(empty, FundingAllocationSubStatus.AwaitingContractTypeConfig), Times.Once);
            _repository.Verify(r => r.SetFundingAllocationsParkedSubStatus(empty, FundingAllocationSubStatus.AwaitingFundingAllocationConfig), Times.Once);
            _repository.Verify(r => r.SetFundingAllocationsParkedSubStatus(empty, FundingAllocationSubStatus.AwaitingFundingLineConfig), Times.Once);
            _repository.VerifyNoOtherCalls();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetStatuses_WhenMutualExclusiveListEmpty_DoesNotDiscard()
        {
            var empty = new List<string>();

            await _sut.SetStatuses(empty, empty, empty, empty, empty, empty, empty);

            _repository.Verify(r => r.SetFundingAllocationStatusSubStatus(It.IsAny<IEnumerable<string>>(), FundingAllocationStatus.Discarded, It.IsAny<FundingAllocationSubStatus>()), Times.Never);
            _repository.Verify(r => r.InsertOrUpdateParkingInfoLastDiscarded(It.IsAny<IEnumerable<string>>(), It.IsAny<DateTime>()), Times.Never);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingIdsToBeUnParkedOnApproval_BuildsResultFromParkedAllocationsAndFilters()
        {
            const string approved = "PSG-AY-2122-1001-2_0";
            var parkedIds = new List<string> { "PSG-AY-2122-1001-3_0", "PSG-AY-2122-1001-4_0", "PSG-AY-2122-1001-5_0" };
            var allocations = parkedIds.Select(id => Allocation(id)).ToList();

            _repository
                .Setup(r => r.GetFundingIdsForFundingNamesAndStatus(It.IsAny<IEnumerable<string>>(), FundingAllocationStatus.Parked))
                .ReturnsAsync(parkedIds);
            _repository
                .Setup(r => r.GetFundingAllocationsIncludingProvidersAndLines(parkedIds))
                .ReturnsAsync(allocations);

            IReadOnlyCollection<FundingAllocationValidationInput> validationInputs = null;
            _configValidationService
                .Setup(s => s.GetAwaitingConfigFilterResult(It.IsAny<IReadOnlyCollection<FundingAllocationValidationInput>>()))
                .Callback<IReadOnlyCollection<FundingAllocationValidationInput>>(i => validationInputs = i)
                .ReturnsAsync(new ConfigValidationResult(
                    new[] { "faCfg" }, new[] { "ctCfg" }, new[] { "lineCfg" }, new[] { parkedIds[0], parkedIds[1] }));
            _nonMaterialCheckService
                .Setup(s => s.GetFilterCheckResult(It.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { parkedIds[0], parkedIds[1] }))))
                .ReturnsAsync(new FilterCheckResult(new[] { parkedIds[1] }, new[] { parkedIds[0] }));
            var approvedIds = new List<string> { approved };
            _nonMaterialCheckService
                .Setup(s => s.GetLoanFilterCheckResult(approvedIds))
                .ReturnsAsync(new FilterCheckResult(new string[0], new[] { "mx" }));

            var result = await _sut.GetFundingIdsToBeUnParkedOnApproval(approvedIds);

            _repository.Verify(r => r.GetFundingIdsForFundingNamesAndStatus(
                It.Is<IEnumerable<string>>(n => n.SequenceEqual(new[] { "PSG-AY-2122-1001" })), FundingAllocationStatus.Parked), Times.Once);
            validationInputs.Select(v => v.FundingId).Should().Equal(parkedIds);
            result.FundingIdsForContractControl.Should().Equal(parkedIds[1]);
            result.FundingIdsForParkingAwaitingOutcome.Should().BeEmpty();
            result.FundingIdsForDiscardingNonMaterialUpdate.Should().Equal(parkedIds[0]);
            result.FundingIdsAwaitingFundingAllocationConfig.Should().Equal("faCfg");
            result.FundingIdsAwaitingContractTypeConfig.Should().Equal("ctCfg");
            result.FundingIdsAwaitingFundingLineConfig.Should().Equal("lineCfg");
            result.AllFundingAllocations.Should().BeSameAs(allocations);
            result.MutualExclusiveForAdultFilterCheckResult.Should().Equal("mx");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFundingIdsToBeUnParkedOnApproval_WhenLoanFilterReturnsNull_LeavesMutualExclusiveNull()
        {
            var noIds = new List<string>();
            _repository
                .Setup(r => r.GetFundingIdsForFundingNamesAndStatus(It.IsAny<IEnumerable<string>>(), FundingAllocationStatus.Parked))
                .ReturnsAsync(noIds);
            _repository
                .Setup(r => r.GetFundingAllocationsIncludingProvidersAndLines(noIds))
                .ReturnsAsync(new List<FundingAllocation>());
            _configValidationService
                .Setup(s => s.GetAwaitingConfigFilterResult(It.IsAny<IReadOnlyCollection<FundingAllocationValidationInput>>()))
                .ReturnsAsync(new ConfigValidationResult(noIds, noIds, noIds, noIds));
            _nonMaterialCheckService
                .Setup(s => s.GetFilterCheckResult(It.IsAny<IReadOnlyCollection<string>>()))
                .ReturnsAsync(new FilterCheckResult(noIds, noIds));
            _nonMaterialCheckService
                .Setup(s => s.GetLoanFilterCheckResult(It.IsAny<IReadOnlyCollection<string>>()))
                .ReturnsAsync((FilterCheckResult)null);

            var result = await _sut.GetFundingIdsToBeUnParkedOnApproval(new List<string> { "X-1_0" });

            result.MutualExclusiveForAdultFilterCheckResult.Should().BeNull();
            result.FundingIdsForContractControl.Should().BeEmpty();
        }

        private static List<string> Ids(string prefix) => new List<string> { $"{prefix}-1", $"{prefix}-2" };

        private static FundingAllocation Allocation(string fundingId)
        {
            var fa = new FundingAllocation(fundingId, "1_0", "AY-2122", "PSG", "10001", 0, 0, 0, 1, 1);
            var pfa = new ProviderFundingAllocation("PF-" + fundingId, fundingId)
            {
                ProviderFunding = new ProviderFunding("PF-" + fundingId, 10001, "Academy", "Sub")
            };
            pfa.ProviderFunding.FundingAllocationLines.Add(new FundingAllocationLine("PF-" + fundingId, "L1"));
            fa.ProviderFundingAllocations.Add(pfa);
            return fa;
        }
    }
}
