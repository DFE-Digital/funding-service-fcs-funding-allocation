namespace FundingAllocation.Tests.Coverage.Entities
{
    using System;
    using System.Collections.Generic;
    using FluentAssertions;
    using global::FundingAllocation.Slack;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using NServiceBus.Faults;
    using SFA.FCT.CrossDomain.Integration.Entities;
    using SFA.FCT.CrossDomain.Integration.Entities.CorporateContract;
    using SFA.FCT.CrossDomain.Integration.Messages.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.Dtos;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Commands;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Dtos;
    using SFA.FCT.CrossDomain.Integration.Messages.Messages;

    [TestClass]
    public class CovMessagesCommandsTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public void CheckReleaseGroupsCanBeReleasedCommand_GuardsAndFactories()
        {
            Action both = () => new CheckReleaseGroupsCanBeReleasedCommand(new[] { "f1" }, 3);
            both.Should().Throw<ArgumentException>();

            var nullIds = new CheckReleaseGroupsCanBeReleasedCommand(null, 3);
            nullIds.FundingAllocationIds.Should().BeEmpty();
            nullIds.ReleaseGroupId.Should().Be(3);
            nullIds.ToString().Should().Be("FundingAllocationIds: , ReleaseGroupId: 3");

            var byIds = CheckReleaseGroupsCanBeReleasedCommand.Create(new[] { "f1", "f2" });
            byIds.ReleaseGroupId.Should().BeNull();
            byIds.ToString().Should().Be("FundingAllocationIds: f1, f2, ReleaseGroupId: ");

            var byGroup = CheckReleaseGroupsCanBeReleasedCommand.Create(7);
            byGroup.FundingAllocationIds.Should().BeEmpty();
            byGroup.ReleaseGroupId.Should().Be(7);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void UpdateContractFromFundingCommand_VersionsDependOnIntent()
        {
            var identity = new CrmContractIdentity("LEVY-1", 2, 4, "crm");

            var amendment = new UpdateContractFromFundingCommand(identity, null, "reply", ContractIntent.Amendment, "Variation", 5, true);
            amendment.VersionToCreate.Should().Be(6);
            amendment.SubVersionToCreate.Should().Be(0);
            amendment.ToString().Should().Be(
                "ContractIntent: Amendment, CrmContractIdentity: Number: LEVY-1, Version: 2, SubVersion: 4, CrmEntityId: crm, Allocations: , " +
                "SubVersionToCreate: 0, VersionToCreate: 6, LatestOverallVersionNumber: 5, AmendmentType Variation");

            var draft = new UpdateContractFromFundingCommand(identity, new List<ExtendedContractAllocation>(), "reply", ContractIntent.UpdateDraft, null, 5, false);
            draft.VersionToCreate.Should().Be(2);
            draft.SubVersionToCreate.Should().Be(5);
            draft.ReplyFromDocumentationTo.Should().Be("reply");
            draft.IsAmendment.Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void CrmContractInfo_ExistingAllocationNumberAndIdentity()
        {
            var info = new CrmContractInfo("LEVY-1", 2, 3, 100, "crm", "MASTER", "Variation", new[]
            {
                new CrmAllocationInfo("AS", null, "LEVY-12"),
                new CrmAllocationInfo("AS", "200", "LEVY-34")
            }, 9);

            info.GetExistingAllocationNumber("AS", 100).IfNone(-1).Should().Be(12);
            info.GetExistingAllocationNumber("AS", 200).IfNone(-1).Should().Be(34);
            info.GetExistingAllocationNumber("AS", 300).IsNone.Should().BeTrue();
            info.GetExistingAllocationNumber("XX", 100).IsNone.Should().BeTrue();

            var identity = info.ToCrmContractIdentity();
            identity.Number.Should().Be("LEVY-1");
            identity.Version.Should().Be(2);
            identity.SubVersion.Should().Be(3);
            identity.CrmEntityId.Should().Be("crm");

            info.ToString().Should().Be("Number: LEVY-1, Version: 2, SubVersion: 3, CrmEntityId: crm, Master: MASTER, AmendmentType: Variation" +
                                        "CrmAllocationInfos: {FundingStreamCode: AS, DeliveryOrgUkprn: , AllocationNumber: LEVY-12},{FundingStreamCode: AS, DeliveryOrgUkprn: 200, AllocationNumber: LEVY-34}");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ContractItemsMappingResult_EqualityAndPeriodType()
        {
            var result = new ContractItemsMappingResult("LEVY", "AY2122", "FSPG", "CT");

            result.Equals(new ContractItemsMappingResult("LEVY", "AY2122", "FSPG", "CT")).Should().BeTrue();
            result.Equals((object)new ContractItemsMappingResult("LEVY", "AY2122", "FSPG", "CT")).Should().BeTrue();
            result.Equals((object)result).Should().BeTrue();
            result.Equals(result).Should().BeTrue();
            result.Equals((ContractItemsMappingResult)null).Should().BeFalse();
            result.Equals((object)null).Should().BeFalse();
            result.Equals("LEVY").Should().BeFalse();
            result.Equals(new ContractItemsMappingResult("LEVY", "AY2122", "FSPG", "OTHER")).Should().BeFalse();
            result.GetHashCode().Should().Be(new ContractItemsMappingResult("LEVY", "AY2122", "FSPG", "CT").GetHashCode());
            result.ToString().Should().Be("FundingTypeCode: LEVY, FundingPeriodCode: AY2122, FSPGroupCode: FSPG, ContractType: CT");

            result.GetPeriodTypeCode().Should().Be(periodTypeCodeType.AY);
            new ContractItemsMappingResult("LEVY", "FY2122", "FSPG", "CT").GetPeriodTypeCode().Should().Be(periodTypeCodeType.FY);
            Action invalid = () => new ContractItemsMappingResult("LEVY", "XX2122", "FSPG", "CT").GetPeriodTypeCode();
            invalid.Should().Throw<InvalidOperationException>().WithMessage("*XX2122*");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void CrmContractStatusInfo_StatusFlags()
        {
            CrmContractStatusInfo Create(string status) => new CrmContractStatusInfo("LEVY-1", status, "Sub", true, 1, 0, new DateTime(2021, 1, 1), "crm", "M", "2122", "LEVY", false, "None");

            Create("Draft").IsDraft.Should().BeTrue();
            Create("Draft").IsApproved.Should().BeFalse();
            Create("Approved").IsApproved.Should().BeTrue();
            Create("Approved").IsDraft.Should().BeFalse();
            Create("Draft").ToString().Should().StartWith("{Number: LEVY-1, Status: Draft, SubStatus: Sub, LatestVersion: True, Version: 1, SubVersion: 0").And.EndWith("Amendment Type: None}");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void CheckConnectivityReply_ToString()
        {
            new CheckConnectivityReply(new[] { new CheckConnectivityReply.Result("Sql", true, null, "info") }).ToString()
                .Should().Be("Results:  Service: Sql, CanConnect: True, ErrorInfo: , SupplementaryInfo: info");
            new CheckConnectivityReply(null).ToString().Should().Be("Results: ");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void SimpleCommands_ToStringFormats()
        {
            var identity = new ContractIdentity("C1", 1, 2);
            var status = new ContractAndStatus(identity, "S", "SS");
            status.ToString().Should().Be("ContractIdentity: ContractNumber: C1, Version: 1, SubVersion: 2, Status: S, SubStatus: SS");

            new CreateContractCommand().ToString().Should().Be("Empty");
            new FundingAllocationReleaseGroupCommand { ReleaseGroupNames = new[] { "R1", "R2" }, OnlyQueuedFundingAllocations = true }.ToString()
                .Should().Be("ReleaseGroupNames: R1, R2, OnlyQueuedFundingAllocations: True, EventSourceContractIdentities: , OverrideStatuses: , IgnoreContractIdentitiesWhenConsideringIntent: False");
            new HoldFundingAllocationCommand { FundingId = "F" }.ToString().Should().Be("FundingId: F");
            new UnHoldFundingAllocationCommand { FundingId = "F" }.ToString().Should().Be("FundingId: F");
            new WithdrawFundingAllocationCommand { FundingId = "F" }.ToString().Should().Be("FundingId: F");
            new ReinstateFundingAllocationCommand("F").ToString().Should().Be("FundingId: F");

            var release = new ReleaseQueuedFundingAllocationsForContractsCommand(new[] { identity });
            release.GetOverrideStatuses().Should().BeEmpty();
            release.ToString().Should().Be("ContractIdentities: ContractNumber: C1, Version: 1, SubVersion: 2,OverrideStatuses: , IgnoreContractIdentitiesWhenConsideringIntent: False");
            release.OverrideStatuses = new[] { status };
            release.GetOverrideStatuses().Should().ContainSingle();

            new UpdateFundingAllocationWithReleaseGroupCommand { FundingId = "F", ReleaseGroupId = 2 }.ToString().Should().Be("FundingId: F, ReleaseGroupId: 2");
            new CheckForJobCompleteCommand { ReadId = 4 }.ToString().Should().Be("ReadId: 4");
            new CheckForReadCompleteCommand { FundingAllocationId = "F" }.ToString().Should().Be("FundingAllocationId: F");
            new CheckForReleaseGroupGroupReleased("R").ToString().Should().Be("ReleaseGroupName: R");
            new CreateFundingAllocationInCrmCommand().ToString().Should().Be("FundingId: , FundingVersion: ");
            var dto = new FundingAllocationDto { FundingId = "F", FundingVersion = "1" };
            dto.ToString().Should().Be("FundingId: F, FundingVersion: 1");
            new EnrichFundingAllocationCommand { FundingAllocation = dto }.ToString().Should().Be("FundingId: F, FundingVersion: 1");
            new EnrichProviderFundingCommand { FundingId = "F", ProviderFundingId = "P" }.ToString().Should().Be("FundingId: F, ProviderFundingId: P");
            new GetFundingAllocationsPageCommand { ReadId = 1, PageNumber = 2 }.ToString().Should().Be("ReadId: 1, PageNumber: 2");
            new IgnoreItemsOfNoInterestCommand().ToString().Should().Be("FundingAllocationIds: ");
            new JobCompletedCommand(3).ToString().Should().Be("ReadId: 3");
            new QueueFundingAllocationsGroupCommand { FundingAllocationIds = new[] { "a", "b" } }.ToString().Should().Be("Funding Ids: a,b, CrmContractInfo: ");
            new ReinstateFundingAllocationInCrmCommand("F", "R").ToString().Should().Be("FundingAllocationCrmEntityId: F, ReleaseGroupCrmEntityId: R");
            new ReleaseGroupSetToReleasedCommand("R").ToString().Should().Be("ReleaseGroupName: R");
            new ReleaseGroupSetToReleasedCommand().ReleaseGroupName.Should().BeNull();
            new ResetReleaseGroupsBackToAwaitingReleaseCommand(new[] { "a", "b" }).ToString().Should().Be("a, b");
            new SetBatchToDiscardedCommand(new[] { "a" }, 9).ToString().Should().Be("ReadIdToIgnore: 9, FundingNamesForDiscarding or count: a");
            new UnParkFundingAllocationsCommand { FundingAllocationIds = new[] { "a", "b" } }.ToString().Should().Be("Funding Ids: a, b");
            new UpdateFundingAllocationWithReleaseGrpInCrmCommand { CrmFundingId = "F", CrmReleaseGrpId = "R" }.ToString().Should().Be("CrmFundingId: F, CrmReleaseGrpId: R");
            new DocumentGenerationComplete { Ukprn = 1, ContractNumber = "C", ContractVersionNumber = 2 }.ToString().Should().Be("Ukprn: 1, ContractNumber: C, ContractVersionNumber: 2");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ContractCommands_ToStringIncludesMappingAndContractInfo()
        {
            var mapping = new ContractItemsMappingResult("LEVY", "AY2122", "FSPG", "CT");
            var info = new CrmContractInfo("C", 1, 0, 100, "crm", "M", "A", null, 1);

            new UpdateContractWithFundingAllocationsCommand(info, 100, ContractIntent.New, mapping, null).ToString()
                .Should().Be($"CrmContractInfo: [{info}], ContractingUkprn: 100, ContractIntent: New, ContractItemsMappings: [{mapping}], FundingIds: []");
            new CreateContractForFundingAllocationContractGroupCommand { FundingAllocationIds = new[] { "a" }, ContractItemsMappings = mapping, ContractIntent = ContractIntent.Queue }
                .ToString().Should().StartWith($"Funding Ids: a, Contract Item Mappings: {mapping}, ContractIntent: Queue, ContractInfo: ");
            info.ToString().Should().EndWith("CrmAllocationInfos: ");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FailedMessage_ToErrorMessage_IncludesPresentHeadersOnly()
        {
            var headers = new Dictionary<string, string>
            {
                ["NServiceBus.ProcessingEndpoint"] = "endpoint",
                ["NServiceBus.FailedQ"] = "queue",
                ["Other"] = "ignored"
            };
            var failed = new FailedMessage("id", headers, new byte[0], new Exception("boom"), "error");

            var message = failed.ToErrorMessage("PROD");

            message.text.Should().Be("FCS.Core (PROD) NServiceBus.ProcessingEndpoint : endpoint" + Environment.NewLine + "NServiceBus.FailedQ : queue");
            message.as_user.Should().BeTrue();
            new FailedMessage("id", new Dictionary<string, string>(), new byte[0], new Exception(), "error")
                .ToErrorMessage("DEV").text.Should().Be("FCS.Core (DEV) ");
        }
    }
}
