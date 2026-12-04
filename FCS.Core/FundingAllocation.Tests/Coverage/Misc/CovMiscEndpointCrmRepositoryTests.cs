namespace FundingAllocation.Tests.Coverage.Misc
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.Tests.Coverage.Clients;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Newtonsoft.Json.Linq;
    using SFA.FCT.CrossDomain.Integration.Entities.Xrm.OptionSets;
    using AwaitingReleaseRepository = global::FundingAllocation.Endpoints.ReleaseGroup.Repositories.CrmReleaseGroupRepository;
    using CrmUpdateFundingAllocationRepository = global::FundingAllocation.Endpoints.UpdateFundingAllocation.CrmUpdateFundingAllocationRepository;
    using ReleasedRepository = global::FundingAllocation.Endpoints.ReleaseGroupSetToReleased.Repositories.CrmReleaseGroupRepository;

    [TestClass]
    public class CovMiscEndpointCrmRepositoryTests
    {
        private const string ApiUrl = CovHttpTestSupport.CrmResourceId + "/api/data/v9.1";
        private CovFakeHttpMessageHandler _handler;

        [TestInitialize]
        public void Setup()
        {
            CovHttpTestSupport.SeedCrmAccessToken();
            _handler = new CovFakeHttpMessageHandler();
        }

        private T WithFakeClient<T>(T repository, string fieldName)
        {
            CovHttpTestSupport.SetPrivateField(repository, fieldName, new HttpClient(_handler));
            return repository;
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ReleaseGroupRepository_SetToAwaitingRelease_PatchesReleaseStatus()
        {
            _handler.Respond(HttpStatusCode.NoContent);
            var sut = WithFakeClient(new AwaitingReleaseRepository(CovHttpTestSupport.Configuration()), "HttpClient");

            await sut.SetToAwaitingRelease("rg-123");

            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Patch);
            request.Uri.ToString().Should().Be(ApiUrl + "/sfa_releasegroups(rg-123)");
            request.Authorization.Should().Be("bearer " + CovHttpTestSupport.CrmToken);
            ((int)JObject.Parse(request.Body)["sfa_releasestatus"]).Should().Be((int)sfa_ReleaseGroupStatus.AwaitingRelease);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ReleaseGroupSetToReleasedRepository_SetToReleased_PatchesReleasedStatus()
        {
            _handler.Respond(HttpStatusCode.NoContent);
            var sut = WithFakeClient(new ReleasedRepository(CovHttpTestSupport.Configuration()), "HttpClient");

            await sut.SetToReleased("rg-456");

            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Patch);
            request.Uri.ToString().Should().Be(ApiUrl + "/sfa_releasegroups(rg-456)");
            ((int)JObject.Parse(request.Body)["sfa_releasestatus"]).Should().Be((int)sfa_ReleaseGroupStatus.Released);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void ReleaseGroupSetToReleasedRepository_ErrorResponse_ThrowsArgumentException()
        {
            _handler.Respond(HttpStatusCode.BadRequest, "{\"error\":{\"message\":\"bad\"}}");
            var sut = WithFakeClient(new ReleasedRepository(CovHttpTestSupport.Configuration()), "HttpClient");

            Func<Task> act = () => sut.SetToReleased("rg-789");

            act.Should().Throw<ArgumentException>().WithMessage("*sfa_releasegroups(rg-789)*");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task CrmUpdateFundingAllocationRepository_ReturnToScheduling_ClearsContractLinksAndSetsResponse()
        {
            _handler.Respond(HttpStatusCode.NoContent);
            var sut = WithFakeClient(new CrmUpdateFundingAllocationRepository(CovHttpTestSupport.Configuration()), "_httpClient");

            await sut.ReturnToScheduling("fa-1", sfa_FundingAllocationServiceResponse.ContractWithdrawn);

            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Patch);
            request.Uri.ToString().Should().Be(ApiUrl + "/sfa_fundingallocations(fa-1)");
            var body = JObject.Parse(request.Body);
            body["sfa_contract"].Type.Should().Be(JTokenType.Null);
            body["sfa_contractversion"].Type.Should().Be(JTokenType.Null);
            body["sfa_releasegroup@odata.bind"].Type.Should().Be(JTokenType.Null);
            ((int)body["sfa_serviceresponse"]).Should().Be((int)sfa_FundingAllocationServiceResponse.ContractWithdrawn);
        }
    }
}
