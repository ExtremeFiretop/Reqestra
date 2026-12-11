#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

namespace Ombi.Updater
{
    /// <summary>
    /// Restorable, per-file update transaction. Only release-owned paths are modified;
    /// existing application data and files absent from the release are untouched.
    /// Backup copies are verified BEFORE shutdown. A retained manifest permits an
    /// operator to recover after an unexpected host shutdown.
    /// </summary>
    public sealed class UpdateFileTransaction : IDisposable
    {
        private const string BackupFolderName = ".ReqestraUpdateBackups";
        private static readonly string[] ProtectedNames = { "TempUpdate", "Logs", BackupFolderName };
        private readonly string _application;
        private readonly string _stage;
        private readonly string _backup;
        private readonly Manifest _manifest;
        private readonly FileStream? _updateLock;

        private UpdateFileTransaction(string application, string stage, string backup, Manifest manifest, FileStream? updateLock = null)
        {
            _application = application;
            _stage = stage;
            _backup = backup;
            _manifest = manifest;
            _updateLock = updateLock;
        }

        public void Dispose() => _updateLock?.Dispose();

        public string BackupDirectory => _backup;
        public string State => _manifest.State;

        public static UpdateFileTransaction Prepare(string stageDirectory, string applicationDirectory)
        {
            var application = Path.GetFullPath(applicationDirectory);
            var stage = Path.GetFullPath(stageDirectory);
            if (string.Equals(application.TrimEnd(Path.DirectorySeparatorChar),
                              stage.TrimEnd(Path.DirectorySeparatorChar), PathComparison))
            {
                throw new InvalidOperationException("The update staging directory cannot be the live installation.");
            }
            if (!Directory.Exists(application) || !Directory.Exists(stage))
            {
                throw new DirectoryNotFoundException("Application or update staging directory not found.");
            }
            CheckForLinks(application, application);
            CheckForLinks(stage, stage);
            var backupRoot = Path.Combine(application, BackupFolderName);
            Directory.CreateDirectory(backupRoot);
            CheckForLinks(application, backupRoot);
            // Held for the lifetime of the native installer; another updater may not
            // simultaneously prepare/modify this installation, even if Quartz queues it.
            var lockFile = new FileStream(Path.Combine(backupRoot, "update.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            string? backup = null;
            try
            {
                if (Directory.EnumerateDirectories(backupRoot).Any(dir =>
                {
                    CheckForLinks(backupRoot, dir);
                    return File.Exists(Path.Combine(dir, "pending.flag"));
                }))
                    throw new InvalidOperationException(
                        "An interrupted update backup exists. Perform offline recovery before starting another update.");
                var id = Guid.NewGuid().ToString("N");
                backup = Path.Combine(backupRoot, id);
                Directory.CreateDirectory(Path.Combine(backup, "originals"));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(backupRoot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                File.SetUnixFileMode(backup, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                File.SetUnixFileMode(Path.Combine(backup, "originals"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
                var manifest = new Manifest { State = "Prepared" };
                foreach (var source in EnumerateSafeFiles(stage))
                {
                    var relative = Path.GetRelativePath(stage, source);
                    var rootComponent = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
                    if (ProtectedNames.Contains(rootComponent, StringComparer.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException("The release contains a protected application directory.");
                    }
                    var target = SafeTarget(application, relative);
                    var exists = File.Exists(target);
                    var item = new Entry
                    {
                        Path = relative,
                        Existing = exists,
                        TargetHash = Hash(source),
                        PreviousHash = exists ? Hash(target) : null,
                        OriginalUnixMode = exists && !OperatingSystem.IsWindows()
                            ? (int)File.GetUnixFileMode(target) : null
                    };
                    if (exists)
                    {
                        var original = Path.Combine(backup, "originals", relative);
                        Directory.CreateDirectory(Path.GetDirectoryName(original)!);
                        File.Copy(target, original, false);
                        if (Hash(original) != item.PreviousHash)
                        {
                            throw new IOException("Backup checksum verification failed: " + relative);
                        }
                    }
                    manifest.Files.Add(item);
                }
                if (manifest.Files.Count == 0 || !manifest.Files.Any(e =>
                        string.Equals(e.Path, OperatingSystem.IsWindows() ? "Ombi.exe" : "Ombi", StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidDataException("The release is missing the main Reqestra executable.");
                }
                var transaction = new UpdateFileTransaction(application, stage, backup, manifest, lockFile);
                transaction.SaveManifest();
                return transaction;
            }
            catch
            {
                lockFile.Dispose();
                if (backup != null && Directory.Exists(backup))
                    Directory.Delete(backup, true);
                throw;
            }
        }

        public void Apply()
        {
            if (_manifest.State != "Prepared")
                throw new InvalidOperationException("Update must be prepared before applying.");
            _manifest.State = "Applying";
            SaveManifest();
            File.WriteAllText(Path.Combine(_backup, "pending.flag"), "Recovery required if the updater terminates unexpectedly.");
            foreach (var file in _manifest.Files)
            {
                var source = SafeTarget(_stage, file.Path);
                if (Hash(source) != file.TargetHash)
                    throw new IOException("Staged release changed after backup preparation: " + file.Path);
                var destination = SafeTarget(_application, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                Replace(source, destination, file.TargetHash);
            }
            _manifest.State = "Restarting";
            SaveManifest();
        }

        public void Commit()
        {
            if (_manifest.State != "Restarting")
                throw new InvalidOperationException("Cannot commit before restart verification.");
            _manifest.State = "Committed";
            SaveManifest();
            File.Delete(Path.Combine(_backup, "pending.flag"));
            // Intentionally retain a verified rollback snapshot for operator recovery.
        }

        public void Rollback()
        {
            if (_manifest.State == "Committed")
                throw new InvalidOperationException("An accepted update requires explicit offline recovery.");
            _manifest.State = "RollingBack";
            SaveManifest();
            try
            {
                foreach (var file in _manifest.Files.AsEnumerable().Reverse())
                {
                    var destination = SafeTarget(_application, file.Path);
                    if (file.Existing)
                    {
                        var original = Path.Combine(_backup, "originals", file.Path);
                        if (!File.Exists(original) || Hash(original) != file.PreviousHash)
                            throw new IOException("Original backup is missing or damaged: " + file.Path);
                        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                        Replace(original, destination, file.PreviousHash!);
                        if (!OperatingSystem.IsWindows() && file.OriginalUnixMode.HasValue)
                            File.SetUnixFileMode(destination, (UnixFileMode)file.OriginalUnixMode.Value);
                    }
                    else if (File.Exists(destination))
                    {
                        File.Delete(destination);
                    }
                }
                _manifest.State = "RolledBack";
                SaveManifest();
                File.Delete(Path.Combine(_backup, "pending.flag"));
            }
            catch
            {
                _manifest.State = "RollbackFailed";
                SaveManifest();
                throw;
            }
        }

        /// <summary>For offline/manual recovery after an interrupted update. Stop the app first.</summary>
        public static void RecoverOffline(string applicationDirectory, string backupDirectory)
        {
            var app = Path.GetFullPath(applicationDirectory);
            var backup = Path.GetFullPath(backupDirectory);
            var root = Path.GetFullPath(Path.Combine(app, BackupFolderName));
            if (!backup.StartsWith(root + Path.DirectorySeparatorChar, PathComparison))
                throw new InvalidOperationException("Backup directory is outside the Reqestra update backup root.");
            CheckForLinks(app, backup);
            if (!File.Exists(Path.Combine(backup, "pending.flag")))
                throw new InvalidOperationException("Not a pending Reqestra updater backup.");
            using var updateLock = new FileStream(Path.Combine(root, "update.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(Path.Combine(backup, "manifest.json")))
                ?? throw new InvalidDataException("Missing recovery manifest.");
            new UpdateFileTransaction(app, app, backup, manifest).Rollback();
        }

        private void SaveManifest()
        {
            var file = Path.Combine(_backup, "manifest.json");
            var temporary = file + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_manifest, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, file, true);
        }

        private static IEnumerable<string> EnumerateSafeFiles(string root)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                var directory = pending.Pop();
                CheckForLinks(root, directory);
                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    CheckForLinks(root, file);
                    yield return file;
                }
                foreach (var child in Directory.EnumerateDirectories(directory))
                {
                    CheckForLinks(root, child);
                    pending.Push(child);
                }
            }
        }

        private static string SafeTarget(string root, string relative)
        {
            if (Path.IsPathRooted(relative)) throw new InvalidDataException("Absolute update path.");
            var full = Path.GetFullPath(Path.Combine(root, relative));
            if (!full.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, PathComparison))
                throw new InvalidDataException("Update path escapes installation.");
            CheckForLinks(root, full);
            return full;
        }

        private static void CheckForLinks(string root, string path)
        {
            // Never traverse reparse points / Unix symlinks, even through ancestor directories.
            var current = Path.GetFullPath(root);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked application/staging root is not supported: " + current);
            var relative = Path.GetRelativePath(current, Path.GetFullPath(path));
            if (relative == ".") return;
            foreach (var component in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            {
                current = Path.Combine(current, component);
                if (File.Exists(current) || Directory.Exists(current))
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Update path contains a symlink or reparse point: " + current);
                }
            }
        }

        private static void Replace(string source, string destination, string checksum)
        {
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                var temporary = destination + ".reqestra-install-" + Guid.NewGuid().ToString("N");
                try
                {
                    File.Copy(source, temporary, false);
                    if (!OperatingSystem.IsWindows())
                        File.SetUnixFileMode(temporary, File.GetUnixFileMode(source));
                    if (Hash(temporary) != checksum)
                        throw new IOException("Update copy checksum verification failed: " + destination);
                    File.Move(temporary, destination, true);
                    if (Hash(destination) != checksum)
                        throw new IOException("Installed file checksum verification failed: " + destination);
                    return;
                }
                catch (IOException) when (attempt < 3)
                {
                    Thread.Sleep(attempt * 1000);
                }
                finally
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
            }
        }

        private static string Hash(string path)
        {
            using var file = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(file));
        }

        private static StringComparison PathComparison => OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        public sealed class Manifest
        {
            public string State { get; set; } = "Prepared";
            public List<Entry> Files { get; set; } = new();
        }
        public sealed class Entry
        {
            public string Path { get; set; } = string.Empty;
            public bool Existing { get; set; }
            public string TargetHash { get; set; } = string.Empty;
            public string? PreviousHash { get; set; }
            public int? OriginalUnixMode { get; set; }
        }
    }
}
