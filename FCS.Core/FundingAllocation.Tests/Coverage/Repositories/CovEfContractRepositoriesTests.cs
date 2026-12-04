namespace FundingAllocation.Tests.Coverage.Repositories
{
    using System;
    using System.Linq;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.DataStore.Model;
    using FundingAllocation.Endpoints.ReleaseGroup.Repositories;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using DocGenContractRepository = global::FundingAllocation.Endpoints.DocumentGenerationComplete.Repositories.ContractRepository;
    using SharedContractRepository = global::FundingAllocation.Repositories.ContractRepository;

    [TestClass]
    public class CovEfContractRepositoriesTests
    {
        private CovEfDatabase _db;

        [TestInitialize]
        public void Setup() => _db = new CovEfDatabase();

        private int SeedContractWithAllocations(string number, int version, int subVersion, RelationshipToFundingAllocationEnum relationship,
            params (string fundingId, Guid? crmId)[] allocations)
        {
            var contractId = 0;
            _db.Seed(c =>
            {
                var contract = CovEfData.Contract(number, version, subVersion, relationship);
                c.Contracts.Add(contract);
                c.SaveChanges();
                contractId = contract.Id;
                foreach (var (fundingId, crmId) in allocations)
                {
                    c.FundingAllocations.Add(CovEfData.Fa(fundingId, crmEntityId: crmId, contractId: contract.Id));
                }
            });
            return contractId;
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task DocGen_GetFundingAllocationIdsForContract_ReturnsIdsForCreatedVersionOnly()
        {
            SeedContractWithAllocations("C1", 1, 0, RelationshipToFundingAllocationEnum.Created, ("A-1-1_0", null), ("A-2-1_0", null));
            SeedContractWithAllocations("C1", 1, 1, RelationshipToFundingAllocationEnum.Created, ("A-3-1_0", null));
            SeedContractWithAllocations("C2", 1, 0, RelationshipToFundingAllocationEnum.Queued, ("A-4-1_0", null));
            var repo = new DocGenContractRepository(_db.NewContext());

            (await repo.GetFundingAllocationIdsForContract("C1", 1, 0)).Should().BeEquivalentTo("A-1-1_0", "A-2-1_0");
            (await repo.GetFundingAllocationIdsForContract("C2", 1, 0)).Should().BeEmpty("queued contracts are excluded");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task DocGen_SetContractCreatedInCrmFlag_FlagsMatchingCreatedContractOnly()
        {
            SeedContractWithAllocations("C1", 2, 0, RelationshipToFundingAllocationEnum.Created);
            SeedContractWithAllocations("C1", 2, 0, RelationshipToFundingAllocationEnum.Queued);
            SeedContractWithAllocations("C1", 3, 0, RelationshipToFundingAllocationEnum.Created);

            await new DocGenContractRepository(_db.NewContext()).SetContractCreatedInCrmFlag("C1", 2, 0);

            var stored = _db.Query(c => c.Contracts.ToList());
            stored.Where(c => c.IsCreatedInCrm).Should().ContainSingle()
                .Which.Should().Match<Contract>(c => c.ContractVersionNumber == 2 && c.RelationshipToFundingAllocation == "Created");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Shared_GetFundingAllocationInfosInContractControl_ReturnsAllocationsWithCrmIds()
        {
            var crmId = Guid.NewGuid();
            SeedContractWithAllocations("C1", 1, 0, RelationshipToFundingAllocationEnum.Created, ("A-1-1_0", crmId), ("A-2-1_0", null));
            SeedContractWithAllocations("C1", 2, 0, RelationshipToFundingAllocationEnum.Created, ("A-3-1_0", Guid.NewGuid()));
            SeedContractWithAllocations("C1", 1, 1, RelationshipToFundingAllocationEnum.Queued, ("A-4-1_0", Guid.NewGuid()));

            var result = await new SharedContractRepository(_db.NewContext()).GetFundingAllocationInfosInContractControl("C1", 1);

            result.Should().ContainSingle();
            result.Single().FundingId.Should().Be("A-1-1_0");
            result.Single().CrmEntityId.Should().Be(crmId.ToString());
            result.Single().FundingAllocationName.Should().Be("A-1");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ContractCommand_AddContract_ReturnsGeneratedIdAndPersists()
        {
            // The relationship column relies on a SQL default which the InMemory provider does not apply.
            var db = new CovEfDatabase(applySqlDefaults: false);
            var repo = new ContractCommandRepository(db.NewContext());

            var id1 = await repo.AddContract("C9", 3, 1);
            var id2 = await repo.AddContract("C9", 4, 0);

            id2.Should().NotBe(id1);
            var stored = db.Query(c => c.Contracts.Single(x => x.Id == id1));
            stored.ContractNumber.Should().Be("C9");
            stored.ContractVersionNumber.Should().Be(3);
            stored.ContractSubVersionNumber.Should().Be(1);
        }
    }
}
