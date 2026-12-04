namespace FundingAllocation.Tests.Coverage.Clients
{
    using System;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.Infrastructure;
    using FundingAllocation.Repositories;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Newtonsoft.Json.Linq;

    [TestClass]
    public class CovCrmHttpApiCallerTests
    {
        private CovFakeHttpMessageHandler _handler;
        private HttpClient _client;

        [TestInitialize]
        public void Setup()
        {
            CovHttpTestSupport.SeedCrmAccessToken();
            _handler = new CovFakeHttpMessageHandler();
            _client = new HttpClient(_handler);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void HttpGet_SendsBearerTokenAndParsesJson()
        {
            _handler.Respond(HttpStatusCode.OK, "{\"value\":[{\"id\":\"abc\"}]}");

            var result = CrmHttpApiCaller.HttpGet("https://crm/x", _client, "tok1");

            ((string)result["value"][0]["id"]).Should().Be("abc");
            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Get);
            request.Uri.Should().Be(new Uri("https://crm/x"));
            request.Authorization.Should().Be("bearer tok1");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task HttpGetAsync_SendsBearerTokenAndParsesJson()
        {
            _handler.Respond(HttpStatusCode.OK, "{\"name\":\"n1\"}");

            var result = await CrmHttpApiCaller.HttpGetAsync("https://crm/y", _client, "tok2");

            ((string)result["name"]).Should().Be("n1");
            _handler.Requests.Single().Authorization.Should().Be("bearer tok2");
            _handler.Requests.Single().Uri.Should().Be(new Uri("https://crm/y"));
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task HttpPost_NoContentResponse_PostsJsonWithCachedToken()
        {
            _handler.Respond(HttpStatusCode.NoContent);

            await CrmHttpApiCaller.HttpPost("https://crm/post", _client, CovHttpTestSupport.Configuration(), new { a = 1, b = "two" });

            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Post);
            request.ContentType.Should().Be("application/json");
            request.Authorization.Should().Be("bearer " + CovHttpTestSupport.CrmToken);
            var body = JObject.Parse(request.Body);
            ((int)body["a"]).Should().Be(1);
            ((string)body["b"]).Should().Be("two");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void HttpPost_ErrorResponseWithJson_ThrowsArgumentException()
        {
            _handler.Respond(HttpStatusCode.BadRequest, "{\"error\":{\"message\":\"boom\"}}");

            Func<Task> act = () => CrmHttpApiCaller.HttpPost("https://crm/post", _client, CovHttpTestSupport.Configuration(), new { a = 1 });

            act.Should().Throw<ArgumentException>()
                .Where(e => e.Message.Contains("POST to this url:https://crm/post") && e.Message.Contains("boom"));
        }

        [TestMethod, TestCategory("UnitTest")]
        public void HttpPost_NonNoContentWithEmptyBody_DoesNotThrow()
        {
            _handler.Respond(HttpStatusCode.OK, string.Empty);

            Func<Task> act = () => CrmHttpApiCaller.HttpPost("https://crm/post", _client, CovHttpTestSupport.Configuration(), new { a = 1 });

            act.Should().NotThrow();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task HttpPatch_NoContentResponse_SendsPatch()
        {
            _handler.Respond(HttpStatusCode.NoContent);

            await CrmHttpApiCaller.HttpPatch("https://crm/patch", _client, CovHttpTestSupport.Configuration(), new { x = "y" });

            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Patch);
            ((string)JObject.Parse(request.Body)["x"]).Should().Be("y");
            request.Authorization.Should().Be("bearer " + CovHttpTestSupport.CrmToken);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void HttpPatch_ErrorResponseWithJson_ThrowsArgumentException()
        {
            _handler.Respond(HttpStatusCode.InternalServerError, "{\"error\":\"bad patch\"}");

            Func<Task> act = () => CrmHttpApiCaller.HttpPatch("https://crm/patch", _client, CovHttpTestSupport.Configuration(), new { x = "y" });

            act.Should().Throw<ArgumentException>()
                .Where(e => e.Message.Contains("PATCH to this url:https://crm/patch") && e.Message.Contains("bad patch"));
        }

        [TestMethod, TestCategory("UnitTest")]
        public void HttpPatch_NonNoContentWithEmptyBody_DoesNotThrow()
        {
            _handler.Respond(HttpStatusCode.OK, string.Empty);

            Func<Task> act = () => CrmHttpApiCaller.HttpPatch("https://crm/patch", _client, CovHttpTestSupport.Configuration(), new { x = "y" });

            act.Should().NotThrow();
        }
    }

    [TestClass]
    public class CovCrmPolicyConfigRepositoryTests
    {
        private const string RestApiUrl = "https://crm.cov.test/api/data/v9.1/";
        private CovFakeHttpMessageHandler _handler;
        private HttpClient _client;
        private CrmPolicyConfigRepository _sut;

        [TestInitialize]
        public void Setup()
        {
            _handler = new CovFakeHttpMessageHandler();
            _client = new HttpClient(_handler);
            _sut = new CrmPolicyConfigRepository();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetFundingTypeEntityReference_QueriesByCodeAndReturnsUpperCaseId()
        {
            _handler.Respond(HttpStatusCode.OK, "{\"value\":[{\"sfa_fundingtypeid\":\"aa-bb\"}]}");

            var result = _sut.GetFundingTypeEntityReference(RestApiUrl, _client, "tok", "16-19");

            result.Should().Be("AA-BB");
            var request = _handler.Requests.Single();
            request.Uri.ToString().Should().StartWith(RestApiUrl + "sfa_fundingtypes?$select=sfa_fundingtypeid&$top=1&$filter=sfa_fundingtypecode eq '16-19'");
            request.Authorization.Should().Be("bearer tok");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetPeriodEntityReference_QueriesByPeriodNameAndReturnsUpperCaseId()
        {
            _handler.Respond(HttpStatusCode.OK, "{\"value\":[{\"sfa_periodid\":\"cc-dd\"}]}");

            var result = _sut.GetPeriodEntityReference(RestApiUrl, _client, "tok", "2122");

            result.Should().Be("CC-DD");
            Uri.UnescapeDataString(_handler.Requests.Single().Uri.ToString())
                .Should().Contain("sfa_periods?$select=sfa_periodid&$top=1&$filter=sfa_periodname eq '2122'");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetContractTypeId_QueriesByNameAndReturnsUpperCaseId()
        {
            _handler.Respond(HttpStatusCode.OK, "{\"value\":[{\"sfa_contracttypeid\":\"ee-ff\"}]}");

            var result = _sut.GetContractTypeId(RestApiUrl, _client, "tok", "CT1");

            result.Should().Be("EE-FF");
            Uri.UnescapeDataString(_handler.Requests.Single().Uri.ToString())
                .Should().Contain("sfa_contracttypes?$select=sfa_contracttypeid&$top=1&$filter=sfa_name eq 'CT1'");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetFspGroupId_QueriesByNameAndReturnsUpperCaseId()
        {
            _handler.Respond(HttpStatusCode.OK, "{\"value\":[{\"sfa_fspgroupid\":\"ab-cd\"}]}");

            var result = _sut.GetFspGroupId(RestApiUrl, _client, "tok", "FSP1");

            result.Should().Be("AB-CD");
            Uri.UnescapeDataString(_handler.Requests.Single().Uri.ToString())
                .Should().Contain("sfa_fspgroups?$select=sfa_fspgroupid&$top=1&$filter=sfa_name eq 'FSP1'");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetOptionSets_ParsesOptionValuesAndLabels()
        {
            const string json = "{\"@odata.context\":\"ctx\",\"value\":[{\"LogicalName\":\"sfa_status\",\"OptionSet\":{\"Options\":[" +
                                "{\"Value\":100,\"Label\":{\"UserLocalizedLabel\":{\"Label\":\"Active\"}}}," +
                                "{\"Value\":200,\"Label\":{\"UserLocalizedLabel\":{\"Label\":\"Inactive\"}}}]}}]}";
            _handler.Respond(HttpStatusCode.OK, json);

            var result = _sut.GetOptionSets(RestApiUrl, _client, "tok", "sfa_status");

            result.Select(o => o.OptionSetNumber).Should().Equal(100, 200);
            result.Select(o => o.OptionValueLabel).Should().Equal("Active", "Inactive");
            Uri.UnescapeDataString(_handler.Requests.Single().Uri.ToString())
                .Should().Contain("EntityDefinitions(LogicalName='sfa_fundingallocation')").And.Contain("LogicalName eq 'sfa_status'");
        }
    }

    [TestClass]
    public class CovCrmProviderRepositoryTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public async Task GetProviderEntityReference_QueriesAccountsByUkprnAndReturnsUpperCaseId()
        {
            CovHttpTestSupport.SeedCrmAccessToken();
            var handler = new CovFakeHttpMessageHandler().Respond(HttpStatusCode.OK, "{\"value\":[{\"accountid\":\"acc-1a\"}]}");
            var sut = new CrmProviderRepository(CovHttpTestSupport.Configuration());
            CovHttpTestSupport.SetPrivateField(sut, "_httpClient", new HttpClient(handler));

            var result = await sut.GetProviderEntityReference("10001234");

            result.Should().Be("ACC-1A");
            var request = handler.Requests.Single();
            Uri.UnescapeDataString(request.Uri.ToString()).Should()
                .Be("https://crm.cov.test/api/data/v9.1/accounts?$select=accountid&$top=1&$filter=sfa_ukprn eq '10001234'");
            request.Authorization.Should().Be("bearer " + CovHttpTestSupport.CrmToken);
        }
    }
}
