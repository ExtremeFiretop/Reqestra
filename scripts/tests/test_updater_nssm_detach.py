"""Static regression guard for the detached Windows service updater.

These checks do not replace a Windows integration test against NSSM/Task Scheduler.
"""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]

def source(path):
    return (ROOT / path).read_text(encoding="utf-8-sig")

class NssmUpdaterContractTests(unittest.TestCase):
    def test_windows_service_uses_task_scheduler_not_process_start(self):
        s = source("src/Ombi.Schedule/Jobs/Ombi/OmbiAutomaticUpdater.cs")
        self.assertIn("if (settings.WindowsService)", s)
        self.assertIn("WindowsServiceUpdaterLauncher.Launch(start)", s)
        self.assertIn("else\n                    {\n                        using var proc", s)

    def test_task_is_on_demand_system_and_independent(self):
        s = source("src/Ombi.Schedule/Jobs/Ombi/WindowsServiceUpdaterLauncher.cs")
        for fragment in ["WindowsIdentity.GetCurrent", "identity.IsSystem",
                         'Type.GetTypeFromProgID("Schedule.Service")',
                         "definition.Actions.Create(0)", "definition.Principal.UserId = \"SYSTEM\"",
                         "task.Run(null)", "--scheduledTaskName"]:
            self.assertIn(fragment.replace('\\"', '"'), s)
        self.assertNotIn("definition.Triggers.Create", s)

    def test_worker_logs_and_cleans_up(self):
        s = source("src/Ombi.Updater/Program.cs")
        self.assertIn("AddSerilog(Log.Logger", s)
        self.assertIn('"updater-.log"', s)
        self.assertIn("Log.CloseAndFlush()", s)
        self.assertIn("RemoveDetachedTask(options)", s)
        self.assertIn("return 1;", s)

    def test_installer_reports_and_recovers_from_failures(self):
        s = source("src/Ombi.Updater/Installer.cs")
        self.assertIn("throw new InvalidOperationException", s)
        # The transactional installer restarts through StartOmbi(opt), not through
        # a direct StartService(opt.WindowsServiceName) call in its catch block.
        recovery = s.split("catch (Exception upgradeFailure)", 1)[1].split("finally", 1)[0]
        self.assertIn("if (!stopped) throw;", recovery)
        self.assertIn("if (opt.IsWindowsService)", recovery)
        self.assertIn("if (!_processProvider.Kill(opt))", recovery)
        self.assertIn("snapshot.Rollback();", recovery)
        self.assertIn("using var restoredProcess = StartOmbi(opt);", recovery)
        self.assertLess(recovery.index("snapshot.Rollback();"),
                        recovery.index("StartOmbi(opt);"))
        self.assertIn("probe.WaitForVersion(null, TimeSpan.FromMinutes(2))", recovery)
        self.assertIn("throw new AggregateException", recovery)

        # Verify that recovery's StartOmbi(opt) still calls the real Windows
        # service API instead of simply spawning a child of the updater.
        restart = s.split("private Process StartOmbi(StartupOptions options)", 1)[1]
        restart = restart.split("private static bool ManagedUnixEnvironmentDetected", 1)[0]
        self.assertIn("if (options.IsWindowsService)", restart)
        self.assertIn("_processProvider.StartService(options.WindowsServiceName)", restart)
        self.assertNotIn("Environment.Exit(0)", s)

if __name__ == "__main__":
    unittest.main()
