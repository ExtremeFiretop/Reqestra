extern alias ReqestraNativeUpdater;
using System;
using System.IO;
using NUnit.Framework;
using UpdateFileTransaction = ReqestraNativeUpdater::Ombi.Updater.UpdateFileTransaction;

namespace Ombi.Schedule.Tests
{
    [TestFixture]
    public class UpdateFileTransactionTests
    {
        private string _root;
        private string _app;
        private string _stage;
        private string _binary;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "Reqestra-updater-tests-" + Guid.NewGuid().ToString("N"));
            _app = Path.Combine(_root, "application");
            _stage = Path.Combine(_app, "TempUpdate");
            Directory.CreateDirectory(_stage);
            _binary = OperatingSystem.IsWindows() ? "Ombi.exe" : "Ombi";
            File.WriteAllText(Path.Combine(_app, _binary), "original-binary");
            File.WriteAllText(Path.Combine(_stage, _binary), "replacement-binary");
            Directory.CreateDirectory(Path.Combine(_app, "ClientApp"));
            Directory.CreateDirectory(Path.Combine(_stage, "ClientApp"));
            File.WriteAllText(Path.Combine(_app, "ClientApp", "index.html"), "original-html");
            File.WriteAllText(Path.Combine(_stage, "ClientApp", "index.html"), "new-html");
            File.WriteAllText(Path.Combine(_stage, "new-asset.txt"), "added");
            File.WriteAllText(Path.Combine(_app, "user-settings.db"), "preserved-user-data");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(Path.Combine(_app, _binary), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                File.SetUnixFileMode(Path.Combine(_stage, _binary), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void ApplyAndRollbackRestoresExactFilesAndPreservesUserData()
        {
            using var tx = UpdateFileTransaction.Prepare(_stage, _app);
            Assert.That(File.Exists(Path.Combine(tx.BackupDirectory, "originals", _binary)), Is.True);
            tx.Apply();
            Assert.That(File.ReadAllText(Path.Combine(_app, _binary)), Is.EqualTo("replacement-binary"));
            Assert.That(File.Exists(Path.Combine(_app, "new-asset.txt")), Is.True);
            tx.Rollback();
            Assert.That(File.ReadAllText(Path.Combine(_app, _binary)), Is.EqualTo("original-binary"));
            Assert.That(File.ReadAllText(Path.Combine(_app, "ClientApp", "index.html")), Is.EqualTo("original-html"));
            Assert.That(File.Exists(Path.Combine(_app, "new-asset.txt")), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(_app, "user-settings.db")), Is.EqualTo("preserved-user-data"));
            Assert.That(tx.State, Is.EqualTo("RolledBack"));
            Assert.That(File.Exists(Path.Combine(tx.BackupDirectory, "pending.flag")), Is.False);
        }

        [Test]
        public void CommitRequiresAppliedHealthyReleaseAndRetainsBackup()
        {
            using var tx = UpdateFileTransaction.Prepare(_stage, _app);
            Assert.Throws<InvalidOperationException>(() => tx.Commit());
            tx.Apply();
            tx.Commit();
            Assert.That(tx.State, Is.EqualTo("Committed"));
            Assert.That(File.Exists(Path.Combine(tx.BackupDirectory, "pending.flag")), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(tx.BackupDirectory, "originals", _binary)), Is.EqualTo("original-binary"));
            Assert.Throws<InvalidOperationException>(() => tx.Rollback());
        }

        [Test]
        public void ChangedStagingFileIsRejectedAndOriginalRestored()
        {
            using var tx = UpdateFileTransaction.Prepare(_stage, _app);
            File.WriteAllText(Path.Combine(_stage, _binary), "tampered");
            Assert.Throws<IOException>(() => tx.Apply());
            tx.Rollback();
            Assert.That(File.ReadAllText(Path.Combine(_app, _binary)), Is.EqualTo("original-binary"));
        }

        [Test]
        public void DamagedBackupIsDetectedRatherThanClaimingSuccessfulRollback()
        {
            using var tx = UpdateFileTransaction.Prepare(_stage, _app);
            tx.Apply();
            File.WriteAllText(Path.Combine(tx.BackupDirectory, "originals", _binary), "corrupted");
            Assert.Throws<IOException>(() => tx.Rollback());
            Assert.That(tx.State, Is.EqualTo("RollbackFailed"));
            Assert.That(File.Exists(Path.Combine(tx.BackupDirectory, "pending.flag")), Is.True);
        }

        [Test]
        public void StalePendingUpdateBlocksNewUpdateAndAllowsOfflineRecovery()
        {
            using var tx = UpdateFileTransaction.Prepare(_stage, _app);
            tx.Apply();
            tx.Dispose(); // Simulate an updater process terminated without clearing its journal.
            Assert.Throws<InvalidOperationException>(() => UpdateFileTransaction.Prepare(_stage, _app));
            UpdateFileTransaction.RecoverOffline(_app, tx.BackupDirectory);
            Assert.That(File.ReadAllText(Path.Combine(_app, _binary)), Is.EqualTo("original-binary"));
        }

        [Test]
        public void ReleaseCannotOverwriteUpdaterBackupOrLogsDirectory()
        {
            Directory.CreateDirectory(Path.Combine(_stage, "Logs"));
            File.WriteAllText(Path.Combine(_stage, "Logs", "log.txt"), "bad");
            Assert.Throws<InvalidDataException>(() => UpdateFileTransaction.Prepare(_stage, _app));
        }

        [Test]
        public void RefusesSymlinkedDestinationPathOnUnix()
        {
            if (OperatingSystem.IsWindows()) Assert.Ignore("Unix symlink contract");
            var external = Path.Combine(_root, "external");
            Directory.CreateDirectory(external);
            var linked = Path.Combine(_app, "linked");
            Directory.CreateSymbolicLink(linked, external);
            Directory.CreateDirectory(Path.Combine(_stage, "linked"));
            File.WriteAllText(Path.Combine(_stage, "linked", "victim"), "bad");
            Assert.Throws<IOException>(() => UpdateFileTransaction.Prepare(_stage, _app));
        }

        [Test]
        public void PreservesUnixExecutePermissionAcrossUpdateAndRollback()
        {
            if (OperatingSystem.IsWindows()) Assert.Ignore("Unix mode contract");
            var destination = Path.Combine(_app, _binary);
            var before = File.GetUnixFileMode(destination);
            using var tx = UpdateFileTransaction.Prepare(_stage, _app);
            tx.Apply();
            Assert.That(File.GetUnixFileMode(destination) & UnixFileMode.UserExecute, Is.Not.EqualTo(UnixFileMode.None));
            tx.Rollback();
            Assert.That(File.GetUnixFileMode(destination), Is.EqualTo(before));
        }
    }
}
