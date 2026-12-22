using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;

namespace Ombi.Schedule.Jobs.Ombi
{
    /// <summary>
    /// Runs Windows-service updates outside the NSSM-managed process tree.
    /// NSSM stops the application's child processes when its service stops, so
    /// Process.Start cannot safely launch an updater that stops that service.
    /// A demand-start Task Scheduler task has no triggers and is run once.
    /// </summary>
    internal static class WindowsServiceUpdaterLauncher
    {
        internal const string TaskPrefix = "ReqestraUpdater-";

        internal static void RequestIsolatedUpdate()
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException();

            using var identity = WindowsIdentity.GetCurrent();
            if (identity.IsSystem || !string.Equals(identity.Name, Environment.MachineName + @"\reqestra_svc",
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected isolated service identity.");

            var type = Type.GetTypeFromProgID("Schedule.Service")
                ?? throw new InvalidOperationException("Windows Task Scheduler is unavailable.");
            dynamic scheduler = Activator.CreateInstance(type);
            scheduler.Connect();
            // Admin-provisioned task with a fixed action. No task registration or fallback here.
            dynamic task = scheduler.GetFolder(@"\").GetTask("ReqestraIsolatedUpdate");
            task.Run(null);
        }

        internal static void Launch(ProcessStartInfo start)
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("Windows service updating requires Windows.");
            }

            // Do not let an ordinary account create a SYSTEM task. This path
            // intentionally supports Reqestra's existing LocalSystem NSSM service.
            using var identity = WindowsIdentity.GetCurrent();
            if (!identity.IsSystem)
            {
                throw new InvalidOperationException(
                    "Detached Windows service updates require Reqestra to run as LocalSystem.");
            }

            if (start == null || !Path.IsPathFullyQualified(start.FileName) ||
                !File.Exists(start.FileName))
            {
                throw new FileNotFoundException(
                    "The packaged Reqestra updater executable is missing.", start?.FileName);
            }

            if (!Path.IsPathFullyQualified(start.WorkingDirectory) ||
                !Directory.Exists(start.WorkingDirectory))
            {
                throw new DirectoryNotFoundException("The Reqestra update staging directory is missing.");
            }

            var schedulerType = Type.GetTypeFromProgID("Schedule.Service")
                ?? throw new InvalidOperationException("Windows Task Scheduler is unavailable.");
            dynamic scheduler = Activator.CreateInstance(schedulerType);
            scheduler.Connect();
            dynamic folder = scheduler.GetFolder("\\");
            dynamic definition = scheduler.NewTask(0);
            definition.RegistrationInfo.Description = "Reqestra one-time detached service update";
            definition.Principal.UserId = "SYSTEM";
            definition.Principal.LogonType = 5; // TASK_LOGON_SERVICE_ACCOUNT
            definition.Principal.RunLevel = 1;  // TASK_RUNLEVEL_HIGHEST
            definition.Settings.Enabled = true;
            definition.Settings.AllowDemandStart = true;
            definition.Settings.DisallowStartIfOnBatteries = false;
            definition.Settings.StopIfGoingOnBatteries = false;
            definition.Settings.ExecutionTimeLimit = "PT1H";

            var taskName = TaskPrefix + Guid.NewGuid().ToString("N");
            dynamic action = definition.Actions.Create(0); // TASK_ACTION_EXEC
            action.Path = start.FileName;
            action.WorkingDirectory = start.WorkingDirectory;
            action.Arguments = start.Arguments + " --scheduledTaskName " + taskName;

            // No schedule trigger: this task cannot automatically repeat on reboot.
            dynamic task = folder.RegisterTaskDefinition(
                taskName, definition, 2, "SYSTEM", null, 5, null); // TASK_CREATE
            try
            {
                task.Run(null);
            }
            catch
            {
                try { folder.DeleteTask(taskName, 0); }
                catch { /* Preserve the original launch error. */ }
                throw;
            }
        }
    }
}
