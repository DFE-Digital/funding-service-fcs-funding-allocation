namespace FundingAllocation.Tests.Coverage.Entities
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using FluentAssertions;
    using global::FundingAllocation.DataStore.Model;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using FaModel = global::FundingAllocation.DataStore.Model.FundingAllocation;

    [TestClass]
    public class CovDataStoreModelTests
    {
        private const string FundingId = "AS-2122-LocalAuthority-10024294-1_0";

        private static FaModel CreateFundingAllocation(string ukprn = "10024294") =>
            new FaModel(FundingId, "1_0", "AS-2122", "AS", ukprn, 123.45m, 2, 3, 4, 5);

        private static FundingAllocationLine Line(string providerFundingId, string code, params decimal[] values)
        {
            var line = new FundingAllocationLine(providerFundingId, code);
            var period = 202101;
            foreach (var value in values)
            {
                line.FundingAllocationProfilePeriods.Add(new FundingAllocationProfilePeriod(providerFundingId, code, period++, value));
            }

            return line;
        }

        private static ProviderFundingAllocation ProviderFundingAllocation(string providerFundingId, params FundingAllocationLine[] lines)
        {
            var providerFunding = new ProviderFunding(providerFundingId, 10024294, "LA", "LA-SUB");
            providerFunding.FundingAllocationLines.AddRange(lines);
            return new ProviderFundingAllocation(providerFundingId, FundingId) { ProviderFunding = providerFunding };
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocation_Constructor_MapsValuesAndDerivesName()
        {
            var fa = CreateFundingAllocation();

            fa.FundingId.Should().Be(FundingId);
            fa.FundingVersion.Should().Be("1_0");
            fa.Period.Should().Be("AS-2122");
            fa.AllocationFundingStream.Should().Be("AS");
            fa.UKPRN.Should().Be("10024294");
            fa.Value.Should().Be(123.45m);
            fa.PageNumber.Should().Be(2);
            fa.PositionInPage.Should().Be(3);
            fa.ProviderFundingCount.Should().Be(4);
            fa.ReadId.Should().Be(5);
            fa.FundingAllocationName.Should().Be("AS-2122-LocalAuthority-10024294");
            fa.UkprnAsInt().Should().Be(10024294);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocation_StatusEnums_RoundTripThroughStrings()
        {
            var fa = CreateFundingAllocation();
            fa.FundingAllocationStatus.Should().Be(FundingAllocationStatus.NotSet);
            fa.FundingAllocationSubStatus.Should().Be(FundingAllocationSubStatus.NotSet);

            fa.FundingAllocationStatus = FundingAllocationStatus.Parked;
            fa.FundingAllocationSubStatus = FundingAllocationSubStatus.AwaitingProvider;
            fa.Status.Should().Be("Parked");
            fa.SubStatus.Should().Be("AwaitingProvider");
            fa.FundingAllocationStatus.Should().Be(FundingAllocationStatus.Parked);
            fa.FundingAllocationSubStatus.Should().Be(FundingAllocationSubStatus.AwaitingProvider);

            fa.FundingAllocationStatus = FundingAllocationStatus.NotSet;
            fa.FundingAllocationSubStatus = FundingAllocationSubStatus.NotSet;
            fa.Status.Should().BeNull();
            fa.SubStatus.Should().BeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocation_LineQueries_AggregateAcrossProviderFundings()
        {
            var fa = CreateFundingAllocation();
            var l1 = Line("PF-1-1_0", "L1", 10m, 20m);
            var l2 = Line("PF-1-1_0", "L2", 5m);
            var l3 = Line("PF-2-1_0", "L3", 0m);
            l3.IsOfNoInterest = true;
            fa.ProviderFundingAllocations.Add(ProviderFundingAllocation("PF-1-1_0", l1, l2));
            fa.ProviderFundingAllocations.Add(ProviderFundingAllocation("PF-2-1_0", l3));

            fa.GetTotalPlannedValue().Should().Be(35m);
            fa.GetFundingAllocationLines().Should().Equal(l1, l2, l3);
            var tuples = fa.GetProviderAllocationLines();
            tuples.Should().HaveCount(3);
            tuples.First().allocationFundingStream.Should().Be("AS");
            tuples.First().cfsPeriod.Should().Be("AS-2122");
            tuples.First().contractingUkprn.Should().Be("10024294");
            tuples.First().fundingAllocationLine.Should().BeSameAs(l1);
            fa.HasLinesOfInterest.Should().BeTrue();

            fa.RemoveLines(new[] { new FundingAllocationLine("PF-1-1_0", "L1"), new FundingAllocationLine("PF-1-1_0", "L2") });

            fa.GetFundingAllocationLines().Should().Equal(l3);
            fa.HasLinesOfInterest.Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocation_GetContractItemsMappingInputAndValidationInput()
        {
            var fa = CreateFundingAllocation();
            fa.ProviderFundingAllocations.Add(ProviderFundingAllocation("PF-1-1_0", Line("PF-1-1_0", "L1", 1m), Line("PF-1-1_0", "L2", 1m)));

            var mapping = fa.GetContractItemsMappingInput();
            mapping.AllocationFundingStreamCode.Should().Be("AS");
            mapping.AllocationPeriodId.Should().Be("AS-2122");
            mapping.ProviderType.Should().Be("LA");
            mapping.ProviderSubType.Should().Be("LA-SUB");
            mapping.ContractingUkprn.Should().Be("10024294");

            var validation = fa.ToValidationInput();
            validation.FundingId.Should().Be(FundingId);
            validation.FundingLineCodes.Should().Equal("L1", "L2");
            validation.MappingInput.ProviderType.Should().Be("LA");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocation_GetContractItemsMappingInput_ThrowsWhenNoProviderFundings()
        {
            Action act = () => CreateFundingAllocation().GetContractItemsMappingInput();

            act.Should().Throw<InvalidOperationException>().WithMessage("*one or more ProviderFundingAllocations*");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ProviderFunding_NamesAndNonZeroDetection()
        {
            var pfa = ProviderFundingAllocation("PF-ABC-2_1", Line("PF-ABC-2_1", "L1", 0m));
            var providerFunding = pfa.ProviderFunding;

            pfa.GetProviderFundingName().Should().Be("PF-ABC");
            pfa.GetFundingName().Should().Be("AS-2122-LocalAuthority-10024294");
            providerFunding.GetProviderFundingName().Should().Be("PF-ABC");
            providerFunding.DeliveryUkprn.Should().Be(10024294);
            providerFunding.ProviderFundingAllocations.Should().BeEmpty();
            providerFunding.HasOneOrMoreFundingLinesWithOneOrMoreNonZeroPeriods().Should().BeFalse();

            providerFunding.FundingAllocationLines.Add(Line("PF-ABC-2_1", "L2", 0m, 3m));
            providerFunding.HasOneOrMoreFundingLinesWithOneOrMoreNonZeroPeriods().Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocationLine_EqualityAndNonZeroPeriods()
        {
            var line = Line("PF-1-1_0", "L1", 0m, 4m, 0m);

            line.HaveAnyPeriodsWithPlannedValue().Should().BeTrue();
            line.NonZeroFundingAllocationProfilePeriods.Should().ContainSingle().Which.PlannedValue.Should().Be(4m);
            line.GetProviderFundingName().Should().Be("PF-1");
            line.Equals(new FundingAllocationLine("PF-1-1_0", "L1")).Should().BeTrue();
            line.GetHashCode().Should().Be(new FundingAllocationLine("PF-1-1_0", "L1").GetHashCode());
            line.Equals(new FundingAllocationLine("PF-1-1_0", "L2")).Should().BeFalse();
            line.Equals(null).Should().BeFalse();
            Line("PF-1-1_0", "L1", 0m).HaveAnyPeriodsWithPlannedValue().Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocationProfilePeriod_ParsesPeriodAndIgnoresVersionForEquality()
        {
            var period = new FundingAllocationProfilePeriod("PF-1-1_0", "L1", 202203, 9.5m);

            period.PeriodYear.Should().Be(2022);
            period.PeriodMonth.Should().Be(3);
            period.Equals(new FundingAllocationProfilePeriod("PF-1-2_0", "L1", 202203, 9.5m)).Should().BeTrue();
            period.Equals(new FundingAllocationProfilePeriod("PF-1-1_0", "L1", 202204, 9.5m)).Should().BeFalse();
            period.Equals("other").Should().BeFalse();
            period.GetHashCode().Should().Be(new FundingAllocationProfilePeriod("PF-1-1_0", "L1", 202203, 9.5m).GetHashCode());
        }

        [TestMethod, TestCategory("UnitTest")]
        public void BulkUploadStatus_ProgressStatusMapsToString()
        {
            var id = Guid.NewGuid();
            var status = new BulkUploadStatus(id, "LEVY", "2122", null);

            status.BulkUploadBatchId.Should().Be(id);
            status.FundingTypeCode.Should().Be("LEVY");
            status.FundingPeriodName.Should().Be("2122");
            status.BulkUploadProgressStatus.Should().Be(BulkUploadStatus.UploadStatus.NotSet);

            status.BulkUploadProgressStatus = BulkUploadStatus.UploadStatus.InProgress;
            status.Status.Should().Be("InProgress");
            status.BulkUploadProgressStatus.Should().Be(BulkUploadStatus.UploadStatus.InProgress);

            status.BulkUploadProgressStatus = BulkUploadStatus.UploadStatus.NotSet;
            status.Status.Should().BeNull();

            new BulkUploadStatus { Status = "Loaded" }.BulkUploadProgressStatus.Should().Be(BulkUploadStatus.UploadStatus.Loaded);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingTypeFundingPeriodConfig_MapsConstructorArguments()
        {
            var config = new FundingTypeFundingPeriodConfig("LEVY", "2122", "GRP", "PREV-FT", "2021", true, false, null);

            config.FundingTypeCode.Should().Be("LEVY");
            config.FundingPeriod.Should().Be("2122");
            config.FtpGroupCode.Should().Be("GRP");
            config.PrecedingFtpFundingType.Should().Be("PREV-FT");
            config.PrecedingFtpFundingPeriod.Should().Be("2021");
            config.IncludeAllContractsOnSummaryOfFunding.Should().BeTrue();
            config.AllowNewAmendment.Should().BeFalse();
            config.AllAmendmentsRequireSigning.Should().BeNull();
            config.ContractExpiryDate.Should().BeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingStreamPeriodConfig_MapsArgumentsAndToString()
        {
            var start = new DateTime(2021, 8, 1);
            var end = new DateTime(2022, 7, 31);
            var config = new FundingStreamPeriodConfig("AEB-AS2122", "AEB", "AEBP", start, end);

            config.FundingStreamPeriodCode.Should().Be("AEB-AS2122");
            config.FundingStreamCode.Should().Be("AEB");
            config.AllocationReferencePrefix.Should().Be("AEBP");
            config.StartDate.Should().Be(start);
            config.EndDate.Should().Be(end);
            config.ToString().Should().Be("FundingStreamPeriodCode: AEB-AS2122");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ContractAndReleaseGroup_EnumPropertiesMapToStrings()
        {
            var contract = new Contract("LEVY-1", 2, 3) { RelationshipToFundingAllocationEnum = RelationshipToFundingAllocationEnum.Queued };
            contract.ContractNumber.Should().Be("LEVY-1");
            contract.ContractVersionNumber.Should().Be(2);
            contract.ContractSubVersionNumber.Should().Be(3);
            contract.RelationshipToFundingAllocation.Should().Be("Queued");
            contract.RelationshipToFundingAllocationEnum.Should().Be(RelationshipToFundingAllocationEnum.Queued);

            var crmId = Guid.NewGuid();
            var group = new ReleaseGroup("LEVY", "2122", "FSPG", "CT", crmId, "RG-1");
            group.ReleaseGroupStatus.Should().Be(ReleaseGroupStatus.AwaitingRelease);
            group.Status.Should().Be("AwaitingRelease");
            group.CrmEntityId.Should().Be(crmId);
            group.FundingAllocations.Should().BeEmpty();
            group.ReleaseGroupStatus = ReleaseGroupStatus.Released;
            group.Status.Should().Be("Released");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void SimpleConfigModels_MapConstructorArguments()
        {
            var afs = new AllocationFundingStreamConfig("AS", "AS-2122", "LEVY", "2122", "FSPG");
            afs.AllocationFundingStreamCode.Should().Be("AS");
            afs.AllocationPeriodId.Should().Be("AS-2122");
            afs.FundingTypeCode.Should().Be("LEVY");
            afs.FundingPeriodCode.Should().Be("2122");
            afs.FSPGroupCode.Should().Be("FSPG");

            var line = new AllocationLineConfig("AS", "AS-2122", "L1", "Cat", "FSP", 7);
            line.FundingStreamCode.Should().Be("AS");
            line.PeriodId.Should().Be("AS-2122");
            line.FundingLineCode.Should().Be("L1");
            line.ProviderCategory.Should().Be("Cat");
            line.FspCode.Should().Be("FSP");
            line.DeliverableCode.Should().Be(7);

            var cfs = new CfsCodesToContractTypeConfig("LEVY", "2122", "Cat", "CT");
            cfs.ContractType.Should().Be("CT");
            cfs.ProviderCategory.Should().Be("Cat");

            var fsp = new FspDeliverableConfig("FSP", 3, "Name", 1);
            fsp.DeliverableName.Should().Be("Name");
            fsp.DisplayOrder.Should().Be(1);

            new FundingTypeConfig("LEVY", "LEV").ContractReferencePrefix.Should().Be("LEV");
            new ProviderCategoryException("LEVY", "2122", "1", "Cat").Category.Should().Be("Cat");
            new ProviderTypeConfig("T", "S", "C").Subtype.Should().Be("S");
            new ReleaseGroupGroup(1, 2).ReleaseGroupId.Should().Be(2);
            new StatusSubStatusConfig("S", "SS").SubStatus.Should().Be("SS");
            new ProcessedMessage("m", "e", "t", "b").BusinessKey.Should().Be("b");
            new FundingAllocationPageControl(1, 2).PageNumber.Should().Be(2);
        }
    }
}
