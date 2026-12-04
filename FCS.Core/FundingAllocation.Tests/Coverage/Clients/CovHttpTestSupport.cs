namespace FundingAllocation.Tests.Coverage.Clients
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Reflection;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using FundingAllocation.Infrastructure;
    using FundingAllocation.Services;
    using Microsoft.Extensions.Caching.Memory;
    using Microsoft.Extensions.Configuration;

    public class CovRecordedRequest
    {
        public HttpMethod Method { get; set; }
        public Uri Uri { get; set; }
        public string Body { get; set; }
        public string ContentType { get; set; }
        public string Authorization { get; set; }
        public IReadOnlyDictionary<string, string> Headers { get; set; }
    }

    public class CovFakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responses =
            new Queue<Func<HttpRequestMessage, HttpResponseMessage>>();

        public List<CovRecordedRequest> Requests { get; } = new List<CovRecordedRequest>();

        public CovFakeHttpMessageHandler Respond(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responses.Enqueue(responder);
            return this;
        }

        public CovFakeHttpMessageHandler Respond(HttpStatusCode statusCode, string content = null)
        {
            return Respond(_ => new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(content ?? string.Empty, Encoding.UTF8, "application/json")
            });
        }

        public CovFakeHttpMessageHandler Throw(Exception exception)
        {
            return Respond(_ => throw exception);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new CovRecordedRequest
            {
                Method = request.Method,
                Uri = request.RequestUri,
                Body = request.Content == null ? null : await request.Content.ReadAsStringAsync(),
                ContentType = request.Content?.Headers.ContentType?.MediaType,
                Authorization = request.Headers.Authorization?.ToString(),
                Headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value))
            });

            if (_responses.Count == 0)
            {
                throw new InvalidOperationException($"No canned response configured for {request.Method} {request.RequestUri}");
            }

            return _responses.Dequeue()(request);
        }
    }

    public static class CovHttpTestSupport
    {
        public const string CrmToken = "cov-crm-test-token";
        public const string CfsToken = "cov-cfs-test-token";
        public const string CrmResourceId = "https://crm.cov.test";

        public static IConfigurationRoot Configuration(IDictionary<string, string> values = null)
        {
            var settings = new Dictionary<string, string> { { "CRM:ResourceId", CrmResourceId } };
            if (values != null)
            {
                foreach (var kv in values)
                {
                    settings[kv.Key] = kv.Value;
                }
            }

            return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        }

        // The token factories are static with a private MemoryCache; seeding the cache avoids any network call.
        public static void SeedCrmAccessToken()
        {
            SeedCache(typeof(CrmAccessTokenFactory), "DYNAMICS_365_OAUTH_ACCESS_TOKEN", CrmToken);
        }

        public static void SeedCfsAccessToken()
        {
            SeedCache(typeof(OAuthAccessTokenFactory), OAuthAccessTokenFactory.SecureApplication.Cfs.ToString(), CfsToken);
        }

        public static void SetPrivateField(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null)
            {
                throw new InvalidOperationException($"Field {fieldName} not found on {target.GetType()}");
            }

            field.SetValue(target, value);
        }

        public static HttpClient GetStaticHttpClient(Type type, string fieldName)
        {
            var field = type.GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic);
            if (field == null)
            {
                throw new InvalidOperationException($"Static field {fieldName} not found on {type}");
            }

            return (HttpClient)field.GetValue(null);
        }

        // Redirects an existing (e.g. static readonly) HttpClient to the fake handler.
        public static void RedirectHttpClient(HttpClient client, HttpMessageHandler handler)
        {
            var handlerField = typeof(HttpMessageInvoker)
                .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(f => f.FieldType == typeof(HttpMessageHandler));

            handlerField.SetValue(client, handler);
        }

        private static void SeedCache(Type factoryType, string key, string token)
        {
            var cacheField = factoryType
                .GetFields(BindingFlags.Static | BindingFlags.NonPublic)
                .Single(f => typeof(IMemoryCache).IsAssignableFrom(f.FieldType));

            var cache = (IMemoryCache)cacheField.GetValue(null);
            cache.Set(key, token, TimeSpan.FromHours(1));
        }
    }
}
