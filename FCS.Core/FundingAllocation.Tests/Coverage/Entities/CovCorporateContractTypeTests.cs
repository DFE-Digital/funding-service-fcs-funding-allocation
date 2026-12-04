namespace FundingAllocation.Tests.Coverage.Entities
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using FluentAssertions;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using SFA.FCT.CrossDomain.Integration.Entities.CorporateContract;
    using CcAllocation = SFA.FCT.CrossDomain.Integration.Entities.CorporateContract.contractAllocationsContractAllocation;
    using CcContract = SFA.FCT.CrossDomain.Integration.Entities.CorporateContract.contract;
    using CcContractType = SFA.FCT.CrossDomain.Integration.Entities.CorporateContract.contractType;
    using CcDeliverable = SFA.FCT.CrossDomain.Integration.Entities.CorporateContract.contractDeliverablesTypeContractDeliverable;
    using CcPeriod = SFA.FCT.CrossDomain.Integration.Entities.CorporateContract.contractDeliverablePeriodsTypeContractDeliverablePeriod;

    [TestClass]
    public class CovCorporateContractTypeTests
    {
        private static CcAllocation Allocation(string number, string fsp = null, string fundingStreamCode = "FS")
        {
            var allocation = new CcAllocation { contractAllocationNumber = number, fundingStreamPeriodCode = fsp };
            allocation.fundingStream.fundingStreamCode = fundingStreamCode;
            return allocation;
        }

        private static CcDeliverable Deliverable(int code, params CcPeriod[] periods)
        {
            var deliverable = new CcDeliverable();
            deliverable.deliverable.deliverableCode = code;
            deliverable.contractDeliverablePeriods.AddRange(periods);
            return deliverable;
        }

        private static ExtendedContractAllocation ExtendedAllocation(string number, params CcDeliverable[] deliverables)
        {
            var allocation = new ExtendedContractAllocation { contractAllocationNumber = number };
            allocation.contractDeliverables.AddRange(deliverables);
            return allocation;
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetFundingPeriod_CombinesPeriodTypeCodeAndPeriod()
        {
            var contract = new CcContractType();
            contract.period.periodType.periodTypeCode = periodTypeCodeType.FY;
            contract.period.period1 = "2122";

            contract.GetFundingPeriod().Should().Be("FY2122");
            contract.IsPeriod("2122").Should().BeTrue();
            contract.IsPeriod("2223").Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetFundingPeriod_WhenPeriodNull_Throws()
        {
            var contract = new CcContractType { period = null };

            Action act = () => contract.GetFundingPeriod();

            act.Should().Throw<InvalidOperationException>().WithMessage("The period is null");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetFspCodes_ReturnsDistinctCodesAndFiltersChangedAndSbps()
        {
            var contract = new CcContractType();
            var a1 = Allocation("A-1", "FSP1");
            a1.HasBeenAddedOrUpdated = true;
            var a2 = Allocation("A-2", "FSP1");
            var a3 = Allocation("A-3", "FSP2", "SBPS");
            a3.HasBeenAddedOrUpdated = true;
            var a4 = Allocation("A-4", "FSP3");
            contract.contractAllocations.AddRange(new[] { a1, a2, a3, a4 });

            contract.GetFspCodes().Should().BeEquivalentTo(new[] { "FSP1", "FSP2", "FSP3" });
            contract.GetFspCodesForAllocationsThatHaveChanged().Should().BeEquivalentTo(new[] { "FSP1", "FSP2" });
            contract.GetFspCodesForAllAllocations().Should().BeEquivalentTo(new[] { "FSP1", "FSP3" });
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetOrganisation_ReturnsDeliveryOrganisationDetailOnlyWhenPresent()
        {
            var contract = new CcContractType();
            contract.contractor.ukprn = 100;
            var withDeliveryOrg = Allocation("A-1");
            withDeliveryOrg.DeliveryOrganisation = "200";
            withDeliveryOrg.DeliveryOrganisationDetail = new contractor { ukprn = 200, legalName = "Delivery Org" };
            var withoutDeliveryOrg = Allocation("A-2");
            withoutDeliveryOrg.DeliveryOrganisation = "300";
            contract.contractAllocations.AddRange(new[] { withDeliveryOrg, withoutDeliveryOrg });

            contract.GetOrganisation("A-1").ukprn.Should().Be(200);
            contract.GetOrganisation("A-2").Should().BeSameAs(contract.contractor);
            withDeliveryOrg.GetDeliverOrgOrDefault(1).Should().Be(200);
            withoutDeliveryOrg.GetDeliverOrgOrDefault(1).Should().Be(1);
        }

        [TestMethod, TestCategory("UnitTest")]
        [DataRow("ESF", "ESF-4999", true)]
        [DataRow("ESF", "ESF-5000", false)]
        [DataRow("AEB", "AEB-0001", false)]
        public void IsRoundOneEsf_DependsOnFundingTypeAndNumber(string fundingType, string number, bool expected)
        {
            var contract = new CcContractType { contractNumber = number };
            contract.fundingType.fundingTypeCode = fundingType;

            contract.IsRoundOneEsf().Should().Be(expected);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetNumberPartOfNumber_ParsesSecondSegment()
        {
            new CcContractType { contractNumber = "LEVY-1234" }.GetNumberPartOfNumber().Should().Be(1234);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void RemoveTimeComponentsFromDate_TruncatesContractAndAllocationDates()
        {
            var contract = new CcContractType
            {
                startDate = new DateTime(2021, 8, 1, 10, 30, 0),
                endDate = new DateTime(2022, 7, 31, 23, 59, 59)
            };
            var a1 = Allocation("A-1");
            a1.startDate = new DateTime(2021, 9, 1, 5, 0, 0);
            a1.endDate = new DateTime(2022, 3, 1, 6, 0, 0);
            var a2 = Allocation("A-2");
            a2.startDate = new DateTime(2021, 10, 1, 7, 0, 0);
            contract.contractAllocations.AddRange(new[] { a1, a2 });

            contract.RemoveTimeComponentsFromDate();

            contract.startDate.Should().Be(new DateTime(2021, 8, 1));
            contract.endDate.Should().Be(new DateTime(2022, 7, 31));
            a1.startDate.Should().Be(new DateTime(2021, 9, 1));
            a1.endDate.Should().Be(new DateTime(2022, 3, 1));
            a2.startDate.Should().Be(new DateTime(2021, 10, 1));
            a2.endDate.Should().BeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void RemoveTimeComponentsFromDate_NullStartAndEnd_UsesDefaultStart()
        {
            var contract = new CcContractType();

            contract.RemoveTimeComponentsFromDate();

            contract.startDate.Should().Be(DateTime.MinValue);
            contract.endDate.Should().BeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FlattenDeliverablesOnAllocations_MovesChildrenToAllocationLevel()
        {
            var contract = new CcContractType();
            var parent = Deliverable(1);
            var child = Deliverable(2);
            parent.contractDeliverables.Add(child);
            var allocation = Allocation("A-1");
            allocation.contractDeliverables.Add(parent);
            contract.contractAllocations.Add(allocation);

            contract.FlattenDeliverablesOnAllocations();

            allocation.contractDeliverables.Select(d => d.deliverable.deliverableCode).Should().BeEquivalentTo(new[] { 1, 2 });
            allocation.contractDeliverables.Should().OnlyContain(d => d.contractDeliverables.Count == 0);
            child.ParentDeliverableCode.Should().Be(1);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void AlignDeliveryOrgs_WhenSomeAllocationsForOtherOrg_FillsMissingWithContractor()
        {
            var contract = new CcContractType();
            contract.contractor.ukprn = 100;
            var other = Allocation("A-1");
            other.DeliveryOrganisation = "200";
            var missing = Allocation("A-2");
            contract.contractAllocations.AddRange(new[] { other, missing });

            contract.AlignDeliveryOrgs();

            other.DeliveryOrganisation.Should().Be("200");
            missing.DeliveryOrganisation.Should().Be("100");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void AlignDeliveryOrgs_WhenAllForContractor_ClearsDeliveryOrgs()
        {
            var contract = new CcContractType();
            contract.contractor.ukprn = 100;
            var same = Allocation("A-1");
            same.DeliveryOrganisation = "100";
            var missing = Allocation("A-2");
            contract.contractAllocations.AddRange(new[] { same, missing });

            contract.AlignDeliveryOrgs();

            contract.contractAllocations.Should().OnlyContain(a => a.DeliveryOrganisation == null);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void MergeAllocations_AddsAllocationsNotAlreadyOnContract()
        {
            var contract = new CcContractType();
            contract.contractAllocations.Add(Allocation("A-1"));

            contract.MergeAllocationsOnToContract(new[] { ExtendedAllocation("A-2") }, ContractIntent.New);

            contract.contractAllocations.Select(a => a.contractAllocationNumber).Should().Equal("A-1", "A-2");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void MergeAllocations_UpdateDraft_AppendsNewDeliverables()
        {
            var contract = new CcContractType();
            var existing = Allocation("A-1");
            existing.contractDeliverables.Add(Deliverable(1));
            contract.contractAllocations.Add(existing);

            contract.MergeAllocationsOnToContract(new[] { ExtendedAllocation("A-1", Deliverable(2)) }, ContractIntent.UpdateDraft);

            existing.contractDeliverables.Select(d => d.deliverable.deliverableCode).Should().Equal(1, 2);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void MergeAllocations_UpdateDraft_WithDuplicateDeliverable_Throws()
        {
            var contract = new CcContractType();
            var existing = Allocation("A-1");
            existing.contractDeliverables.Add(Deliverable(1));
            contract.contractAllocations.Add(existing);

            Action act = () => contract.MergeAllocationsOnToContract(new[] { ExtendedAllocation("A-1", Deliverable(1)) }, ContractIntent.UpdateDraft);

            act.Should().Throw<InvalidOperationException>().WithMessage("*should not already be on allocation*");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void MergeAllocations_OtherIntent_UpdatesMatchingPeriodsAndAddsNewDeliverables()
        {
            var contract = new CcContractType();
            var existingPeriod = new CcPeriod { year = 2021, period = 1, plannedValue = 10m };
            var unmatchedPeriod = new CcPeriod { year = 2021, period = 2, plannedValue = 20m };
            var existing = Allocation("A-1");
            existing.contractDeliverables.Add(Deliverable(1, existingPeriod, unmatchedPeriod));
            existing.contractDeliverables.Add(Deliverable(5));
            contract.contractAllocations.Add(existing);

            var toMerge = ExtendedAllocation(
                "A-1",
                Deliverable(1, new CcPeriod { year = 2021, period = 1, plannedValue = 99m }, new CcPeriod { year = 2022, period = 1, plannedValue = 1m }),
                Deliverable(3));

            contract.MergeAllocationsOnToContract(new[] { toMerge }, ContractIntent.Amendment);

            existingPeriod.plannedValue.Should().Be(99m);
            unmatchedPeriod.plannedValue.Should().Be(20m);
            existing.contractDeliverables.Select(d => d.deliverable.deliverableCode).Should().Equal(1, 5, 3);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ComputedFlags_ReflectUnderlyingState()
        {
            var contract = new CcContractType();
            contract.IsNotification.Should().BeTrue();
            contract.IsModified.Should().BeFalse();
            contract.SharedMasterApprovedContracts.Should().BeEmpty();

            contract.IsVariation = true;
            var allocation = Allocation("A-1");
            allocation.NewStartsSuspendedReason = "reason";
            contract.contractAllocations.Add(allocation);
            var shared = new List<ApprovedContractInfo>();
            contract.SharedMasterApprovedContracts = shared;

            contract.IsNotification.Should().BeFalse();
            contract.IsModified.Should().BeTrue();
            contract.SharedMasterApprovedContracts.Should().BeSameAs(shared);

            contract.contractAllocations = null;
            contract.IsModified.Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ExtendedContractType_ChildContractAndAllocations()
        {
            var contract = new ExtendedContractType();
            contract.ChildContract().Should().BeNull();
            contract.contractAllocations.Should().NotBeNull().And.BeEmpty();

            var child = new ExtendedContractType { contractNumber = "C-2" };
            contract.contracts = new List<ExtendedContractType> { child };
            contract.ChildContract().Should().BeSameAs(child);

            var allocations = new List<ExtendedContractAllocation> { ExtendedAllocation("A-1") };
            contract.contractAllocations = allocations;
            contract.contractAllocations.Should().BeSameAs(allocations);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ExtendedContractType_ToString_ListsChildContracts()
        {
            var contract = new ExtendedContractType { contractNumber = "M-1", contractVersionNumber = 3 };
            contract.contractor.ukprn = 12345;
            contract.contracts = new List<ExtendedContractType>
            {
                new ExtendedContractType { contractNumber = "C-1", contractVersionNumber = 1 },
                new ExtendedContractType { contractNumber = "C-2", contractVersionNumber = 2 }
            };

            contract.ToString().Should().Be("{UKPRN: 12345, contractNumber: M-1, version: 3, contracts: [\"C-1-v1\", \"C-2-v2\"]}");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ExtendedContractType_CopyTerminationDetailsToProvisionalFields()
        {
            var stop = new DateTime(2022, 1, 1);
            var termination = new DateTime(2022, 2, 1);
            var cessation = new DateTime(2022, 3, 1);
            var contract = new ExtendedContractType
            {
                StopNewStartsDate = stop,
                NewStartsSuspendedReason = "suspended",
                TerminationDate = termination,
                TerminationReason = "terminated"
            };
            var allocation = new ExtendedContractAllocation
            {
                StopNewStartsDate = stop,
                NewStartsSuspendedReason = "alloc-suspended",
                FundingCessationDate = cessation
            };
            contract.contractAllocations.Add(allocation);

            contract.CopyTerminationDetailsToProvisionalFields();

            contract.InflightStopNewStartsDate.Should().Be(stop);
            contract.InflightNewStartsSuspendedReason.Should().Be("suspended");
            contract.InflightTerminationDate.Should().Be(termination);
            contract.InflightTerminationReason.Should().Be("terminated");
            allocation.InflightStopNewStartsDate.Should().Be(stop);
            allocation.InflightNewStartsSuspendedReason.Should().Be("alloc-suspended");
            allocation.InflightTerminationDate.Should().Be(cessation);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ExtendedContract_DefaultsSchemaVersion()
        {
            var contract = new ExtendedContract();
            contract.schemaVersion.Should().Be(8.04m);
            contract.schemaVersion = 9m;
            contract.schemaVersion.Should().Be(9m);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ExtendedContractAllocation_ToStringAndValueVariation()
        {
            var allocation = new ExtendedContractAllocation { contractAllocationNumber = "ABC-1", ValueVariation = 5m };

            allocation.ToString().Should().Be("AllocationNumber: ABC-1");
            allocation.ValueVariation.Should().Be(5m);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Contract_ToString_SingleChildContract()
        {
            var contract = new CcContract();
            contract.contractor.ukprn = 1000;
            contract.contracts.Add(new CcContractType { contractNumber = "C-1", contractVersionNumber = 2 });

            contract.ToString().Should().Be("{'UKPRN': 1000, 'contractNumber': 'C-1', 'version': 2}");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Contract_ToString_NoChildContracts_DescribesChild()
        {
            var contract = new CcContract { contractNumber = "C-9", contractVersionNumber = 4, contractSubVersionNumber = 1 };

            contract.ToString().Should().Be("Child Contract - Number: C-9, Version: 4, SubVersion: 1");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Contract_ToString_SingleChildWithoutNumber_FallsBackToTypeName()
        {
            var contract = new CcContract();
            contract.contracts.Add(new CcContractType());

            contract.ToString().Should().Be(typeof(CcContract).FullName);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Contract_GetAllocationNumbers_FlattensAcrossChildContracts()
        {
            var contract = new CcContract();
            var c1 = new CcContractType();
            c1.contractAllocations.Add(Allocation("A-1"));
            c1.contractAllocations.Add(Allocation("A-2"));
            var c2 = new CcContractType();
            c2.contractAllocations.Add(Allocation("B-1"));
            contract.contracts.AddRange(new[] { c1, c2 });

            contract.GetAllocationNumbers().Should().Equal("A-1", "A-2", "B-1");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Contractor_GetLegalAddressCsv_SkipsEmptyParts()
        {
            var contractor = new contractor
            {
                addressLine1 = "1 High St",
                addressLine2 = "",
                addressLine3 = null,
                addressLine4 = "Area",
                town = "Coventry",
                county = null,
                postcode = "CV1 1AA"
            };

            contractor.GetLegalAddressCsv().Should().Be("1 High St, Area, Coventry, CV1 1AA");
        }
    }
}
