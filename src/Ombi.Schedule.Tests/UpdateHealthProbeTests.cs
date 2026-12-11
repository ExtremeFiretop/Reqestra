extern alias ReqestraNativeUpdater;
using System;
using System.IO;
using System.Threading;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using UpdateHealthProbe = ReqestraNativeUpdater::Ombi.Updater.UpdateHealthProbe;

namespace Ombi.Schedule.Tests
{
    [TestFixture]
    public class UpdateHealthProbeTests
    {
        [TestCase("v4.73.1", true)]
        [TestCase("4.73.2", false)]
        public async Task StatusInfoMustReturnTheExpectedReleaseVersion(string expected, bool shouldPass)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var server = Task.Run(() => ReplyWithStatusAsync(listener, "\"4.73.1+buildmeta\""));
            using var probe = new UpdateHealthProbe($"http://*:{port}");
            var healthy = probe.CheckOnce(expected);
            var requestLine = await server;
            Assert.That(requestLine, Does.StartWith("GET /api/v1/Status/info HTTP/"));
            Assert.That(healthy, Is.EqualTo(shouldPass));
        }

        [Test]
        public async Task ProbeRewritesRemoteBindingsToLoopback()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var server = Task.Run(() => ReplyWithStatusAsync(listener, "\"4.73.1\""));
            using var probe = new UpdateHealthProbe($"http://example.invalid:{port}");
            var healthy = probe.CheckOnce("4.73.1");
            var requestLine = await server;
            Assert.That(requestLine, Does.StartWith("GET /api/v1/Status/info HTTP/"));
            Assert.That(healthy, Is.True);
        }


        // Read the complete request before closing the accepted TCP connection.
        // In particular, Windows can reset a socket closed with unread receive data,
        // making an otherwise valid HTTP response fail the client-side health check.
        private static async Task<string> ReplyWithStatusAsync(TcpListener listener, string body)
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var accepted = await listener.AcceptTcpClientAsync(cancellation.Token);
            using var stream = accepted.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);

            var requestLine = await reader.ReadLineAsync(cancellation.Token);
            if (string.IsNullOrWhiteSpace(requestLine))
                throw new InvalidDataException("The health probe sent no HTTP request line.");

            string header;
            do
            {
                header = await reader.ReadLineAsync(cancellation.Token);
                if (header == null)
                    throw new EndOfStreamException("Health probe request ended before its headers.");
            }
            while (header.Length > 0);

            var payload = Encoding.UTF8.GetBytes(body);
            var responseHeaders = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(responseHeaders, cancellation.Token);
            await stream.WriteAsync(payload, cancellation.Token);
            await stream.FlushAsync(cancellation.Token);
            return requestLine;
        }

        [Test]
        public void WithoutHostOrHttpBindingUpdaterFailsBeforeStop()
        {
            Assert.Throws<InvalidOperationException>(() => new UpdateHealthProbe(null));
            Assert.Throws<InvalidOperationException>(() => new UpdateHealthProbe("ftp://example.invalid:9000"));
        }
    }
}
