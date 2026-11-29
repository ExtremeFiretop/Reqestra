using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace Ombi.Updater
{
    public class Installer : IInstaller
    {
        private const int MaxRetries = 3;
        private const int RetryDelayMs = 1000;

        public Installer(ILogger<Installer> log, IProcessProvider processProvider)
        {
            _log = log;
            _processProvider = processProvider;
        }

        private readonly ILogger<Installer> _log;
        private readonly IProcessProvider _processProvider;

        public void Start(StartupOptions opt)
        {
            if (opt == null)
            {
                throw new ArgumentNullException(nameof(opt));
            }

            if (!_processProvider.Kill(opt))
            {
                throw new InvalidOperationException(
                    "Unable to stop Reqestra; refusing to replace files while it is running.");
            }

            // Brief pause to ensure file handles are released.
            Thread.Sleep(2000);

            try
            {
                _log.LogInformation("Starting to move the files");
                MoveFiles(opt);
                _log.LogInformation("Files replaced successfully");
                StartOmbi(opt);
            }
            catch (Exception e)
            {
                _log.LogError(e, "Reqestra update failed after the application was stopped");
                if (opt.IsWindowsService)
                {
                    // Recovery is best effort. This is not a rollback: a copy failure
                    // could leave mixed binaries, which the updater log must report.
                    try
                    {
                        if (!_processProvider.StartService(opt.WindowsServiceName))
                        {
                            _log.LogError("Reqestra service recovery restart failed");
                        }
                    }
                    catch (Exception restartError)
                    {
                        _log.LogError(restartError, "Reqestra service recovery restart threw an error");
                    }
                }

                throw;
            }
        }

        private void StartOmbi(StartupOptions options)
        {
            var startupArgsBuilder = new StringBuilder();
            _log.LogDebug("Starting ombi");
            var fileName = "Ombi.exe";
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                fileName = "Ombi";
            }
            if (options.IsWindowsService)
            {
                if (!_processProvider.StartService(options.WindowsServiceName))
                {
                    _log.LogError(
                        "Reqestra files were updated, but Windows service {ServiceName} could not be restarted",
                        options.WindowsServiceName);
                    throw new InvalidOperationException(
                        "Reqestra files were updated but the Windows service did not restart.");
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(options.Host))
                {
                    startupArgsBuilder.Append($"--host \"{options.Host}\" ");
                }
                if (!string.IsNullOrEmpty(options.Storage))
                {
                    startupArgsBuilder.Append($"--storage \"{options.Storage}\"");
                }

                var start = new ProcessStartInfo
                {
                    UseShellExecute = false,
                    FileName = Path.Combine(options.ApplicationPath, fileName),
                    WorkingDirectory = options.ApplicationPath,
                    Arguments = startupArgsBuilder.ToString()
                };
                using (var proc = new Process { StartInfo = start })
                {
                    proc.Start();
                }
            }

            _log.LogDebug($"Ombi started, now exiting");
            _log.LogDebug($"Working dir: {options.ApplicationPath} (Application Path)");
            _log.LogDebug($"Filename: {Path.Combine(options.ApplicationPath, fileName)}");
            _log.LogDebug($"Startup Args: {startupArgsBuilder.ToString()}");
            // Return to Program so updater logs are flushed and the one-time
            // scheduled task is removed before the updater process exits.
        }

        private void MoveFiles(StartupOptions options)
        {
            // Assembly.Location is empty for a bundled single-file executable. The updater is
            // published as a self-contained single file, so use its process base directory to
            // locate the parent TempUpdate directory containing the extracted release.
            var location = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            _log.LogDebug("We are currently in dir {0}", location);
            var updatedLocation = Directory.GetParent(location)?.FullName
                ?? throw new InvalidOperationException($"Unable to resolve update directory from '{location}'.");
            _log.LogDebug("The files are in {0}", updatedLocation); // Since the updater is a folder deeper
            _log.LogDebug("Ombi is installed at {0}", options.ApplicationPath);

            //Now Create all of the directories
            foreach (string dirPath in Directory.GetDirectories(updatedLocation, "*",
                SearchOption.AllDirectories))
            {
                var newDir = dirPath.Replace(updatedLocation, options.ApplicationPath);
                Directory.CreateDirectory(newDir);
                _log.LogDebug("Created dir {0}", newDir);
            }
            //Copy all the files & Replaces any files with the same name
            foreach (string currentPath in Directory.GetFiles(updatedLocation, "*.*",
                SearchOption.AllDirectories))
            {
                var newFile = currentPath.Replace(updatedLocation, options.ApplicationPath);
                CopyFileWithRetry(currentPath, newFile);
                _log.LogDebug("Replaced file {0}", newFile);
            }
        }

        private void CopyFileWithRetry(string source, string destination)
        {
            for (int attempt = 1; attempt <= MaxRetries; attempt++)
            {
                try
                {
                    File.Copy(source, destination, true);
                    return;
                }
                catch (IOException) when (attempt < MaxRetries)
                {
                    _log.LogWarning("File copy failed for {0}, attempt {1}/{2}. Retrying...", destination, attempt, MaxRetries);
                    Thread.Sleep(RetryDelayMs * attempt);
                }
            }
        }
    }
}
