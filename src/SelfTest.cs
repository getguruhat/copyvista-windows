using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CopyVista
{
    /// <summary>Built-in checks, run on the target PC:
    ///   CopyVista.exe --selftest dir   logic, OCR, redaction, presets, window capture, MCP protocol, UI renders
    ///   CopyVista.exe --e2e dir        drives the real capture overlay with simulated mouse and keyboard, plus the AI-tool request flow
    /// Results go to dir\results.json (and log); PNGs of what was rendered go to dir.</summary>
    static class SelfTest
    {
        static readonly List<object> Results = new List<object>();
        static string outDir; static int failed;
        static TextWriter log;

        static void Say(string s) { Console.WriteLine(s); log.WriteLine(s); log.Flush(); }

        static async Task T(string name, Func<Task<object>> fn)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var detail = await fn();
                Results.Add(new Dictionary<string, object> { { "name", name }, { "ok", true }, { "ms", sw.ElapsedMilliseconds }, { "detail", detail } });
                Say("PASS  " + name + (detail != null ? "  " + Json.Stringify(detail) : ""));
            }
            catch (Exception e)
            {
                failed++;
                Results.Add(new Dictionary<string, object> { { "name", name }, { "ok", false }, { "ms", sw.ElapsedMilliseconds }, { "detail", e.Message } });
                Say("FAIL  " + name + "  " + e.Message);
            }
        }

        static Task<object> Sync(Func<object> f) { return Task.FromResult(f()); }
        static void Assert(bool cond, string msg = "assertion failed") { if (!cond) throw new Exception(msg); }
        static void SavePng(string name, Image img) { img.Save(Path.Combine(outDir, name), ImageFormat.Png); }

        public static int Run(string flag, string dir)
        {
            outDir = dir; Directory.CreateDirectory(dir);
            log = new StreamWriter(Path.Combine(dir, "selftest.log"), false, new UTF8Encoding(false));
            var host = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000), Size = new Size(1, 1) };
            host.Shown += async (s, e) =>
            {
                Say("CopyVista " + AppInfo.Version + " " + flag + " on .NET Framework " + Environment.Version + ", " + (Environment.Is64BitProcess ? "64" : "32") + "-bit, output " + dir);
                try
                {
                    if (flag == "--e2e") await E2E();
                    else { await Logic(); await UpdaterChecks(); await Images(); await Windows(); await Mcp(); await Renders(); }
                }
                catch (Exception ex) { failed++; Results.Add(new Dictionary<string, object> { { "name", "harness" }, { "ok", false }, { "detail", ex.ToString() } }); Say("HARNESS ERROR " + ex); }
                File.WriteAllText(Path.Combine(dir, flag == "--e2e" ? "results-e2e.json" : "results.json"),
                    Json.Pretty(new Dictionary<string, object> { { "flag", flag }, { "passed", Results.Count - failed }, { "failed", failed }, { "results", Results } }));
                Say("\n" + (Results.Count - failed) + " passed, " + failed + " failed");
                log.Flush();
                Environment.ExitCode = failed > 0 ? 1 : 0;
                host.Close(); Application.ExitThread();
            };
            Application.Run(host);
            return Environment.ExitCode;
        }

        // ---------------------------------------------------------------- logic

        static async Task Logic()
        {
            await T("namer: names from text and app, picks a category", () => Sync(() =>
            {
                string n, c; Namer.Analyze("Acme invoice 4821\ntotal due $128.50\n12", "Microsoft Edge", out n, out c);
                Assert(n.Contains("Acme invoice 4821"), n);
                string en, ec; Namer.Analyze("Unhandled exception: module not found", "Windows Terminal", out en, out ec);
                Assert(ec == "Errors", ec);
                string xn, xc; Namer.Analyze("", null, out xn, out xc); Assert(xn == "Screenshot", "empty");
                return new Dictionary<string, object> { { "name", n }, { "category", c }, { "errorCategory", ec } };
            }));

            await T("saver: sanitizes names for Windows", () => Sync(() =>
            {
                Assert(Saver.Sanitize("a/b\\c:d*e?\"f<g>h|i") == "a b c d e f g h i", "bad chars");
                Assert(Saver.Sanitize("CON") == "CON file", "reserved");
                Assert(Saver.Sanitize(new string('x', 200)).Length <= 70, "length");
                Assert(Saver.Sanitize("...  name. ") == "name", "trim");
                Assert(System.Text.RegularExpressions.Regex.IsMatch(Saver.TimestampName(), @"^Screenshot \d{4}-\d{2}-\d{2} at \d{2}\.\d{2}\.\d{2}$"), "timestamp");
                return null;
            }));

            await T("redactor: emails, cards (Luhn), secrets, phones, literals", () => Sync(() =>
            {
                Func<string, string[], string[], string> m = (t, k, l) => string.Join("|", Redactor.Matches(t, k, l ?? new string[0]).Select(x => x.Kind + ":" + t.Substring(x.Start, x.End - x.Start)));
                Assert(m("mail jane.doe@example.com now", new[] { "email" }, null) == "email:jane.doe@example.com", "email");
                Assert(m("card 4242 4242 4242 4242 ok", new[] { "cards" }, null) != "", "valid card");
                Assert(m("card 4242 4242 4242 4241 ok", new[] { "cards" }, null) == "", "invalid Luhn must not match");
                Assert(m("ghp_abcdefghijklmnopqrstuvwxyz0123456789", new[] { "secrets" }, null) != "", "github token");
                Assert(m("password=hunter2hunter2", new[] { "secrets" }, null) != "", "password=");
                Assert(m("call +1 (415) 555-0132", new[] { "phone" }, null) != "", "phone");
                Assert(m("Hello Project Falcon", new string[0], new[] { "project falcon" }) == "text:Project Falcon", "literal");
                Assert(string.Join(",", Redactor.KindsFrom(true)) == "email,secrets,cards" && Redactor.KindsFrom("all").Count == 4, "kindsFrom");
                Assert(Redactor.Luhn("4242424242424242") && !Redactor.Luhn("4242424242424241"), "luhn");
                return null;
            }));

            await T("presets: built-ins, override rules, save and delete", () => Sync(() =>
            {
                Assert(Presets.Find("docs-light").Value.Value.Background == "#f4f1ea", "docs-light");
                var req = new Dictionary<string, object> { { "padding", 10 } };
                Presets.Apply("docs-dark", req);
                Assert((int)req["padding"] == 10 && (string)req["background"] == "#1a1b26" && (bool)req["shadow"], "explicit value wins, rest filled");
                var k = Presets.Save("Docs Site!", new Preset { Padding = 12, Shadow = false });
                Assert(k == "docs-site", "key " + k);
                Assert(Presets.Names().Contains("docs-site"), "listed");
                Assert(Presets.Remove("docs-site") && !Presets.Remove("docs-site"), "delete once");
                Presets.Save("docs-light", new Preset { Padding = 1 });
                Assert(Presets.Find("docs-light").Value.Value.Padding == 1, "replaced built-in");
                Presets.Remove("docs-light");
                Assert(Presets.Find("docs-light").Value.Value.Padding == 64, "built-in restored");
                return null;
            }));

            await T("index: search ranks name over text and filters", () => Sync(() =>
            {
                var now = DateTime.UtcNow; var old = now.AddDays(-40);
                Func<string, string, string, string, string, DateTime, Index.Entry> E = (id, name, cat, app, text, d) => new Index.Entry { Id = id, Path = id, Name = name, Category = cat, App = app, Text = text, Date = d, Width = 1, Height = 1 };
                var all = new List<Index.Entry> { E("1", "Acme invoice 4821", "Documents", "Edge", "total due", now), E("2", "Build error", "Errors", "Code", "invoice 4821 failed", now), E("3", "Old shot", "Other", "Code", "nothing", old) };
                var hits = Index.Search(all, "invoice 4821", null, null, null, 10);
                Assert(hits.Count == 2 && hits[0].Entry.Id == "1", "ranking");
                Assert(Index.Search(all, "", null, null, 7, 10).Count == 2, "days filter");
                Assert(Index.Search(all, "", "code", null, null, 10).Count == 2, "app filter");
                Assert(Index.Search(all, "zzz", null, null, null, 10).Count == 0, "no match");
                Assert(Index.Search(all, "invoice", null, "errors", null, 10)[0].Snippet.Contains("invoice"), "snippet");
                return null;
            }));
        }

        static async Task UpdaterChecks()
        {
            await T("updater: versions, checksum files, feed parsing", async () =>
            {
                Version v; Assert(Updater.TryVersion("v1.2.3", out v) && v == new Version(1, 2, 3), "tag parse");
                Assert(Updater.HashFromSums(new string('a', 64) + "  CopyVista-Setup-1.2.3.exe\n" + new string('b', 64) + " *other.exe\n", "CopyVista-Setup-1.2.3.exe") == new string('a', 64), "sums line");
                Assert(Updater.HashFromSums("garbage", "x.exe") == null, "no sums");
                Func<string, Task<string>> fetch = u => Task.FromResult(new string('c', 64) + "  CopyVista-Setup-9.9.9.exe\n");
                string feed = "{\"tag_name\":\"v9.9.9\",\"html_url\":\"https://x/y\",\"body\":\"notes\",\"assets\":[{\"name\":\"CopyVista-Setup-9.9.9.exe\",\"browser_download_url\":\"https://x/s.exe\"},{\"name\":\"SHA256SUMS.txt\",\"browser_download_url\":\"https://x/sums\"}]}";
                var r = await Updater.Parse(feed, new Version(1, 1, 0), fetch);
                Assert(r != null && r.Version == new Version(9, 9, 9) && r.Sha256 == new string('c', 64) && r.InstallerName == "CopyVista-Setup-9.9.9.exe", "newer release");
                Assert(await Updater.Parse(feed, new Version(9, 9, 9), fetch) == null, "same version is not an update");
                Assert(await Updater.Parse(feed.Replace("CopyVista-Setup-9.9.9.exe", "other.zip"), new Version(1, 1, 0), fetch) == null, "no installer asset");
                var inBody = await Updater.Parse(feed.Replace("\"body\":\"notes\"", "\"body\":\"sha256: " + new string('d', 64) + "\"").Replace("SHA256SUMS.txt", "x.txt"), new Version(1, 1, 0), u => Task.FromResult("nothing"));
                Assert(inBody != null && inBody.Sha256 == new string('d', 64), "checksum in the notes");
                return null;
            });

            await T("updater: downloads over HTTP from a local feed, verifies checksum, rejects tampering", async () =>
            {
                var payload = File.ReadAllBytes(Assembly.GetExecutingAssembly().Location); // a real, unsigned executable
                var good = Updater.Sha256Of(WriteTemp(payload));
                var listener = new System.Net.HttpListener(); int port = 49200 + new Random().Next(0, 500);
                listener.Prefixes.Add("http://127.0.0.1:" + port + "/"); listener.Start();
                var serve = Task.Run(async () =>
                {
                    while (listener.IsListening)
                    {
                        System.Net.HttpListenerContext ctx; try { ctx = await listener.GetContextAsync(); } catch { return; }
                        byte[] body; var path = ctx.Request.Url.AbsolutePath;
                        if (path == "/latest.json") body = Encoding.UTF8.GetBytes("{\"tag_name\":\"v9.9.9\",\"html_url\":\"http://x\",\"assets\":[{\"name\":\"CopyVista-Setup-9.9.9.exe\",\"browser_download_url\":\"http://127.0.0.1:" + port + "/setup.exe\"},{\"name\":\"SHA256SUMS.txt\",\"browser_download_url\":\"http://127.0.0.1:" + port + "/sums\"}]}");
                        else if (path == "/sums") body = Encoding.UTF8.GetBytes(good + "  CopyVista-Setup-9.9.9.exe\n");
                        else body = payload;
                        ctx.Response.ContentLength64 = body.Length; await ctx.Response.OutputStream.WriteAsync(body, 0, body.Length); ctx.Response.Close();
                    }
                });
                var old = Environment.GetEnvironmentVariable("COPYVISTA_UPDATE_URL");
                try
                {
                    Environment.SetEnvironmentVariable("COPYVISTA_UPDATE_URL", "http://127.0.0.1:" + port + "/latest.json");
                    var rel = await Updater.Check(); Assert(rel != null && rel.Version == new Version(9, 9, 9), "feed found the newer release");
                    int lastPct = 0; var file = await Updater.Download(rel, p => lastPct = p);
                    Assert(File.Exists(file) && Updater.Sha256Of(file) == good, "downloaded file matches"); Assert(lastPct == 100, "progress reached " + lastPct);
                    Assert(Updater.SignatureProblem(file) == null, "an unsigned file passes the signature check (hash is what protects it)");
                    rel.Sha256 = new string('0', 64);
                    try { await Updater.Download(rel, null); Assert(false, "tampered download was accepted"); } catch (Exception e) { Assert(e.Message.Contains("checksum"), e.Message); }
                    rel.Sha256 = null;
                    try { await Updater.Download(rel, null); Assert(false, "download without checksum was accepted"); } catch (Exception e) { Assert(e.Message.Contains("checksum"), e.Message); }
                    return new Dictionary<string, object> { { "bytes", payload.Length } };
                }
                finally { Environment.SetEnvironmentVariable("COPYVISTA_UPDATE_URL", old); listener.Stop(); }
            });
        }

        static string WriteTemp(byte[] data) { var f = Path.Combine(Path.GetTempPath(), "cv-" + Guid.NewGuid().ToString("N") + ".bin"); File.WriteAllBytes(f, data); return f; }

        // ---------------------------------------------------------------- images, OCR, redaction

        public static Bitmap TextImage(string[] lines, int w, int h, float size)
        {
            var b = new Bitmap(w, h);
            using (var g = Graphics.FromImage(b))
            using (var f = new Font("Segoe UI", size, GraphicsUnit.Pixel))
            {
                g.Clear(Color.White); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                for (int i = 0; i < lines.Length; i++) g.DrawString(lines[i], f, Brushes.Black, 24, 20 + i * size * 1.6f);
            }
            return b;
        }

        /// <summary>A clear subject on a plain background: a red apple with a leaf on a pale blue gradient.</summary>
        public static void DrawSubject(Graphics g, int w, int h)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var bg = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(214, 232, 247), Color.FromArgb(240, 246, 252), 90f)) g.FillRectangle(bg, 0, 0, w, h);
            float d = Math.Min(w, h) * 0.62f, x = (w - d) / 2, y = (h - d) / 2 + h * 0.04f;
            using (var b = new System.Drawing.Drawing2D.PathGradientBrush(new[] { new PointF(x, y), new PointF(x + d, y), new PointF(x + d, y + d), new PointF(x, y + d) }))
            using (var path = new System.Drawing.Drawing2D.GraphicsPath())
            {
                path.AddEllipse(x, y, d, d);
                using (var pg = new System.Drawing.Drawing2D.PathGradientBrush(path) { CenterColor = Color.FromArgb(240, 80, 70), SurroundColors = new[] { Color.FromArgb(150, 20, 25) }, CenterPoint = new PointF(x + d * 0.38f, y + d * 0.35f) }) g.FillPath(pg, path);
            }
            using (var stem = new Pen(Color.FromArgb(90, 55, 30), d * 0.04f)) g.DrawLine(stem, x + d / 2, y + d * 0.04f, x + d / 2 + d * 0.05f, y - d * 0.14f);
            using (var leaf = new SolidBrush(Color.FromArgb(70, 160, 70))) g.FillEllipse(leaf, x + d / 2 + d * 0.04f, y - d * 0.2f, d * 0.26f, d * 0.12f);
        }

        static async Task Images()
        {
            var lines = new[] { "Acme invoice 4821 total due $128.50", "Contact: jane.doe@example.com", "Card 4242 4242 4242 4242", "Token ghp_1234567890abcdefABCDEF1234567890" };
            byte[] png;
            using (var img = TextImage(lines, 1100, 330, 30)) { png = Gfx.Png(img); SavePng("redact-before.png", img); }

            await T("OCR: Windows text recognition reads a rendered image", async () =>
            {
                var status = await Ocr.Status(); Assert(status.StartsWith("Windows text recognition ready"), status);
                var r = await Ocr.Recognize(png); Assert(r.Error == null, r.Error);
                var text = Ocr.TextOf(r); Assert(System.Text.RegularExpressions.Regex.IsMatch(text, "invoice", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && text.Contains("4821"), "text was: " + text);
                return new Dictionary<string, object> { { "lang", r.Lang }, { "lines", r.Lines.Count }, { "sample", text.Split('\n')[0] } };
            });

            await T("redaction: paints boxes, re-reads, nothing sensitive remains", async () =>
            {
                var r = await Redactor.Redact(png, Redactor.DefaultKinds.ToList(), new List<string>());
                File.WriteAllBytes(Path.Combine(outDir, "redact-after.png"), r.Png);
                Assert(r.Total >= 3, "expected at least 3 boxes (email, card, token), got " + Json.Stringify(r.Counts));
                Assert(r.Remaining == 0, r.Remaining + " matches still readable");
                return new Dictionary<string, object> { { "counts", r.Counts }, { "remaining", r.Remaining } };
            });

            await T("cutout: u2netp (Windows ML) separates a subject from its background", async () =>
            {
                using (var src = new Bitmap(480, 360)) using (var g = Graphics.FromImage(src))
                {
                    DrawSubject(g, 480, 360); SavePng("cutout-input.png", src);
                    var sw = Stopwatch.StartNew();
                    using (var res = await Cutout.Remove(src))
                    {
                        Assert(res != null, "no subject found in an image with an obvious subject");
                        int centre = res.GetPixel(240, 190).A, corner = res.GetPixel(6, 6).A, corner2 = res.GetPixel(473, 353).A;
                        using (var preview = new Bitmap(480, 360)) using (var pg = Graphics.FromImage(preview)) { pg.Clear(Color.FromArgb(255, 0, 255)); pg.DrawImage(res, 0, 0); SavePng("cutout-result.png", preview); }
                        res.Save(Path.Combine(outDir, "cutout-transparent.png"), ImageFormat.Png);
                        Assert(centre > 220, "subject centre should be opaque, alpha=" + centre);
                        Assert(corner < 40 && corner2 < 40, "background corners should be transparent, alpha=" + corner + "," + corner2);
                        return new Dictionary<string, object> { { "centreAlpha", centre }, { "cornerAlpha", corner }, { "ms", sw.ElapsedMilliseconds } };
                    }
                }
            });

            await T("window compose: docs-light look (background, padding, shadow, rounded)", () => Sync(() =>
            {
                using (var src = new Bitmap(400, 300)) using (var g = Graphics.FromImage(src))
                {
                    g.Clear(Color.FromArgb(51, 102, 204));
                    var p = Presets.Find("docs-light").Value.Value;
                    using (var o = Gfx.ComposeWindow(src, Gfx.ParseBackground(p.Background), p.Padding.Value, p.Shadow.Value, 1, 8))
                    {
                        SavePng("compose-docs-light.png", o);
                        Assert(o.Width == 528 && o.Height == 428, o.Width + "x" + o.Height);
                    }
                    using (var t = Gfx.ComposeWindow(src, null, 0, false, 2, 8)) Assert(t.Width == 800 && t.Height == 600, "scale 2");
                }
                return new Dictionary<string, object> { { "width", 528 }, { "height", 428 } };
            }));
        }

        // ---------------------------------------------------------------- windows

        static async Task<WindowCapture.Win> StartNotepad(string txt, string text, string titlePart)
        {
            File.WriteAllText(txt, text);
            Process.Start(new ProcessStartInfo("notepad.exe", "\"" + txt + "\"") { UseShellExecute = true });
            for (int i = 0; i < 30; i++)
            {
                await Task.Delay(700);
                var w = WindowCapture.Pick(WindowCapture.List(), "notepad", titlePart, null);
                if (w != null) { await Task.Delay(800); return w; }
            }
            return null;
        }

        static async Task Windows()
        {
            await T("windows: lists app windows and the foreground window", () => Sync(() =>
            {
                var list = WindowCapture.List(); var fg = WindowCapture.Foreground();
                Assert(list != null && fg != null, "list and foreground");
                return new Dictionary<string, object> { { "windows", list.Count }, { "apps", list.Select(w => w.App).Distinct().Take(6).ToList() } };
            }));

            await T("windows: captures one window cleanly (Notepad)", async () =>
            {
                var win = await StartNotepad(Path.Combine(outDir, "notepad-sample.txt"), "CopyVista window capture test\r\nWrite to jane.doe@example.com\r\nKey: ghp_1234567890abcdefABCDEF1234567890\r\n", "notepad-sample");
                Assert(win != null, "Notepad window not found");
                var shot = WindowCapture.Capture(win, new WindowCapture.Options());
                File.WriteAllBytes(Path.Combine(outDir, "window-notepad.png"), shot.Png);
                var size = Gfx.PngSize(shot.Png); Assert(size.Width > 100 && size.Height > 100, size.ToString());
                var styled = WindowCapture.Capture(win, new WindowCapture.Options { Background = "#f4f1ea", Padding = 64, Shadow = true });
                File.WriteAllBytes(Path.Combine(outDir, "window-notepad-docs-light.png"), styled.Png);
                return new Dictionary<string, object> { { "app", win.App }, { "process", win.Process }, { "size", size.Width + "x" + size.Height } };
            });
        }

        // ---------------------------------------------------------------- MCP client over the real stdio protocol

        class McpClient : IDisposable
        {
            readonly Process p; readonly Dictionary<int, TaskCompletionSource<Dictionary<string, object>>> waiting = new Dictionary<int, TaskCompletionSource<Dictionary<string, object>>>();
            int next = 1; public string Err = "";

            public McpClient()
            {
                p = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--mcp")
                { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true });
                Task.Run(() =>
                {
                    string line;
                    while ((line = p.StandardOutput.ReadLine()) != null)
                    {
                        var m = Json.Obj(Json.Parse(line)); if (m == null || !m.ContainsKey("id")) continue;
                        int id = Convert.ToInt32(m["id"]); TaskCompletionSource<Dictionary<string, object>> w;
                        lock (waiting) { if (!waiting.TryGetValue(id, out w)) continue; waiting.Remove(id); }
                        w.TrySetResult(m);
                    }
                });
                Task.Run(() => { Err += p.StandardError.ReadToEnd(); });
            }

            public async Task<Dictionary<string, object>> Rpc(string method, Dictionary<string, object> ps)
            {
                int id = next++; var tcs = new TaskCompletionSource<Dictionary<string, object>>();
                lock (waiting) waiting[id] = tcs;
                p.StandardInput.WriteLine(Json.Stringify(new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "method", method }, { "params", ps } }));
                p.StandardInput.Flush();
                var done = await Task.WhenAny(tcs.Task, Task.Delay(120000));
                if (done != tcs.Task) throw new Exception("MCP " + method + " timed out (exited=" + p.HasExited + ", stderr=" + Err + ")");
                return tcs.Task.Result;
            }

            public async Task<Dictionary<string, object>> Call(string name, Dictionary<string, object> args = null)
            {
                var r = await Rpc("tools/call", new Dictionary<string, object> { { "name", name }, { "arguments", args ?? new Dictionary<string, object>() } });
                return Json.Obj(r["result"]);
            }

            public void Dispose() { try { p.StandardInput.Close(); if (!p.WaitForExit(2000)) p.Kill(); } catch { } }
        }

        static string TextOf(Dictionary<string, object> r) { return string.Join("\n", Json.Arr(r["content"]).Select(Json.Obj).Where(c => Json.Str(c, "type") == "text").Select(c => Json.Str(c, "text"))); }
        static bool HasImage(Dictionary<string, object> r) { return Json.Arr(r["content"]).Select(Json.Obj).Any(c => Json.Str(c, "type") == "image" && (Json.Str(c, "data") ?? "").Length > 100); }
        static bool IsError(Dictionary<string, object> r) { return r.ContainsKey("isError") && (bool)r["isError"]; }
        static Dictionary<string, object> A(params object[] kv) { var d = new Dictionary<string, object>(); for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1]; return d; }

        static async Task Mcp()
        {
            using (var c = new McpClient())
            {
                await T("MCP: initialize negotiates protocol and lists 9 tools", async () =>
                {
                    var init = Json.Obj((await c.Rpc("initialize", A("protocolVersion", "2025-06-18", "capabilities", A(), "clientInfo", A("name", "selftest", "version", "1"))))["result"]);
                    Assert(Json.Str(init, "protocolVersion") == "2025-06-18" && Json.Str(Json.Obj(init["serverInfo"]), "name") == "copyvista", "init");
                    var tools = Json.Arr(Json.Obj((await c.Rpc("tools/list", A()))["result"])["tools"]).Select(t => Json.Str(Json.Obj(t), "name")).ToList();
                    foreach (var n in new[] { "search_screenshots", "get_screenshot", "latest_screenshot", "list_windows", "capture_window", "list_presets", "save_preset", "delete_preset", "request_screenshot" }) Assert(tools.Contains(n), "missing " + n);
                    var bad = await c.Rpc("nope", A()); Assert(bad.ContainsKey("error") && Convert.ToInt32(Json.Obj(bad["error"])["code"]) == -32601, "unknown method error");
                    return new Dictionary<string, object> { { "protocol", "2025-06-18" }, { "tools", tools.Count } };
                });

                await T("MCP: presets round trip (list, save, delete)", async () =>
                {
                    var r = await c.Call("list_presets"); Assert(TextOf(r).Contains("docs-light") && TextOf(r).Contains("docs-dark"), "built-ins listed");
                    r = await c.Call("save_preset", A("name", "mcp-test", "background", "#102030", "padding", 20, "redact", new List<object> { "email" })); Assert(!IsError(r) && TextOf(r).Contains("mcp-test"), TextOf(r));
                    r = await c.Call("save_preset", A("name", "bad", "background", "purple-ish")); Assert(IsError(r), "invalid background rejected");
                    r = await c.Call("delete_preset", A("name", "docs-light")); Assert(IsError(r) && TextOf(r).Contains("built in"), "built-in cannot be deleted");
                    r = await c.Call("delete_preset", A("name", "mcp-test")); Assert(!IsError(r), TextOf(r));
                    return null;
                });

                await T("MCP: search finds screenshots by their text, returns image", async () =>
                {
                    var dir = Path.Combine(outDir, "mcp-shots"); Directory.CreateDirectory(dir); Prefs.Set("saveFolder", dir);
                    using (var img = TextImage(new[] { "Acme invoice 4821 total due $128.50", "Thank you for your business" }, 900, 160, 30)) img.Save(Path.Combine(dir, "Imported invoice.png"), ImageFormat.Png);
                    var r = await c.Call("search_screenshots", A("query", "invoice 4821"));
                    var found = Json.Obj(Json.Parse(TextOf(r))); Assert(Convert.ToInt32(found["count"]) == 1, "one hit for the unindexed file, got " + found["count"]);
                    var id = Json.Str(Json.Obj(Json.Arr(found["screenshots"])[0]), "id");
                    r = await c.Call("get_screenshot", A("id", id)); Assert(HasImage(r) && TextOf(r).Contains("4821"), "image and text attached");
                    r = await c.Call("get_screenshot", A("id", id, "include_image", false)); Assert(!HasImage(r), "image omitted on request");
                    r = await c.Call("get_screenshot", A("id", "nope")); Assert(IsError(r), "unknown id is an error");
                    r = await c.Call("latest_screenshot"); Assert(!IsError(r), "latest works");
                    return new Dictionary<string, object> { { "id", id }, { "hits", 1 } };
                });

                await T("MCP: switching \"Let AI tools see my screenshots\" off blocks every tool", async () =>
                {
                    Prefs.Set("mcpEnabled", false); var r = await c.Call("search_screenshots"); Prefs.Set("mcpEnabled", true);
                    Assert(IsError(r) && TextOf(r).Contains("Access is off"), TextOf(r)); return null;
                });

                await T("MCP: window tools respect the window-capture switch", async () =>
                {
                    Prefs.Set("windowCaptureEnabled", false); var r = await c.Call("list_windows"); Prefs.Set("windowCaptureEnabled", true);
                    Assert(IsError(r) && TextOf(r).Contains("Window capture is off"), TextOf(r)); return null;
                });
            }
        }

        // ---------------------------------------------------------------- UI renders

        static Bitmap Snap(Control c) { var b = new Bitmap(c.Width, c.Height); c.DrawToBitmap(b, new Rectangle(0, 0, c.Width, c.Height)); return b; }

        static async Task Renders()
        {
            var dir = Path.Combine(outDir, "render-shots", "Documents"); Directory.CreateDirectory(dir);
            var recents = new List<object>(); var colors = new[] { Color.FromArgb(217, 120, 143), Color.FromArgb(169, 116, 224), Color.FromArgb(133, 193, 224) };
            var names = new[] { "Figma onboarding screen draft", "Xcode build error missing module", "Acme invoice 4821 total due" };
            for (int i = 0; i < 3; i++)
            {
                var p = Path.Combine(dir, names[i] + ".png");
                using (var b = new Bitmap(200, 140)) { using (var g = Graphics.FromImage(b)) g.Clear(colors[i]); b.Save(p, ImageFormat.Png); }
                recents.Add(A("path", p, "date", DateTime.UtcNow.ToString("o")));
            }
            Prefs.Set("saveFolder", Path.Combine(outDir, "render-shots"));
            AppInfo.OcrStatus = await Ocr.Status();

            foreach (var scheme in new[] { "light", "dark" })
            {
                Prefs.Set("appearance", scheme);
                var panel = new PanelForm();
                foreach (var empty in new[] { true, false })
                {
                    Prefs.Set("recentShots", empty ? new List<object>() : recents);
                    var label = (empty ? "panel-empty-" : "panel-") + scheme;
                    await T("render panel, " + (empty ? "empty state" : "recent screenshots") + ", " + scheme, async () =>
                    {
                        panel.ShowNear(new Point(1400, 880)); await Task.Delay(500);
                        using (var s = Snap(panel)) { SavePng(label + ".png", s); Assert(s.Width >= 340 && s.Height >= 180, s.Size.ToString()); return new Dictionary<string, object> { { "width", s.Width }, { "height", s.Height } }; }
                    });
                    panel.Hide();
                }
                panel.Dispose();
                var st = new SettingsForm(); st.Show(); await Task.Delay(500);
                foreach (var tab in new[] { "General", "Saving", "Toolbar", "AI Tools", "About" })
                    await T("render settings " + tab + ", " + scheme, async () =>
                    {
                        st.SetTab(tab); await Task.Delay(300);
                        using (var s = Snap(st.Surface)) { SavePng("settings-" + tab.ToLower().Replace(' ', '-') + "-" + scheme + ".png", s); Assert(s.Width >= 400 && s.Height >= 150, s.Size.ToString()); return new Dictionary<string, object> { { "width", s.Width }, { "height", s.Height } }; }
                    });
                st.Close(); st.Dispose();
            }
            Prefs.Set("appearance", "system");
        }

        // ---------------------------------------------------------------- end to end with simulated input

        static async Task<T> WaitFor<T>(Func<T> f, string what, int timeoutMs = 20000) where T : class
        {
            var sw = Stopwatch.StartNew();
            for (;;) { var v = f(); if (v != null) return v; if (sw.ElapsedMilliseconds > timeoutMs) throw new Exception("timed out waiting for " + what); await Task.Delay(150); }
        }

        static async Task<bool> WaitUntil(Func<bool> f, string what, int timeoutMs = 20000)
        {
            await WaitFor(() => f() ? (object)true : null, what, timeoutMs); return true;
        }

        static async Task<OverlayForm> OpenOverlay(TrayApp app, string hint = null)
        {
            app.StartCapture(hint);
            var o = await WaitFor(() => app.Overlays.FirstOrDefault(x => x.Visible), "overlay window");
            await Task.Delay(500); return o;
        }

        static double D(Dictionary<string, object> s, string k) { return Convert.ToDouble(s[k]); }

        static async Task E2E()
        {
            var shots = Path.Combine(outDir, "e2e-shots"); if (Directory.Exists(shots)) Directory.Delete(shots, true);
            Prefs.Set("saveFolder", shots); Prefs.Set("useAI", true); Prefs.Set("sortByCategory", true); Prefs.Set("copyOnSave", false);
            Prefs.SetList("hiddenToolbarItems", new string[0]); Prefs.Set("recentShots", new List<object>()); Prefs.Set("alwaysAllowedApps", new List<object>());
            var app = new TrayApp(true, true);

            // A window with real text on the desktop so the capture has something to read.
            var page = new Form { Text = "Invoice window", StartPosition = FormStartPosition.Manual, Location = new Point(60, 60), Size = new Size(1000, 600), TopMost = true, BackColor = Color.White };
            page.Controls.Add(new Label { AutoSize = false, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 26f), Padding = new Padding(30),
                Text = "Acme invoice 4821\r\nTotal due: $128.50\r\nContact: jane.doe@example.com\r\nError: payment failed (code 0x80070005)" });
            page.Show(); await Task.Delay(1200);

            OverlayForm o = null; double ds = 1;
            Func<double, int> P = v => (int)Math.Round(v * ds);

            await T("e2e: capture opens a frozen overlay on the display", async () =>
            {
                o = await OpenOverlay(app); ds = D(o.State(), "ds");
                var s = o.State(); Assert(Convert.ToString(s["phase"]) == "Idle", "idle");
                using (var b = o.Screenshot()) SavePng("e2e-1-idle.png", b);
                return new Dictionary<string, object> { { "width", s["width"] }, { "height", s["height"] }, { "dpiScale", ds } };
            });

            await T("e2e: drag selects an area, toolbars appear", async () =>
            {
                o.SimDrag(P(100), P(100), P(760), P(420));
                var s = o.State(); Assert(Convert.ToString(s["phase"]) == "Editing" && D(s, "w") > P(600), Json.Stringify(s));
                var ids = o.ButtonIds(); Assert(ids.Contains("move") && ids.Contains("save") && ids.Contains("copy") && ids.Contains("undo") && ids.Contains("close") && ids.Contains("color") && ids.Contains("aspect"), string.Join(",", ids));
                return new Dictionary<string, object> { { "buttons", ids.Count } };
            });

            await T("e2e: all ten tools draw (rect, ellipse, arrow, line, pen, marker, magnifier, pixelate, text)", async () =>
            {
                var order = new[] { "rect", "ellipse", "arrow", "line", "pen", "marker", "magnifier", "pixelate" };
                for (int i = 0; i < order.Length; i++)
                {
                    Assert(o.ClickButton(order[i]), "button " + order[i]); Assert(Convert.ToString(o.State()["tool"]) == order[i], "tool " + order[i]);
                    int x = P(140 + (i % 4) * 150), y = P(140 + (i / 4) * 130); o.SimDrag(x, y, x + P(110), y + P(80));
                }
                Assert(o.ClickButton("text"), "text button");
                o.SimMouse("down", P(200), P(380)); o.SimMouse("up", P(200), P(380)); o.SimChars("CopyVista Windows"); o.SimKey(Keys.Enter);
                var n = Convert.ToInt32(o.State()["annotations"]); Assert(n == 9, "expected 9 annotations, got " + n);
                return n;
            });

            await T("e2e: colour palette, stroke size (wheel) and zoom stepper", async () =>
            {
                Assert(o.ClickButton("color") && (bool)o.State()["paletteOpen"], "palette opens");
                Assert(o.ClickButton("c4"), "swatch"); var col = Convert.ToString(o.State()["color"]); Assert(col.ToUpper() == "#007AFF", "colour " + col);
                o.ClickButton("rect"); var before = D(o.State(), "units"); o.SimWheel(120, P(400), P(300)); var after = D(o.State(), "units"); Assert(after == before + 1, "stroke size " + before + " -> " + after);
                o.ClickButton("magnifier"); Assert(o.ButtonIds().Contains("zplus"), "zoom pill for the magnifier"); o.ClickButton("zplus");
                var z = D(o.State(), "zoom"); Assert(Math.Abs(z - 2.5) < 0.01, "zoom " + z);
                return new Dictionary<string, object> { { "color", col }, { "zoom", z }, { "units", after } };
            });

            await T("e2e: undo removes the last annotation", async () => { o.ClickButton("undo"); Assert(Convert.ToInt32(o.State()["annotations"]) == 8, "after undo"); return null; });

            await T("e2e: aspect ratio locks the selection to 16:9", async () =>
            {
                o.ClickButton("aspect"); Assert((bool)o.State()["aspectOpen"], "aspect card opens"); o.ClickButton("alandscape");
                var s = o.State(); var ratio = D(s, "w") / D(s, "h"); Assert(Math.Abs(ratio - 16.0 / 9) < 0.02, "ratio " + ratio);
                o.ClickButton("aspect"); o.ClickButton("acustom");
                return new Dictionary<string, object> { { "ratio", Math.Round(ratio, 3) } };
            });

            await T("e2e: Save names the file from its text, files it by category, indexes it", async () =>
            {
                using (var b = o.Screenshot()) SavePng("e2e-2-annotated.png", b);
                // the 16:9 step shrank the selection: take a fresh one over the invoice text (pointer tool, drag from outside)
                o.ClickButton("move"); o.SimDrag(P(70), P(75), P(900), P(330));
                Assert(o.ClickButton("save"), "save button");
                await WaitUntil(() => app.Overlays.Count == 0, "overlay to close");
                var file = await WaitFor(() => Directory.Exists(shots) ? Directory.GetFiles(shots, "*.png", SearchOption.AllDirectories).FirstOrDefault() : null, "saved PNG", 40000);
                var size = Gfx.PngSize(File.ReadAllBytes(file)); Assert(size.Width > 300 && size.Height > 100, size.ToString());
                var entry = Index.Load().FirstOrDefault(e => e.Path == file);
                Assert(entry != null && System.Text.RegularExpressions.Regex.IsMatch(entry.Name + entry.Text, "Acme|invoice|Invoice|Error|payment"), "index entry has the text: " + (entry != null ? entry.Text : "(none)"));
                Assert(Prefs.Recents().Any(r => r.Path == file), "recent list updated");
                return new Dictionary<string, object> { { "file", file.Substring(shots.Length + 1) }, { "pixels", size.Width + "x" + size.Height }, { "category", entry.Category }, { "indexedText", entry.Text.Split('\n').Take(2).ToList() } };
            });

            await T("e2e: Ctrl+C copies the annotated image to the clipboard", async () =>
            {
                Clipboard.Clear();
                var w2 = await OpenOverlay(app); w2.SimDrag(P(100), P(100), P(500), P(300)); w2.SimKey(Keys.C, true);
                await WaitUntil(() => Clipboard.ContainsImage(), "clipboard image");
                using (var img = Clipboard.GetImage()) { Assert(img.Width > 100, img.Size.ToString()); return new Dictionary<string, object> { { "width", img.Width }, { "height", img.Height } }; }
            });

            await T("e2e: Copy text reads the selection with OCR and puts the text on the clipboard", async () =>
            {
                Clipboard.Clear();
                var ot = await OpenOverlay(app); ot.SimDrag(P(70), P(75), P(900), P(330));
                Assert(ot.ButtonIds().Contains("copytext"), "Copy text button");
                Assert(ot.ClickButton("copytext"), "click"); await ot.CopyTextTask;
                await WaitUntil(() => app.Overlays.Count == 0, "overlay to close");
                var text = await WaitFor(() => Clipboard.ContainsText() ? Clipboard.GetText() : null, "clipboard text");
                Assert(text.IndexOf("invoice", StringComparison.OrdinalIgnoreCase) >= 0 && text.Contains("4821"), "clipboard text was: " + text);
                return new Dictionary<string, object> { { "text", text.Replace("\r", "").Split('\n').Take(3).ToList() } };
            });

            await T("e2e: pixelated text is absent from the index, the file name, search and the saved picture", async () =>
            {
                var secretPage = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), Size = new Size(P(900), P(520)), TopMost = true, BackColor = Color.White };
                Func<string, float, int, Label> line = (text, size, y) => { var l = new Label { AutoSize = true, Text = text, Font = new Font("Segoe UI", size), Location = new Point(30, P(y)) }; secretPage.Controls.Add(l); return l; };
                var secrets = new[] { line("Zebulon Quarterly Merger Codename", 30f, 30), line("password walrus 8821 for the marigold account", 16f, 130) };
                line("Acme invoice 4821 total due", 22f, 420);
                var words = new[] { "zebulon", "merger", "codename", "walrus", "8821", "marigold" };
                Func<string, string[]> found = text => words.Where(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
                secretPage.Show(); secretPage.Activate(); await Task.Delay(1200);
                try
                {
                    Func<OverlayForm, Label, Rectangle> on = (ov, l) => { var r = l.RectangleToScreen(l.ClientRectangle); r.Offset(-ov.Display.Bounds.X, -ov.Display.Bounds.Y); return r; };
                    Func<OverlayForm, Task> select = async ov => { var r = secretPage.Bounds; r.Offset(-ov.Display.Bounds.X, -ov.Display.Bounds.Y); ov.SimDrag(r.Left + 2, r.Top + 2, r.Right - 2, r.Bottom - 2); await Task.Delay(100); };

                    // Control: without pixelation every private word is read, so the checks below mean something.
                    Clipboard.Clear();
                    var c = await OpenOverlay(app); await select(c); Assert(c.ClickButton("copytext"), "copy text"); await c.CopyTextTask;
                    var control = await WaitFor(() => Clipboard.ContainsText() ? Clipboard.GetText() : null, "control text");
                    Assert(found(control).Length == words.Length, "control read only: " + control);
                    await WaitUntil(() => app.Overlays.Count == 0, "overlay to close");

                    var before = new HashSet<string>(Index.Load().Select(e => e.Id));
                    var v = await OpenOverlay(app); await select(v);
                    Assert(v.ClickButton("pixelate"), "pixelate");
                    foreach (var l in secrets) { var r = on(v, l); v.SimDrag(r.Left, r.Top, r.Right, r.Bottom); }
                    // A magnifier over pixelated text must not bring it back.
                    Assert(v.ClickButton("magnifier"), "magnifier");
                    var d = on(v, secrets[1]); v.SimDrag(d.Left + P(60), d.Top, d.Left + P(280), d.Bottom);
                    Assert(Convert.ToInt32(v.State()["annotations"]) == 3, "expected 3 annotations");
                    using (var b = v.Screenshot()) SavePng("e2e-pixelate.png", b);
                    Assert(v.ClickButton("save"), "save");
                    var entry = await WaitFor(() => Index.Load().FirstOrDefault(e => !before.Contains(e.Id)), "index entry", 40000);

                    Assert(entry.Text.Contains("4821"), "public text is still indexed: " + entry.Text);
                    Assert(found(entry.Text).Length == 0, "private text in the index: " + entry.Text);
                    Assert(found(entry.Path.Substring(shots.Length) + " " + entry.Name + " " + entry.Category).Length == 0, "private text in the name: " + entry.Path);
                    foreach (var w in words) Assert(Index.Search(new List<Index.Entry> { entry }, w, null, null, null, 5).Count == 0, "search finds " + w);
                    var picture = Ocr.TextOf(await Ocr.RecognizeFile(entry.Path));
                    Assert(found(picture).Length == 0, "private text readable in the saved picture: " + picture);
                    return new Dictionary<string, object> { { "name", entry.Name }, { "indexedText", entry.Text.Split('\n').ToList() } };
                }
                finally { secretPage.Close(); secretPage.Dispose(); }
            });

            await T("e2e: Copy text on an area with no text says so and keeps the overlay open", async () =>
            {
                var ob = await OpenOverlay(app); var sc = ob.Display.Bounds;
                ob.SimDrag(sc.Width - P(200), sc.Height - P(200), sc.Width - P(60), sc.Height - P(120)); // empty desktop corner
                ob.ClickButton("copytext"); await ob.CopyTextTask;
                Assert(app.Overlays.Count == 1 && (Convert.ToString(ob.State()["phase"]) == "Editing"), "overlay stays open");
                ob.SimKey(Keys.Escape); await WaitUntil(() => app.Overlays.Count == 0, "overlay to close");
                return null;
            });

            // A page with an obvious subject on a plain background, to drive the real Cut out button.
            var cutPage = new Form { Text = "Cut out page", StartPosition = FormStartPosition.Manual, Location = new Point(60, 60), Size = new Size(760, 600), TopMost = true, BackColor = Color.White };
            cutPage.Paint += (s, e) => DrawSubject(e.Graphics, cutPage.ClientSize.Width, cutPage.ClientSize.Height);
            cutPage.Show(); await Task.Delay(1200);
            await T("e2e: Cut out removes the background, preview toggles, Save keeps it transparent", async () =>
            {
                var oc = await OpenOverlay(app);
                var rc = cutPage.RectangleToScreen(cutPage.ClientRectangle);
                oc.SimDrag(rc.Left + 10, rc.Top + 10, rc.Right - 10, rc.Bottom - 10);
                Assert(oc.ClickButton("cutout"), "Cut out button");
                Assert((bool)oc.State()["cutoutBusy"], "busy while the model runs");
                await oc.CutoutTask;
                Assert((bool)oc.State()["cutout"], "no subject found");
                await Task.Delay(200); using (var b = oc.Screenshot()) SavePng("e2e-cutout-preview.png", b);
                oc.ClickButton("cutout"); Assert(!(bool)oc.State()["cutout"], "toggles off");
                oc.ClickButton("cutout"); await oc.CutoutTask; Assert((bool)oc.State()["cutout"], "toggles on again");
                var existing = new HashSet<string>(Directory.GetFiles(shots, "*.png", SearchOption.AllDirectories));
                Assert(oc.ClickButton("save"), "save");
                await WaitUntil(() => app.Overlays.Count == 0, "overlay to close");
                var file = await WaitFor(() => Directory.GetFiles(shots, "*.png", SearchOption.AllDirectories).FirstOrDefault(f => !existing.Contains(f)), "saved cut-out PNG", 40000);
                await Task.Delay(300);
                using (var img = new Bitmap(file))
                {
                    int corner = img.GetPixel(4, 4).A, centre = img.GetPixel(img.Width / 2, img.Height / 2).A;
                    Assert(img.PixelFormat == PixelFormat.Format32bppArgb && corner < 40 && centre > 200, "saved PNG should keep transparency: corner alpha " + corner + ", centre alpha " + centre);
                    File.Copy(file, Path.Combine(outDir, "e2e-cutout-saved.png"), true);
                    return new Dictionary<string, object> { { "file", Path.GetFileName(file) }, { "cornerAlpha", corner }, { "centreAlpha", centre } };
                }
            });
            cutPage.Close();

            await T("e2e: Esc cancels and saves nothing", async () =>
            {
                int before = Index.Load().Count; var w3 = await OpenOverlay(app); w3.SimDrag(P(100), P(100), P(300), P(250)); w3.SimKey(Keys.Escape);
                await WaitUntil(() => app.Overlays.Count == 0, "overlay to close"); await Task.Delay(400);
                Assert(Index.Load().Count == before, "nothing indexed"); return null;
            });

            using (var c = new McpClient())
            {
                await T("e2e MCP: request_screenshot opens the overlay, user saves, tool returns the image", async () =>
                {
                    await c.Rpc("initialize", A("protocolVersion", "2025-06-18", "capabilities", A(), "clientInfo", A("name", "e2e", "version", "1")));
                    var pending = c.Call("request_screenshot", A("reason", "the invoice window", "timeout", 60));
                    var w = await WaitFor(() => app.Overlays.FirstOrDefault(x => x.Visible), "overlay for the AI request"); await Task.Delay(600);
                    w.SimDrag(P(120), P(120), P(700), P(360)); w.ClickButton("save");
                    var r = await pending; Assert(!IsError(r), TextOf(r)); Assert(HasImage(r), "image returned to the AI tool");
                    var info = Json.Obj(Json.Parse(TextOf(r))); return new Dictionary<string, object> { { "id", info["id"] }, { "name", info["name"] }, { "size", info["size"] } };
                });

                await T("e2e MCP: request_screenshot reports a cancel", async () =>
                {
                    var pending = c.Call("request_screenshot", A("reason", "cancel me", "timeout", 30));
                    var w = await WaitFor(() => app.Overlays.FirstOrDefault(x => x.Visible), "overlay"); await Task.Delay(400); w.SimKey(Keys.Escape);
                    var r = await pending; Assert(IsError(r) && TextOf(r).Contains("cancelled"), TextOf(r)); return null;
                });

                await T("e2e MCP: list_windows hides titles until an app is allowed", async () =>
                {
                    var r = await c.Call("list_windows"); Assert(!IsError(r), TextOf(r));
                    var ws = Json.Arr(Json.Obj(Json.Parse(TextOf(r)))["windows"]).Select(Json.Obj).ToList();
                    Assert(ws.Count > 0 && ws.All(x => x.ContainsKey("titleHidden") && !x.ContainsKey("title")), "titles hidden");
                    return new Dictionary<string, object> { { "windows", ws.Count } };
                });

                await T("e2e MCP: capture_window with preset and redaction hides the email, reports 0 remaining", async () =>
                {
                    Prefs.SetList("alwaysAllowedApps", new[] { "Notepad" });
                    var win = await StartNotepad(Path.Combine(outDir, "redact-sample.txt"), "Acme invoice 4821 - total due $128.50\r\nContact: jane.doe@example.com\r\nCard 4242 4242 4242 4242\r\n", "redact-sample");
                    Assert(win != null, "Notepad window"); await Task.Delay(1000);
                    var r = await c.Call("capture_window", A("app", "notepad", "title", "redact-sample", "preset", "docs-light", "redact", true, "name", "Notepad docs"));
                    Assert(!IsError(r), TextOf(r));
                    var info = Json.Obj(Json.Parse(TextOf(r))); var cap = Json.Obj(info["capture"]);
                    Assert(Json.Str(cap, "preset") == "docs-light", "preset applied");
                    Assert(Convert.ToInt32(cap["redaction_remaining"]) == 0, "remaining " + cap["redaction_remaining"]);
                    var red = Json.Obj(cap["redacted"]); Assert(red.ContainsKey("email"), "email redacted: " + Json.Stringify(red) + " text=" + info["text"]);
                    Assert(!Convert.ToString(info["text"]).Contains("jane.doe@example.com"), "index text has no email");
                    Assert(HasImage(r), "image returned");
                    File.Copy(Convert.ToString(info["path"]), Path.Combine(outDir, "e2e-capture-window.png"), true);
                    return new Dictionary<string, object> { { "path", info["path"] }, { "capture", cap } };
                });
            }
            page.Close();
        }
    }
}
