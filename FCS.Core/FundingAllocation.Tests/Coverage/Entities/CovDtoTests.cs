namespace FundingAllocation.Tests.Coverage.Entities
{
    using System;
    using System.Collections.Generic;
    using FluentAssertions;
    using global::FundingAllocation.DataStore.Model;
    using global::FundingAllocation.Dto;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Dtos;

    [TestClass]
    public class CovDtoTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocationLevelInfo_EqualityHashCodeAndToString()
        {
            var info = new FundingAllocationLevelInfo("100", "AS-2122", "AS");

            info.ToString().Should().Be("ContractingUkprn: 100, AllocationPeriod: AS-2122, AllocationFundingStreamCode:AS");
            info.Equals(new FundingAllocationLevelInfo("100", "AS-2122", "AS")).Should().BeTrue();
            info.GetHashCode().Should().Be(new FundingAllocationLevelInfo("100", "AS-2122", "AS").GetHashCode());
            info.Equals(new FundingAllocationLevelInfo("100", "AS-2122", "XX")).Should().BeFalse();
            info.Equals(new FundingAllocationLevelInfo("101", "AS-2122", "AS")).Should().BeFalse();
            info.Equals("100").Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ContractAllocationInfo_TotalsAndDeliveryUkprn()
        {
            var deliverables = new[]
            {
                new ContractDeliverableInfo(1, "D1", 1, new[]
                {
                    new FundingAllocationProfilePeriod("PF-1", "L1", 202101, 10m),
                    new FundingAllocationProfilePeriod("PF-1", "L1", 202102, 2.5m)
                }),
                new ContractDeliverableInfo(2, "D2", 2, new[] { new FundingAllocationProfilePeriod("PF-1", "L2", 202101, 7.5m) })
            };
            var single = new ContractAllocationInfo("AS-2122", "AS", "ASP", 100, deliverables, 1);

            deliverables[0].GetTotalPlannedValue().Should().Be(12.5m);
            single.GetTotalPlannedValue().Should().Be(20m);
            single.GetDeliveryUkprnIfDifferentToContracting(100).Should().BeEmpty();
            single.GetDeliveryUkprnIfDifferentToContracting(200).Should().Be("100");
            new ContractAllocationInfo("AS-2122", "AS", "ASP", 100, deliverables, 2)
                .GetDeliveryUkprnIfDifferentToContracting(100).Should().Be("100");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingTypeFundingPeriod_EqualityAndToString()
        {
            var ftp = new FundingTypeFundingPeriod("LEVY", "2122");

            ftp.ToString().Should().Be("(FundingType: LEVY, FundingPeriod: 2122)");
            ftp.Equals(ftp).Should().BeTrue();
            ftp.Equals(new FundingTypeFundingPeriod("LEVY", "2122")).Should().BeTrue();
            ftp.GetHashCode().Should().Be(new FundingTypeFundingPeriod("LEVY", "2122").GetHashCode());
            ftp.Equals(new FundingTypeFundingPeriod("LEVY", "2223")).Should().BeFalse();
            ftp.Equals(null).Should().BeFalse();
            ftp.Equals("LEVY").Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void LogicalAllocationInfo_EqualityAndToString()
        {
            var info = new LogicalAllocationInfo("FSP", 100);

            info.ToString().Should().Be("FspCode: FSP, Ukprn: 100");
            info.Equals(info).Should().BeTrue();
            info.Equals(new LogicalAllocationInfo("FSP", 100)).Should().BeTrue();
            info.GetHashCode().Should().Be(new LogicalAllocationInfo("FSP", 100).GetHashCode());
            info.Equals(new LogicalAllocationInfo("FSP", 101)).Should().BeFalse();
            info.Equals(null).Should().BeFalse();
            info.Equals(1).Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ProviderFundingInfo_EqualityAndToString()
        {
            ProviderFundingInfo Create(string line = "L1") => new ProviderFundingInfo("T", "S", "AS", "AS-2122", line, "100");
            var info = Create();

            info.ToString().Should().Be("ProviderType: T, ProviderSubType: S, FundingStreamCode: AS, FundingPeriodId: AS-2122, FundingLineCode: L1, ContractingUkprn: 100");
            info.Equals(Create()).Should().BeTrue();
            info.GetHashCode().Should().Be(Create().GetHashCode());
            info.Equals(Create("L2")).Should().BeFalse();
            info.Equals(new object()).Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ResultDtos_ToStringFormats()
        {
            new CheckForReadCompleteResult(true, 5).ToString().Should().Be("IsComplete: True, ReadId: 5");
            new ConfigValidationResult(new[] { "a", "b" }, new[] { "c" }, new string[0], new[] { "d" }).ToString()
                .Should().Be("AwaitingFundingAllocationConfig: a, b, AwaitingContractTypeConfig: c, AwaitingFundingLineCodeFundingIds: Passed: d");
            new FilterCheckResult(new[] { "a", "b" }, new[] { "c" }).ToString()
                .Should().Be("FundingIdsForContractControl: 2, FundingIdsFilteredOut: 1");
            new ReleaseGroupNameValidationResult(new[] { "a" }, new string[0]).ToString()
                .Should().Be("ValidReleaseGroupNames: 1, ReleaseGroupNamesWithFundingInfoBulkUploadedInProgress:0");

            var mapping = new ContractItemsMappingResult("LEVY", "AY2122", "FSPG", "CT");
            new FundingAllocationContractGroup(100, "LEVY", "AY2122", new[] { "f1", "f2" }, mapping).ToString()
                .Should().Be("ContractingUkprn: 100, FundingType: LEVY, FundingPeriod: AY2122 ContractItemsMappings: [" + mapping + "], FundingAllocationIds: [f1, f2]");
            new FundingAllocationContractGroup(100, "LEVY", "AY2122", null, mapping).ToString()
                .Should().EndWith("FundingAllocationIds: []");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocationInfoAndGroupingInfo_DeriveValues()
        {
            new FundingAllocationInfo("AS-2122-LA-100-1_0", "crm").FundingAllocationName.Should().Be("AS-2122-LA-100");

            var grouping = new FundingAllocationGroupingInfo("F1", "AS", "AS-2122", "100", "T", "S");
            var input = grouping.GetContractItemsMappingInput;
            input.AllocationFundingStreamCode.Should().Be("AS");
            input.AllocationPeriodId.Should().Be("AS-2122");
            input.ProviderType.Should().Be("T");
            input.ProviderSubType.Should().Be("S");
            input.ContractingUkprn.Should().Be("100");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ApiDtos_ValidationAndPeriodParsing()
        {
            new FundingAllocationLineApiDto { Type = "Payment", Value = "10" }.IsValid().Should().BeTrue();
            new FundingAllocationLineApiDto { Type = "Information", Value = "10" }.IsValid().Should().BeFalse();
            new FundingAllocationLineApiDto { Type = "Payment", Value = "" }.IsValid().Should().BeFalse();

            new FundingAllocationProfilePeriodApiDto { Month = "March", Year = 2022 }.GetPeriod().Should().Be(202203);
            new FundingAllocationProfilePeriodApiDto { Month = "November", Year = 2021 }.GetPeriod().Should().Be(202111);
        }
    }
}
