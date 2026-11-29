using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Ombi.Updater
{
    public class Installer : IInstaller
    {
        public Installer(ILogger<Installer> log, IProcessProvider processProvider)
        {
            _log = log;
            _processProvider = processProvider;
        }

        private readonly ILogger<Installer> _log;
        private readonly IProcessProvider _processProvider;

        public void Start(StartupOptions opt)
        {
            if (opt == null) throw new ArgumentNullException(nameof(opt));
            // Container images and process supervisors own their application lifecycle.
            // Killing an app inside their cgroup/job can also kill its updater child.
            if (!OperatingSystem.IsWindows() && ManagedUnixEnvironmentDetected())
                throw new InvalidOperationException(
                    "Native self-update cannot safely detach from this Unix supervisor/container. Upgrade through the supervisor or replace the container image instead.");

            var updaterDirectory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            var stagedDirectory = Directory.GetParent(updaterDirectory)?.FullName
                ?? throw new InvalidOperationException("Unable to locate native updater staging files.");
            // Existing installed builds do not pass --expectedVersion. Derive it from
            // the packaged version.json during the first upgrade to this new updater.
            var expectedVersion = opt.ExpectedVersion;
            if (string.IsNullOrWhiteSpace(expectedVersion))
            {
                var metadata = Path.Combine(stagedDirectory, "version.json");
                if (!File.Exists(metadata))
                    throw new InvalidDataException("Release metadata is missing; refusing an unverifiable update.");
                using var document = JsonDocument.Parse(File.ReadAllText(metadata));
                expectedVersion = document.RootElement.GetProperty("version").GetString();
            }
            if (string.IsNullOrWhiteSpace(expectedVersion) ||
                !Version.TryParse(expectedVersion.TrimStart('v', 'V').Split('-', '+')[0], out _))
                throw new InvalidDataException("Release version is missing or invalid; update aborted.");
            // Prove the original running application answers on the same loopback URL
            // before risking any downtime. TLS errors and nonstandard base paths fail closed.
            using var probe = new UpdateHealthProbe(opt.Host);
            if (!probe.CheckOnce())
                throw new InvalidOperationException("Pre-update local status endpoint did not respond; installation was not touched.");

            using var snapshot = UpdateFileTransaction.Prepare(stagedDirectory, opt.ApplicationPath);
            _log.LogInformation("Verified updater backup created at {BackupDirectory}", snapshot.BackupDirectory);
            bool stopped = false;
            bool applying = false;
            Process newProcess = null;
            try
            {
                if (!_processProvider.Kill(opt))
                    throw new InvalidOperationException("Unable to stop Reqestra; refusing to replace files.");
                stopped = true;
                Thread.Sleep(2000);

                applying = true;
                snapshot.Apply();
                _log.LogInformation("Installed release files; waiting for application health validation");
                newProcess = StartOmbi(opt);
                if (!probe.WaitForVersion(expectedVersion, TimeSpan.FromMinutes(2)))
                    throw new InvalidOperationException("Updated Reqestra did not become healthy with the expected release version.");

                snapshot.Commit();
                _log.LogInformation("Transactional update accepted after versioned HTTP health check; backup retained at {BackupDirectory}", snapshot.BackupDirectory);
            }
            catch (Exception upgradeFailure)
            {
                _log.LogError(upgradeFailure, "Transactional Reqestra update failed; initiating recovery");
                if (!stopped) throw;
                try
                {
                    // Stop a partially restarted new version before touching its binaries.
                    if (opt.IsWindowsService)
                    {
                        if (!_processProvider.Kill(opt))
                            throw new InvalidOperationException("Cannot stop the failed new Windows service; refusing unsafe rollback.");
                    }
                    else if (newProcess != null && !newProcess.HasExited)
                    {
                        if (!_processProvider.Kill(new StartupOptions
                        {
                            ProcessName = opt.ProcessName,
                            OmbiProcessId = newProcess.Id
                        }))
                            throw new InvalidOperationException("Cannot stop the failed new process; refusing unsafe rollback.");
                    }

                    if (applying)
                    {
                        snapshot.Rollback();
                        _log.LogWarning("Original release files restored from verified backup");
                    }
                    using var restoredProcess = StartOmbi(opt);
                    if (!probe.WaitForVersion(null, TimeSpan.FromMinutes(2)))
                        throw new InvalidOperationException("Rollback restored files but the previous application did not become HTTP healthy.");
                    _log.LogWarning("Previous Reqestra version restarted successfully after failed update");
                }
                catch (Exception recoveryFailure)
                {
                    _log.LogCritical(recoveryFailure,
                        "Automatic recovery FAILED. Preserve {BackupDirectory}; do not retry update until repaired.", snapshot.BackupDirectory);
                    throw new AggregateException("Update failed and recovery was not verified", upgradeFailure, recoveryFailure);
                }
                throw;
            }
            finally
            {
                newProcess?.Dispose();
            }
        }

        private Process StartOmbi(StartupOptions options)
        {
            var fileName = OperatingSystem.IsWindows() ? "Ombi.exe" : "Ombi";
            if (options.IsWindowsService)
            {
                if (!_processProvider.StartService(options.WindowsServiceName))
                    throw new InvalidOperationException("The updated Reqestra Windows service did not restart.");
                return null;
            }

            var args = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(options.Host))
                args.Append($"--host \"{options.Host}\" ");
            if (!string.IsNullOrWhiteSpace(options.Storage))
                args.Append($"--storage \"{options.Storage}\"");
            var info = new ProcessStartInfo
            {
                UseShellExecute = false,
                FileName = Path.Combine(options.ApplicationPath, fileName),
                WorkingDirectory = options.ApplicationPath,
                Arguments = args.ToString()
            };
            var process = Process.Start(info);
            if (process == null)
                throw new InvalidOperationException("Unable to restart Reqestra after update.");
            return process;
        }

        private static bool ManagedUnixEnvironmentDetected()
        {
            return Environment.ProcessId == 1
                || Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER")?.Equals("true", StringComparison.OrdinalIgnoreCase) == true
                || Environment.GetEnvironmentVariable("KUBERNETES_SERVICE_HOST") != null
                || Environment.GetEnvironmentVariable("INVOCATION_ID") != null
                || Environment.GetEnvironmentVariable("NOTIFY_SOCKET") != null
                || Environment.GetEnvironmentVariable("LAUNCH_JOBKEY_LABEL") != null
                || OperatingSystem.IsLinux() && (File.Exists("/.dockerenv") || File.Exists("/run/.containerenv"));
        }
    }
}
