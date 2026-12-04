namespace FundingAllocation.Tests.Coverage.Handlers
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using NServiceBus;
    using NServiceBus.Testing;
    using FundingAllocationEntity = FundingAllocation.DataStore.Model.FundingAllocation;
    using ParkCheckResult = FundingAllocation.Dto.PreContractControlParkCheckResult;
    using ProviderFunding = FundingAllocation.DataStore.Model.ProviderFunding;
    using ProviderFundingAllocation = FundingAllocation.DataStore.Model.ProviderFundingAllocation;

    internal static class CovHandlersTestHelper
    {
        public static FundingAllocationEntity Entity(string fundingId, Guid? crmEntityId = null)
        {
            return new FundingAllocationEntity(fundingId, "1_0", "AY-2021", "AEB", "10000001", 100m, 1, 1, 1, 1)
            {
                CrmEntityId = crmEntityId
            };
        }

        public static FundingAllocationEntity EntityWithProvider(string fundingId, Guid? crmEntityId = null)
        {
            var entity = Entity(fundingId, crmEntityId);
            entity.ProviderFundingAllocations.Add(new ProviderFundingAllocation("PF-" + fundingId, fundingId)
            {
                ProviderFunding = new ProviderFunding("PF-" + fundingId, 10000001, "ProvType", "ProvSubType")
            });
            return entity;
        }

        public static ParkCheckResult ParkResult(
            IReadOnlyCollection<FundingAllocationEntity> forContractControl = null,
            IReadOnlyCollection<string> parkingAwaitingOutcome = null,
            IReadOnlyCollection<string> discardingNonMaterial = null,
            IReadOnlyCollection<string> awaitingFundingAllocationConfig = null,
            IReadOnlyCollection<string> awaitingContractTypeConfig = null,
            IReadOnlyCollection<string> awaitingFundingLineConfig = null,
            IReadOnlyCollection<string> mutualExclusive = null)
        {
            return new ParkCheckResult(
                forContractControl ?? new List<FundingAllocationEntity>(),
                parkingAwaitingOutcome ?? new List<string>(),
                discardingNonMaterial ?? new List<string>(),
                awaitingFundingAllocationConfig ?? new List<string>(),
                awaitingContractTypeConfig ?? new List<string>(),
                awaitingFundingLineConfig ?? new List<string>(),
                new List<FundingAllocationEntity>(),
                mutualExclusive ?? new List<string>());
        }

        public static IReadOnlyCollection<T> Sent<T>(this TestableMessageHandlerContext context)
        {
            return context.SentMessages.Select(m => m.Message).OfType<T>().ToList();
        }

        public static IReadOnlyCollection<T> SentLocal<T>(this TestableMessageHandlerContext context)
        {
            return context.SentMessages
                .Where(m => m.Options.IsRoutingToThisEndpoint())
                .Select(m => m.Message).OfType<T>().ToList();
        }
    }
}
