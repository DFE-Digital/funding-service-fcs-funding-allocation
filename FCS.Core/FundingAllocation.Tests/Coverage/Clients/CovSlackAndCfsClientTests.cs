namespace FundingAllocation.Tests.Coverage.Clients
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.Services;
    using FundingAllocation.Slack;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using Newtonsoft.Json.Linq;
    using NServiceBus.Faults;
    using SFA.FCT.Framework.Logging.Interfaces;

    [TestClass]
    public class CovSlackMessageSenderTests
    {
        private const string GeneralUrl = "https://hooks.cov.test/general";
        private const string CfsReadUrl = "https://hooks.cov.test/cfsread";
        private CovFakeHttpMessageHandler _handler;
        private Mock<ILogger> _logger;

        [TestInitialize]
        public void Setup()
        {
            _handler = new CovFakeHttpMessageHandler();
            _logger = new Mock<ILogger>();
            CovHttpTestSupport.RedirectHttpClient(
                CovHttpTestSupport.GetStaticHttpClient(typeof(SlackMessageSender), "HttpClient"), _handler);
        }

        private static SlackMessageSender CreateSut(string environment) =>
            new SlackMessageSender(CovHttpTestSupport.Configuration(new Dictionary<string, string>
            {
                { "ErrorWebhook:Url:General", GeneralUrl },
                { "ErrorWebhook:Url:Cfs_Read", CfsReadUrl },
                { "StorageTableSuffix", environment }
            }));

        [TestMethod, TestCategory("UnitTest")]
        public async Task SendMessage_Text_PostsJsonToGeneralWebhook()
        {
            _handler.Respond(HttpStatusCode.OK);

            await CreateSut("Dev").SendMessage("hello", _logger.Object, SlackChannel.General);

            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Post);
            request.Uri.ToString().Should().Be(GeneralUrl);
            request.ContentType.Should().Be("application/json");
            request.Headers["Accept"].Should().Contain("application/json");
            var body = JObject.Parse(request.Body);
            ((string)body["text"]).Should().Be("FCS.Core hello");
            ((bool)body["as_user"]).Should().BeTrue();
            _logger.Verify(l => l.LogError(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<object[]>()), Times.Never);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SendMessage_CfsReadChannel_PostsToCfsReadWebhook()
        {
            _handler.Respond(HttpStatusCode.OK);

            await CreateSut("Dev").SendMessage("read done", _logger.Object, SlackChannel.CfsRead);

            _handler.Requests.Single().Uri.ToString().Should().Be(CfsReadUrl);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SendMessage_FailedMessage_IncludesEnvironmentAndRelevantHeadersOnly()
        {
            _handler.Respond(HttpStatusCode.OK);
            var headers = new Dictionary<string, string>
            {
                { "NServiceBus.ProcessingEndpoint", "proc-ep" },
                { "NServiceBus.ExceptionInfo.Message", "it broke" },
                { "NServiceBus.Other", "ignored" }
            };
            var failed = new FailedMessage("id", headers, new byte[0], new Exception("x"), "error");

            await CreateSut("Test1").SendMessage(failed, _logger.Object, SlackChannel.General);

            var text = (string)JObject.Parse(_handler.Requests.Single().Body)["text"];
            text.Should().StartWith("FCS.Core (Test1) ");
            text.Should().Contain("NServiceBus.ProcessingEndpoint : proc-ep");
            text.Should().Contain("NServiceBus.ExceptionInfo.Message : it broke");
            text.Should().NotContain("ignored");
            text.Should().NotContain("NServiceBus.FailedQ");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SendMessage_FailedMessageWithNoEnvironment_UsesLive()
        {
            _handler.Respond(HttpStatusCode.OK);
            var failed = new FailedMessage("id", new Dictionary<string, string>(), new byte[0], new Exception("x"), "error");

            await CreateSut(string.Empty).SendMessage(failed, _logger.Object, SlackChannel.General);

            ((string)JObject.Parse(_handler.Requests.Single().Body)["text"]).Should().StartWith("FCS.Core (Live)");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SendMessage_UnsupportedChannel_LogsErrorWithoutSending()
        {
            await CreateSut("Dev").SendMessage("hello", _logger.Object, (SlackChannel)99);

            _handler.Requests.Should().BeEmpty();
            _logger.Verify(l => l.LogError(1, It.Is<string>(s => s.Contains("We don't support this slackChannel: 99")), It.IsAny<object[]>()), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task SendMessage_HttpFailure_IsSwallowedAndLogged()
        {
            _handler.Throw(new HttpRequestException("network down"));

            await CreateSut("Dev").SendMessage("hello", _logger.Object, SlackChannel.General);

            _logger.Verify(l => l.LogError(1, It.Is<string>(s => s.Contains("Error sending message to slack: network down")), It.IsAny<object[]>()), Times.Once);
        }
    }

    [TestClass]
    public class CovFundingNotificationApiTests
    {
        private const string RootUrl = "https://cfs.cov.test";
        private CovFakeHttpMessageHandler _handler;
        private FundingNotificationApi _sut;

        [TestInitialize]
        public void Setup()
        {
            CovHttpTestSupport.SeedCfsAccessToken();
            _handler = new CovFakeHttpMessageHandler();
            CovHttpTestSupport.RedirectHttpClient(
                CovHttpTestSupport.GetStaticHttpClient(typeof(FundingNotificationApi), "HttpClient"), _handler);
            _sut = new FundingNotificationApi(CovHttpTestSupport.Configuration(new Dictionary<string, string> { { "Cfs:RootUrl", RootUrl } }));
        }

        private static JObject AtomEntry(string fundingId, decimal value, params string[] providerFundingIds) =>
            new JObject(new JProperty("content", new JObject(new JProperty("funding", new JObject(
                new JProperty("id", fundingId),
                new JProperty("fundingVersion", "1_0"),
                new JProperty("fundingPeriod", new JObject(new JProperty("id", "AS-2122"))),
                new JProperty("fundingStream", new JObject(new JProperty("code", "1619"))),
                new JProperty("organisationGroup", new JObject(new JProperty("groupTypeIdentifier", new JObject(new JProperty("value", "10001234"))))),
                new JProperty("fundingValue", new JObject(new JProperty("totalValue", value))),
                new JProperty("providerFundings", new JArray(providerFundingIds)))))));

        private static string Page(string prevLink, params JObject[] entries)
        {
            var links = new JArray(new JObject(new JProperty("href", RootUrl + "/self"), new JProperty("rel", "self")));
            if (prevLink != null)
            {
                links.Add(new JObject(new JProperty("href", prevLink), new JProperty("rel", "prev-archive")));
            }

            return new JObject(new JProperty("link", links), new JProperty("atomEntry", new JArray(entries))).ToString();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetLatestPageData_WithPrevArchiveLink_ReturnsNextPageNumberAndEnrichedItems()
        {
            _handler.Respond(HttpStatusCode.OK, Page(RootUrl + "/api/v4/contracts/funding/notifications/7?groupingreasons=Contracting",
                AtomEntry("F1", 10.5m, "PF1"), AtomEntry("F2", 20m, "PF2", "PF3")));

            var result = await _sut.GetLatestPageData();

            result.PageNumber.Should().Be(8);
            result.AtomItems.Should().HaveCount(2);
            result.AtomItems.Should().OnlyContain(a => a.PageNumber == 8);
            result.AtomItems[0].FundingId.Should().Be("F1");
            result.AtomItems[0].Value.Should().Be(10.5m);
            result.AtomItems[1].ProviderFundingIds.Should().Equal("PF2", "PF3");
            result.AtomItems[1].PositionInPage.Should().Be(2);

            var request = _handler.Requests.Single();
            request.Method.Should().Be(HttpMethod.Get);
            request.Uri.ToString().Should().Be(RootUrl + "/api/v4/contracts/funding/notifications?groupingreasons=Contracting&pageSize=500");
            request.Authorization.Should().Be("bearer " + CovHttpTestSupport.CfsToken);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetLatestPageData_WithoutPrevLink_IsPageOne()
        {
            _handler.Respond(HttpStatusCode.OK, Page(null, AtomEntry("F1", 1m, "PF1")));

            var result = await _sut.GetLatestPageData();

            result.PageNumber.Should().Be(1);
            result.AtomItems.Single().PageNumber.Should().Be(1);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetPage_RequestsPageAndSetsPageNumberOnItems()
        {
            _handler.Respond(HttpStatusCode.OK, Page(null, AtomEntry("F9", 5m, "PF9")));

            var result = await _sut.GetPage(42);

            result.Single().FundingId.Should().Be("F9");
            result.Single().PageNumber.Should().Be(42);
            _handler.Requests.Single().Uri.ToString().Should().Be(RootUrl + "/api/v4/contracts/funding/notifications/42?groupingreasons=Contracting&pageSize=500");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task GetProviderFundingAllocation_ParsesProviderFunding()
        {
            var json = new JObject(
                new JProperty("id", "PF-1"),
                new JProperty("provider", new JObject(
                    new JProperty("providerType", "Academy"),
                    new JProperty("providerSubType", "Free"),
                    new JProperty("identifier", "10001234"))),
                new JProperty("fundingValue", new JObject(new JProperty("fundingLines", new JArray(
                    new JObject(
                        new JProperty("fundingLineCode", "FL1"),
                        new JProperty("type", "Payment"),
                        new JProperty("value", "100"),
                        new JProperty("distributionPeriods", new JArray(new JObject(new JProperty("profilePeriods", new JArray(
                            new JObject(new JProperty("year", 2021), new JProperty("typeValue", "August"), new JProperty("profiledValue", 60)),
                            new JObject(new JProperty("year", 2021), new JProperty("typeValue", "September"), new JProperty("profiledValue", 40))))))))))))).ToString();
            _handler.Respond(HttpStatusCode.OK, json);

            var result = await _sut.GetProviderFundingAllocation("PF-1");

            result.ProviderFundingId.Should().Be("PF-1");
            result.ProviderType.Should().Be("Academy");
            result.DeliveryUkprn.Should().Be(10001234);
            var line = result.FundingAllocationLines.Single();
            line.FundingLineCode.Should().Be("FL1");
            line.FundingAllocationProfilePeriods.Select(p => p.Month).Should().Equal("August", "September");
            line.FundingAllocationProfilePeriods.Sum(p => p.PlannedValue).Should().Be(100m);
            _handler.Requests.Single().Uri.ToString().Should().Be(RootUrl + "/api/v4/contracts/funding/provider/PF-1");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void GetPage_ErrorStatus_ThrowsHttpRequestException()
        {
            _handler.Respond(HttpStatusCode.ServiceUnavailable, "down");

            Func<Task> act = () => _sut.GetPage(1);

            act.Should().Throw<HttpRequestException>();
        }
    }
}
