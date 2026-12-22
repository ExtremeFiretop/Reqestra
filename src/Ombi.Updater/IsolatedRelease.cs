using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ombi.Updater
{
    // Inputs come from the broker's direct HTTPS connection to the fixed repository.
    internal sealed class IsolatedRelease
    {
        internal const long Limit = 512L * 1024 * 1024;
        internal Version Version { get; private set; }
        internal string Url { get; private set; }
        internal string Digest { get; private set; }
        internal long Size { get; private set; }

        internal static Version Parse(string value)
        {
            if (value == null || !Regex.IsMatch(value, @"\A[0-9]+\.[0-9]+\.[0-9]+\z") ||
                !System.Version.TryParse(value, out var version) || version.ToString() != value)
                throw new InvalidDataException("Expected a three-part release version.");
            return version;
        }

        internal static Version Installed(string directory)
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "version.json")));
            return Parse(json.RootElement.GetProperty("version").GetString());
        }

        internal static IsolatedRelease Select(string json, bool develop, Version current)
        {
            using var doc = JsonDocument.Parse(json);
            var candidate = doc.RootElement.EnumerateArray()
                .Where(r => !r.GetProperty("draft").GetBoolean() &&
                            r.GetProperty("prerelease").GetBoolean() == develop)
                .Select(r => new { Release = r, Tag = r.GetProperty("tag_name").GetString() })
                .Where(x => x.Tag != null && Regex.IsMatch(x.Tag, @"\Av[0-9]+\.[0-9]+\.[0-9]+\z"))
                .Select(x => new { x.Release, x.Tag, Number = Parse(x.Tag.Substring(1)) })
                .OrderByDescending(x => x.Number).FirstOrDefault();
            if (candidate == null || candidate.Number <= current)
                throw new InvalidDataException("No newer release on the configured channel.");

            var asset = candidate.Release.GetProperty("assets").EnumerateArray()
                .Single(a => a.GetProperty("name").GetString() == "win-x64.zip");
            string url = "https://github.com/ExtremeFiretop/Reqestra/releases/download/" + candidate.Tag + "/win-x64.zip";
            var digest = asset.GetProperty("digest").GetString();
            long size = asset.GetProperty("size").GetInt64();
            if (asset.GetProperty("state").GetString() != "uploaded" ||
                asset.GetProperty("browser_download_url").GetString() != url ||
                size <= 0 || size > Limit || digest == null ||
                !Regex.IsMatch(digest, @"\Asha256:[a-fA-F0-9]{64}\z"))
                throw new InvalidDataException("Untrusted release metadata.");
            return new IsolatedRelease { Version = candidate.Number, Url = url, Size = size, Digest = digest.Substring(7) };
        }

        internal void Extract(Stream file, string stage)
        {
            file.Position = 0;
            if (file.Length != Size || !string.Equals(Convert.ToHexString(SHA256.HashData(file)),
                    Digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Release digest mismatch.");

            file.Position = 0;
            using var zip = new ZipArchive(file, ZipArchiveMode.Read, true);
            long budget = 2L * 1024 * 1024 * 1024;
            if (zip.Entries.Count > 30000) throw new InvalidDataException("Too many entries.");
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName;
                if (name.StartsWith("./", StringComparison.Ordinal)) name = name.Substring(2);
                if (name == "" && entry.FullName == "./") continue;
                bool folder = name.EndsWith("/", StringComparison.Ordinal);
                if (folder) name = name.Substring(0, name.Length - 1);
                var parts = name.Split('/');
                if (parts.Any(p => p.Length == 0 || p.EndsWith(".", StringComparison.Ordinal) ||
                        p.EndsWith(" ", StringComparison.Ordinal) || p.Any(char.IsControl) ||
                        p.IndexOfAny("\\:*?\"<>|~".ToCharArray()) >= 0 ||
                        Regex.IsMatch(p, @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]) *(\.|$)", RegexOptions.IgnoreCase)) ||
                    new[] { "Logs", "TempUpdate", ".ReqestraUpdateBackups", "database.json" }
                        .Contains(parts[0], StringComparer.OrdinalIgnoreCase) ||
                    (entry.ExternalAttributes & 0xf0000000u) == 0xa0000000u ||
                    (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                    entry.Length > budget)
                    throw new InvalidDataException("Unsupported archive entry.");
                budget -= entry.Length;
                string path = Path.Combine(stage, name);
                if (folder) { Directory.CreateDirectory(path); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using var input = entry.Open();
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                CopyExact(input, output, entry.Length);
            }
            if (Installed(stage) != Version || !File.Exists(Path.Combine(stage, "Ombi.exe")) ||
                !File.Exists(Path.Combine(stage, "updater", "Ombi.Updater.exe")) ||
                !File.Exists(Path.Combine(stage, "ClientApp", "dist", "browser", "index.html")))
                throw new InvalidDataException("Incomplete or mismatched release.");
        }

        internal static void CopyExact(Stream input, Stream output, long remaining)
        {
            var buffer = new byte[81920];
            while (remaining > 0)
            {
                int n = input.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
                if (n == 0) throw new EndOfStreamException();
                output.Write(buffer, 0, n);
                remaining -= n;
            }
            if (input.ReadByte() != -1) throw new InvalidDataException("Unexpected extra bytes.");
        }
    }
}
