namespace FundingAllocation.Tests.Coverage.Entities
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Xml.Serialization;
    using FluentAssertions;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using SFA.FCT.CrossDomain.Integration.Entities.ContractRequest;
    using CrAllocation = SFA.FCT.CrossDomain.Integration.Entities.ContractRequest.contractAllocation;
    using CrContractType = SFA.FCT.CrossDomain.Integration.Entities.ContractRequest.contractType;

    [TestClass]
    public class CovContractRequestTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public void Constructor_InitialisesCollectionsAndChildren()
        {
            var contract = new CrContractType();

            contract.contractor.Should().NotBeNull();
            contract.period.Should().NotBeNull();
            contract.period.periodType1.Should().NotBeNull();
            contract.contracts.Should().BeEmpty();
            contract.contractAllocations.Should().BeEmpty();
            contract.ApprovedAllocationValues.Should().BeEmpty();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void HasUnnumberedAllocations_DetectsMissingNumbers()
        {
            var contract = new CrContractType();
            contract.HasUnnumberedAllocations().Should().BeFalse();

            contract.contractAllocations.Add(new CrAllocation { contractAllocationNumber = "A-1" });
            contract.HasUnnumberedAllocations().Should().BeFalse();

            contract.contractAllocations.Add(new CrAllocation { contractAllocationNumber = "" });
            contract.HasUnnumberedAllocations().Should().BeTrue();

            contract.contractAllocations = null;
            contract.HasUnnumberedAllocations().Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void IsLevyContractAndHasContractNumber()
        {
            new CrContractType { fundingTypeCode = "LEVY" }.IsLevyContract().Should().BeTrue();
            new CrContractType { fundingTypeCode = "AEB" }.IsLevyContract().Should().BeFalse();
            new CrContractType { contractNumber = "LEVY-1" }.HasContractNumber().Should().BeTrue();
            new CrContractType().HasContractNumber().Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        [DataRow(intent.New, true, false, true)]
        [DataRow(intent.RevisedNew, true, false, false)]
        [DataRow(intent.UpdateDraft, true, false, false)]
        [DataRow(intent.Amendment, false, true, false)]
        [DataRow(intent.UpdateDraftAmendment, false, true, false)]
        [DataRow(intent.NewAmendment, false, false, true)]
        [DataRow(intent.DeleteDraft, false, false, false)]
        public void IntentClassification(intent crmIntent, bool isNew, bool isAmendment, bool isNewOrNewAmendment)
        {
            var contract = new CrContractType { CRMIntent = crmIntent };

            contract.IsNewRevisedNewOrUpdateDraft().Should().Be(isNew);
            contract.IsAmendment().Should().Be(isAmendment);
            crmIntent.IsNewOrNewAmendment().Should().Be(isNewOrNewAmendment);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void EnsureAllAllocationsHaveTheSameModificationDetails_CopiesFromFirstModified()
        {
            var stop = new DateTime(2022, 4, 1);
            var inflightStop = new DateTime(2022, 5, 1);
            var contract = new CrContractType();
            var plain = new CrAllocation();
            var modified = new CrAllocation
            {
                StopNewStartsDate = stop,
                InflightStopNewStartsDate = inflightStop,
                NewStartsSuspendedReason = "reason",
                InflightNewStartsSuspendedReason = "inflight"
            };
            contract.contractAllocations.AddRange(new[] { plain, modified });

            contract.EnsureAllAllocationsHaveTheSameModificationDetails(true);

            plain.StopNewStartsDate.Should().Be(stop);
            plain.InflightStopNewStartsDate.Should().Be(inflightStop);
            plain.NewStartsSuspendedReason.Should().Be("reason");
            plain.InflightNewStartsSuspendedReason.Should().Be("inflight");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void EnsureAllAllocationsHaveTheSameModificationDetails_NoOpWhenNotModified()
        {
            var contract = new CrContractType();
            var plain = new CrAllocation();
            contract.contractAllocations.AddRange(new[] { plain, new CrAllocation { NewStartsSuspendedReason = "reason" } });

            contract.EnsureAllAllocationsHaveTheSameModificationDetails(false);

            plain.NewStartsSuspendedReason.Should().BeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Allocation_ComputedProperties()
        {
            var allocation = new CrAllocation();
            allocation.contractDeliverables.Should().BeEmpty();
            allocation.period.Should().NotBeNull();
            allocation.DeliveryOrganisationDetail.Should().NotBeNull();
            allocation.HasBeenAddedOrUpdated.Should().BeFalse();
            allocation.HasDeliveryOrganisation().Should().BeFalse();
            allocation.HasModificationDetails.Should().BeFalse();

            allocation.HasBeenUpdated = true;
            allocation.HasBeenAddedOrUpdated.Should().BeTrue();
            new CrAllocation { HasBeenAdded = true }.HasBeenAddedOrUpdated.Should().BeTrue();

            allocation.DeliveryOrganisation = "123";
            allocation.HasDeliveryOrganisation().Should().BeTrue();

            new CrAllocation { StopNewStartsDate = DateTime.Today }.HasModificationDetails.Should().BeTrue();
            new CrAllocation { NewStartsSuspendedReason = "r" }.HasModificationDetails.Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ContractType_XmlRoundTrip_PreservesSerializedAndDropsIgnoredFields()
        {
            var contract = new CrContractType
            {
                contractNumber = "LEVY-9",
                contractVersionNumber = 3,
                fundingTypeCode = "LEVY",
                CRMIntent = intent.UpdateDraft,
                startDate = new DateTime(2021, 8, 1),
                IsPresentInCrm = true
            };
            contract.contractAllocations.Add(new CrAllocation { contractAllocationNumber = "LEVY-9-1", maximumContractValue = 100m });

            var serializer = new XmlSerializer(typeof(CrContractType));
            string xml;
            using (var writer = new StringWriter())
            {
                serializer.Serialize(writer, contract);
                xml = writer.ToString();
            }

            xml.Should().Contain("Update Draft");
            xml.Should().NotContain("IsPresentInCrm");

            CrContractType result;
            using (var reader = new StringReader(xml))
            {
                result = (CrContractType)serializer.Deserialize(reader);
            }

            result.contractNumber.Should().Be("LEVY-9");
            result.contractVersionNumber.Should().Be(3);
            result.CRMIntent.Should().Be(intent.UpdateDraft);
            result.startDate.Should().Be(new DateTime(2021, 8, 1));
            result.IsPresentInCrm.Should().BeFalse();
            result.contractAllocations.Single().contractAllocationNumber.Should().Be("LEVY-9-1");
            result.IsLevyContract().Should().BeTrue();
        }
    }
}
