namespace FundingAllocation.Tests.Coverage.Repositories
{
    using System;
    using System.Linq;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Endpoints.ReleaseGroup.Repositories;
    using FundingAllocation.Repositories;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;

    [TestClass]
    public class CovEfConfigRepositoriesTests
    {
        private CovEfDatabase _db;

        [TestInitialize]
        public void Setup() => _db = new CovEfDatabase();

        [TestMethod, TestCategory("UnitTest")]
        public async Task AllocationFundingStreamConfig_TryGetAndGet_ReturnMatchingRow()
        {
            _db.Seed(c => c.AllocationFundingStreamConfigRows.Add(new AllocationFundingStreamConfig("AFS", "AP1", "FT", "FP", "FSPG")));
            var repo = new AllocationFundingStreamConfigRepository(_db.NewContext());

            var option = await repo.TryGetAllocationFundingStreamConfig("AFS", "AP1");
            var config = await repo.GetAllocationFundingStreamConfig("AFS", "AP1");

            option.IsSome.Should().BeTrue();
            config.Should().Be(("FSPG", "FP", "FT"));
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task AllocationFundingStreamConfig_WhenMissing_TryGetIsNoneAndGetThrows()
        {
            _db.Seed(c => c.AllocationFundingStreamConfigRows.Add(new AllocationFundingStreamConfig("AFS", "AP1", "FT", "FP", "FSPG")));
            var repo = new AllocationFundingStreamConfigRepository(_db.NewContext());

            (await repo.TryGetAllocationFundingStreamConfig("AFS", "AP2")).IsNone.Should().BeTrue();
            Func<Task> act = () => repo.GetAllocationFundingStreamConfig("AFS", "AP2");
            (await act.Should().ThrowAsync<ArgumentException>()).WithMessage("*allocationFundingStreamCode: AFS*allocationPeriodId: AP2*");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ContractType_PrefersExactProviderCategoryThenDefault()
        {
            _db.Seed(c =>
            {
                c.CfsCodesToContractTypeConfigRows.Add(new CfsCodesToContractTypeConfig("FT", "FP", "Academy", "CT-Academy"));
                c.CfsCodesToContractTypeConfigRows.Add(new CfsCodesToContractTypeConfig("FT", "FP", "DEFAULT", "CT-Default"));
                c.CfsCodesToContractTypeConfigRows.Add(new CfsCodesToContractTypeConfig("FT", "OTHER", "LA", "CT-Other"));
            });
            var repo = new ContractTypeRepository(_db.NewContext());

            (await repo.GetContractType("FT", "FP", "Academy")).Should().Be("CT-Academy");
            (await repo.GetContractType("FT", "FP", "LA")).Should().Be("CT-Default");
            (await repo.TryGetContractType("FT", "OTHER", "Academy")).IsNone.Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ContractType_GetWhenMissing_Throws()
        {
            var repo = new ContractTypeRepository(_db.NewContext());

            Func<Task> act = () => repo.GetContractType("FT", "FP", "LA");

            (await act.Should().ThrowAsync<ArgumentException>()).WithMessage("Contract Type not found*FT*FP*LA");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ProviderCategory_ExceptionTakesPrecedenceOverTypeConfig()
        {
            _db.Seed(c =>
            {
                c.ProviderTypeConfigRows.Add(new ProviderTypeConfig("Type", "Sub", "FromType"));
                c.ProviderCategoryExceptions.Add(new ProviderCategoryException("FT", "FP", "100", "FromException"));
            });
            var repo = new ProviderCategoryRepository(_db.NewContext());

            (await repo.GetProviderCategoryExceptionOrDefault("Type", "Sub", "FT", "FP", "100")).Should().Be("FromException");
            (await repo.GetProviderCategoryExceptionOrDefault("Type", "Sub", "FT", "FP", "200")).Should().Be("FromType");
            (await repo.TryGetProviderCategoryExceptionOrDefault("X", "Y", "FT", "FP", "100")).IfNone("none").Should().Be("FromException");
            (await repo.TryGetProviderCategoryExceptionOrDefault("Type", "Sub", "FT", "FP", "200")).IfNone("none").Should().Be("FromType");
            (await repo.TryGetProviderCategoryExceptionOrDefault("X", "Y", "FT", "FP", "200")).IsNone.Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ProviderCategory_GetWhenNothingMatches_Throws()
        {
            var repo = new ProviderCategoryRepository(_db.NewContext());

            Func<Task> act = () => repo.GetProviderCategoryExceptionOrDefault("X", "Y", "FT", "FP", "1");

            (await act.Should().ThrowAsync<ArgumentException>()).WithMessage("Provider Category not found providerType: X, providerSubType: Y");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task BulkUploadStatus_InProgressThenLoaded()
        {
            var batchId = Guid.NewGuid();
            var repo = new BulkUploadStatusRepository(_db.NewContext());

            (await repo.IsInProgress("FT", "FP")).Should().BeFalse();
            await repo.SetToInProgress(batchId, "FT", "FP");
            (await new BulkUploadStatusRepository(_db.NewContext()).IsInProgress("FT", "FP")).Should().BeTrue();
            (await new BulkUploadStatusRepository(_db.NewContext()).IsInProgress("FT", "OTHER")).Should().BeFalse();

            await new BulkUploadStatusRepository(_db.NewContext()).SetToLoaded(batchId.ToString());

            _db.Query(c => c.BulkUploadStatuses.Single().Status).Should().Be("Loaded");
            (await new BulkUploadStatusRepository(_db.NewContext()).IsInProgress("FT", "FP")).Should().BeFalse();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task FundingStreamPeriod_ReturnsDatesAsUtc()
        {
            var start = new DateTime(2022, 8, 1);
            var end = new DateTime(2023, 7, 31);
            _db.Seed(c => c.FundingStreamPeriodConfigRows.Add(new FundingStreamPeriodConfig("FSP1", "FS", "PFX", start, end)));

            var (startDate, endDate) = await new FundingStreamPeriodRepository(_db.NewContext()).GetFspStartAndEndDate("FSP1");

            startDate.Should().Be(start);
            startDate.Kind.Should().Be(DateTimeKind.Utc);
            endDate.Should().Be(end);
            endDate.Kind.Should().Be(DateTimeKind.Utc);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task FundingType_GetContractNumberPrefix_ReadsAndCachesPerFundingType()
        {
            var fundingTypeCode = "FT-" + Guid.NewGuid();
            _db.Seed(c => c.FundingTypeConfigRows.Add(new FundingTypeConfig(fundingTypeCode, "PREFIX")));

            (await new FundingTypeRepository(_db.NewContext()).GetContractNumberPrefix(fundingTypeCode)).Should().Be("PREFIX");

            // A second repository over an empty database still gets the cached value.
            var emptyDb = new CovEfDatabase();
            (await new FundingTypeRepository(emptyDb.NewContext()).GetContractNumberPrefix(fundingTypeCode)).Should().Be("PREFIX");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task FundingTypeFundingPeriod_GetAmendmentInfoAndSigning()
        {
            _db.Seed(c =>
            {
                c.FundingTypeFundingPeriodConfigRows.Add(new FundingTypeFundingPeriodConfig("FT", "FP", "GRP", "PFT", "PFP", true, true, true));
                c.FundingTypeFundingPeriodConfigRows.Add(new FundingTypeFundingPeriodConfig("FT", "FP2", null, null, null, false, false, null));
            });
            var repo = new FundingTypeFundingPeriodRepository(_db.NewContext(), Mock.Of<IOverrideDateRepository>());

            var info = await repo.GetAmendmentInfo("FT", "FP");
            info.AllowNewAmendment.Should().BeTrue();
            info.FtpGroupCode.Should().Be("GRP");
            info.PrecedingFtpFundingType.Should().Be("PFT");
            info.PrecedingFtpFundingPeriod.Should().Be("PFP");

            (await repo.DoAllAmendmentsRequireSigning("FT", "FP")).Should().BeTrue();
            (await repo.DoAllAmendmentsRequireSigning("FT", "FP2")).Should().BeFalse("a null flag defaults to false");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task FundingTypeFundingPeriod_DoAmendmentTypeToNotificationOnExpiredContract()
        {
            _db.Seed(c =>
            {
                var expired = new FundingTypeFundingPeriodConfig("FT", "EXPIRED", null, null, null, false, false, null);
                var future = new FundingTypeFundingPeriodConfig("FT", "FUTURE", null, null, null, false, false, null);
                c.FundingTypeFundingPeriodConfigRows.Add(expired);
                c.FundingTypeFundingPeriodConfigRows.Add(future);
                c.FundingTypeFundingPeriodConfigRows.Add(new FundingTypeFundingPeriodConfig("FT", "NODATE", null, null, null, false, false, null));
                c.Entry(expired).Property(e => e.ContractExpiryDate).CurrentValue = new DateTime(2023, 1, 1);
                c.Entry(future).Property(e => e.ContractExpiryDate).CurrentValue = new DateTime(2025, 1, 1);
            });
            var overrideDate = new Mock<IOverrideDateRepository>();
            overrideDate.Setup(o => o.GetDate()).ReturnsAsync(new DateTime(2024, 1, 1));
            var repo = new FundingTypeFundingPeriodRepository(_db.NewContext(), overrideDate.Object);

            (await repo.DoAmendmentTypeToNotificationOnExpiredContract("FT", "EXPIRED")).Should().BeTrue();
            (await repo.DoAmendmentTypeToNotificationOnExpiredContract("FT", "FUTURE")).Should().BeFalse();
            (await repo.DoAmendmentTypeToNotificationOnExpiredContract("FT", "NODATE")).Should().BeFalse();
            overrideDate.Verify(o => o.GetDate(), Times.Exactly(2));
        }
    }
}
