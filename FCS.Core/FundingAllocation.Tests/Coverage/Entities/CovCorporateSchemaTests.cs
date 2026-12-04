namespace FundingAllocation.Tests.Coverage.Entities
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Xml.Serialization;
    using FluentAssertions;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using CsAllocation = SFA.FCT.CrossDomain.Integration.Entities.CorporateSchema.Contract.contractAllocationsContractAllocation;
    using CsContract = SFA.FCT.CrossDomain.Integration.Entities.CorporateSchema.Contract.contract;
    using CsContractType = SFA.FCT.CrossDomain.Integration.Entities.CorporateSchema.Contract.contractType;
    using CsDeliverable = SFA.FCT.CrossDomain.Integration.Entities.CorporateSchema.Contract.contractDeliverablesTypeContractDeliverable;
    using CsOrgRelationship = SFA.FCT.CrossDomain.Integration.Entities.CorporateSchema.Contract.organisationRelationship;

    [TestClass]
    public class CovCorporateSchemaTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public void Contract_WithSingleChild_FormatsToStringAndNumber()
        {
            var approval = new DateTime(2021, 5, 1);
            var contract = new CsContract();
            contract.contractor.ukprn = 10001;
            contract.contracts.Add(new CsContractType
            {
                contractNumber = "LEVY-1",
                contractVersionNumber = 2,
                contractSubVersionNumber = 3,
                ContractApprovalDate = approval
            });

            contract.ToString().Should().Be("{UKPRN: 10001, contractNumber: LEVY-1, version: 2}");
            contract.GetFirstContractNumber().Should().Be("LEVY-1:2.3");
            contract.GetFirstContractApprovalDate().Should().Be(approval);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Contract_WithoutSingleNumberedChild_FallsBackToTypeName()
        {
            var empty = new CsContract();
            empty.ToString().Should().Be(typeof(CsContract).FullName);
            empty.GetFirstContractNumber().Should().Be(typeof(CsContract).FullName);
            empty.GetFirstContractApprovalDate().Should().BeNull();

            var unnumbered = new CsContract();
            unnumbered.contracts.Add(new CsContractType());
            unnumbered.ToString().Should().Be(typeof(CsContract).FullName);
            unnumbered.GetFirstContractNumber().Should().Be(typeof(CsContract).FullName);

            new CsContract { contracts = null }.GetFirstContractNumber().Should().Be(typeof(CsContract).FullName);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ContractType_ShouldSerialize_DefaultsAreFalse()
        {
            var contract = new CsContractType();

            contract.ShouldSerializecontracts().Should().BeFalse();
            contract.ShouldSerializecontractAllocations().Should().BeFalse();
            contract.ShouldSerializeTerminationContractAttrs().Should().BeFalse();
            contract.ShouldSerializefundingStream().Should().BeFalse();
            contract.ShouldSerializeContractApprovalDate().Should().BeFalse();
            contract.ShouldSerializeStatusLastUpdatedDate().Should().BeFalse();
            contract.ShouldSerializeLastModifiedDate().Should().BeFalse();
            contract.ShouldSerializestartDate().Should().BeFalse();
            contract.ShouldSerializeendDate().Should().BeFalse();
            contract.ShouldSerializecontractValue().Should().BeFalse();
            contract.ShouldSerializeparentContractVersionNumber().Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ContractType_ShouldSerialize_TrueWhenPopulated()
        {
            var contract = new CsContractType
            {
                ContractApprovalDate = DateTime.Today,
                StatusLastUpdatedDate = DateTime.Today,
                LastModifiedDate = DateTime.Today,
                startDate = DateTime.Today,
                endDate = DateTime.Today,
                contractValue = 1m,
                parentContractVersionNumber = 1
            };
            contract.contracts.Add(new CsContractType());
            contract.contractAllocations.Add(new CsAllocation());
            contract.fundingStream.fundingStreamCode = "FS";
            contract.fundingStream.fundingStreamName = "Name";
            contract.fundingStream.fundingTypeCode = "FT";
            contract.TerminationContractAttrs.terminationDate = new DateTime(2022, 1, 1);

            contract.ShouldSerializecontracts().Should().BeTrue();
            contract.ShouldSerializecontractAllocations().Should().BeTrue();
            contract.ShouldSerializeTerminationContractAttrs().Should().BeTrue();
            contract.ShouldSerializefundingStream().Should().BeTrue();
            contract.ShouldSerializeContractApprovalDate().Should().BeTrue();
            contract.ShouldSerializeStatusLastUpdatedDate().Should().BeTrue();
            contract.ShouldSerializeLastModifiedDate().Should().BeTrue();
            contract.ShouldSerializestartDate().Should().BeTrue();
            contract.ShouldSerializeendDate().Should().BeTrue();
            contract.ShouldSerializecontractValue().Should().BeTrue();
            contract.ShouldSerializeparentContractVersionNumber().Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ContractType_ShouldSerializeTerminationAttrs_ConsidersAllocations()
        {
            var contract = new CsContractType();
            contract.TerminationContractAttrs.terminationDate = DateTime.MinValue;
            var allocation = new CsAllocation();
            contract.contractAllocations.Add(allocation);

            contract.ShouldSerializeTerminationContractAttrs().Should().BeFalse();

            allocation.allocationTerminationAttrs.fundingCessationDate = new DateTime(2022, 3, 1);
            contract.ShouldSerializeTerminationContractAttrs().Should().BeTrue();

            contract.TerminationContractAttrs = null;
            contract.ShouldSerializeTerminationContractAttrs().Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ContractType_ShouldSerializeFundingStream_RequiresAllFields()
        {
            var contract = new CsContractType();
            contract.fundingStream.fundingStreamCode = "FS";
            contract.fundingStream.fundingStreamName = "Name";
            contract.ShouldSerializefundingStream().Should().BeFalse();

            contract.fundingStream = null;
            contract.ShouldSerializefundingStream().Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Allocation_ShouldSerialize_DefaultsAreFalse()
        {
            var allocation = new CsAllocation();

            allocation.ShouldSerializecontractAllocations().Should().BeFalse();
            allocation.ShouldSerializecontractDeliverables().Should().BeFalse();
            allocation.ShouldSerializeProcurementAttrs().Should().BeFalse();
            allocation.ShouldSerializeendDate().Should().BeFalse();
            allocation.ShouldSerializeallocationTerminationAttrs().Should().BeFalse();

            allocation.ProcurementAttrs = null;
            allocation.allocationTerminationAttrs = null;
            allocation.ShouldSerializeProcurementAttrs().Should().BeFalse();
            allocation.ShouldSerializeallocationTerminationAttrs().Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Allocation_ShouldSerialize_TrueWhenPopulated()
        {
            var allocation = new CsAllocation { endDate = DateTime.Today };
            allocation.contractAllocations.Add(new CsAllocation());
            allocation.contractDeliverables.Add(new CsDeliverable());
            allocation.ProcurementAttrs.TenderSpecReference = "TS-1";

            allocation.ShouldSerializecontractAllocations().Should().BeTrue();
            allocation.ShouldSerializecontractDeliverables().Should().BeTrue();
            allocation.ShouldSerializeProcurementAttrs().Should().BeTrue();
            allocation.ShouldSerializeendDate().Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Allocation_ShouldSerializeTerminationAttrs_AnyTerminationFieldCounts()
        {
            var byCessation = new CsAllocation();
            byCessation.allocationTerminationAttrs.fundingCessationDate = DateTime.Today;
            byCessation.ShouldSerializeallocationTerminationAttrs().Should().BeTrue();

            var byReason = new CsAllocation();
            byReason.allocationTerminationAttrs.newStartsSuspendedReason = "reason";
            byReason.ShouldSerializeallocationTerminationAttrs().Should().BeTrue();

            var byStopDate = new CsAllocation();
            byStopDate.allocationTerminationAttrs.stopNewStartsFromDate = DateTime.Today;
            byStopDate.ShouldSerializeallocationTerminationAttrs().Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Allocation_GetFlattenedDeliverables_WalksHierarchyDepthFirst()
        {
            var allocation = new CsAllocation();
            var d1 = new CsDeliverable();
            d1.deliverable.deliverableCode = 1;
            var d2 = new CsDeliverable();
            d2.deliverable.deliverableCode = 2;
            var d3 = new CsDeliverable();
            d3.deliverable.deliverableCode = 3;
            d1.contractDeliverables.Add(d2);
            allocation.contractDeliverables.Add(d1);
            allocation.contractDeliverables.Add(d3);

            allocation.GetFlattenedDeliverables().Select(d => d.deliverable.deliverableCode).Should().Equal(1, 2, 3);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Deliverable_ShouldSerialize_ReflectsCollections()
        {
            var deliverable = new CsDeliverable();
            deliverable.ShouldSerializecontractDeliverables().Should().BeFalse();
            deliverable.ShouldSerializedeliverableOrganisationRelationships().Should().BeFalse();

            deliverable.contractDeliverables.Add(new CsDeliverable());
            deliverable.deliverableOrganisationRelationships.Add(new CsOrgRelationship());
            deliverable.ShouldSerializecontractDeliverables().Should().BeTrue();
            deliverable.ShouldSerializedeliverableOrganisationRelationships().Should().BeTrue();

            deliverable.contractDeliverables = null;
            deliverable.deliverableOrganisationRelationships = null;
            deliverable.ShouldSerializecontractDeliverables().Should().BeFalse();
            deliverable.ShouldSerializedeliverableOrganisationRelationships().Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Contract_XmlRoundTrip_OmitsUnsetOptionalElements()
        {
            var contract = new CsContract();
            contract.contractor.ukprn = 10001;
            var child = new CsContractType { contractNumber = "LEVY-1", contractVersionNumber = 2, contractValue = 12.5m };
            contract.contracts.Add(child);

            var serializer = new XmlSerializer(typeof(CsContract));
            string xml;
            using (var writer = new StringWriter())
            {
                serializer.Serialize(writer, contract);
                xml = writer.ToString();
            }

            xml.Should().Contain("LEVY-1");
            xml.Should().NotContain("ContractApprovalDate");
            xml.Should().NotContain("parentContractVersionNumber");

            CsContract roundTripped;
            using (var reader = new StringReader(xml))
            {
                roundTripped = (CsContract)serializer.Deserialize(reader);
            }

            roundTripped.contractor.ukprn.Should().Be(10001);
            roundTripped.contracts.Should().ContainSingle();
            roundTripped.contracts.First().contractNumber.Should().Be("LEVY-1");
            roundTripped.contracts.First().contractValue.Should().Be(12.5m);
            roundTripped.ToString().Should().Be("{UKPRN: 10001, contractNumber: LEVY-1, version: 2}");
        }
    }
}
