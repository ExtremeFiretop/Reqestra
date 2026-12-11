using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Ombi.Updater
{
    /// <summary>
    /// Probes Reqestra's existing anonymous Status/info API directly on loopback.
    /// Does not follow redirects or use proxies; verifies the VERSION of the process
    /// that actually restarted rather than trusting a service Running state alone.
    /// </summary>
    public sealed class UpdateHealthProbe : IDisposable
    {
        private readonly HttpClient _client;
        private readonly Uri _url;

        public UpdateHealthProbe(string host)
        {
            _url = ToLoopbackStatusUrl(host);
            _client = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false
            }) { Timeout = TimeSpan.FromSeconds(5) };
        }

        public bool CheckOnce(string expectedVersion = null)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, _url);
                request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                using var response = _client.Send(request);
                if (response.StatusCode != HttpStatusCode.OK) return false;
                var raw = response.Content.ReadAsStringAsync().GetAwaiter().GetResult().Trim();
                var version = raw.StartsWith('"')
                    ? JsonSerializer.Deserialize<string>(raw)
                    : raw;
                if (string.IsNullOrWhiteSpace(version)) return false;
                if (string.IsNullOrWhiteSpace(expectedVersion))
                    return Version.TryParse(NormalizeVersion(version), out _);
                return SameVersion(version, expectedVersion);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                       or InvalidOperationException)
            {
                return false;
            }
        }

        public bool WaitForVersion(string expectedVersion, TimeSpan timeout)
        {
            var end = DateTime.UtcNow + timeout;
            var consecutiveHealthy = 0;
            do
            {
                // Three consecutive healthy responses protect against a process that
                // accepts one request and then exits during startup initialization.
                consecutiveHealthy = CheckOnce(expectedVersion) ? consecutiveHealthy + 1 : 0;
                if (consecutiveHealthy >= 3) return true;
                if (DateTime.UtcNow >= end) break;
                Thread.Sleep(2000);
            }
            while (true);
            return false;
        }

        public void Dispose() => _client.Dispose();

        private static string NormalizeVersion(string value)
        {
            var v = value.Trim().TrimStart('v', 'V');
            var suffix = v.IndexOfAny(new[] { '-', '+' });
            return suffix >= 0 ? v[..suffix] : v;
        }

        private static bool SameVersion(string actual, string expected)
        {
            return Version.TryParse(NormalizeVersion(actual), out var a)
                && Version.TryParse(NormalizeVersion(expected), out var b)
                && a == b;
        }

        private static Uri ToLoopbackStatusUrl(string host)
        {
            if (string.IsNullOrWhiteSpace(host))
                throw new InvalidOperationException("A configured HTTP binding is required for safe updater health validation.");
            foreach (var candidate in host.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var normalized = candidate.Replace("://*:", "://127.0.0.1:")
                    .Replace("://+:", "://127.0.0.1:")
                    .Replace("://0.0.0.0:", "://127.0.0.1:")
                    .Replace("://[::]:", "://127.0.0.1:");
                if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri)
                    || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                    continue;
                // Restrict all health checks to local loopback; never probe a remote host.
                var builder = new UriBuilder(uri)
                {
                    Host = "127.0.0.1",
                    Path = uri.AbsolutePath.TrimEnd('/') + "/api/v1/Status/info",
                    Query = "",
                    Fragment = ""
                };
                return builder.Uri;
            }
            throw new InvalidOperationException("No suitable HTTP endpoint found for updater health validation.");
        }
    }
}
