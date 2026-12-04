namespace FundingAllocation.Tests.Coverage.Services
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Runtime.Caching;
    using System.Security.Authentication;
    using FluentAssertions;
    using FundingAllocation.Services;
    using Microsoft.Extensions.Configuration;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using SFA.FCT.CrossDomain.Integration.Entities;
    using SFA.FCT.CrossDomain.Integration.Entities.CorporateContract;

    [TestClass]
    public class CovContractDeliverableEnricherTests
    {
        private const string CacheName = "fscDeliverableData";

        [TestMethod, TestCategory("UnitTest")]
        public void Enrich_WhenAggregateAndMandatoryDeliverablesMissing_AddsThemAndBuildsHierarchy()
        {
            // arrange
            var fsp = UniqueFsp();
            SeedStructure(fsp, new FSCDeliverableStructureDefinitionResponse
            {
                DeliverableStructureList = new List<DeliverableConfigurationType>
                {
                    Config(1, "Total", null, null, mandatory: true, allowProfile: false, displayOrder: 1),
                    Config(2, "Line A", 1, DeliverableParentRelationshipType.Aggregate, mandatory: false, allowProfile: true, displayOrder: 2),
                    Config(3, "Sub Total", 1, DeliverableParentRelationshipType.Aggregate, mandatory: false, allowProfile: false, displayOrder: 3),
                    Config(4, "Line B", 3, DeliverableParentRelationshipType.Aggregate, mandatory: false, allowProfile: true, displayOrder: 4),
                    Config(5, "Mandatory Empty", null, null, mandatory: true, allowProfile: false, displayOrder: 5),
                }
            });

            var allocation = Allocation("ASF-1618", fsp, new DateTime(2021, 8, 15), new DateTime(2021, 10, 2));
            allocation.contractDeliverables.Add(Deliverable(2, "old name",
                Period(2021, 8, plannedValue: 100m),
                Period(2021, 9, plannedValue: 0m, plannedVolume: 2, unitCost: 25m)));
            allocation.contractDeliverables.Add(Deliverable(4, "old name", Period(2021, 8, plannedValue: 10m)));
            allocation.contractDeliverables.Add(Deliverable(99, "monitoring only", Period(2021, 8, plannedValue: 5m)));

            var master = Master(Contract(allocation));

            // act
            Enricher().Enrich(master);

            // assert
            var top = allocation.contractDeliverables;
            top.Select(d => d.deliverable.deliverableCode).Should().Equal(5, 1);

            var mandatory = top.Single(d => d.deliverable.deliverableCode == 5);
            mandatory.deliverable.deliverableName.Should().Be("Mandatory Empty");
            mandatory.deliverable.fundingStreamCode.Should().Be("ASF-1618");
            mandatory.DisplayOrder.Should().Be(5);
            mandatory.plannedValue.Should().Be(0);
            mandatory.contractDeliverablePeriods.Select(p => (p.year, p.period)).Should().Equal((2021, 8), (2021, 9), (2021, 10));
            mandatory.contractDeliverablePeriods.Should().OnlyContain(p => !p.aggregate && p.periodType.periodTypeCode == periodTypeCodeType.CM);
            mandatory.contractDeliverablePeriods.Select(p => p.periodName).Should().Equal("Aug-21", "Sep-21", "Oct-21");
            mandatory.contractDeliverablePeriods.Select(p => p.displayOrder).Should().Equal(202108, 202109, 202110);

            var aggregate = top.Single(d => d.deliverable.deliverableCode == 1);
            aggregate.deliverable.deliverableName.Should().Be("Total");
            aggregate.DisplayOrder.Should().Be(1);
            aggregate.plannedValue.Should().Be(160m);
            aggregate.contractDeliverablePeriods.Should().OnlyContain(p => p.aggregate);
            aggregate.contractDeliverablePeriods.Select(p => p.plannedValue).Should().Equal(110m, 50m, 0m);
            aggregate.contractDeliverablePeriods.Select(p => p.periodName).Should().Equal("Aug-21", "Sep-21", "Oct-21");

            var child = aggregate.contractDeliverables.Single();
            child.deliverable.deliverableCode.Should().Be(2);
            child.deliverable.deliverableName.Should().Be("Line A");
            child.ParentDeliverableCode.Should().Be(1);
            child.DisplayOrder.Should().Be(2);
            child.plannedValue.Should().Be(150m);
            child.plannedVolume.Should().Be(2);
            child.contractDeliverablePeriods.Select(p => p.plannedValue).Should().Equal(100m, 50m);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Enrich_WhenDeliverableAlreadyHasNestedDeliverables_RenamesNestedOnesFromStructure()
        {
            var fsp = UniqueFsp();
            SeedStructure(fsp, new FSCDeliverableStructureDefinitionResponse
            {
                DeliverableStructureList = new List<DeliverableConfigurationType>
                {
                    Config(20, "Parent", null, null, mandatory: true, allowProfile: false, displayOrder: 7),
                    Config(21, "Nested", 20, DeliverableParentRelationshipType.Linked, mandatory: false, allowProfile: false, displayOrder: 8),
                }
            });

            var nested = Deliverable(21, "stale nested", Period(2022, 1, plannedValue: 5m));
            var parent = Deliverable(20, "stale parent", Period(2022, 1, plannedValue: 5m));
            parent.contractDeliverables.Add(nested);
            var allocation = Allocation("ASF", fsp, new DateTime(2022, 1, 1), new DateTime(2022, 1, 31));
            allocation.contractDeliverables.Add(parent);

            Enricher().Enrich(Master(Contract(allocation)));

            parent.deliverable.deliverableName.Should().Be("Parent");
            parent.DisplayOrder.Should().Be(7);
            nested.deliverable.deliverableName.Should().Be("Nested");
            nested.DisplayOrder.Should().Be(8);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Enrich_WhenAggregateDeliverableAlreadyExists_RecalculatesItsPeriods()
        {
            // arrange
            var fsp = UniqueFsp();
            SeedStructure(fsp, new FSCDeliverableStructureDefinitionResponse
            {
                DeliverableStructureList = new List<DeliverableConfigurationType>
                {
                    Config(10, "Aggregate", null, null, mandatory: true, allowProfile: false, displayOrder: 1),
                    Config(11, "Profile", 10, DeliverableParentRelationshipType.Aggregate, mandatory: false, allowProfile: true, displayOrder: 2),
                    Config(12, "Mandatory Existing", null, null, mandatory: true, allowProfile: false, displayOrder: 3),
                }
            });

            var allocation = Allocation("ASF", fsp, new DateTime(2022, 1, 1), new DateTime(2022, 2, 28));
            allocation.contractDeliverables.Add(Deliverable(10, "stale aggregate",
                Period(2020, 1, plannedValue: 999m, aggregate: true)));
            allocation.contractDeliverables.Add(Deliverable(11, "profile",
                Period(2022, 1, plannedValue: 30m),
                Period(2022, 2, plannedValue: 70m)));
            allocation.contractDeliverables.Add(Deliverable(12, "existing mandatory", Period(2022, 1, plannedValue: 1m)));

            var master = Master(Contract(allocation));

            // act
            Enricher().Enrich(master);

            // assert
            allocation.contractDeliverables.Select(d => d.deliverable.deliverableCode).Should().Equal(10, 12);

            var aggregate = allocation.contractDeliverables.Single(d => d.deliverable.deliverableCode == 10);
            aggregate.plannedValue.Should().Be(100m);
            aggregate.deliverable.deliverableName.Should().Be("Aggregate");
            aggregate.contractDeliverablePeriods.Select(p => (p.year, p.period, p.plannedValue)).Should()
                .Equal((2022, 1, 30m), (2022, 2, 70m));
            aggregate.contractDeliverablePeriods.Should().OnlyContain(p => p.aggregate);
            aggregate.contractDeliverables.Single().deliverable.deliverableCode.Should().Be(11);

            var existingMandatory = allocation.contractDeliverables.Single(d => d.deliverable.deliverableCode == 12);
            existingMandatory.deliverable.deliverableName.Should().Be("Mandatory Existing");
            existingMandatory.contractDeliverablePeriods.Should().HaveCount(1);
            existingMandatory.plannedValue.Should().Be(1m);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Enrich_WhenAllocationHasNoStartAndNoEndDate_UsesContractStartAndCreatesSinglePeriod()
        {
            // arrange
            var fsp = UniqueFsp();
            SeedStructure(fsp, new FSCDeliverableStructureDefinitionResponse
            {
                DeliverableStructureList = new List<DeliverableConfigurationType>
                {
                    Config(20, "Aggregate", null, null, mandatory: true, allowProfile: false, displayOrder: 1),
                    Config(21, "Profile", 20, DeliverableParentRelationshipType.Aggregate, mandatory: false, allowProfile: true, displayOrder: 2),
                    Config(22, "Empty", null, null, mandatory: true, allowProfile: false, displayOrder: 3),
                }
            });

            var allocation = Allocation("ASF", fsp, DateTime.MinValue, null);
            var contract = Contract(allocation);
            contract.startDate = new DateTime(2023, 3, 20);
            contract.endDate = new DateTime(2023, 7, 31);

            // act
            Enricher().Enrich(Master(contract));

            // assert
            var empty = allocation.contractDeliverables.Single(d => d.deliverable.deliverableCode == 22);
            var period = empty.contractDeliverablePeriods.Should().ContainSingle().Subject;
            period.year.Should().Be(2023);
            period.period.Should().Be(3);
            period.periodName.Should().Be("Mar-23");
            period.displayOrder.Should().Be(202303);

            var aggregate = allocation.contractDeliverables.Single(d => d.deliverable.deliverableCode == 20);
            aggregate.plannedValue.Should().Be(0m);
            aggregate.contractDeliverablePeriods.Should().BeEmpty("there is no end date to iterate towards");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Enrich_WhenFundingStreamIsNotAggregated_LeavesAllocationUntouched()
        {
            // arrange
            var allocation = Allocation("DSG", "UNSEEDED-" + Guid.NewGuid(), new DateTime(2021, 1, 1), new DateTime(2021, 3, 1));
            allocation.contractDeliverables.Add(Deliverable(99, "untouched", Period(2021, 1, plannedValue: 0m, plannedVolume: 3, unitCost: 2m)));

            // act
            Enricher().Enrich(Master(Contract(allocation)));

            // assert
            var deliverable = allocation.contractDeliverables.Single();
            deliverable.deliverable.deliverableName.Should().Be("untouched");
            deliverable.contractDeliverablePeriods.Single().plannedValue.Should().Be(0m);
            deliverable.contractDeliverablePeriods.Single().periodName.Should().BeNull();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Enrich_WhenStructureNotCachedAndConfigMissing_AttemptsFetchAndThrows()
        {
            // arrange
            MemoryCache.Default.Remove(CacheName);
            var allocation = Allocation("ASF", "UNSEEDED-" + Guid.NewGuid(), new DateTime(2021, 1, 1), new DateTime(2021, 2, 1));

            // act
            Action act = () => Enricher().Enrich(Master(Contract(allocation)));

            // assert
            act.Should().Throw<ArgumentNullException>();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetFullDeliverableStructure_WhenAuthenticationConfigMissing_Throws()
        {
            Action act = () => Enricher().GetFullDeliverableStructure("ASF-2021");

            act.Should().Throw<ArgumentNullException>();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetAuthenticationResult_WhenTokenRequestKeepsFailing_ThrowsAuthenticationExceptionAfterRetries()
        {
            // arrange - a relative authority makes HttpClient fail locally without any network call
            var enricher = Enricher(new Dictionary<string, string>
            {
                ["ida:AADInstance_Fsc"] = "{0}",
                ["ida:Tenant_Fsc"] = string.Empty,
                ["ida:ClientId_Fsc"] = "client",
                ["ida:AppKey_Fsc"] = "key",
                ["ida:ResourceId_Fsc"] = "resource",
            });

            // act
            Action act = () => enricher.GetAuthenticationResult("Fsc");

            // assert
            act.Should().Throw<AuthenticationException>()
                .WithMessage("Could not authenticate with the OAUTH2 claims provider after several attempts");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FilterProfileDeliverableStructure_KeepsProfileDeliverablesAndTheirAncestorsInCodeOrder()
        {
            // arrange
            var structure = new FSCDeliverableStructureDefinitionResponse
            {
                DeliverableStructureList = new List<DeliverableConfigurationType>
                {
                    Config(5, "Unrelated", null, null, mandatory: true, allowProfile: false, displayOrder: 5),
                    Config(3, "Grandchild profile", 2, DeliverableParentRelationshipType.Aggregate, mandatory: false, allowProfile: true, displayOrder: 3),
                    Config(1, "Root", null, null, mandatory: false, allowProfile: false, displayOrder: 1),
                    Config(4, "Child profile", 1, DeliverableParentRelationshipType.Aggregate, mandatory: false, allowProfile: true, displayOrder: 4),
                    Config(2, "Child aggregate", 1, DeliverableParentRelationshipType.Aggregate, mandatory: false, allowProfile: false, displayOrder: 2),
                    Config(7, "Orphan profile", 99, DeliverableParentRelationshipType.Linked, mandatory: false, allowProfile: true, displayOrder: 7),
                    Config(6, "No parent details", null, null, mandatory: false, allowProfile: true, displayOrder: 6),
                    Config(8, "Not a profile", 1, DeliverableParentRelationshipType.Aggregate, mandatory: false, allowProfile: false, displayOrder: 8),
                }
            };
            structure.DeliverableStructureList.Single(d => d.DeliverableCode == 6).ParentDetails = null;

            // act
            var result = ContractDeliverableEnricher.FilterProfileDeliverableStructure(structure);

            // assert
            result.Should().BeSameAs(structure);
            result.DeliverableStructureList.Select(d => d.DeliverableCode).Should().Equal(1, 2, 3, 4, 6, 7);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FilterProfileDeliverableStructure_WhenNoProfileDeliverables_ReturnsEmptyList()
        {
            var structure = new FSCDeliverableStructureDefinitionResponse
            {
                DeliverableStructureList = new List<DeliverableConfigurationType>
                {
                    Config(1, "Root", null, null, mandatory: true, allowProfile: false, displayOrder: 1),
                }
            };

            ContractDeliverableEnricher.FilterProfileDeliverableStructure(structure)
                .DeliverableStructureList.Should().BeEmpty();
        }

        private static ContractDeliverableEnricher Enricher(Dictionary<string, string> settings = null)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(settings ?? new Dictionary<string, string>())
                .Build();
            return new ContractDeliverableEnricher(configuration);
        }

        private static string UniqueFsp() => "ASF-COV-" + Guid.NewGuid().ToString("N");

        private static void SeedStructure(string fsp, FSCDeliverableStructureDefinitionResponse structure)
        {
            if (!(MemoryCache.Default[CacheName] is IDictionary<string, FSCDeliverableStructureDefinitionResponse> cache))
            {
                cache = new Dictionary<string, FSCDeliverableStructureDefinitionResponse>();
                MemoryCache.Default.Set(CacheName, cache, DateTimeOffset.Now.AddHours(1));
            }

            cache[fsp] = structure;
        }

        private static DeliverableConfigurationType Config(
            int code, string name, int? parentCode, DeliverableParentRelationshipType? relationship,
            bool mandatory, bool allowProfile, int displayOrder)
        {
            return new DeliverableConfigurationType
            {
                DeliverableCode = code,
                DeliverableName = name,
                ParentDetails = new DeliverableConfigurationTypeParentDetails
                {
                    ParentDeliverableCode = parentCode,
                    ParentRelationship = relationship
                },
                Settings = new List<DeliverableSettingsType>
                {
                    new DeliverableSettingsType { SettingCode = "mandatory", SettingValue = mandatory ? "Mandatory" : "Optional" },
                    new DeliverableSettingsType { SettingCode = "allowprofile", SettingValue = allowProfile ? "Yes" : "No" },
                    new DeliverableSettingsType { SettingCode = "displayorder", SettingValue = displayOrder.ToString() },
                }
            };
        }

        private static ExtendedContractAllocation Allocation(string fundingStreamCode, string fsp, DateTime start, DateTime? end)
        {
            var allocation = new ExtendedContractAllocation
            {
                fundingStreamPeriodCode = fsp,
                startDate = start,
                endDate = end,
            };
            allocation.fundingStream.fundingStreamCode = fundingStreamCode;
            return allocation;
        }

        private static contractDeliverablesTypeContractDeliverable Deliverable(
            int code, string name, params contractDeliverablePeriodsTypeContractDeliverablePeriod[] periods)
        {
            var deliverable = new contractDeliverablesTypeContractDeliverable();
            deliverable.deliverable.deliverableCode = code;
            deliverable.deliverable.deliverableName = name;
            deliverable.contractDeliverablePeriods.AddRange(periods);
            return deliverable;
        }

        private static contractDeliverablePeriodsTypeContractDeliverablePeriod Period(
            int year, int month, decimal plannedValue, int plannedVolume = 0, decimal unitCost = 0m, bool aggregate = false)
        {
            return new contractDeliverablePeriodsTypeContractDeliverablePeriod
            {
                year = year,
                period = month,
                plannedValue = plannedValue,
                plannedVolume = plannedVolume,
                unitCost = unitCost,
                aggregate = aggregate
            };
        }

        private static ExtendedContractType Contract(params ExtendedContractAllocation[] allocations)
        {
            return new ExtendedContractType { contractAllocations = allocations.ToList() };
        }

        private static ExtendedContractType Master(params ExtendedContractType[] contracts)
        {
            return new ExtendedContractType { contracts = contracts.ToList() };
        }
    }
}
