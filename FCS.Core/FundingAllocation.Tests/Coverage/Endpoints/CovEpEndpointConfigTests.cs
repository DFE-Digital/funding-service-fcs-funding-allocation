namespace FundingAllocation.Tests.Coverage.Endpoints
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using FluentAssertions;
    using FundingAllocation.Tests.Coverage.Endpoints.Samples;
    using FundingAllocation.Tests.Coverage.Endpoints.Samples.Commands;
    using FundingAllocation.Tests.Coverage.Endpoints.Samples.Messages;
    using Microsoft.Extensions.Configuration;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using SFA.FCS.Worker.Common;
    using SFA.FCT.Framework.Logging.Interfaces;

    [TestClass]
    public class CovEpEndpointConfigTests
    {
        private enum EventStyle
        {
            FromSubscriptions,
            NameEndsWithEvents,
            PublishedEvent
        }

        private sealed class Expected
        {
            public EventStyle Events { get; set; } = EventStyle.FromSubscriptions;
            public string PublishedEvent { get; set; }
            public bool MessagesNamespaceIsCommand { get; set; }
            public bool DefinesMessages { get; set; }
            public (string Destination, string Command)[] Routes { get; set; } = new (string, string)[0];
            public (string Publisher, string Event)[] Subscriptions { get; set; } = new (string, string)[0];
        }

        private static readonly IReadOnlyDictionary<string, Expected> ExpectedByEndpoint = new Dictionary<string, Expected>
        {
            ["FundingAllocation.BulkUpload"] = new Expected
            {
                Subscriptions = new[]
                {
                    ("CDI setup in console", "BulkUploadInProgressEvent"),
                    ("CDI setup in console", "BulkUploadCompleteEvent")
                }
            },
            ["FundingAllocation.CheckForJobComplete"] = new Expected
            {
                Routes = new[] { ("FundingAllocation.JobCompleted", "JobCompletedCommand") }
            },
            ["FundingAllocation.CheckForMissingProvidersComplete"] = new Expected
            {
                Routes = new[] { ("Operations.FundingAllocationExtract", "CreateFundingAllocationExtractCommand") }
            },
            ["FundingAllocation.CheckForReadComplete"] = new Expected
            {
                Routes = new[]
                {
                    ("ContractCreateDomain.CreateProvidersIfNecessary", "CreateProvidersIfNecessaryCommand"),
                    ("FundingAllocation.CheckForJobComplete", "CheckForJobCompleteCommand")
                }
            },
            ["FundingAllocation.ContractApproved"] = new Expected
            {
                Subscriptions = new[] { ("contractmanagementdomain.contractapproved", "ContractApprovedEvent") },
                Routes = new[]
                {
                    ("ContractCreateDomain.EnrichForDocumentation", "EnrichContractForDocumentationCommand"),
                    ("FundingAllocation.IgnoreItemsOfNoInterest", "IgnoreItemsOfNoInterestCommand"),
                    ("FundingAllocation.ReleaseGroup", "ReleaseQueuedFundingAllocationsForContractsCommand")
                }
            },
            ["FundingAllocation.ContractPublished"] = new Expected
            {
                Subscriptions = new[] { ("ContractManagementDomain.PublishContractToProvider", "ContractPublishedEvent") }
            },
            ["FundingAllocation.ContractWithdrawn"] = new Expected
            {
                Subscriptions = new[] { ("contractmanagementdomain.initiatecontractwithdrawal", "ContractWithdrawnEvent") },
                Routes = new[]
                {
                    ("FundingAllocation.UpdateFundingAllocation", "ReturnToSchedulingFundingAllocationCommand"),
                    ("FundingAllocation.ReleaseGroup", "ReleaseQueuedFundingAllocationsForContractsCommand")
                }
            },
            ["FundingAllocation.CreateFundingAllocationInCrm"] = new Expected
            {
                Events = EventStyle.NameEndsWithEvents,
                Routes = new[]
                {
                    ("FundingAllocation.UpdateFundingAllocation", "UpdateFundingAllocationWithReleaseGroupCommand"),
                    ("FundingAllocation.CheckForJobComplete", "CheckForJobCompleteCommand")
                }
            },
            ["FundingAllocation.CreateProvidersIfNecessaryReply"] = new Expected
            {
                Routes = new[]
                {
                    ("FundingAllocation.IgnoreItemsOfNoInterest", "IgnoreItemsOfNoInterestCommand"),
                    ("FundingAllocation.CheckForJobComplete", "CheckForJobCompleteCommand"),
                    ("FundingAllocation.CheckForMissingProvidersComplete", "CheckForMissingProvidersPostReadCompleteCommand")
                }
            },
            ["FundingAllocation.DocumentGenerationComplete"] = new Expected
            {
                Events = EventStyle.NameEndsWithEvents,
                MessagesNamespaceIsCommand = true,
                Routes = new[]
                {
                    ("ContractCreateDomain.XrmService", "CreateContractCommand"),
                    ("ContractCreateDomain.XrmService", "UpdateContractCommand"),
                    ("ContractCreateDomain.XrmService", "CreateNewAmendedContractCommand"),
                    ("ContractCreateDomain.XrmService", "AmendContractCommand"),
                    ("FundingAllocation.ReleaseGroupSetToReleased", "CheckReleaseGroupsCanBeReleasedCommand")
                }
            },
            ["FundingAllocation.DraftContractDeleted"] = new Expected
            {
                Subscriptions = new[] { ("contractmanagement.deletecontract", "DraftContractDeletedEvent") },
                Routes = new[]
                {
                    ("FundingAllocation.UpdateFundingAllocation", "ReturnToSchedulingFundingAllocationCommand"),
                    ("FundingAllocation.ReleaseGroup", "ReleaseQueuedFundingAllocationsForContractsCommand")
                }
            },
            ["FundingAllocation.EnrichProviderFunding"] = new Expected
            {
                Events = EventStyle.NameEndsWithEvents,
                Routes = new[] { ("FundingAllocation.CheckForReadComplete", "CheckForReadCompleteCommand") }
            },
            ["FundingAllocation.GetFundingAllocationsPage"] = new Expected
            {
                Events = EventStyle.NameEndsWithEvents,
                Routes = new[] { ("FundingAllocation.EnrichProviderFunding", "EnrichFundingAllocationCommand") }
            },
            ["FundingAllocation.IgnoreItemsOfNoInterest"] = new Expected
            {
                Routes = new[]
                {
                    ("FundingAllocation.CreateFundingAllocationInCrm", "CreateFundingAllocationInCrmCommand"),
                    ("FundingAllocation.CheckForJobComplete", "CheckForJobCompleteCommand")
                }
            },
            ["FundingAllocation.JobCompleted"] = new Expected
            {
                Routes = new[]
                {
                    ("ContractCreateDomain.CreateProvidersIfNecessary", "CreateProvidersIfNecessaryCommand"),
                    ("Operations.FundingAllocationExtract", "CreateFundingAllocationExtractCommand")
                }
            },
            ["FundingAllocation.Operational"] = new Expected
            {
                DefinesMessages = true
            },
            ["FundingAllocation.PullFundingAllocation"] = new Expected
            {
                Events = EventStyle.NameEndsWithEvents,
                Routes = new[]
                {
                    ("FundingAllocation.GetFundingAllocationsPage", "GetFundingAllocationsPageCommand"),
                    ("FundingAllocation.JobCompleted", "JobCompletedCommand")
                }
            },
            ["FundingAllocation.ReleaseGroup"] = new Expected
            {
                Events = EventStyle.PublishedEvent,
                PublishedEvent = "FundingAllocationReleaseInProgressEvent",
                Routes = new[]
                {
                    ("ContractCreateDomain.EnrichForDocumentation", "EnrichContractForDocumentationCommand"),
                    ("ContractCreateDomain.UpdateContract", "UpdateContractFromFundingCommand"),
                    ("FundingAllocation.ReleaseGroupSetToReleased", "CheckReleaseGroupsCanBeReleasedCommand")
                }
            },
            ["FundingAllocation.ReleaseGroupSetToReleased"] = new Expected
            {
                Events = EventStyle.PublishedEvent,
                PublishedEvent = "FundingAllocationReleaseGroupGroupReleasedEvent"
            },
            ["FundingAllocation.UnParkFundingAllocation"] = new Expected
            {
                Events = EventStyle.NameEndsWithEvents,
                Routes = new[]
                {
                    ("FundingAllocation.IgnoreItemsOfNoInterest", "IgnoreItemsOfNoInterestCommand"),
                    ("Operations.FundingAllocationExtract", "CreateFundingAllocationExtractCommand")
                }
            },
            ["FundingAllocation.UpdateFundingAllocation"] = new Expected
            {
                Routes = new[] { ("FundingAllocation.IgnoreItemsOfNoInterest", "IgnoreItemsOfNoInterestCommand") }
            }
        };

        public static IEnumerable<object[]> EndpointConfigTypes =>
            CovEpEndpointConfigTestSupport.AllEndpointConfigTypes().Select(t => new object[] { t });

        private static IEndpointCoreConfig Create(Type type) => (IEndpointCoreConfig)Activator.CreateInstance(type);

        [TestMethod, TestCategory("UnitTest")]
        public void AllEndpointConfigs_AreDiscoveredAndHaveExpectations()
        {
            var names = CovEpEndpointConfigTestSupport.AllEndpointConfigTypes().Select(t => Create(t).EndpointName).ToList();

            names.Should().OnlyHaveUniqueItems();
            names.Should().BeEquivalentTo(ExpectedByEndpoint.Keys);
        }

        [TestMethod, TestCategory("UnitTest")]
        [DynamicData(nameof(EndpointConfigTypes))]
        public void Metadata_MatchesExpectedRoutesAndSubscriptions(Type configType)
        {
            var sut = Create(configType);
            var expected = ExpectedByEndpoint[sut.EndpointName];

            sut.NameOfAssembly.Should().Be("FundingAllocation.dll");
            sut.EndpointName.Should().StartWith("FundingAllocation.");
            sut.EndpointName.Length.Should().BeLessOrEqualTo(50, "Azure Service Bus entity names are limited to 50 characters");

            sut.Routes.Select(r => (r.Destination, r.CommandType.Name))
                .Should().BeEquivalentTo(expected.Routes, o => o.WithStrictOrdering());
            sut.Subscriptions.Select(s => (s.PublisherName, s.EventType.Name))
                .Should().BeEquivalentTo(expected.Subscriptions, o => o.WithStrictOrdering());
        }

        [TestMethod, TestCategory("UnitTest")]
        [DynamicData(nameof(EndpointConfigTypes))]
        public void GetEndpointConfiguration_LogsStartupAndAppliesMessageConventions(Type configType)
        {
            var sut = Create(configType);
            var expected = ExpectedByEndpoint[sut.EndpointName];
            var logger = new Mock<ILogger>();

            var configuration = sut.GetEndpointConfiguration(logger.Object, CovEpEndpointConfigTestSupport.Configuration());

            configuration.Should().NotBeNull();
            logger.Verify(l => l.LogInformation(1, $"Started Endpoint {sut.EndpointName} on FundingAllocation", It.IsAny<object[]>()), Times.Once);

            var conventions = CovEpEndpointConfigTestSupport.GetConventions(configuration);

            conventions.IsCommandType(typeof(CovEpSampleCommand)).Should().BeTrue();
            conventions.IsCommandType(typeof(CovEpPlainType)).Should().BeFalse();
            conventions.IsEventType(typeof(CovEpPlainType)).Should().BeFalse();
            conventions.IsCommandType(typeof(CovEpSampleMessage)).Should().Be(expected.MessagesNamespaceIsCommand);
            if (expected.DefinesMessages)
            {
                conventions.IsMessageType(typeof(CovEpSampleMessage)).Should().BeTrue();
            }

            foreach (var route in sut.Routes)
            {
                conventions.IsCommandType(route.CommandType).Should().BeTrue($"{route.CommandType.Name} is routed by {sut.EndpointName}");
            }

            foreach (var subscription in sut.Subscriptions)
            {
                conventions.IsEventType(subscription.EventType).Should().BeTrue($"{sut.EndpointName} subscribes to {subscription.EventType.Name}");
            }

            conventions.IsEventType(typeof(CovEpSampleEvents)).Should().Be(expected.Events == EventStyle.NameEndsWithEvents);

            if (expected.Events == EventStyle.PublishedEvent)
            {
                var publishedType = typeof(SFA.FCT.CrossDomain.Integration.Events.FundingAllocationReleaseInProgressEvent).Assembly
                    .GetTypes().Single(t => t.Name == expected.PublishedEvent);
                conventions.IsEventType(publishedType).Should().BeTrue();
            }
        }

        [TestMethod, TestCategory("UnitTest")]
        [DynamicData(nameof(EndpointConfigTypes))]
        public void GetEndpointConfiguration_ContainerConfigurationInstallsEndpointComponents(Type configType)
        {
            var sut = Create(configType);
            var logger = Mock.Of<ILogger>();
            var appConfiguration = CovEpEndpointConfigTestSupport.Configuration();

            var configuration = sut.GetEndpointConfiguration(logger, appConfiguration);

            CovEpEndpointConfigTestSupport.GetContainerConfigurations(configuration).Should().HaveCount(1);

            using (var container = CovEpEndpointConfigTestSupport.BuildContainer(configuration))
            {
                container.Resolve<ILogger>().Should().BeSameAs(logger);
                container.Kernel.GetAssignableHandlers(typeof(object)).Length.Should().BeGreaterThan(1);

                if (container.Kernel.HasComponent(typeof(IConfigurationRoot)))
                {
                    container.Resolve<IConfigurationRoot>().Should().BeSameAs(appConfiguration);
                }
            }
        }

        [TestMethod, TestCategory("UnitTest")]
        public void StaticNames_MatchInstanceEndpointNames()
        {
            global::FundingAllocation.Endpoints.CreateFundingAllocationInCrm.EndpointConfig.Name
                .Should().Be(new global::FundingAllocation.Endpoints.CreateFundingAllocationInCrm.EndpointConfig().EndpointName);
            global::FundingAllocation.Endpoints.CreateProvidersIfNecessaryReply.EndpointConfig.Name
                .Should().Be(new global::FundingAllocation.Endpoints.CreateProvidersIfNecessaryReply.EndpointConfig().EndpointName);
            global::FundingAllocation.Endpoints.ReleaseGroup.EndpointConfig.Name
                .Should().Be(new global::FundingAllocation.Endpoints.ReleaseGroup.EndpointConfig().EndpointName);
            global::FundingAllocation.Endpoints.UpdateFundingAllocation.EndpointConfig.Name
                .Should().Be(new global::FundingAllocation.Endpoints.UpdateFundingAllocation.EndpointConfig().EndpointName);
        }
    }
}
