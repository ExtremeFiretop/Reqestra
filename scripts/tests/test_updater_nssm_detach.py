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
        self.assertIn("_processProvider.StartService(opt.WindowsServiceName)", s)
        self.assertNotIn("Environment.Exit(0)", s)

if __name__ == "__main__":
    unittest.main()
