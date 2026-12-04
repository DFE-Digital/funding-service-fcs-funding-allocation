namespace FundingAllocation.Tests.Coverage.Services
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Extensions;
    using FundingAllocation.Services;
    using Microsoft.Extensions.Configuration;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    [TestClass]
    public class CovFundingAllocationEnumerableExtensionsTests
    {
        private static readonly Dictionary<FundingAllocationLine, decimal> Envelopes =
            new Dictionary<FundingAllocationLine, decimal>(ReferenceEqualityComparer.Instance as IEqualityComparer<FundingAllocationLine>);

        [TestMethod, TestCategory("UnitTest")]
        public void WhereInTheseFundingIds_ReturnsOnlyMatchingAllocations()
        {
            var a = Allocation("PSG-A-1_0");
            var b = Allocation("PSG-B-1_0");
            var c = Allocation("PSG-C-1_0");

            var result = new[] { a, b, c }.WhereInTheseFundingIds(new[] { "PSG-C-1_0", "PSG-A-1_0", "UNKNOWN" });

            result.Should().Equal(a, c);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetFundingAllocationLines_FlattensLinesAcrossAllocationsAndProviders()
        {
            var a = Allocation("PSG-A-1_0", ("PF1", new[] { ("L1", 0m), ("L2", 0m) }), ("PF2", new[] { ("L3", 0m) }));
            var b = Allocation("PSG-B-1_0", ("PF3", new[] { ("L4", 0m) }));

            var result = new[] { a, b }.GetFundingAllocationLines();

            result.Select(l => l.FundingLineCode).Should().Equal("L1", "L2", "L3", "L4");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ToValidationInputs_MapsEachAllocation()
        {
            var a = Allocation("PSG-A-1_0", ("PF1", new[] { ("L1", 0m), ("L2", 0m) }));
            var b = Allocation("PSG-B-1_0", ("PF2", new[] { ("L3", 0m) }));

            var result = new[] { a, b }.ToValidationInputs().ToList();

            result.Select(r => r.FundingId).Should().Equal("PSG-A-1_0", "PSG-B-1_0");
            result[0].FundingLineCodes.Should().Equal("L1", "L2");
            result[0].MappingInput.AllocationFundingStreamCode.Should().Be("PSG");
            result[0].MappingInput.ProviderType.Should().Be("Academy");
            result[0].MappingInput.ContractingUkprn.Should().Be("10001");
            result[1].FundingLineCodes.Should().Equal("L3");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ToValidationInputs_WhenAllocationHasNoProviders_Throws()
        {
            Action act = () => new[] { Allocation("PSG-A-1_0") }.ToValidationInputs();

            act.Should().Throw<InvalidOperationException>();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void IsAnyFundingAllocationEnvelopeGreater_WhenLineEnvelopeIncreased_ReturnsTrue()
        {
            var current = Allocation("PSG-A-2_0", ("PF1", new[] { ("L1", 10m), ("L2", 50m) }));
            var previous = Allocation("PSG-A-1_0", ("PF1", new[] { ("L1", 10m), ("L2", 40m) }));

            new[] { current }.IsAnyFundingAllocationEnvelopeGreater(new[] { previous }, Envelope).Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void IsAnyFundingAllocationEnvelopeGreater_WhenEnvelopesEqualOrLower_ReturnsFalse()
        {
            var current = Allocation("PSG-A-2_0", ("PF1", new[] { ("L1", 10m), ("L2", 30m) }));
            var previous = Allocation("PSG-A-1_0", ("PF1", new[] { ("L1", 10m), ("L2", 40m) }));

            new[] { current }.IsAnyFundingAllocationEnvelopeGreater(new[] { previous }, Envelope).Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void IsAnyFundingAllocationEnvelopeGreater_WhenLineIsNewWithPositiveEnvelope_ReturnsTrue()
        {
            var current = Allocation("PSG-A-2_0", ("PF1", new[] { ("NEW", 1m) }));
            var previous = Allocation("PSG-A-1_0", ("PF1", new[] { ("L1", 100m) }));

            new[] { current }.IsAnyFundingAllocationEnvelopeGreater(new[] { previous }, Envelope).Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void IsAnyFundingAllocationEnvelopeGreater_WhenNewLineHasZeroOrNegativeEnvelope_ReturnsFalse()
        {
            var current = Allocation("PSG-A-2_0", ("PF2", new[] { ("L1", 0m), ("L2", -5m) }));
            var previous = Allocation("PSG-A-1_0", ("PF1", new[] { ("L1", 0m) }));

            new[] { current }.IsAnyFundingAllocationEnvelopeGreater(new[] { previous }, Envelope).Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void IsAnyFundingAllocationEnvelopeGreater_WhenNoMatchingOtherAllocation_Throws()
        {
            var current = Allocation("PSG-A-2_0", ("PF1", new[] { ("L1", 1m) }));
            var previous = Allocation("PSG-B-1_0", ("PF1", new[] { ("L1", 0m) }));

            Action act = () => new[] { current }.IsAnyFundingAllocationEnvelopeGreater(new[] { previous }, Envelope);

            act.Should().Throw<InvalidOperationException>();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ReadOnlyCollection_IsEmptyAndGetValueOrEmpty_HandleNullAndEmpty()
        {
            ((IReadOnlyCollection<int>)null).IsEmpty().Should().BeTrue();
            new List<int>().IsEmpty().Should().BeTrue();
            new List<int> { 1 }.IsEmpty().Should().BeFalse();

            ((IReadOnlyCollection<int>)null).GetValueOrEmpty().Should().NotBeNull().And.BeEmpty();
            IReadOnlyCollection<int> items = new List<int> { 1 };
            items.GetValueOrEmpty().Should().BeSameAs(items);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ReadOnlyCollection_ShouldNotBeEmpty_ThrowsOnlyWhenEmpty()
        {
            Action empty = () => new List<int>().ShouldNotBeEmpty("empty!");
            Action notEmpty = () => new List<int> { 1 }.ShouldNotBeEmpty("empty!");

            empty.Should().Throw<InvalidOperationException>().WithMessage("empty!");
            notEmpty.Should().NotThrow();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ReadOnlyCollection_ShouldContainOne_ThrowsUnlessExactlyOne()
        {
            Action none = () => new List<int>().ShouldContainOne("not one");
            Action two = () => new List<int> { 1, 2 }.ShouldContainOne("not one");
            Action one = () => new List<int> { 1 }.ShouldContainOne("not one");

            none.Should().Throw<InvalidOperationException>().WithMessage("not one");
            two.Should().Throw<InvalidOperationException>().WithMessage("not one");
            one.Should().NotThrow();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ReadOnlyCollection_ToCsvOrCountIfTooMany_ReturnsCsvBelowTenOtherwiseCount()
        {
            new List<int> { 1, 2, 3 }.ToCsvOrCountIfTooMany().Should().Be("1, 2, 3");
            ((IReadOnlyCollection<int>)null).ToCsvOrCountIfTooMany().Should().BeEmpty();
            Enumerable.Range(1, 10).ToList().ToCsvOrCountIfTooMany().Should().Be("10");
            Enumerable.Range(1, 3).ToReadonlyCollection().Should().Equal(1, 2, 3);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void EnvironmentHelper_GetEnvironmentSuffix_DefaultsToLive()
        {
            EnvironmentHelper.GetEnvironmentSuffix(Config(null)).Should().Be("Live");
            EnvironmentHelper.GetEnvironmentSuffix(Config("")).Should().Be("Live");
            EnvironmentHelper.GetEnvironmentSuffix(Config("Test")).Should().Be("Test");
        }

        private static IConfigurationRoot Config(string suffix)
        {
            var values = new Dictionary<string, string>();
            if (suffix != null)
            {
                values["StorageTableSuffix"] = suffix;
            }

            return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        }

        private static decimal Envelope(FundingAllocationLine line) => Envelopes[line];

        private static FundingAllocation Allocation(string fundingId, params (string pfId, (string code, decimal envelope)[] lines)[] providers)
        {
            var fa = new FundingAllocation(fundingId, "1_0", "AY-2122", "PSG", "10001", 0, 0, 0, providers.Length, 1);
            foreach (var (pfId, lines) in providers)
            {
                var pfa = new ProviderFundingAllocation(pfId, fundingId)
                {
                    ProviderFunding = new ProviderFunding(pfId, 1, "Academy", "Sub")
                };
                foreach (var (code, envelope) in lines)
                {
                    var line = new FundingAllocationLine(pfId, code);
                    lock (Envelopes)
                    {
                        Envelopes[line] = envelope;
                    }

                    pfa.ProviderFunding.FundingAllocationLines.Add(line);
                }

                fa.ProviderFundingAllocations.Add(pfa);
            }

            return fa;
        }
    }
}
