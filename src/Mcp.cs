using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CopyVista
{
    /// <summary>`CopyVista.exe --mcp`: a Model Context Protocol server on stdin/stdout, so Claude Code, Codex and other MCP clients can search and
    /// look at the user's CopyVista screenshots. Reading goes through the screenshot index and needs no running app. A client can only see
    /// screenshots CopyVista saved (or that sit in its save folder), by id, and can only ask for a new one: the user still picks the area and presses Save.</summary>
    public static class McpServer
    {
        static readonly string[] Supported = { "2025-06-18", "2025-03-26", "2024-11-05" };
        const string Instructions = "CopyVista is the user's screenshot tool. It names and files every screenshot by what it shows and keeps the text found in it, so you can find one by content. Use search_screenshots (an empty query lists the newest) and get_screenshot to see an image. Only open screenshots that relate to what the user asked, and don't repeat private details from unrelated ones. If the user needs to show you something on screen, call request_screenshot once: it opens CopyVista for them to pick an area and waits. Don't call it again if they cancel. To get a clean screenshot of an app's window (for a website, docs or a bug report), call list_windows if you need to see what is open, then capture_window. It captures just that window without the desktop or cursor, saves a PNG in the user's CopyVista folder and returns its path, so copy that file into the project. The user may be asked to approve; if they say no, don't ask again. For documentation, pass preset (see list_presets) so every image matches, and redact whenever the image will be published: it blacks out emails, keys and card numbers, and the result's capture.redaction_remaining should be 0. To show an open menu or popover, open it first and pass include_menus. If a tool says access is off, tell the user to turn on \"Let AI tools see my screenshots\" in CopyVista Settings; don't try to work around it.";
        const string AccessOff = "Access is off. Ask the user to turn on \"Let AI tools see my screenshots\" in CopyVista Settings (tray icon -> gear).";

        static StreamWriter stdout;

        // ---------------------------------------------------------------- tool definitions

        static Dictionary<string, object> P(string type, string description, Dictionary<string, object> extra = null)
        {
            var d = new Dictionary<string, object> { { "type", type }, { "description", description } };
            if (extra != null) foreach (var kv in extra) d[kv.Key] = kv.Value;
            return d;
        }

        static Dictionary<string, object> Tool(string name, string title, string description, Dictionary<string, object> props = null, string[] required = null, bool readOnly = true)
        {
            return new Dictionary<string, object>
            {
                { "name", name }, { "title", title }, { "description", description },
                { "inputSchema", new Dictionary<string, object> { { "type", "object" }, { "properties", props ?? new Dictionary<string, object>() }, { "required", (required ?? new string[0]).Cast<object>().ToList() } } },
                { "annotations", new Dictionary<string, object> { { "title", title }, { "readOnlyHint", readOnly }, { "destructiveHint", false }, { "openWorldHint", false } } },
            };
        }

        static Dictionary<string, object> RedactSchema(string description)
        {
            return new Dictionary<string, object> { { "description", description }, { "oneOf", new List<object> {
                new Dictionary<string, object> { { "type", "boolean" } },
                new Dictionary<string, object> { { "type", "array" }, { "items", new Dictionary<string, object> { { "type", "string" } } } } } } };
        }

        static Dictionary<string, object> ImageProp() { return new Dictionary<string, object> { { "include_image", P("boolean", "Attach the image itself. Default true. Set false to get only the text CopyVista read from it.") } }; }

        static Dictionary<string, object> Merge(Dictionary<string, object> a, Dictionary<string, object> b) { var d = new Dictionary<string, object>(a); foreach (var kv in b) d[kv.Key] = kv.Value; return d; }

        public static List<object> Tools()
        {
            var idProp = new Dictionary<string, object> { { "id", P("string", "The screenshot's id, from search_screenshots.") } };
            return new List<object>
            {
                Tool("search_screenshots", "Search screenshots", "Find the user's screenshots by what they show. Every word of the query must match the file name, folder, app or the text read from the image. An empty query returns the newest. Returns ids, names, dates and a text snippet, not images.",
                    new Dictionary<string, object> {
                        { "query", P("string", "Words to look for, e.g. \"invoice 4821\" or \"build error\".") },
                        { "app", P("string", "Only screenshots taken in this app, e.g. Code.") },
                        { "category", P("string", "Only this folder/category, e.g. Code, Errors, Documents.") },
                        { "days", P("integer", "Only screenshots from the last N days.") },
                        { "limit", P("integer", "How many, up to 25. Default 10.") } }),
                Tool("get_screenshot", "Get screenshot", "One screenshot: its details, the text CopyVista read from it and, unless turned off, the image (scaled to at most 1568 px).", Merge(idProp, ImageProp()), new[] { "id" }),
                Tool("latest_screenshot", "Latest screenshot", "The most recent screenshot, with its text and image. Use when the user says \"my last screenshot\" or \"the screenshot I just took\".", ImageProp()),
                Tool("list_windows", "List open windows", "The windows open on the user's PC, by app, with size and whether they are visible. Titles are only shown for apps the user has allowed. Use it to pick an app or window for capture_window. Needs \"Let AI tools capture app windows\" turned on in CopyVista Settings."),
                Tool("capture_window", "Capture an app window", "Takes a clean screenshot of one app window (no desktop, taskbar or cursor; rounded corners stay transparent) and saves it as a PNG in the user's CopyVista folder. Returns the file path and the image. The user is asked to approve unless they allowed that app before. The window must be visible (not minimized).",
                    Merge(new Dictionary<string, object> {
                        { "app", P("string", "App name or process name, e.g. Notepad or chrome.") },
                        { "title", P("string", "Part of the window title, to pick one of several windows.") },
                        { "window_id", P("integer", "Exact id from list_windows. Overrides app and title.") },
                        { "shadow", P("boolean", "Include a drop shadow behind the window. Default false.") },
                        { "scale", P("integer", "Size multiplier, 1 to 3, relative to the window's own pixels. Default 1.") },
                        { "background", P("string", "transparent (default), white, black, or a hex colour like #1a1b26.") },
                        { "padding", P("integer", "Margin around the window in pixels, 0 to 200, filled with the background. Default 0.") },
                        { "name", P("string", "File name without extension. Defaults to the app and window title.") },
                        { "bring_to_front", P("boolean", "Activate the app first. Default false. Don't use it with include_menus: switching apps closes open menus.") },
                        { "preset", P("string", "A saved look from list_presets (e.g. docs-light), so every image in a set matches. Anything else you pass here overrides the preset.") },
                        { "redact", RedactSchema("Black out sensitive text before the image is saved. true = emails, secrets (API keys, tokens, private keys) and card numbers. Or a list of kinds: email, secrets, cards, phone, or \"all\". The result says how many were hidden and whether any are still readable (redaction_remaining should be 0). Use it for anything that will be published.") },
                        { "redact_text", P("array", "Extra exact strings to black out wherever they appear, e.g. a person's name or an internal host name (3+ characters each).", new Dictionary<string, object> { { "items", new Dictionary<string, object> { { "type", "string" } } } }) },
                        { "include_menus", P("boolean", "Also capture the app's open menus, popovers and tooltips that overlap the window, in place. Open the menu first (for example by clicking it); it closes if the app loses focus. Approve the app with \"Always allow\" beforehand, because the permission question itself would close the menu.") },
                        { "delay", P("number", "Seconds to wait before capturing, 0 to 10. Use it after hovering something so a tooltip has time to appear.") } }, ImageProp()), null, false),
                Tool("list_presets", "List style presets", "The saved looks for window captures (background, padding, shadow, scale, redaction). Built-in: docs-light and docs-dark. Pass a name to capture_window as `preset`."),
                Tool("save_preset", "Save a style preset", "Saves or replaces a named look for window captures so every screenshot in a set of docs matches. Only the fields you give are stored. Saving under a built-in name replaces it until deleted.",
                    new Dictionary<string, object> {
                        { "name", P("string", "Letters, digits, - or _, up to 32 characters, e.g. docs-site.") },
                        { "background", P("string", "transparent, white, black, gray or a hex colour like #f4f1ea.") },
                        { "padding", P("integer", "Margin around the window in pixels, 0 to 200.") },
                        { "shadow", P("boolean", "Include a drop shadow.") },
                        { "scale", P("integer", "Size multiplier, 1 to 3.") },
                        { "redact", RedactSchema("true, or a list of kinds (email, secrets, cards, phone, all), to black out sensitive text on every capture made with this preset. An empty list turns redaction off.") } }, new[] { "name" }, false),
                Tool("delete_preset", "Delete a style preset", "Deletes a saved preset. A built-in preset that had been replaced comes back. Built-ins can't be removed.",
                    new Dictionary<string, object> { { "name", P("string", "The preset's name.") } }, new[] { "name" }, false),
                Tool("request_screenshot", "Ask the user for a screenshot", "Opens CopyVista on the user's screen so they can select an area and press Save or Copy, then returns that screenshot. They stay in control and can cancel. Use when you need to see something on their screen. Waits up to 90 seconds.",
                    Merge(new Dictionary<string, object> {
                        { "reason", P("string", "Shown to the user, e.g. \"the error in your terminal\". Keep it short.") },
                        { "timeout", P("integer", "Seconds to wait, 10 to 300. Default 90.") } }, ImageProp()), null, false),
            };
        }

        // ---------------------------------------------------------------- results

        static Dictionary<string, object> Result(List<object> content, bool isError) { return new Dictionary<string, object> { { "content", content }, { "isError", isError } }; }
        static Dictionary<string, object> TextBlock(string t) { return new Dictionary<string, object> { { "type", "text" }, { "text", t } }; }
        static Dictionary<string, object> Ok(object o) { return Result(new List<object> { TextBlock(Json.Pretty(o)) }, false); }
        static Dictionary<string, object> Fail(string m) { return Result(new List<object> { TextBlock(m) }, true); }

        static Dictionary<string, object> Summary(Index.Entry e, string snippet = null)
        {
            var d = new Dictionary<string, object> { { "id", e.Id }, { "name", e.Name }, { "date", e.Date.ToString("o") }, { "size", e.Width + "x" + e.Height }, { "path", e.Path } };
            if (!string.IsNullOrEmpty(e.Category)) d["category"] = e.Category;
            if (!string.IsNullOrEmpty(e.App)) d["app"] = e.App;
            if (snippet != null) d["match"] = snippet;
            return d;
        }

        /// <summary>PNG (or JPEG if the PNG is large) no bigger than maxSide pixels, as base64. Transparent areas become white.</summary>
        public static bool EncodedImage(string file, out string base64, out string mime, int maxSide = 1568)
        {
            base64 = null; mime = null;
            try
            {
                using (var img = Image.FromFile(file))
                using (var scaled = Gfx.Scaled(img, maxSide))
                {
                    var png = Gfx.Png(scaled);
                    if (png.Length < 1500000) { base64 = Convert.ToBase64String(png); mime = "image/png"; }
                    else { base64 = Convert.ToBase64String(Gfx.Jpeg(scaled, 85)); mime = "image/jpeg"; }
                    return true;
                }
            }
            catch { return false; }
        }

        static Dictionary<string, object> Describe(Index.Entry e, bool includeImage, Dictionary<string, object> extra = null)
        {
            var info = Summary(e);
            if (extra != null) foreach (var kv in extra) info[kv.Key] = kv.Value;
            info["text"] = string.IsNullOrEmpty(e.Text) ? "(no text found)" : e.Text;
            var content = new List<object> { TextBlock(Json.Pretty(info)) };
            if (includeImage)
            {
                string b64, mime;
                if (EncodedImage(e.Path, out b64, out mime)) content.Add(new Dictionary<string, object> { { "type", "image" }, { "data", b64 }, { "mimeType", mime } });
                else content.Add(TextBlock("The image file couldn't be read."));
            }
            return Result(content, false);
        }

        static Dictionary<string, object> Problem(Dictionary<string, object> a)
        {
            switch (Json.Str(a, "status"))
            {
                case "cancelled": return Fail("The user cancelled. Don't ask again unless they ask you to.");
                case "denied": return Fail(Json.Str(a, "message") ?? "The user said no. Don't ask again unless they ask you to.");
                case "busy": return Fail("CopyVista is already capturing. Try again in a moment.");
                default: return Fail(Json.Str(a, "message") ?? "CopyVista couldn't take the screenshot.");
            }
        }

        // ---------------------------------------------------------------- talking to the running app

        static bool AppRunning()
        {
            try
            {
                int pid = int.Parse(File.ReadAllText(Requests.PidFile).Trim());
                var p = Process.GetProcessById(pid);
                return !p.HasExited && p.ProcessName.Equals("CopyVista", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        static bool EnsureAppRunning()
        {
            if (AppRunning()) return true;
            try { Process.Start(new ProcessStartInfo(StorePackage.Packaged ? StorePackage.ExecutablePath : Assembly.GetExecutingAssembly().Location) { UseShellExecute = false }); } catch { return false; }
            var end = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < end) { if (AppRunning()) { Thread.Sleep(1500); return true; } Thread.Sleep(250); }
            return false;
        }

        /// <summary>Hands a request to the running CopyVista app and waits for its answer.</summary>
        static Dictionary<string, object> RoundTrip(Dictionary<string, object> payload, int timeoutSeconds, out Dictionary<string, object> failure)
        {
            failure = null;
            if (!EnsureAppRunning()) { failure = Fail("CopyVista isn't running and couldn't be opened. Ask the user to open CopyVista from the Start menu."); return null; }
            var id = Guid.NewGuid().ToString("N").Substring(0, 12);
            payload["created"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Requests.WriteRequest(id, payload);
            try
            {
                var end = DateTime.UtcNow.AddSeconds(timeoutSeconds);
                while (DateTime.UtcNow < end)
                {
                    var answer = Requests.ReadResponse(id);
                    if (answer != null) return answer;
                    Thread.Sleep(400);
                }
                failure = Fail("CopyVista didn't answer in time. The user may not have responded.");
                return null;
            }
            finally { Requests.Cleanup(id); }
        }

        static Dictionary<string, object> FromEntry(Dictionary<string, object> answer, bool includeImage, Dictionary<string, object> extra = null)
        {
            var id = Json.Str(answer, "entry");
            var entry = Index.Load().FirstOrDefault(e => e.Id == id);
            return entry == null ? Fail("The screenshot was saved but couldn't be found in the index.") : Describe(entry, includeImage, extra);
        }

        // ---------------------------------------------------------------- tool calls

        static Dictionary<string, object> SavePreset(Dictionary<string, object> args)
        {
            var p = new Preset();
            if (args.ContainsKey("background"))
            {
                var bg = Json.Str(args, "background");
                if (!Gfx.IsValidBackground(bg)) return Fail("background must be transparent, white, black, gray or a hex colour like #f4f1ea.");
                p.Background = bg;
            }
            var pad = Json.Num(args, "padding"); if (pad.HasValue) p.Padding = (int)Math.Min(200, Math.Max(0, pad.Value));
            var sh = Json.Bool(args, "shadow"); if (sh.HasValue) p.Shadow = sh;
            var sc = Json.Num(args, "scale"); if (sc.HasValue) p.Scale = (int)Math.Min(3, Math.Max(1, sc.Value));
            if (args.ContainsKey("redact")) p.Redact = Redactor.KindsFrom(args["redact"]).OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (p.Background == null && !p.Padding.HasValue && !p.Shadow.HasValue && !p.Scale.HasValue && p.Redact == null) return Fail("Give at least one of background, padding, shadow, scale or redact.");
            try { var saved = Presets.Save(Json.Str(args, "name") ?? "", p); return Ok(new Dictionary<string, object> { { "saved", saved }, { "summary", p.Summary() } }); }
            catch (Exception e) { return Fail(e.Message); }
        }

        public static async Task<Dictionary<string, object>> Call(string name, Dictionary<string, object> args)
        {
            if (Prefs.Get("mcpEnabled") is bool && !(bool)Prefs.Get("mcpEnabled")) return Fail(AccessOff);
            var folder = Prefs.SaveFolder;
            bool includeImage = Json.Bool(args, "include_image") != false;
            Dictionary<string, object> failure;
            switch (name)
            {
                case "search_screenshots":
                {
                    var entries = await Index.Sync(folder);
                    int limit = (int)Math.Min(25, Math.Max(1, Json.Num(args, "limit") ?? 10));
                    var days = Json.Num(args, "days");
                    var hits = Index.Search(entries, Json.Str(args, "query"), Json.Str(args, "app"), Json.Str(args, "category"), days.HasValue ? (int?)days.Value : null, limit);
                    return Ok(new Dictionary<string, object> { { "count", hits.Count }, { "screenshots", hits.Select(h => (object)Summary(h.Entry, h.Snippet)).ToList() } });
                }
                case "get_screenshot":
                {
                    var entries = await Index.Sync(folder); var id = Json.Str(args, "id") ?? "";
                    var e = entries.FirstOrDefault(x => x.Id == id);
                    return e == null ? Fail("No screenshot with id \"" + id + "\". Use search_screenshots to find ids.") : Describe(e, includeImage);
                }
                case "latest_screenshot":
                {
                    var entries = await Index.Sync(folder);
                    return entries.Count == 0 ? Fail("There are no screenshots yet.") : Describe(entries.OrderByDescending(x => x.Date).First(), includeImage);
                }
                case "list_presets":
                    return Ok(new Dictionary<string, object> { { "presets", Presets.All().OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv =>
                    {
                        var d = new Dictionary<string, object> { { "name", kv.Key }, { "summary", kv.Value.Summary() }, { "builtIn", Presets.IsBuiltIn(kv.Key) } };
                        foreach (var x in kv.Value.ToDict()) d[x.Key] = x.Value;
                        return (object)d;
                    }).ToList() } });
                case "save_preset": return SavePreset(args);
                case "delete_preset":
                {
                    var key = Presets.Key(Json.Str(args, "name"));
                    if (Presets.Remove(Json.Str(args, "name"))) return Ok(new Dictionary<string, object> { { "deleted", key } });
                    return Fail(Presets.BuiltIn.ContainsKey(key) ? "\"" + key + "\" is built in and can't be deleted." : "No saved preset called \"" + Json.Str(args, "name") + "\". Use list_presets.");
                }
                case "list_windows":
                case "capture_window":
                {
                    if (Prefs.Get("windowCaptureEnabled") is bool && !(bool)Prefs.Get("windowCaptureEnabled"))
                        return Fail("Window capture is off. Ask the user to turn on \"Let AI tools capture app windows\" in CopyVista Settings -> AI Tools.");
                    if (name == "list_windows")
                    {
                        var a = RoundTrip(new Dictionary<string, object> { { "kind", "list_windows" } }, 20, out failure);
                        if (failure != null) return failure;
                        if (Json.Str(a, "status") != "ok") return Problem(a);
                        return Ok(new Dictionary<string, object> { { "windows", a.ContainsKey("windows") ? a["windows"] : new List<object>() } });
                    }
                    var payload = new Dictionary<string, object> { { "kind", "window" } };
                    foreach (var k in new[] { "app", "title", "window_id", "shadow", "scale", "background", "padding", "name", "bring_to_front", "preset", "redact", "redact_text", "include_menus", "delay" })
                        if (args.ContainsKey(k)) payload[k] = args[k];
                    if (!payload.ContainsKey("app") && !payload.ContainsKey("window_id")) return Fail("Give an app name or a window_id from list_windows.");
                    var preset = Json.Str(args, "preset");
                    if (preset != null && Presets.Find(preset) == null) return Fail("No preset called \"" + preset + "\". Available: " + string.Join(", ", Presets.Names()) + ".");
                    var r = RoundTrip(payload, 90, out failure);
                    if (failure != null) return failure;
                    if (Json.Str(r, "status") == "saved")
                        return FromEntry(r, includeImage, new Dictionary<string, object> { { "window", r.ContainsKey("window") ? r["window"] : new Dictionary<string, object>() }, { "capture", r.ContainsKey("capture") ? r["capture"] : new Dictionary<string, object>() } });
                    return Problem(r);
                }
                case "request_screenshot":
                {
                    var reason = (Json.Str(args, "reason") ?? "").Trim(); if (reason.Length > 120) reason = reason.Substring(0, 120);
                    int timeout = (int)Math.Min(300, Math.Max(10, Json.Num(args, "timeout") ?? 90));
                    var r = RoundTrip(new Dictionary<string, object> { { "kind", "screenshot" }, { "reason", reason } }, timeout, out failure);
                    if (failure != null) return failure;
                    return Json.Str(r, "status") == "saved" ? FromEntry(r, includeImage) : Problem(r);
                }
                default: return Fail("unknown tool " + name);
            }
        }

        // ---------------------------------------------------------------- JSON-RPC over stdio

        static void Send(object o) { stdout.WriteLine(Json.Stringify(o)); }
        static void Reply(object id, object result) { Send(new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "result", result } }); }

        static void Handle(Dictionary<string, object> m)
        {
            object id; string method = Json.Str(m, "method");
            if (method == null || !m.TryGetValue("id", out id)) return;
            var ps = Json.Obj(m.ContainsKey("params") ? m["params"] : null) ?? new Dictionary<string, object>();
            switch (method)
            {
                case "initialize":
                {
                    var req = Json.Str(ps, "protocolVersion") ?? "";
                    Reply(id, new Dictionary<string, object> {
                        { "protocolVersion", Supported.Contains(req) ? req : Supported[0] },
                        { "capabilities", new Dictionary<string, object> { { "tools", new Dictionary<string, object>() } } },
                        { "serverInfo", new Dictionary<string, object> { { "name", "copyvista" }, { "title", "CopyVista" }, { "version", Version() } } },
                        { "instructions", Instructions } });
                    break;
                }
                case "ping": Reply(id, new Dictionary<string, object>()); break;
                case "tools/list": Reply(id, new Dictionary<string, object> { { "tools", Tools() } }); break;
                case "tools/call":
                {
                    var name = Json.Str(ps, "name") ?? "";
                    var args = Json.Obj(ps.ContainsKey("arguments") ? ps["arguments"] : null) ?? new Dictionary<string, object>();
                    Dictionary<string, object> result;
                    try { result = Call(name, args).GetAwaiter().GetResult(); } catch (Exception e) { result = Fail(name + " failed: " + e.Message); }
                    Reply(id, result);
                    break;
                }
                default:
                    Send(new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "error", new Dictionary<string, object> { { "code", -32601 }, { "message", "method not found: " + method } } } });
                    break;
            }
        }

        public static string Version() { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); }

        public static void Run()
        {
            stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            string line;
            while ((line = stdin.ReadLine()) != null)
            {
                if (line.Trim().Length == 0) continue;
                var m = Json.Obj(Json.Parse(line));
                if (m == null) { Send(new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", null }, { "error", new Dictionary<string, object> { { "code", -32700 }, { "message", "parse error" } } } }); continue; }
                Handle(m); // one call at a time, in order
            }
        }
    }
}
