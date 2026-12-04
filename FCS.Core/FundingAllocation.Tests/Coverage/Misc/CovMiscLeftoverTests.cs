namespace FundingAllocation.Tests.Coverage.Misc
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using System.Threading;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore;
    using FundingAllocation.Dto;
    using FundingAllocation.Endpoints.ReleaseGroup.Repositories;
    using FundingAllocation.Endpoints.ReleaseGroup.Services;
    using FundingAllocation.Infrastructure;
    using FundingAllocation.ServiceBus;
    using FundingAllocation.Services;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using SFA.FCS.Worker.Common;
    using SFA.FCT.ContractCreateDomain.Common.Messages.Commands;
    using SFA.FCT.CrossDomain.Integration.Entities.CorporateContract;
    using SFA.FCT.CrossDomain.Integration.Entities.ContractRequest;
    using SFA.FCT.CrossDomain.Integration.Events;
    using SFA.FCT.Framework.Logging.Interfaces;
    using DeliveryDeliverableType = SFA.FCT.CrossDomain.Integration.Entities.DeliveryAllocation.deliverableType;

    [TestClass]
    public class CovMiscInfrastructureTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public void NetCoreCloudEnvironment_ReturnsRoleAndDeploymentDetails()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string> { { "DeploymentId", "deploy-1" } })
                .Build();

            var sut = new NetCoreCloudEnvironment(config, "role-7");

            sut.GetRoleName().Should().Be("role name");
            sut.GetRoleId().Should().Be("role-7");
            sut.GetDeploymentId().Should().Be("deploy-1");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void NetCoreCloudEnvironment_NoDeploymentId_ReturnsNull()
        {
            new NetCoreCloudEnvironment(new ConfigurationBuilder().Build(), "r").GetDeploymentId().Should().BeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task AsyncLazy_RunsFactoryOnceOnFirstAccess()
        {
            var calls = 0;
            var sut = new AsyncLazy<int>(() =>
            {
                Interlocked.Increment(ref calls);
                return Task.FromResult(42);
            });

            sut.IsValueCreated.Should().BeFalse();
            calls.Should().Be(0);

            (await sut.Value).Should().Be(42);
            (await sut.Value).Should().Be(42);
            calls.Should().Be(1);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void NsbLoggerFactory_ByNameAndType_ReturnLoggersDelegatingToFrameworkLogger()
        {
            var logger = new Mock<ILogger>();
            var sut = new NsbLoggerFactory(logger.Object);

            var byName = sut.GetLogger("cov");
            var byType = sut.GetLogger(typeof(CovMiscInfrastructureTests));

            byName.Should().BeOfType<NsbLogger>();
            byType.Should().BeOfType<NsbLogger>();
            byName.Info("from name");
            byType.Warn("from type");
            logger.Verify(l => l.LogInformation("from name", It.IsAny<object[]>()), Times.Once);
            logger.Verify(l => l.LogWarning("from type", It.IsAny<object[]>()), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocationDbContextFactory_CreatesSqlServerContextForLocalDb()
        {
            using (var context = new FundingAllocationDbContextFactory().CreateDbContext(new string[0]))
            {
                context.Database.ProviderName.Should().Be("Microsoft.EntityFrameworkCore.SqlServer");
                context.Database.GetConnectionString().Should().Contain("Initial Catalog=fct-database-debug");
            }
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task AmendmentTypeServiceChecks_DoAmendmentTypeToNotificationOnExpiredContract_DelegatesToRepository()
        {
            var repository = new Mock<IFundingTypeFundingPeriodRepository>();
            repository.Setup(r => r.DoAmendmentTypeToNotificationOnExpiredContract("FT", "FP")).ReturnsAsync(true);
            var sut = new AmendmentTypeServiceChecks(repository.Object, Mock.Of<ICfsToFcsCodeMappingService>());

            (await sut.DoAmendmentTypeToNotificationOnExpiredContract("FT", "FP")).Should().BeTrue();
            (await sut.DoAmendmentTypeToNotificationOnExpiredContract("FT", "OTHER")).Should().BeFalse();
        }
    }

    [TestClass]
    public class CovMiscModelTests
    {
        public static IEnumerable<object[]> DataStoreModelTypesWithPrivateCtor =>
            typeof(global::FundingAllocation.DataStore.Model.FundingAllocation).Assembly.GetTypes()
                .Where(t => t.Namespace == "FundingAllocation.DataStore.Model" && t.IsClass && !t.IsAbstract)
                .Where(t => t.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)?.IsPrivate == true)
                .OrderBy(t => t.Name)
                .Select(t => new object[] { t });

        [TestMethod, TestCategory("UnitTest")]
        public void DataStoreModels_HavePrivateParameterlessConstructorsForEf()
        {
            DataStoreModelTypesWithPrivateCtor.Select(r => ((Type)r[0]).Name).Should().Contain(new[]
            {
                "FundingAllocation", "ProviderFunding", "ProviderFundingAllocation", "FundingAllocationLine", "ReleaseGroup", "Contract"
            });
        }

        [TestMethod, TestCategory("UnitTest")]
        [DynamicData(nameof(DataStoreModelTypesWithPrivateCtor))]
        public void DataStoreModel_PrivateConstructor_CreatesEmptyInstance(Type modelType)
        {
            var instance = Activator.CreateInstance(modelType, nonPublic: true);

            instance.Should().NotBeNull().And.BeOfType(modelType);
            foreach (var property in modelType.GetProperties().Where(p => p.PropertyType == typeof(string) && p.GetIndexParameters().Length == 0))
            {
                property.GetValue(instance).Should().BeNull($"{modelType.Name}.{property.Name} is not set by the EF constructor");
            }
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ReleaseGroupGroupInfo_ExposesConstructorValues()
        {
            var sut = new ReleaseGroupGroupInfo(5, "FT", "FP");

            sut.ReleaseGroupGroupId.Should().Be(5);
            sut.FundingTypeCode.Should().Be("FT");
            sut.FundingPeriodCode.Should().Be("FP");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocationIdWithProviderFundingInfos_ExposesConstructorValues()
        {
            var infos = new[] { new ProviderFundingInfo("PT", "PST", "FS", "FP", "FL", "10001234") };

            var sut = new FundingAllocationIdWithProviderFundingInfos("FUND-1", infos);

            sut.FundingId.Should().Be("FUND-1");
            sut.ProviderFundingInfos.Should().BeSameAs(infos);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void CommandRouteAndSubscription_ExposeConstructorValues()
        {
            var route = new CommandRoute("Dest.Endpoint", typeof(CreateProvidersIfNecessaryCommand));
            var subscription = new Subscription("Publisher.Endpoint", typeof(FundingAllocationReleaseInProgressEvent));

            route.Destination.Should().Be("Dest.Endpoint");
            route.CommandType.Should().Be(typeof(CreateProvidersIfNecessaryCommand));
            subscription.PublisherName.Should().Be("Publisher.Endpoint");
            subscription.EventType.Should().Be(typeof(FundingAllocationReleaseInProgressEvent));
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Events_ToString_DescribeTheirValues()
        {
            new FundingAllocationReleaseInProgressEvent("FT", "Period 1", 9).ToString()
                .Should().Be("FundingTypeCode: FT, FundingPeriodName: Period 1, ReleaseGroupGroupId: 9");
            new FundingAllocationReleaseGroupGroupReleasedEvent(11).ToString()
                .Should().Be("ReleaseGroupGroupId: 11");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Commands_ToString_DescribeTheirValues()
        {
            new CreateProvidersIfNecessaryCommand("FUND-1", new[] { 1, 2, 3 }, true, 7, false, "Sub").ToString()
                .Should().Be("FundingId: FUND-1, Ukprns count: 3, PassedConfigValidation: True, ReadId: 7, IsPostReadProviderNotFoundCheck: False, ParkedConfigSubStatus: Sub");

            var enrich = new EnrichContractForDocumentationCommand
            {
                Contract = new SFA.FCT.CrossDomain.Integration.Entities.CorporateContract.contract { contractor = new SFA.FCT.CrossDomain.Integration.Entities.CorporateContract.contractor { ukprn = 10001234 } },
                MasterContractNumber = "MASTER-1",
                ReplyToEndpointName = "Reply.Endpoint"
            };
            enrich.ToString().Should().Contain("MasterContractNumber: MASTER-1")
                .And.Contain("ReplyToEndpointName: Reply.Endpoint")
                .And.EndWith("Ukprn: 10001234");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ContractRequestDeliverables_ConstructorsInitialiseChildren()
        {
            var deliverable = new contractDeliverable();
            var period = new contractDeliverablePeriodType();

            deliverable.deliverable.Should().NotBeNull();
            deliverable.contractDeliverablePeriods.Should().NotBeNull().And.BeEmpty();
            deliverable.deliverableOrganisationRelationships.Should().NotBeNull().And.BeEmpty();
            deliverable.deliverableDimensionRelationships.Should().NotBeNull().And.BeEmpty();
            period.periodType.Should().NotBeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ApprovedContractInfo_AllocationsDefaultToEmptyAndCanBeReplaced()
        {
            var sut = new ApprovedContractInfo();
            sut.Allocations.Should().NotBeNull().And.BeEmpty();

            var replacement = new List<ApprovedContractAllocationInfo> { new ApprovedContractAllocationInfo() };
            sut.Allocations = replacement;

            sut.Allocations.Should().BeSameAs(replacement);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void DeliveryAllocationDeliverableType_DisplayOrderRoundTrips()
        {
            var sut = new DeliveryDeliverableType { DisplayOrder = 4 };

            sut.DisplayOrder.Should().Be(4);
        }
    }
}
