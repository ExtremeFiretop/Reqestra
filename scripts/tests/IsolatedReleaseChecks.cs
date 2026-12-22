using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Ombi.Updater;

public static class IsolatedReleaseChecks
{
    private static int checks;
    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or FormatException)
        {
            checks++;
            return;
        }
        throw new Exception("Unexpected acceptance at check " + checks);
    }

    private static MemoryStream Package(string extra = null, string version = "4.75.7")
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (string path in new[] { "./Ombi.exe", "updater/Ombi.Updater.exe", "ClientApp/dist/browser/index.html", "version.json", extra })
            {
                if (path == null) continue;
                using var writer = new StreamWriter(zip.CreateEntry(path).Open());
                writer.Write(JsonSerializer.Serialize(new { version }));
            }
        }
        return stream;
    }

    private static string Metadata(MemoryStream file) => JsonSerializer.Serialize(new[] {
        new { draft = false, prerelease = true, tag_name = "v4.75.7", assets = new[] {
            new { name = "win-x64.zip", state = "uploaded", size = file.Length,
                browser_download_url = "https://github.com/ExtremeFiretop/Reqestra/releases/download/v4.75.7/win-x64.zip",
                digest = "sha256:" + Convert.ToHexString(SHA256.HashData(file.ToArray())) }
        } }
    });

    public static int Run()
    {
        checks = 0;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var current = new Version(4,75,6);
            using var file = Package();
            string json = Metadata(file);
            var release = IsolatedRelease.Select(json, true, current);
            Reject(() => IsolatedRelease.Select(json, false, current));
            Reject(() => IsolatedRelease.Select(json, true, new Version(4,75,7)));
            Reject(() => IsolatedRelease.Select(json, true, new Version(4,75,8)));
            Reject(() => IsolatedRelease.Select(json.Replace("github.com", "example.invalid"), true, current));
            Reject(() => IsolatedRelease.Select(json.Replace("sha256:", ""), true, current));
            Reject(() => IsolatedRelease.Select(json.Replace("win-x64", "win-x86"), true, current));
            Reject(() => IsolatedRelease.Select(json.Replace("false", "true"), true, current));
            var stable = IsolatedRelease.Select(json.Replace("true", "false"), false, current);
            stable.Extract(file, root.CreateSubdirectory("valid").FullName);
            checks++;
            file.Position = 0;
            file.WriteByte(0);
            Reject(() => release.Extract(file, root.CreateSubdirectory("tamper").FullName));
            using var wrong = Package(null, "4.75.5");
            Reject(() => IsolatedRelease.Select(Metadata(wrong), true, current).Extract(wrong, root.CreateSubdirectory("wrong").FullName));
            foreach (var extra in new[] { "../escape", "/root", "C:/drive", @"a\b", "a:b", "foo./bad", "NUL",
                "Logs/file", "database.json", ".ReqestraUpdateBackups/a", "Ombi.exe" })
            {
                using var bad = Package(extra);
                var stage = root.CreateSubdirectory(Guid.NewGuid().ToString("N"));
                Reject(() => IsolatedRelease.Select(Metadata(bad), true, current).Extract(bad, stage.FullName));
            }
            if (File.Exists(Path.Combine(root.FullName, "escape"))) throw new Exception("Escaped stage");
            // Run the real file transaction on disposable files. Never start binaries or services.
            var app = root.CreateSubdirectory("app").FullName;
            var good = Path.Combine(root.FullName, "valid");
            string exe = OperatingSystem.IsWindows() ? "Ombi.exe" : "Ombi";
            if (!OperatingSystem.IsWindows()) File.Copy(Path.Combine(good, "Ombi.exe"), Path.Combine(good, exe));
            var original = Path.Combine(app, exe);
            File.WriteAllText(original, "previous");
            string backup;
            using (var transaction = UpdateFileTransaction.Prepare(good, app))
            {
                backup = transaction.BackupDirectory;
                transaction.Apply();
                if (IsolatedRelease.Installed(app) != release.Version) throw new Exception("Install failed");
                checks++;
            }
            Reject(() => UpdateFileTransaction.Prepare(good, app).Dispose());
            UpdateFileTransaction.RecoverOffline(app, backup);
            if (File.ReadAllText(original) != "previous" || File.Exists(Path.Combine(app, "version.json")))
                throw new Exception("Offline recovery failed");
            checks++;
            using (var transaction = UpdateFileTransaction.Prepare(good, app))
            {
                File.WriteAllText(Path.Combine(good, exe), "changed after preparation");
                Reject(() => transaction.Apply());
                transaction.Rollback();
                if (File.ReadAllText(original) != "previous") throw new Exception("Rollback failed");
                checks++;
            }
            return checks;
        }
        finally { root.Delete(true); }
    }
}
