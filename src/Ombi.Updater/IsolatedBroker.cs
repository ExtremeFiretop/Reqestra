using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace Ombi.Updater
{
    internal static class IsolatedBroker
    {
        private const string App = @"C:\Reqestra";
        private const string Home = @"C:\Program Files\ReqestraBroker";
        private const string Service = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Reqestra";
        private const string Releases = "https://api.github.com/repos/ExtremeFiretop/Reqestra/releases?per_page=30";

        // The task definition is provisioned by an administrator. There are no $(ArgN) macros.
        internal static int Run(string[] args)
        {
            if (!OperatingSystem.IsWindows() || args.Length != 3 ||
                (args[1] != "develop" && args[1] != "stable") ||
                !Uri.TryCreate(args[2], UriKind.Absolute, out var endpoint) ||
                endpoint.Scheme != "http" || endpoint.Host != "127.0.0.1" ||
                endpoint.UserInfo != "" || endpoint.Query != "" || endpoint.Fragment != "")
                return 2;
            using var identity = WindowsIdentity.GetCurrent();
            if (!identity.IsSystem || !string.Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
                    Home, StringComparison.OrdinalIgnoreCase)) return 3;

            try
            {
                CheckTree(new DirectoryInfo(Home), null);
                using var gate = new FileStream(Path.Combine(Home, "broker.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
                try
                {
                    CheckApplication();
                    var current = IsolatedRelease.Installed(App);
                    using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
                    {
                        Timeout = TimeSpan.FromMinutes(5), MaxResponseContentBufferSize = 8 * 1024 * 1024
                    };
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("ReqestraBroker/1.0");
                    var release = IsolatedRelease.Select(client.GetStringAsync(Releases).GetAwaiter().GetResult(),
                        args[1] == "develop", current);
                    Install(client, release, endpoint);
                    Record("Accepted " + release.Version);
                    return 0;
                }
                catch (Exception error)
                {
                    Record("Update refused or failed: " + error.GetType().Name);
                    return 1;
                }
            }
            catch { return 4; } // No writes if the broker directory cannot be trusted.
        }

        private static void Record(string result) =>
            File.AppendAllText(Path.Combine(Home, "broker.log"), $"{DateTime.UtcNow:O} {result}\r\n");

        internal static int CheckLayout()
        {
            if (!OperatingSystem.IsWindows()) return 2;
            try
            {
                CheckTree(new DirectoryInfo(Home), null);
                CheckApplication();
                Console.WriteLine("Protected broker and application layout passed. Version " + IsolatedRelease.Installed(App));
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }

        private static void CheckApplication()
        {
            var sid = (SecurityIdentifier)new NTAccount(Environment.MachineName, "reqestra_svc")
                .Translate(typeof(SecurityIdentifier));
            CheckTree(new DirectoryInfo(App), sid.Value);
            CheckService();
        }

        private static void CheckService()
        {
            var account = Registry.GetValue(Service, "ObjectName", null) as string;
            var binary = Registry.GetValue(Service + @"\Parameters", "Application", null) as string;
            if (!(string.Equals(account, @".\reqestra_svc", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(account, Environment.MachineName + @"\reqestra_svc", StringComparison.OrdinalIgnoreCase)) ||
                !string.Equals(binary, App + @"\Ombi.exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected NSSM target.");
        }

        private static bool Trusted(string sid) => sid == "S-1-5-18" || sid == "S-1-5-32-544";

        private static void CheckTree(FileSystemInfo item, string reader)
        {
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked path.");
            FileSystemSecurity acl = item is DirectoryInfo dir ? dir.GetAccessControl() : ((FileInfo)item).GetAccessControl();
            if (item is DirectoryInfo && (item.FullName == App || item.FullName == Home) &&
                !acl.AreAccessRulesProtected)
                throw new UnauthorizedAccessException("Expected protected root DACL.");
            if (!Trusted(acl.GetOwner(typeof(SecurityIdentifier)).Value))
                throw new UnauthorizedAccessException("Unexpected owner: " + item.FullName);
            var descriptor = new RawSecurityDescriptor(acl.GetSecurityDescriptorBinaryForm(), 0);
            if (descriptor.DiscretionaryAcl == null || descriptor.DiscretionaryAcl.Count == 0)
                throw new UnauthorizedAccessException("Missing DACL.");
            foreach (GenericAce entry in descriptor.DiscretionaryAcl)
            {
                if (entry is not CommonAce ace || ace.IsCallback || ace.AceQualifier != AceQualifier.AccessAllowed)
                    throw new UnauthorizedAccessException("Unsupported ACE.");
                var sid = ace.SecurityIdentifier.Value;
                if (Trusted(sid)) continue;
                const FileSystemRights read = FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize;
                if ((sid != reader && sid != "S-1-3-4") || (ace.AccessMask & ~(int)read) != 0)
                    throw new UnauthorizedAccessException("Unexpected access: " + item.FullName);
            }
            if (item is DirectoryInfo directory)
                foreach (var child in directory.EnumerateFileSystemInfos()) CheckTree(child, reader);
        }

        private static void Install(HttpClient client, IsolatedRelease release, Uri endpoint)
        {
            var stage = Path.Combine(Home, "stage");
            if (Directory.Exists(stage)) throw new IOException("Previous stage needs administrator review.");
            Directory.CreateDirectory(stage);
            try
            {
                using (var file = new FileStream(Path.Combine(Home, "download.zip"), FileMode.CreateNew,
                    FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose))
                {
                    Download(client, release, file);
                    release.Extract(file, stage);
                }

                CheckService();
                var start = new ProcessStartInfo(Path.Combine(stage, "updater", "Ombi.Updater.exe"))
                {
                    WorkingDirectory = stage, UseShellExecute = false,
                    ArgumentList = { "--applicationPath", App, "--windowsServiceName", "Reqestra",
                        "--processname", "Ombi", "--host", endpoint.AbsoluteUri,
                        "--expectedVersion", release.Version.ToString() }
                };
                using var updater = Process.Start(start) ?? throw new IOException("Updater did not start.");
                updater.WaitForExit();
                if (updater.ExitCode != 0 || IsolatedRelease.Installed(App) != release.Version)
                    throw new IOException("Native update failed.");
            }
            finally { Directory.Delete(stage, true); }
        }

        private static void Download(HttpClient client, IsolatedRelease release, Stream file)
        {
            var url = new Uri(release.Url);
            for (int hop = 0; hop < 4; hop++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                using var response = client.Send(request, HttpCompletionOption.ResponseHeadersRead);
                if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
                {
                    url = response.Headers.Location;
                    if (url == null || !url.IsAbsoluteUri || url.Scheme != "https" || !url.IsDefaultPort ||
                        url.UserInfo != "" || url.Host != "release-assets.githubusercontent.com")
                        throw new InvalidDataException("Untrusted asset redirect.");
                    continue;
                }
                if (response.StatusCode != HttpStatusCode.OK) throw new IOException("Release download failed.");
                using var stream = response.Content.ReadAsStream();
                IsolatedRelease.CopyExact(stream, file, release.Size);
                return;
            }
            throw new IOException("Too many redirects.");
        }
    }
}
