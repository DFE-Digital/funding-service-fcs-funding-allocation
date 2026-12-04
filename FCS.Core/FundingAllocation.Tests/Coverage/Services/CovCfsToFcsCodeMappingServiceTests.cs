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
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Dtos;

    [TestClass]
    public class CovCfsToFcsCodeMappingServiceTests
    {
        private const string LaMaintained = "Local authority maintained schools";

        private Mock<IContractTypeRepository> _contractTypeRepository;
        private Mock<IProviderCategoryRepository> _providerCategoryRepository;
        private Mock<IAllocationFundingStreamConfigRepository> _fundingStreamConfigRepository;
        private Mock<IAllocationLineConfigRepository> _lineConfigRepository;
        private CfsToFcsCodeMappingService _sut;

        [TestInitialize]
        public void Setup()
        {
            _contractTypeRepository = new Mock<IContractTypeRepository>(MockBehavior.Strict);
            _providerCategoryRepository = new Mock<IProviderCategoryRepository>(MockBehavior.Strict);
            _fundingStreamConfigRepository = new Mock<IAllocationFundingStreamConfigRepository>(MockBehavior.Strict);
            _lineConfigRepository = new Mock<IAllocationLineConfigRepository>(MockBehavior.Strict);

            _fundingStreamConfigRepository
                .Setup(r => r.GetAllocationFundingStreamConfig(It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(("GRP", "AY2122", "FT"));

            _sut = new CfsToFcsCodeMappingService(
                _contractTypeRepository.Object,
                _providerCategoryRepository.Object,
                _fundingStreamConfigRepository.Object,
                _lineConfigRepository.Object);
        }

        [TestMethod, TestCategory("UnitTest")]
        [DataRow(LaMaintained, "LA AA", "SSF")]
        [DataRow("Schoo", "LA AA", "SSF")]
        [DataRow(LaMaintained, "OTHER", "OTHER")]
        [DataRow("Academy", "LA AA", "LA AA")]
        [DataRow(null, null, null)]
        public void GetDeliveryUkprnForContracting_MapsLaAaToSsfOnlyForMaintainedSchools(
            string providerType, string category, string expected)
        {
            _sut.GetDeliveryUkprnForContracting(providerType, category).Should().Be(expected);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFspCodeDeliverable_WhenCategoryMatches_ReturnsMatchingConfigAndPassesThroughArguments()
        {
            var pfi = Pfi("Academy", "Sub", "PSG", "AY-2122", "LINE1", "10001");
            SetupCategory("ACAD");
            SetupLines(
                Line("DEF-FSP", "DEFAULT", 1),
                Line("ACAD-FSP", "ACAD", 2));

            var result = await _sut.GetFspCodeDeliverable(pfi);

            result.FspCode.Should().Be("ACAD-FSP");
            result.DeliverableCode.Should().Be(2);
            result.DeliverableName.Should().Be("Name2");
            result.DisplayOrder.Should().Be(20);
            result.FundingStreamCode.Should().Be("FS2");
            result.AllocationReferencePrefix.Should().Be("PRE2");

            _fundingStreamConfigRepository.Verify(r => r.GetAllocationFundingStreamConfig("PSG", "AY-2122"), Times.Once);
            _providerCategoryRepository.Verify(r => r.GetProviderCategoryExceptionOrDefault("Academy", "Sub", "FT", "AY2122", "10001"), Times.Once);
            _lineConfigRepository.Verify(r => r.GetAllocationLineConfigs("PSG", "AY-2122", "LINE1"), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFspCodeDeliverable_WhenNoCategoryMatches_FallsBackToDefault()
        {
            SetupCategory("UNKNOWN");
            SetupLines(Line("ACAD-FSP", "ACAD", 2), Line("DEF-FSP", "DEFAULT", 1));

            var result = await _sut.GetFspCodeDeliverable(Pfi("Academy"));

            result.FspCode.Should().Be("DEF-FSP");
            result.DeliverableCode.Should().Be(1);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetFspCodeDeliverable_ForMaintainedSchoolWithLaAaCategory_UsesSsfConfig()
        {
            SetupCategory("LA AA");
            SetupLines(Line("LAAA-FSP", "LA AA", 1), Line("SSF-FSP", "SSF", 2), Line("DEF-FSP", "DEFAULT", 3));

            var result = await _sut.GetFspCodeDeliverable(Pfi(LaMaintained));

            result.FspCode.Should().Be("SSF-FSP");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetFspCodeDeliverable_WhenNoLineConfig_ThrowsWithProviderFundingInfoInMessage()
        {
            SetupCategory("ACAD");
            SetupLines();

            Func<Task> act = () => _sut.GetFspCodeDeliverable(Pfi("Academy"));

            act.Should().Throw<InvalidOperationException>()
                .WithMessage("Failed to find matching Allocation Line Config for: ProviderType: Academy*");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetFspCodeDeliverable_WhenNoMatchAndNoDefault_Throws()
        {
            SetupCategory("UNKNOWN");
            SetupLines(Line("ACAD-FSP", "ACAD", 2));

            Func<Task> act = () => _sut.GetFspCodeDeliverable(Pfi("Academy"));

            act.Should().Throw<InvalidOperationException>();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetContractItemsMappingResult_CombinesFundingStreamConfigAndContractType()
        {
            SetupCategory("ACAD");
            _contractTypeRepository.Setup(r => r.GetContractType("FT", "AY2122", "ACAD")).ReturnsAsync("CT-1");

            var result = await _sut.GetContractItemsMappingResult(
                new ContractItemsMappingInput("PSG", "AY-2122", "Academy", "Sub", "10001"));

            result.Should().Be(new ContractItemsMappingResult("FT", "AY2122", "GRP", "CT-1"));
            _providerCategoryRepository.Verify(r => r.GetProviderCategoryExceptionOrDefault("Academy", "Sub", "FT", "AY2122", "10001"), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetLogicalAllocations_GroupsByFspCodeAndDeliveryUkprn()
        {
            SetupCategory("DEFAULT");
            _lineConfigRepository
                .Setup(r => r.GetAllocationLineConfigs(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync((string fs, string p, string line) =>
                    new List<AllocationLineDeliverableInfo> { Line(line == "L3" ? "FSP-B" : "FSP-A", "DEFAULT", 1) });

            var fa1 = Allocation("PSG-AY-2122-1001-1_0", ("PF1", 111, new[] { "L1", "L2" }), ("PF2", 222, new[] { "L1" }));
            var fa2 = Allocation("PSG-AY-2122-1002-1_0", ("PF3", 111, new[] { "L3", "L1" }));

            var result = await _sut.GetLogicalAllocations(new[] { fa1, fa2 });

            result.Should().BeEquivalentTo(new[]
            {
                new LogicalAllocationInfo("FSP-A", 111),
                new LogicalAllocationInfo("FSP-A", 222),
                new LogicalAllocationInfo("FSP-B", 111)
            });
            _lineConfigRepository.Verify(r => r.GetAllocationLineConfigs("PSG", "AY-2122", It.IsAny<string>()), Times.Exactly(5));
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetLogicalAllocations_WhenNoAllocations_ReturnsEmpty()
        {
            var result = await _sut.GetLogicalAllocations(Enumerable.Empty<FundingAllocation>());

            result.Should().BeEmpty();
        }

        private static ProviderFundingInfo Pfi(string providerType, string subType = "Sub", string stream = "PSG",
            string period = "AY-2122", string line = "LINE1", string ukprn = "10001") =>
            new ProviderFundingInfo(providerType, subType, stream, period, line, ukprn);

        private static AllocationLineDeliverableInfo Line(string fsp, string category, int code) =>
            new AllocationLineDeliverableInfo(fsp, code, category, $"Name{code}", code * 10, $"FS{code}", $"PRE{code}");

        private void SetupCategory(string category) =>
            _providerCategoryRepository
                .Setup(r => r.GetProviderCategoryExceptionOrDefault(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(category);

        private void SetupLines(params AllocationLineDeliverableInfo[] lines) =>
            _lineConfigRepository
                .Setup(r => r.GetAllocationLineConfigs(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(lines.ToList());

        private static FundingAllocation Allocation(string fundingId, params (string pfId, int ukprn, string[] lines)[] providers)
        {
            var fa = new FundingAllocation(fundingId, "1_0", "AY-2122", "PSG", "10001", 0, 0, 0, providers.Length, 1);
            foreach (var (pfId, ukprn, lines) in providers)
            {
                var pfa = new ProviderFundingAllocation(pfId, fundingId)
                {
                    ProviderFunding = new ProviderFunding(pfId, ukprn, "Academy", "Sub")
                };
                pfa.ProviderFunding.FundingAllocationLines.AddRange(lines.Select(l => new FundingAllocationLine(pfId, l)));
                fa.ProviderFundingAllocations.Add(pfa);
            }

            return fa;
        }
    }
}
