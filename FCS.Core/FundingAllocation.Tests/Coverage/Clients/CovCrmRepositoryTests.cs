namespace FundingAllocation.Tests.Coverage.Clients
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.Endpoints.CreateFundingAllocationInCrm;
    using FundingAllocation.Repositories;
    using Microsoft.Extensions.Configuration;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using Newtonsoft.Json.Linq;
    using SFA.FCT.CrossDomain.Integration.Entities.Xrm.OptionSets;
    using SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Dtos;
    using ApprovedCommandRepository = global::FundingAllocation.Endpoints.ContractApproved.Repositories.CrmFundingAllocationCommandRepository;
    using DocGenCommandRepository = global::FundingAllocation.Endpoints.DocumentGenerationComplete.Repositories.CrmFundingAllocationCommandRepository;

    [TestClass]
    public class CovCrmFundingAllocationRepositoryTests
    {
        private const string RestApiUrl = "https://crm.cov.test/api/data/v9.1/";
        private CovFakeHttpMessageHandler _handler;
        private HttpClient _client;
        private Mock<ICrmPolicyConfigRepository> _policyRepo;
        private Mock<ICrmProviderRepository> _providerRepo;
        private CrmFundingAllocationRepository _sut;

        [TestInitialize]
        public void Setup()
        {
            CovHttpTestSupport.SeedCrmAccessToken();
            _handler = new CovFakeHttpMessageHandler();
            _client = new HttpClient(_handler);
            _policyRepo = new Mock<ICrmPolicyConfigRepository>();
            _providerRepo = new Mock<ICrmProviderRepository>();
            _sut = new CrmFundingAllocationRepository(CovHttpTestSupport.Configuration(), _policyRepo.Object, _providerRepo.Object);
            CovHttpTestSupport.SetPrivateField(_sut, "_httpClient", _client);
        }

        private static FundingAllocationDto Dto(string fundingType = "FT", string period = "P1", string contractType = "CT", string fspGroup = "FSP") =>
            new FundingAllocationDto
            {
                FundingId = "FUND-1",
                FundingVersion = "1_0",
                FundingType = fundingType,
                Period = period,
                ContractType = contractType,
                AllocationFundingStream = "1619",
                FSPGroup = fspGroup,
                UKPRN = "10001234",
                Value = 123.45m
            };

        [TestMethod, TestCategory("UnitTest")]
        public async Task AddFundingAllocation_PostsAllocationAndReturnsEntityIdFromHeader()
        {
            var entityId = Guid.NewGuid();
            _handler.Respond(_ =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.NoContent);
                response.Headers.Add("OData-EntityId", $"{RestApiUrl}sfa_fundingallocations({entityId.ToString().ToLower()})");
                return response;
            });
            var fks = new CrmFundingAllocationFks("ft-id", "p-id", "prov-id", "ct-id", "fsp-id") { ReleaseGroupId = "rg-id" };

            var result = await _sut.AddFundingAllocation(Dto(), fks);

            result.Should().Be(entityId);
            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Post);
            request.Uri.ToString().Should().Be(RestApiUrl + "sfa_fundingallocations");
            request.Authorization.Should().Be("bearer " + CovHttpTestSupport.CrmToken);
            var body = JObject.Parse(request.Body);
            ((string)body["sfa_name"]).Should().Be("FUND-1");
            ((string)body["sfa_fundingversion"]).Should().Be("1_0");
            ((string)body["sfa_allocationfundingstream"]).Should().Be("1619");
            ((string)body["sfa_ukprn"]).Should().Be("10001234");
            ((decimal)body["sfa_value"]).Should().Be(123.45m);
            ((string)body["sfa_fundingtype@odata.bind"]).Should().Be("/sfa_fundingtypes(ft-id)");
            ((string)body["sfa_period@odata.bind"]).Should().Be("/sfa_periods(p-id)");
            ((string)body["sfa_provider@odata.bind"]).Should().Be("/accounts(prov-id)");
            ((string)body["sfa_fspgroupid@odata.bind"]).Should().Be("/sfa_fspgroups(fsp-id)");
            ((string)body["sfa_contracttypeid@odata.bind"]).Should().Be("/sfa_contracttypes(ct-id)");
            ((string)body["sfa_releasegroup@odata.bind"]).Should().Be("/sfa_releasegroups(rg-id)");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void AddFundingAllocation_ErrorStatus_ThrowsInvalidOperationWithErrorBody()
        {
            _handler.Respond(HttpStatusCode.BadRequest, "crm says no");

            Func<Task> act = () => _sut.AddFundingAllocation(Dto(), new CrmFundingAllocationFks("a", "b", "c", "d", "e"));

            act.Should().Throw<InvalidOperationException>()
                .Where(e => e.Message.Contains("statusCode:BadRequest") && e.Message.Contains("crm says no"));
        }

        [TestMethod, TestCategory("UnitTest")]
        public void AddFundingAllocation_NoContentWithoutEntityIdHeader_Throws()
        {
            _handler.Respond(HttpStatusCode.NoContent);

            Func<Task> act = () => _sut.AddFundingAllocation(Dto(), new CrmFundingAllocationFks("a", "b", "c", "d", "e"));

            act.Should().Throw<InvalidOperationException>().Where(e => e.Message.Contains("statusCode:NoContent"));
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetForeignKeys_ResolvesAllReferencesAndCachesPolicyLookups()
        {
            _policyRepo.Setup(r => r.GetFundingTypeEntityReference(RestApiUrl, _client, CovHttpTestSupport.CrmToken, "FT")).Returns("FT-ID");
            _policyRepo.Setup(r => r.GetPeriodEntityReference(RestApiUrl, _client, CovHttpTestSupport.CrmToken, "P1")).Returns("P-ID");
            _policyRepo.Setup(r => r.GetContractTypeId(RestApiUrl, _client, CovHttpTestSupport.CrmToken, "CT")).Returns("CT-ID");
            _policyRepo.Setup(r => r.GetFspGroupId(RestApiUrl, _client, CovHttpTestSupport.CrmToken, "FSP")).Returns("FSP-ID");
            _providerRepo.Setup(r => r.GetProviderEntityReference("10001234")).ReturnsAsync("PROV-ID");

            var first = await _sut.GetForeignKeys(Dto());
            var second = await _sut.GetForeignKeys(Dto());

            foreach (var fks in new[] { first, second })
            {
                fks.FundingTypeId.Should().Be("FT-ID");
                fks.PeriodId.Should().Be("P-ID");
                fks.ProviderId.Should().Be("PROV-ID");
                fks.ContractTypeId.Should().Be("CT-ID");
                fks.FspGroupId.Should().Be("FSP-ID");
                fks.ReleaseGroupId.Should().BeNull();
            }

            _policyRepo.Verify(r => r.GetFundingTypeEntityReference(It.IsAny<string>(), It.IsAny<HttpClient>(), It.IsAny<string>(), It.IsAny<string>()), Times.Once);
            _policyRepo.Verify(r => r.GetPeriodEntityReference(It.IsAny<string>(), It.IsAny<HttpClient>(), It.IsAny<string>(), It.IsAny<string>()), Times.Once);
            _policyRepo.Verify(r => r.GetContractTypeId(It.IsAny<string>(), It.IsAny<HttpClient>(), It.IsAny<string>(), It.IsAny<string>()), Times.Once);
            _policyRepo.Verify(r => r.GetFspGroupId(It.IsAny<string>(), It.IsAny<HttpClient>(), It.IsAny<string>(), It.IsAny<string>()), Times.Once);
            _providerRepo.Verify(r => r.GetProviderEntityReference("10001234"), Times.Exactly(2));
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Update_WithReleaseGroup_PatchesBindAndServiceResponse()
        {
            _handler.Respond(HttpStatusCode.NoContent);

            await _sut.Update("fa-1", "rg-1", sfa_FundingAllocationServiceResponse.Released);

            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Patch);
            request.Uri.ToString().Should().Be(RestApiUrl + "/sfa_fundingallocations(fa-1)");
            var body = JObject.Parse(request.Body);
            ((string)body["sfa_releasegroup@odata.bind"]).Should().Be("/sfa_releasegroups(rg-1)");
            ((int)body["sfa_serviceresponse"]).Should().Be((int)sfa_FundingAllocationServiceResponse.Released);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Update_WithoutReleaseGroup_PatchesNullBind()
        {
            _handler.Respond(HttpStatusCode.NoContent);

            await _sut.Update("fa-2", null, sfa_FundingAllocationServiceResponse.Hold);

            var body = JObject.Parse(_handler.Requests.Single().Body);
            body["sfa_releasegroup@odata.bind"].Type.Should().Be(JTokenType.Null);
            ((int)body["sfa_serviceresponse"]).Should().Be((int)sfa_FundingAllocationServiceResponse.Hold);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetToQueued_PatchesQueuedFields()
        {
            _handler.Respond(HttpStatusCode.NoContent);
            var queuedOn = new DateTime(2021, 5, 6, 7, 8, 9, DateTimeKind.Utc);

            await _sut.SetToQueued("fa-3", "CON-1", queuedOn);

            var request = _handler.Requests.Single();
            request.Uri.ToString().Should().Be(RestApiUrl + "/sfa_fundingallocations(fa-3)");
            var body = JObject.Parse(request.Body);
            ((DateTime)body["sfa_queuedon"]).Should().Be(queuedOn);
            ((string)body["sfa_queuedduetocontract"]).Should().Be("CON-1");
            ((int)body["sfa_serviceresponse"]).Should().Be((int)sfa_FundingAllocationServiceResponse.ReleaseQueued);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ClearQueued_PatchesNullQueuedFields()
        {
            _handler.Respond(HttpStatusCode.NoContent);

            await _sut.ClearQueued("fa-4");

            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Patch);
            request.Uri.ToString().Should().Be(RestApiUrl + "/sfa_fundingallocations(fa-4)");
            var body = JObject.Parse(request.Body);
            body["sfa_queuedon"].Type.Should().Be(JTokenType.Null);
            body["sfa_queuedduetocontract"].Type.Should().Be(JTokenType.Null);
        }
    }

    [TestClass]
    public class CovCrmContractRepositoryTests
    {
        private const string RestApiUrl = "https://crm.cov.test/api/data/v9.1/";
        private CovFakeHttpMessageHandler _handler;
        private CrmContractRepository _sut;
        private List<HttpClient> _createdClients;

        [TestInitialize]
        public void Setup()
        {
            CovHttpTestSupport.SeedCrmAccessToken();
            _handler = new CovFakeHttpMessageHandler();
            _createdClients = new List<HttpClient>();
            var factory = new Mock<IHttpClientFactory>();
            factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() =>
            {
                var client = new HttpClient(_handler, disposeHandler: false);
                _createdClients.Add(client);
                return client;
            });
            _sut = new CrmContractRepository(CovHttpTestSupport.Configuration(), factory.Object);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetContractStatusInfosForUkprn_BuildsFetchXmlQueryAndMapsRows()
        {
            var json = new JObject(new JProperty("value", new JArray(
                new JObject(
                    new JProperty("sfa_number", "CON-1"),
                    new JProperty("sfa_contractstatus", (int)sfa_contractstatus.Approved),
                    new JProperty("s.sfa_name", "Published"),
                    new JProperty("sfa_latestversion", true),
                    new JProperty("sfa_version", 3),
                    new JProperty("sfa_subversion", 1),
                    new JProperty("createdon", "2021-03-04T10:11:12Z"),
                    new JProperty("sfa_contractid", "entity-1"),
                    new JProperty("master.sfa_number", "MASTER-1"),
                    new JProperty("p.sfa_periodname", "2122"),
                    new JProperty("ft.sfa_fundingtypecode", "16-19"),
                    new JProperty("sfa_lastapprovedversion", true),
                    new JProperty("sfa_amendmenttype", (long)sfa_amendmenttype.Variation)),
                new JObject(
                    new JProperty("sfa_number", "CON-2"),
                    new JProperty("sfa_contractstatus", (int)sfa_contractstatus.Draft),
                    new JProperty("s.sfa_name", "Draft"),
                    new JProperty("sfa_version", 4),
                    new JProperty("sfa_subversion", 0),
                    new JProperty("createdon", "2021-03-05T00:00:00Z"),
                    new JProperty("sfa_contractid", "entity-2"),
                    new JProperty("master.sfa_number", "MASTER-1"),
                    new JProperty("p.sfa_periodname", "2122"),
                    new JProperty("ft.sfa_fundingtypecode", "16-19"),
                    new JProperty("sfa_lastapprovedversion", false)))));
            _handler.Respond(HttpStatusCode.OK, json.ToString());

            var result = (await _sut.GetContractStatusInfosForUkprn(10001234, "16-19")).ToList();

            result.Should().HaveCount(2);
            var first = result[0];
            first.Number.Should().Be("CON-1");
            first.Status.Should().Be("Approved");
            first.IsApproved.Should().BeTrue();
            first.SubStatus.Should().Be("Published");
            first.LatestVersion.Should().BeTrue();
            first.Version.Should().Be(3);
            first.SubVersion.Should().Be(1);
            first.CreatedDate.Date.Should().Be(new DateTime(2021, 3, 4));
            first.CrmEntityId.Should().Be("entity-1");
            first.MasterContractNumber.Should().Be("MASTER-1");
            first.FundingPeriod.Should().Be("2122");
            first.FundingType.Should().Be("16-19");
            first.LastApprovedVersion.Should().BeTrue();
            first.AmendmentType.Should().Be("Variation");

            var second = result[1];
            second.IsDraft.Should().BeTrue();
            second.LatestVersion.Should().BeFalse();
            second.AmendmentType.Should().BeEmpty();
            second.LastApprovedVersion.Should().BeFalse();

            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Get);
            request.Authorization.Should().Be("bearer " + CovHttpTestSupport.CrmToken);
            request.Uri.ToString().Should().StartWith(RestApiUrl + "sfa_contracts?fetchXml=");
            var fetchXml = Uri.UnescapeDataString(request.Uri.Query).Replace('+', ' ');
            fetchXml.Should().Contain("<condition attribute='sfa_ukprn' operator='eq' value='10001234' />");
            fetchXml.Should().Contain("<condition attribute='sfa_fundingtypecode' operator='eq' value='16-19' />");
            fetchXml.Should().Contain($"<condition attribute='sfa_hierarchytype' operator='eq' value='{(int)sfa_contracthierarchytype.Contract}' />");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetContractStatusInfosForUkprn_NoRows_ReturnsEmpty()
        {
            _handler.Respond(HttpStatusCode.OK, "{\"value\":[]}");

            var result = await _sut.GetContractStatusInfosForUkprn(1, "X");

            result.Should().BeEmpty();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetAllocationInfosForContractEntityId_SendsPreferHeaderAndMapsFormattedValues()
        {
            const string json = "{\"value\":[{\"_sfa_fundingstreamid_value@OData.Community.Display.V1.FormattedValue\":\"1619\"," +
                                "\"sfa_deliveryorganisationukprn\":\"10001234\",\"sfa_contractallocationnumber\":\"ALLOC-1\"}," +
                                "{\"_sfa_fundingstreamid_value@OData.Community.Display.V1.FormattedValue\":\"AEB\"," +
                                "\"sfa_deliveryorganisationukprn\":\"10005678\",\"sfa_contractallocationnumber\":\"ALLOC-2\"}]}";
            _handler.Respond(HttpStatusCode.OK, json);

            var result = (await _sut.GetAllocationInfosForContractEntityId("entity-9")).ToList();

            result.Select(r => r.FundingStreamCode).Should().Equal("1619", "AEB");
            result.Select(r => r.DeliveryOrgUkprn).Should().Equal("10001234", "10005678");
            result.Select(r => r.AllocationNumber).Should().Equal("ALLOC-1", "ALLOC-2");

            var request = _handler.Requests.Single();
            request.Headers["Prefer"].Should().Contain("odata.include-annotations");
            Uri.UnescapeDataString(request.Uri.ToString()).Should().Be(
                RestApiUrl + "sfa_contractallocations?$select=sfa_contractallocationnumber,sfa_deliveryorganisationukprn,_sfa_fundingstreamid_value&$filter=_sfa_contractid_value eq 'entity-9'");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetAllocationInfosForContractEntityId_NoRows_ReturnsEmpty()
        {
            _handler.Respond(HttpStatusCode.OK, "{\"value\":[]}");

            var result = await _sut.GetAllocationInfosForContractEntityId("entity-0");

            result.Should().BeEmpty();
        }
    }

    [TestClass]
    public class CovCrmReleaseGroupRepositoryTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task CreateReleaseGroup_PostsReleaseGroupWithBindings()
        {
            CovHttpTestSupport.SeedCrmAccessToken();
            var handler = new CovFakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);
            CovHttpTestSupport.RedirectHttpClient(
                CovHttpTestSupport.GetStaticHttpClient(typeof(CrmReleaseGroupRepository), "HttpClient"), handler);
            var sut = new CrmReleaseGroupRepository(CovHttpTestSupport.Configuration());

            await sut.CreateReleaseGroup("RG-NAME", "ft", "fp", "fsp", "ct", "rg-entity");

            var request = handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Post);
            request.Uri.ToString().Should().Be("https://crm.cov.test/api/data/v9.1/sfa_releasegroups");
            request.Authorization.Should().Be("bearer " + CovHttpTestSupport.CrmToken);
            var body = JObject.Parse(request.Body);
            ((string)body["sfa_name"]).Should().Be("RG-NAME");
            ((string)body["sfa_releasegroupid"]).Should().Be("rg-entity");
            ((string)body["sfa_fundingtype@odata.bind"]).Should().Be("/sfa_fundingtypes(ft)");
            ((string)body["sfa_fundingperiod@odata.bind"]).Should().Be("/sfa_periods(fp)");
            ((string)body["sfa_fspgroup@odata.bind"]).Should().Be("/sfa_fspgroups(fsp)");
            ((string)body["sfa_contracttype@odata.bind"]).Should().Be("/sfa_contracttypes(ct)");
        }
    }

    [TestClass]
    public class CovDocumentGenerationCrmFundingAllocationCommandRepositoryTests
    {
        private CovFakeHttpMessageHandler _handler;
        private DocGenCommandRepository _sut;

        [TestInitialize]
        public void Setup()
        {
            CovHttpTestSupport.SeedCrmAccessToken();
            _handler = new CovFakeHttpMessageHandler();
            _sut = new DocGenCommandRepository(CovHttpTestSupport.Configuration());
            CovHttpTestSupport.SetPrivateField(_sut, "_httpClient", new HttpClient(_handler));
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task UpdateFundingAllocation_LooksUpEntityThenPatchesContractDetails()
        {
            _handler.Respond(HttpStatusCode.OK, "{\"value\":[{\"sfa_fundingallocationid\":\"fa-guid-a\"}]}")
                    .Respond(HttpStatusCode.NoContent);

            await _sut.UpdateFundingAllocation("FUND-1", "CON-9", 5, sfa_FundingAllocationServiceResponse.Released);

            _handler.Requests.Should().HaveCount(2);
            var get = _handler.Requests[0];
            get.Method.Should().Be(HttpMethod.Get);
            Uri.UnescapeDataString(get.Uri.ToString()).Should().Be(
                "https://crm.cov.test/api/data/v9.1/sfa_fundingallocations?$select=sfa_fundingallocationid&$top=1&$filter=sfa_name eq 'FUND-1'");
            get.Authorization.Should().Be("bearer " + CovHttpTestSupport.CrmToken);

            var patch = _handler.Requests[1];
            patch.Method.Should().Be(HttpMethod.Patch);
            patch.Uri.ToString().Should().Be("https://crm.cov.test/api/data/v9.1/sfa_fundingallocations(FA-GUID-A)");
            var body = JObject.Parse(patch.Body);
            ((int)body["sfa_contractversion"]).Should().Be(5);
            ((string)body["sfa_contract"]).Should().Be("CON-9");
            ((int)body["sfa_serviceresponse"]).Should().Be((int)sfa_FundingAllocationServiceResponse.Released);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void UpdateFundingAllocation_PatchFails_Throws()
        {
            _handler.Respond(HttpStatusCode.OK, "{\"value\":[{\"sfa_fundingallocationid\":\"x\"}]}")
                    .Respond(HttpStatusCode.BadRequest, "{}");

            Func<Task> act = () => _sut.UpdateFundingAllocation("FUND-1", "CON-9", 5, sfa_FundingAllocationServiceResponse.Released);

            act.Should().Throw<HttpRequestException>();
        }
    }

    [TestClass]
    public class CovContractApprovedCrmFundingAllocationCommandRepositoryTests
    {
        private CovFakeHttpMessageHandler _handler;
        private ApprovedCommandRepository _sut;

        [TestInitialize]
        public void Setup()
        {
            CovHttpTestSupport.SeedCrmAccessToken();
            _handler = new CovFakeHttpMessageHandler();
            _sut = new ApprovedCommandRepository(CovHttpTestSupport.Configuration());
            CovHttpTestSupport.SetPrivateField(_sut, "_httpClient", new HttpClient(_handler));
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SetStatusToContractApproved_PatchesServiceResponse()
        {
            var id = Guid.NewGuid();
            _handler.Respond(HttpStatusCode.NoContent);

            await _sut.SetStatusToContractApproved(id);

            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Patch);
            request.Uri.ToString().Should().Be($"https://crm.cov.test/api/data/v9.1/sfa_fundingallocations({id})");
            request.Authorization.Should().Be("bearer " + CovHttpTestSupport.CrmToken);
            ((int)JObject.Parse(request.Body)["sfa_serviceresponse"]).Should().Be((int)sfa_FundingAllocationServiceResponse.ContractApproved);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void SetStatusToContractApproved_ErrorStatus_Throws()
        {
            _handler.Respond(HttpStatusCode.Unauthorized);

            Func<Task> act = () => _sut.SetStatusToContractApproved(Guid.NewGuid());

            act.Should().Throw<HttpRequestException>();
        }
    }
}
