namespace FundingAllocation.Tests.Coverage.Services
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Extensions;
    using FundingAllocation.Services;
    using Microsoft.Extensions.Configuration;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using SFA.FCT.CrossDomain.Integration.Entities.CorporateContract;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Dtos;

    [TestClass]
    public class CovServicesMiscellaneousTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocationExtensions_GetFundingAllocationLines_FlattensProviderLines()
        {
            var fa = new FundingAllocation("PSG-A-1_0", "1_0", "AY-2122", "PSG", "1", 0, 0, 0, 2, 1);
            foreach (var pfId in new[] { "PF1", "PF2" })
            {
                var pfa = new ProviderFundingAllocation(pfId, fa.FundingId) { ProviderFunding = new ProviderFunding(pfId, 1, "T", "S") };
                pfa.ProviderFunding.FundingAllocationLines.Add(new FundingAllocationLine(pfId, pfId + "-L"));
                fa.ProviderFundingAllocations.Add(pfa);
            }

            var lines = FundingAllocationExtensions.GetFundingAllocationLines(fa);

            lines.Select(l => l.FundingLineCode).Should().Equal("PF1-L", "PF2-L");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetExistingCrmContractInfo_ForDadaNewAmendment_UsesMostRecentlyCreatedContract()
        {
            var older = Info("C-1", 1, new DateTime(2023, 1, 1), "crm-old", latest: true);
            var newer = Info("C-1", 2, new DateTime(2023, 6, 1), "crm-new", latest: false);
            var allocations = new List<CrmAllocationInfo> { new CrmAllocationInfo("DADA", "123", "A-1") };
            string requestedEntityId = null;

            var result = await new[] { older, newer }.ToList().GetExistingCrmContractInfo(
                999, ContractIntent.NewAmendment, "FY2324",
                id =>
                {
                    requestedEntityId = id;
                    return Task.FromResult<IReadOnlyCollection<CrmAllocationInfo>>(allocations);
                });

            requestedEntityId.Should().Be("crm-new");
            result.Version.Should().Be(2);
            result.CrmEntityId.Should().Be("crm-new");
            result.CrmAllocationInfos.Should().BeSameAs(allocations);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingNotificationApiTestImpl_WhenStorageConnectionStringInvalid_FailsBeforeAnyNetworkAccess()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["ConnectionStrings:StorageConnectionString"] = "not-a-valid-connection-string",
                    ["StorageTableSuffix"] = "Test"
                })
                .Build();
            var sut = new FundingNotificationApiTestImpl(config);

            Func<Task> latest = () => sut.GetLatestPageData();
            Func<Task> page = () => sut.GetPage(1);
            Func<Task> provider = () => sut.GetProviderFundingAllocation("PF1");

            latest.Should().Throw<FormatException>();
            page.Should().Throw<FormatException>();
            provider.Should().Throw<FormatException>();
        }

        private static CrmContractStatusInfo Info(string number, int version, DateTime created, string crmEntityId, bool latest) =>
            new CrmContractStatusInfo(number, "Approved", "Approved", latest, version, 0, created, crmEntityId, "M-1", "FY2324", "DADA", true, "None");
    }
}
