namespace FundingAllocation.Tests.Coverage.Entities
{
    using System.Collections.Generic;
    using System.Linq;
    using FluentAssertions;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using CcAllocation = SFA.FCT.CrossDomain.Integration.Entities.CorporateContract.contractAllocationsContractAllocation;
    using CcDeliverable = SFA.FCT.CrossDomain.Integration.Entities.CorporateContract.contractDeliverablesTypeContractDeliverable;
    using CcPeriod = SFA.FCT.CrossDomain.Integration.Entities.CorporateContract.contractDeliverablePeriodsTypeContractDeliverablePeriod;

    [TestClass]
    public class CovCorporateContractAllocationTests
    {
        private static CcDeliverable Deliverable(int code, int? parentCode = null, params CcPeriod[] periods)
        {
            var deliverable = new CcDeliverable { ParentDeliverableCode = parentCode, unitCost = 2.5m };
            deliverable.deliverable.deliverableCode = code;
            deliverable.contractDeliverablePeriods.AddRange(periods);
            return deliverable;
        }

        [TestMethod, TestCategory("UnitTest")]
        public void AssembleChildDeliverables_NoParentCodes_ReturnsFlatList()
        {
            var flat = new List<CcDeliverable> { Deliverable(1), Deliverable(2) };

            var result = new CcAllocation().AssembleChildDeliverables(flat, null);

            result.Should().BeSameAs(flat);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void AssembleChildDeliverables_BuildsHierarchyFromParentCodes()
        {
            var root = Deliverable(1);
            var child = Deliverable(2, 1);
            var grandChild = Deliverable(3, 2);
            var flat = new List<CcDeliverable> { root, child, grandChild };

            var result = new CcAllocation().AssembleChildDeliverables(flat, null);

            result.Should().ContainSingle().Which.Should().BeSameAs(root);
            root.contractDeliverables.Should().ContainSingle().Which.Should().BeSameAs(child);
            child.contractDeliverables.Should().ContainSingle().Which.Should().BeSameAs(grandChild);
            grandChild.contractDeliverables.Should().BeEmpty();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FlattenAndGetAllDeliverables_SetParentCodesAndRemoveDuplicates()
        {
            var allocation = new CcAllocation();
            var root = Deliverable(1, null, new CcPeriod { plannedValue = 10m, plannedVolume = 1 });
            var child = Deliverable(2, null, new CcPeriod { plannedValue = 5m, plannedVolume = 2 });
            root.contractDeliverables.Add(child);
            allocation.contractDeliverables.Add(root);
            allocation.contractDeliverables.Add(Deliverable(2));

            var flattened = allocation.FlattenDeliverables(allocation.contractDeliverables);
            flattened.Select(d => d.deliverable.deliverableCode).Should().Equal(1, 2, 2);
            child.ParentDeliverableCode.Should().Be(1);
            root.ParentDeliverableCode.Should().BeNull();

            allocation.GetAllDeliverables().Select(d => d.deliverable.deliverableCode).Should().BeEquivalentTo(new[] { 1, 2 });
            allocation.TotalAggregatedPlannedValue().Should().Be(15m);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetFundingStreamPeriodCode_FallsBackToFundingStreamAndPeriod()
        {
            var allocation = new CcAllocation();
            allocation.fundingStream.fundingStreamCode = "AEB";
            allocation.period.period1 = "2122";

            allocation.GetFundingStreamPeriodCode().Should().Be("AEB2122");

            allocation.fundingStreamPeriodCode = "AEB-AS2122";
            allocation.GetFundingStreamPeriodCode().Should().Be("AEB-AS2122");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetAllocationPrefixAndToString_UseAllocationNumber()
        {
            var allocation = new CcAllocation { contractAllocationNumber = "LEVY-1234" };

            allocation.GetAllocationPrefix().Should().Be("LEVY");
            allocation.ToString().Should().Be("LEVY-1234");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void DeliveryOrganisationDetail_IsLazilyCreated()
        {
            var allocation = new CcAllocation();

            var detail = allocation.DeliveryOrganisationDetail;

            detail.Should().NotBeNull();
            allocation.DeliveryOrganisationDetail.Should().BeSameAs(detail);
            allocation.HasDeliveryOrganisation().Should().BeFalse();

            allocation.DeliveryOrganisation = "123";
            allocation.HasDeliveryOrganisation().Should().BeFalse();
            detail.legalName = "Org";
            allocation.HasDeliveryOrganisation().Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void IsModified_TrueWhenStopDateOrReasonPresent()
        {
            new CcAllocation().IsModified.Should().BeFalse();
            new CcAllocation { StopNewStartsDate = System.DateTime.Today }.IsModified.Should().BeTrue();
            new CcAllocation { NewStartsSuspendedReason = "r" }.IsModified.Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Deliverable_AggregatesPeriodValues()
        {
            var deliverable = Deliverable(
                7,
                null,
                new CcPeriod { plannedValue = 100m, plannedVolume = 4 },
                new CcPeriod { plannedValue = 50m, plannedVolume = 6 });

            deliverable.GetDeliverableValue().Should().Be(150m);
            deliverable.AggregatedPlannedValue.Should().Be(150m);
            deliverable.GetDeliverableVolume().Should().Be(10m);
            deliverable.AggregatedPlannedVolume.Should().Be(10);
            deliverable.GetDeliverableUnitCost().Should().Be(2.5m);
            deliverable.GetDeliverableVolumeCost().Should().Be(25m);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Deliverable_EqualityBasedOnDeliverableCode()
        {
            var a = Deliverable(1);
            var b = Deliverable(1);
            var c = Deliverable(2);

            a.Equals(b).Should().BeTrue();
            a.GetHashCode().Should().Be(b.GetHashCode());
            a.Equals(c).Should().BeFalse();
            a.Equals("not a deliverable").Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void DeliverablePeriod_GetValue_OnlyForMatchingAggregateFlag()
        {
            var period = new CcPeriod { aggregate = true, plannedValue = 12m };

            period.GetDeliverablePeriodValue(true).Should().Be(12m);
            period.GetDeliverablePeriodValue(false).Should().Be(0m);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void DeliverablePeriod_GetValue_CalculatesFromVolumeWhenNoPlannedValue()
        {
            var period = new CcPeriod { aggregate = false, plannedValue = 0m, plannedVolume = 3, unitCost = 4m };

            period.GetDeliverablePeriodValue(false).Should().Be(12m);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void DeliverablePeriod_CalculateAndSetPlannedValue()
        {
            var calculated = new CcPeriod { plannedValue = 0m, plannedVolume = 5, unitCost = 2m };
            calculated.CalculateAndSetPlannedValue();
            calculated.plannedValue.Should().Be(10m);

            var existing = new CcPeriod { plannedValue = 7m, plannedVolume = 5, unitCost = 2m };
            existing.CalculateAndSetPlannedValue();
            existing.plannedValue.Should().Be(7m);

            var noCost = new CcPeriod { plannedValue = 0m, plannedVolume = 5, unitCost = 0m };
            noCost.CalculateAndSetPlannedValue();
            noCost.plannedValue.Should().Be(0m);
        }
    }
}
