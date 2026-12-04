namespace FundingAllocation.Tests.Coverage.Services
{
    using System.Linq;
    using FluentAssertions;
    using FundingAllocation.Services;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using SFA.FCT.CrossDomain.Integration.Entities.CorporateContract;

    [TestClass]
    public class CovContractValueAggregatorTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public void Aggregate_ForAsfAllocations_SetsMaximumAndContractValueFromDeliverablePeriods()
        {
            var asf = Allocation("ASF-1", 999m, Deliverable(10m, 20m), Deliverable(5m));
            var nonAsf = Allocation("PSG", 7m, Deliverable(1000m));
            var contract = new ExtendedContractType { contractAllocations = new[] { asf, nonAsf }.ToList() };
            var master = new ExtendedContractType { contracts = new[] { contract }.ToList() };

            new ContractValueAggregator().Aggregate(master);

            asf.maximumContractValue.Should().Be(35m);
            nonAsf.maximumContractValue.Should().Be(7m, "non-ASF allocations are not recalculated");
            contract.contractValue.Should().Be(42m);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Aggregate_WhenTotalIsZero_LeavesContractValueUnchanged()
        {
            var contract = new ExtendedContractType
            {
                contractValue = 123m,
                contractAllocations = new[] { Allocation("ASF", 50m, Deliverable(0m)), Allocation("PSG", 0m) }.ToList()
            };
            var other = new ExtendedContractType
            {
                contractValue = 1m,
                contractAllocations = new[] { Allocation("PSG", 8m) }.ToList()
            };

            new ContractValueAggregator().Aggregate(new ExtendedContractType { contracts = new[] { contract, other }.ToList() });

            contract.contractAllocations[0].maximumContractValue.Should().Be(0m);
            contract.contractValue.Should().Be(123m);
            other.contractValue.Should().Be(8m);
        }

        private static ExtendedContractAllocation Allocation(string stream, decimal max, params contractDeliverablesTypeContractDeliverable[] deliverables)
        {
            var allocation = new ExtendedContractAllocation { maximumContractValue = max };
            allocation.fundingStream.fundingStreamCode = stream;
            allocation.contractDeliverables.AddRange(deliverables);
            return allocation;
        }

        private static contractDeliverablesTypeContractDeliverable Deliverable(params decimal[] periodValues)
        {
            var deliverable = new contractDeliverablesTypeContractDeliverable();
            deliverable.contractDeliverablePeriods.AddRange(periodValues.Select(v =>
                new contractDeliverablePeriodsTypeContractDeliverablePeriod { plannedValue = v }));
            return deliverable;
        }
    }
}
