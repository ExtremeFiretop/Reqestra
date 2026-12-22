using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Ombi.Api.External.ExternalApis.Sonarr;
using Ombi.Api.External.ExternalApis.Sonarr.Models;
using Ombi.Helpers;
using ApiClient = Ombi.Api.Api;

namespace Ombi.Core.Tests.Senders
{
    [TestFixture]
    public class SonarrCreateResponseTests
    {
        private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
        {
            public int Posts { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(request.RequestUri.AbsolutePath.TrimEnd('/'), Is.EqualTo("/api/v3/series"));
                Posts++;
                return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
            }
        }

        [TestCase(HttpStatusCode.Created, "{\"id\":42}", 42)]
        [TestCase(HttpStatusCode.OK, "[]", null)]
        [TestCase(HttpStatusCode.InternalServerError, "{\"id\":42}", null)]
        [TestCase(HttpStatusCode.BadRequest, "[]", null)]
        public async Task CreateSendsOnePostAndPreservesHttpErrors(HttpStatusCode status, string body, int? expectedId)
        {
            var handler = new Handler(status, body);
            using var client = new HttpClient(handler);
            var api = new SonarrV3Api(new ApiClient(NullLogger<ApiClient>.Instance, client,
                Mock.Of<ICacheService>(), Mock.Of<IHostEnvironment>()));
            var payload = new NewSeries { tvdbId = 123, title = "Test", qualityProfileId = 1 };

            if ((int)status >= 400)
            {
                var error = Assert.ThrowsAsync<HttpRequestException>(async () =>
                    await api.AddSeries(payload, "key", "http://localhost:8989"));
                Assert.That(error.StatusCode, Is.EqualTo(status));
            }
            else
            {
                var result = await api.AddSeries(payload, "key", "http://localhost:8989");
                Assert.That(result?.id, Is.EqualTo(expectedId));
            }
            Assert.That(handler.Posts, Is.EqualTo(1));
        }
    }
}
