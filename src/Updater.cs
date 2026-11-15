using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CopyVista
{
    /// <summary>
    /// Auto-update from GitHub releases. A release is "newer" when its tag (v1.2.3) beats the running version. The installer asset
    /// (CopyVista-Setup-x.y.z.exe) is downloaded over HTTPS, checked against the SHA-256 published with the release (an asset named
    /// SHA256SUMS.txt, or "sha256: ..." in the notes), its Authenticode signature is verified if it has one, and then it runs
    /// silently with /UPDATE, which replaces the app and starts it again.
    /// For testing, COPYVISTA_UPDATE_URL can point at a feed in the same format (plain HTTP is allowed only then).
    /// </summary>
    public static class Updater
    {
        public const string DefaultFeed = "https://api.github.com/repos/getguruhat/copyvista-windows/releases/latest";

        public class Release { public Version Version; public string Tag, Page, InstallerUrl, InstallerName, Sha256, Notes; }

        /// <summary>One line per update step in %APPDATA%\CopyVista\update.log, so a failed update can be explained.</summary>
        public static void Log(string line)
        {
            try { Directory.CreateDirectory(Prefs.DataDir); File.AppendAllText(Path.Combine(Prefs.DataDir, "update.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + "\n"); } catch { }
        }

        public static string OverrideFeed { get { var v = Environment.GetEnvironmentVariable("COPYVISTA_UPDATE_URL"); return string.IsNullOrWhiteSpace(v) ? null : v; } }
        public static string Feed { get { return OverrideFeed ?? DefaultFeed; } }
        public static Version Current { get { return Assembly.GetExecutingAssembly().GetName().Version; } }

        static HttpClient Http()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("CopyVista/" + Current.ToString(3));
            h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return h;
        }

        public static bool TryVersion(string tag, out Version v)
        {
            return Version.TryParse((tag ?? "").Trim().TrimStart('v', 'V'), out v);
        }

        /// <summary>The line for our installer in a "hash  filename" checksum file (sha256sum / shasum format).</summary>
        public static string HashFromSums(string sums, string fileName)
        {
            foreach (var line in (sums ?? "").Split('\n'))
            {
                var m = Regex.Match(line.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
                if (m.Success && string.Equals(m.Groups[2].Value.Trim(), fileName, StringComparison.OrdinalIgnoreCase)) return m.Groups[1].Value.ToLowerInvariant();
            }
            return null;
        }

        /// <summary>Reads a GitHub "latest release" document. Null when it is not newer than <paramref name="current"/> or has no installer.</summary>
        public static async Task<Release> Parse(string json, Version current, Func<string, Task<string>> fetchText)
        {
            var d = Json.Obj(Json.Parse(json)); if (d == null) throw new Exception("The update feed isn't valid JSON.");
            Version v; if (!TryVersion(Json.Str(d, "tag_name"), out v)) throw new Exception("The update feed has no version.");
            if (v <= current) return null;
            var assets = (Json.Arr(d.ContainsKey("assets") ? d["assets"] : null) ?? new List<object>()).Select(Json.Obj).Where(a => a != null).ToList();
            var inst = assets.FirstOrDefault(a => Regex.IsMatch(Json.Str(a, "name") ?? "", @"^CopyVista-Setup-.*\.exe$", RegexOptions.IgnoreCase));
            if (inst == null) return null;
            var rel = new Release { Version = v, Tag = Json.Str(d, "tag_name"), Page = Json.Str(d, "html_url"), Notes = Json.Str(d, "body"),
                InstallerUrl = Json.Str(inst, "browser_download_url"), InstallerName = Json.Str(inst, "name") };
            var sums = assets.FirstOrDefault(a => string.Equals(Json.Str(a, "name"), "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase));
            if (sums != null) rel.Sha256 = HashFromSums(await fetchText(Json.Str(sums, "browser_download_url")), rel.InstallerName);
            if (rel.Sha256 == null)
            {
                var m = Regex.Match(rel.Notes ?? "", @"sha256:\s*`?([0-9a-fA-F]{64})", RegexOptions.IgnoreCase);
                if (m.Success) rel.Sha256 = m.Groups[1].Value.ToLowerInvariant();
            }
            return rel;
        }

        /// <summary>Asks the feed whether a newer release exists. Throws on network or format problems.</summary>
        public static async Task<Release> Check()
        {
            using (var http = Http())
            {
                var json = await http.GetStringAsync(Feed);
                return await Parse(json, Current, url => http.GetStringAsync(url));
            }
        }

        public static string Sha256Of(string file)
        {
            using (var sha = SHA256.Create()) using (var s = File.OpenRead(file)) return string.Concat(sha.ComputeHash(s).Select(b => b.ToString("x2")));
        }

        /// <summary>Null when the file is unsigned or validly signed; an error message when a signature is present but not valid.</summary>
        public static string SignatureProblem(string file)
        {
            string err;
            var o = Proc.Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"$s = Get-AuthenticodeSignature -LiteralPath '" + file.Replace("'", "''") + "'; $s.Status.ToString()\"", 30000, out err);
            var status = (o ?? "").Trim();
            return status == "NotSigned" || status == "Valid" ? null : "The installer's signature is " + (status.Length > 0 ? status : "unreadable") + ".";
        }

        public static async Task<string> Download(Release r, Action<int> progress)
        {
            bool testFeed = OverrideFeed != null;
            if (!testFeed && !r.InstallerUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new Exception("The update isn't served over HTTPS.");
            if (string.IsNullOrEmpty(r.Sha256)) throw new Exception("The release has no SHA-256 checksum (add a SHA256SUMS.txt asset), so it can't be verified.");
            var dir = Path.Combine(Path.GetTempPath(), "CopyVista-update"); Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, r.InstallerName);
            using (var http = Http())
            {
                http.Timeout = TimeSpan.FromMinutes(10);
                using (var resp = await http.GetAsync(r.InstallerUrl, HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    long total = resp.Content.Headers.ContentLength ?? -1, got = 0;
                    using (var src = await resp.Content.ReadAsStreamAsync()) using (var dst = File.Create(file))
                    {
                        var buf = new byte[81920]; int n, last = -1;
                        while ((n = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                        {
                            await dst.WriteAsync(buf, 0, n); got += n;
                            if (total > 0 && progress != null) { int pct = (int)(got * 100 / total); if (pct != last) { last = pct; progress(pct); } }
                        }
                    }
                }
            }
            var actual = Sha256Of(file);
            if (!string.Equals(actual, r.Sha256, StringComparison.OrdinalIgnoreCase)) { try { File.Delete(file); } catch { } throw new Exception("The download doesn't match its checksum, so it was discarded."); }
            var bad = SignatureProblem(file);
            if (bad != null) { try { File.Delete(file); } catch { } throw new Exception(bad); }
            return file;
        }

        /// <summary>Runs the installer silently. The installer ends this process, replaces the exe and starts the new version.</summary>
        public static void Launch(string installer)
        {
            Process.Start(new ProcessStartInfo(installer, "/S /UPDATE") { UseShellExecute = false });
        }
    }
}
