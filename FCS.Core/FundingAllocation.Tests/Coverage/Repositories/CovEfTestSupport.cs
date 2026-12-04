namespace FundingAllocation.Tests.Coverage.Repositories
{
    using System;
    using FundingAllocation.DataStore;
    using FundingAllocation.DataStore.Model;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Diagnostics;
    using FundingAllocationEntity = global::FundingAllocation.DataStore.Model.FundingAllocation;

    // The production context unconditionally calls UseSqlServer in OnConfiguring, which clashes with the
    // InMemory provider, so tests use this subclass that relies solely on the supplied options.
    internal sealed class CovEfInMemoryFundingAllocationContext : FundingAllocationContext
    {
        public CovEfInMemoryFundingAllocationContext(DbContextOptions<FundingAllocationContext> options)
            : base(options)
        {
        }

        protected override void OnConfiguring(DbContextOptionsBuilder options)
        {
        }
    }

    // InMemory does not apply SQL column defaults, so this variant relaxes the required columns that rely on them
    // (it is a separate type because EF caches the model per context type).
    internal sealed class CovEfInMemoryNoSqlDefaultsFundingAllocationContext : FundingAllocationContext
    {
        public CovEfInMemoryNoSqlDefaultsFundingAllocationContext(DbContextOptions<FundingAllocationContext> options)
            : base(options)
        {
        }

        protected override void OnConfiguring(DbContextOptionsBuilder options)
        {
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Contract>().Property(e => e.RelationshipToFundingAllocation).IsRequired(false);
        }
    }

    internal sealed class CovEfDatabase
    {
        private readonly DbContextOptions<FundingAllocationContext> _options;
        private readonly bool _applySqlDefaults;

        public CovEfDatabase(bool applySqlDefaults = true)
        {
            _applySqlDefaults = applySqlDefaults;
            _options = new DbContextOptionsBuilder<FundingAllocationContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
        }

        public FundingAllocationContext NewContext() => _applySqlDefaults
            ? new CovEfInMemoryFundingAllocationContext(_options)
            : new CovEfInMemoryNoSqlDefaultsFundingAllocationContext(_options);

        public void Seed(Action<FundingAllocationContext> seed)
        {
            using var context = NewContext();
            seed(context);
            context.SaveChanges();
        }

        public T Query<T>(Func<FundingAllocationContext, T> query)
        {
            using var context = NewContext();
            return query(context);
        }
    }

    internal static class CovEfData
    {
        public static FundingAllocationEntity Fa(
            string fundingId,
            int readId = 1,
            string status = null,
            string subStatus = null,
            Guid? crmEntityId = null,
            int? contractId = null,
            int? releaseGroupId = null)
        {
            return new FundingAllocationEntity(fundingId, fundingId.Substring(fundingId.LastIndexOf('-') + 1), "AY-2223", "AS", "10000001",
                100m, 1, 1, 1, readId)
            {
                Status = status,
                SubStatus = subStatus,
                CrmEntityId = crmEntityId,
                ContractId = contractId,
                ReleaseGroupId = releaseGroupId,
            };
        }

        public static void AddProviderGraph(
            FundingAllocationContext context,
            string fundingId,
            string providerFundingId,
            params (string code, bool isOfNoInterest, decimal plannedValue)[] lines)
        {
            var providerFunding = new ProviderFunding(providerFundingId, 10000002, "Academy", "FreeSchool");
            foreach (var (code, isOfNoInterest, plannedValue) in lines)
            {
                var line = new FundingAllocationLine(providerFundingId, code) { IsOfNoInterest = isOfNoInterest };
                line.FundingAllocationProfilePeriods.Add(new FundingAllocationProfilePeriod(providerFundingId, code, 202301, plannedValue));
                providerFunding.FundingAllocationLines.Add(line);
            }

            context.ProviderFundings.Add(providerFunding);
            context.ProviderFundingAllocations.Add(new ProviderFundingAllocation(providerFundingId, fundingId));
        }

        public static ReleaseGroup Rg(string name, string status = "AwaitingRelease", string fundingTypeCode = "FT",
            string fundingPeriodCode = "FP", string fspGroupCode = "FSPG", string contractType = "CT", Guid? crmEntityId = null)
        {
            return new ReleaseGroup(fundingTypeCode, fundingPeriodCode, fspGroupCode, contractType, crmEntityId ?? Guid.NewGuid(), name)
            {
                Status = status,
            };
        }

        public static Contract Contract(string number, int version, int subVersion,
            RelationshipToFundingAllocationEnum relationship = RelationshipToFundingAllocationEnum.Created)
        {
            return new Contract(number, version, subVersion) { RelationshipToFundingAllocationEnum = relationship };
        }
    }
}
