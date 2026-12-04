namespace FundingAllocation.Tests.Coverage.Clients
{
    using System.Linq;
    using FluentAssertions;
    using FundingAllocation.DataStore;
    using FundingAllocation.DataStore.Model;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Infrastructure;
    using Microsoft.EntityFrameworkCore.Metadata;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using FundingAllocationEntity = global::FundingAllocation.DataStore.Model.FundingAllocation;

    [TestClass]
    public class CovFundingAllocationContextModelTests
    {
        private static readonly string[] ExpectedEntityNames =
        {
            "FundingAllocationPageControl", "Contract", "FundingAllocation", "ParkingAndDiscardedInfo", "StatusSubStatusConfig",
            "ProviderFundingAllocation", "FundingAllocationLine", "FundingAllocationProfilePeriod", "ProcessedMessage",
            "ProviderTypeConfig", "ProviderCategoryException", "AllocationLineConfig", "FspDeliverableConfig",
            "AllocationFundingStreamConfig", "CfsCodesToContractTypeConfig", "FundingTypeConfig", "FundingStreamPeriodConfig",
            "ReleaseGroup", "FeedRead", "ProviderFunding", "FundingTypeFundingPeriodConfig", "BulkUploadStatus", "ReleaseGroupGroup"
        };

        private static IModel _model;

        [ClassInitialize]
        public static void BuildModel(TestContext _)
        {
            // Building the model only needs the provider configured; no connection is opened.
            var options = new DbContextOptionsBuilder<FundingAllocationContext>()
                .UseSqlServer("Server=.;Database=CoverageModelOnly")
                .Options;
            using var context = new FundingAllocationContext(options);
            _model = context.GetService<IDesignTimeModel>().Model;
        }

        private static IEntityType Entity<T>() => _model.FindEntityType(typeof(T));

        private static string[] KeyOf<T>() => Entity<T>().FindPrimaryKey().Properties.Select(p => p.Name).ToArray();

        [TestMethod, TestCategory("UnitTest")]
        public void Model_UsesFundingAllocationSchemaAndNonPluralisedTableNames()
        {
            _model.GetDefaultSchema().Should().Be("FundingAllocation");
            _model.GetEntityTypes().Select(e => e.ClrType.Name).Should().BeEquivalentTo(ExpectedEntityNames);

            foreach (var entityType in _model.GetEntityTypes())
            {
                entityType.GetSchema().Should().Be("FundingAllocation");
                entityType.GetTableName().Should().Be(entityType.ClrType.Name);
            }
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Model_ConfiguresCompositeAndSimplePrimaryKeys()
        {
            KeyOf<FundingAllocationPageControl>().Should().Equal("ReadId", "PageNumber");
            KeyOf<FundingAllocationEntity>().Should().Equal("FundingId");
            KeyOf<ParkingAndDiscardedInfo>().Should().Equal("FundingAllocationId");
            KeyOf<StatusSubStatusConfig>().Should().Equal("Status", "SubStatus");
            KeyOf<ProviderFundingAllocation>().Should().Equal("ProviderFundingId", "FundingId");
            KeyOf<ProviderFunding>().Should().Equal("ProviderFundingId");
            KeyOf<FundingAllocationLine>().Should().Equal("ProviderFundingId", "FundingLineCode");
            KeyOf<FundingAllocationProfilePeriod>().Should().Equal("ProviderFundingId", "FundingLineCode", "Period");
            KeyOf<Contract>().Should().Equal("Id");
            KeyOf<ProcessedMessage>().Should().Equal("MessageId");
            KeyOf<ProviderTypeConfig>().Should().Equal("Type", "Subtype");
            KeyOf<AllocationLineConfig>().Should().Equal("FundingStreamCode", "PeriodId", "FundingLineCode", "ProviderCategory");
            KeyOf<FspDeliverableConfig>().Should().Equal("FspCode", "DeliverableCode");
            KeyOf<AllocationFundingStreamConfig>().Should().Equal("AllocationFundingStreamCode", "AllocationPeriodId");
            KeyOf<CfsCodesToContractTypeConfig>().Should().Equal("FundingTypeCode", "FundingPeriodCode", "ProviderCategory");
            KeyOf<FundingTypeConfig>().Should().Equal("FundingTypeCode");
            KeyOf<FundingStreamPeriodConfig>().Should().Equal("FundingStreamPeriodCode");
            KeyOf<FundingTypeFundingPeriodConfig>().Should().Equal("FundingTypeCode", "FundingPeriod");
            KeyOf<ReleaseGroup>().Should().Equal("Id");
            KeyOf<FeedRead>().Should().Equal("ReadId");
            KeyOf<ProviderCategoryException>().Should().Equal("FundingTypeCode", "FundingPeriodCode", "UKPRN");
            KeyOf<BulkUploadStatus>().Should().Equal("BulkUploadBatchId");
            KeyOf<ReleaseGroupGroup>().Should().Equal("ReleaseGroupGroupId", "ReleaseGroupId");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void FundingAllocation_ColumnsIgnoredPropertiesAndRelationshipsAreConfigured()
        {
            var entity = Entity<FundingAllocationEntity>();

            var fundingId = entity.FindProperty("FundingId");
            fundingId.GetColumnType().Should().Be("nvarchar(200)");
            fundingId.GetMaxLength().Should().Be(200);
            fundingId.IsNullable.Should().BeFalse();
            entity.FindProperty("Value").GetColumnType().Should().Be("decimal(18,2)");
            entity.FindProperty("Status").IsNullable.Should().BeTrue();
            entity.FindProperty("FundingAllocationStatus").Should().BeNull();
            entity.FindProperty("FundingAllocationSubStatus").Should().BeNull();

            entity.GetIndexes().Select(i => string.Join(",", i.Properties.Select(p => p.Name)))
                .Should().Contain(new[] { "PageNumber", "FundingAllocationName", "Status,SubStatus" });

            var contractFk = entity.GetForeignKeys().Single(fk => fk.PrincipalEntityType.ClrType == typeof(Contract));
            contractFk.DeleteBehavior.Should().Be(DeleteBehavior.NoAction);
            contractFk.Properties.Single().Name.Should().Be("ContractId");

            var releaseGroupFk = entity.GetForeignKeys().Single(fk => fk.PrincipalEntityType.ClrType == typeof(ReleaseGroup));
            releaseGroupFk.DeleteBehavior.Should().Be(DeleteBehavior.Cascade);

            var pageControlFk = entity.GetForeignKeys().Single(fk => fk.PrincipalEntityType.ClrType == typeof(FundingAllocationPageControl));
            pageControlFk.Properties.Select(p => p.Name).Should().Equal("ReadId", "PageNumber");

            var statusFk = entity.GetForeignKeys().Single(fk => fk.PrincipalEntityType.ClrType == typeof(StatusSubStatusConfig));
            statusFk.Properties.Select(p => p.Name).Should().Equal("Status", "SubStatus");
            statusFk.DeleteBehavior.Should().Be(DeleteBehavior.NoAction);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void OtherEntities_HaveExpectedDefaultsIndexesAndIgnoredProperties()
        {
            var parking = Entity<ParkingAndDiscardedInfo>();
            parking.FindProperty("CreatedDate").GetDefaultValueSql().Should().Be("GETUTCDATE()");
            parking.GetForeignKeys().Single().IsUnique.Should().BeTrue();

            var line = Entity<FundingAllocationLine>();
            line.FindProperty("IsOfNoInterest").GetDefaultValue().Should().Be(false);
            line.FindProperty("NonZeroFundingAllocationProfilePeriods").Should().BeNull();

            var profilePeriod = Entity<FundingAllocationProfilePeriod>().FindProperty("PlannedValue");
            profilePeriod.GetPrecision().Should().Be(18);
            profilePeriod.GetScale().Should().Be(2);

            var contract = Entity<Contract>();
            contract.FindProperty("RelationshipToFundingAllocation").GetDefaultValue().Should().Be("Created");
            contract.FindProperty("RelationshipToFundingAllocationEnum").Should().BeNull();
            contract.GetIndexes().Single().IsUnique.Should().BeTrue();

            Entity<ProcessedMessage>().GetIndexes().Single().Properties.Select(p => p.Name)
                .Should().Equal("Endpoint", "MessageType", "BusinessKey");

            var releaseGroup = Entity<ReleaseGroup>();
            releaseGroup.FindProperty("ReleaseGroupStatus").Should().BeNull();
            releaseGroup.GetIndexes().Should().HaveCount(2).And.OnlyContain(i => i.IsUnique);
            releaseGroup.GetIndexes().Single(i => i.Properties.Count > 1).GetFilter().Should().Be("[ReleasedDate] IS NULL");

            Entity<BulkUploadStatus>().FindProperty("BulkUploadProgressStatus").Should().BeNull();
            Entity<BulkUploadStatus>().FindProperty("BulkUploadBatchId").GetColumnType().Should().Be("UniqueIdentifier");

            Entity<AllocationLineConfig>().GetForeignKeys().Single().Properties.Select(p => p.Name)
                .Should().Equal("FspCode", "DeliverableCode");
        }
    }
}
