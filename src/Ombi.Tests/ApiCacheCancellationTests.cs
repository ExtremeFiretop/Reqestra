using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using NUnit.Framework;
using Ombi.Api;
using ReqestraApi = Ombi.Api.Api;
using Ombi.Helpers;

namespace Ombi.Tests
{
    [TestFixture]
    public class ApiCacheCancellationTests
    {
        [Test]
        public void CancelledCaller_DoesNotRetryOrLogCacheFailure()
        {
            using var cts = new CancellationTokenSource();
            using var handler = new CountingHandler(token =>
            {
                cts.Cancel();
                return Task.FromCanceled<HttpResponseMessage>(token);
            });
            var logger = new Mock<ILogger<ReqestraApi>>();
            var api = CreateApi(handler, logger: logger);

            Assert.CatchAsync<OperationCanceledException>(
                async () => await api.Request<string>(CachedRequest(), cts.Token));

            Assert.That(handler.SendCount, Is.EqualTo(1));
            AssertNoMisleadingCacheWarning(logger);
        }

        [Test]
        public void HttpTimeout_DoesNotRetryOrLogCacheFailure()
        {
            using var handler = new CountingHandler(_ =>
                Task.FromException<HttpResponseMessage>(new TaskCanceledException("upstream timeout")));
            var logger = new Mock<ILogger<ReqestraApi>>();
            var api = CreateApi(handler, logger: logger);

            Assert.CatchAsync<OperationCanceledException>(
                async () => await api.Request<string>(CachedRequest()));

            Assert.That(handler.SendCount, Is.EqualTo(1));
            AssertNoMisleadingCacheWarning(logger);
        }

        [Test]
        public void NetworkException_DoesNotMasqueradeAsCacheFailureOrResend()
        {
            using var handler = new CountingHandler(_ =>
                Task.FromException<HttpResponseMessage>(new HttpRequestException("upstream unavailable")));
            var logger = new Mock<ILogger<ReqestraApi>>();
            var api = CreateApi(handler, logger: logger);

            Assert.CatchAsync<HttpRequestException>(
                async () => await api.Request<string>(CachedRequest()));

            Assert.That(handler.SendCount, Is.EqualTo(1));
            AssertNoMisleadingCacheWarning(logger);
        }

        [Test]
        public void InvalidUpstreamJson_DoesNotCauseSecondRequest()
        {
            using var handler = new CountingHandler(_ => Task.FromResult(Response("not valid json")));
            var logger = new Mock<ILogger<ReqestraApi>>();
            var api = CreateApi(handler, logger: logger);

            Assert.CatchAsync<Newtonsoft.Json.JsonException>(
                async () => await api.Request<string>(CachedRequest()));

            Assert.That(handler.SendCount, Is.EqualTo(1));
            AssertNoMisleadingCacheWarning(logger);
        }

        [Test]
        public void CancelledCacheLookup_DoesNotBypassCacheOrSendHttpRequest()
        {
            using var handler = new CountingHandler(_ => Task.FromResult(Response("\"ok\"")));
            var cache = new Mock<ICacheService>();
            cache.Setup(c => c.GetOrAddAsync<string>(
                    It.IsAny<string>(), It.IsAny<Func<Task<string>>>(), It.IsAny<DateTimeOffset>()))
                .ThrowsAsync(new TaskCanceledException("cache lookup cancelled"));
            var logger = new Mock<ILogger<ReqestraApi>>();
            var api = CreateApi(handler, cache.Object, logger);

            Assert.CatchAsync<OperationCanceledException>(
                async () => await api.Request<string>(CachedRequest()));

            Assert.That(handler.SendCount, Is.EqualTo(0));
            AssertNoMisleadingCacheWarning(logger);
        }

        [Test]
        public async Task GenuineCacheFailure_FallsBackToOneHttpRequestAndLogsWarning()
        {
            using var handler = new CountingHandler(_ => Task.FromResult(Response("\"ok\"")));
            var cache = new Mock<ICacheService>();
            cache.Setup(c => c.GetOrAddAsync<string>(
                    It.IsAny<string>(), It.IsAny<Func<Task<string>>>(), It.IsAny<DateTimeOffset>()))
                .ThrowsAsync(new InvalidOperationException("cache unavailable"));
            var logger = new Mock<ILogger<ReqestraApi>>();
            var api = CreateApi(handler, cache.Object, logger);

            var result = await api.Request<string>(CachedRequest());

            Assert.That(result, Is.EqualTo("ok"));
            Assert.That(handler.SendCount, Is.EqualTo(1));
            Assert.That(LoggedMessages(logger).Any(x => x.Contains("ApiCache: Cache read failed")), Is.True);
        }

        [Test]
        public async Task HealthyCache_CachesSuccessfulResponse()
        {
            using var handler = new CountingHandler(_ => Task.FromResult(Response("\"ok\"")));
            var api = CreateApi(handler);
            var request = CachedRequest();

            Assert.That(await api.Request<string>(request), Is.EqualTo("ok"));
            Assert.That(await api.Request<string>(request), Is.EqualTo("ok"));
            Assert.That(handler.SendCount, Is.EqualTo(1));
        }

        private static Request CachedRequest() => new Request(
            "recommendations", "https://example.test/api", HttpMethod.Get)
        {
            CacheDuration = TimeSpan.FromMinutes(5),
            Retry = false
        };

        private static ReqestraApi CreateApi(
            HttpMessageHandler handler, ICacheService cache = null, Mock<ILogger<ReqestraApi>> logger = null)
        {
            var host = new Mock<IHostEnvironment>();
            host.SetupGet(x => x.EnvironmentName).Returns(Environments.Production);
            cache ??= new CacheService(new MemoryCache(new MemoryCacheOptions()));
            return new ReqestraApi((logger ?? new Mock<ILogger<ReqestraApi>>()).Object, new HttpClient(handler), cache, host.Object);
        }

        private static HttpResponseMessage Response(string json) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };

        private static void AssertNoMisleadingCacheWarning(Mock<ILogger<ReqestraApi>> logger) =>
            Assert.That(LoggedMessages(logger).Any(x => x.Contains("ApiCache: Cache read failed")), Is.False);

        private static string[] LoggedMessages(Mock<ILogger<ReqestraApi>> logger) =>
            logger.Invocations
                .Where(x => x.Method.Name == nameof(ILogger.Log))
                .Select(x => x.Arguments[2]?.ToString() ?? string.Empty)
                .ToArray();

        private sealed class CountingHandler : HttpMessageHandler
        {
            private readonly Func<CancellationToken, Task<HttpResponseMessage>> _send;
            public CountingHandler(Func<CancellationToken, Task<HttpResponseMessage>> send) => _send = send;
            public int SendCount { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                SendCount++;
                return _send(cancellationToken);
            }
        }
    }
}
