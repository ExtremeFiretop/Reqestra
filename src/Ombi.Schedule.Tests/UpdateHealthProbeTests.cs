extern alias ReqestraNativeUpdater;
using System;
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
            var server = Task.Run(async () =>
            {
                using var cancellation = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(10));
                using var accepted = await listener.AcceptTcpClientAsync(cancellation.Token);
                using var stream = accepted.GetStream();
                var body = "\"4.73.1+buildmeta\"";
                var response = Encoding.UTF8.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
                await stream.WriteAsync(response);
            });
            using var probe = new UpdateHealthProbe($"http://*:{port}");
            Assert.That(probe.CheckOnce(expected), Is.EqualTo(shouldPass));
            await server;
        }

        [Test]
        public async Task ProbeRewritesRemoteBindingsToLoopback()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var server = Task.Run(async () =>
            {
                using var cancellation = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(10));
                using var accepted = await listener.AcceptTcpClientAsync(cancellation.Token);
                using var stream = accepted.GetStream();
                var body = "\"4.73.1\"";
                var response = Encoding.UTF8.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
                await stream.WriteAsync(response);
            });
            using var probe = new UpdateHealthProbe($"http://example.invalid:{port}");
            Assert.That(probe.CheckOnce("4.73.1"), Is.True);
            await server;
        }

        [Test]
        public void WithoutHostOrHttpBindingUpdaterFailsBeforeStop()
        {
            Assert.Throws<InvalidOperationException>(() => new UpdateHealthProbe(null));
            Assert.Throws<InvalidOperationException>(() => new UpdateHealthProbe("ftp://example.invalid:9000"));
        }
    }
}
