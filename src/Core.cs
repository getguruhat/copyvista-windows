using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CopyVista
{
    /// <summary>JSON with the framework's own serializer: dictionaries, lists, strings, numbers, bools, null.</summary>
    public static class Json
    {
        static JavaScriptSerializer Ser() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 }; }

        public static object Parse(string text)
        {
            try { return Normalize(Ser().DeserializeObject(text)); } catch { return null; }
        }

        public static string Stringify(object o) { return Ser().Serialize(o); }

        public static string Pretty(object o)
        {
            var sb = new StringBuilder();
            Write(sb, o, 0);
            return sb.ToString();
        }

        static object Normalize(object o)
        {
            var d = o as IDictionary<string, object>;
            if (d != null) return d.ToDictionary(kv => kv.Key, kv => Normalize(kv.Value));
            if (o is string || o == null) return o;
            var e = o as IEnumerable;
            if (e != null) return e.Cast<object>().Select(Normalize).ToList();
            return o;
        }

        static void Write(StringBuilder sb, object o, int ind)
        {
            string pad = new string(' ', ind * 2), pad2 = new string(' ', (ind + 1) * 2);
            var d = o as IDictionary<string, object>;
            if (d != null)
            {
                if (d.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                int i = 0;
                foreach (var kv in d)
                {
                    sb.Append(pad2).Append(Stringify(kv.Key)).Append(": ");
                    Write(sb, kv.Value, ind + 1);
                    sb.Append(++i < d.Count ? ",\n" : "\n");
                }
                sb.Append(pad).Append('}');
                return;
            }
            var e = o as IEnumerable;
            if (e != null && !(o is string))
            {
                var items = e.Cast<object>().ToList();
                if (items.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++)
                {
                    sb.Append(pad2);
                    Write(sb, items[i], ind + 1);
                    sb.Append(i < items.Count - 1 ? ",\n" : "\n");
                }
                sb.Append(pad).Append(']');
                return;
            }
            sb.Append(Stringify(o));
        }

        public static Dictionary<string, object> Obj(object o) { return o as Dictionary<string, object>; }
        public static List<object> Arr(object o) { return o as List<object>; }

        public static string Str(Dictionary<string, object> d, string key)
        {
            object v; return d != null && d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : null;
        }

        public static bool? Bool(Dictionary<string, object> d, string key)
        {
            object v; if (d == null || !d.TryGetValue(key, out v) || v == null) return null;
            if (v is bool) return (bool)v;
            return null;
        }

        public static double? Num(Dictionary<string, object> d, string key)
        {
            object v; if (d == null || !d.TryGetValue(key, out v) || v == null) return null;
            try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return null; }
        }

        public static List<string> Strings(object o)
        {
            var l = Arr(o);
            return l == null ? new List<string>() : l.OfType<string>().ToList();
        }
    }

    /// <summary>Everything the user can change, in %APPDATA%\CopyVista\prefs.json. The MCP process reads the same file, so every read goes to disk.</summary>
    public static class Prefs
    {
        public static readonly string DataDir = Path.Combine(
            Environment.GetEnvironmentVariable("APPDATA") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Roaming"),
            "CopyVista");
        static readonly string FilePath = Path.Combine(DataDir, "prefs.json");
        static readonly object Gate = new object();

        public static event Action<string> Changed;

        static Dictionary<string, object> Defaults()
        {
            return new Dictionary<string, object>
            {
                { "sortByCategory", true }, { "useAI", true }, { "copyOnSave", false }, { "showMenuBarIcon", true },
                { "mcpEnabled", true }, { "windowCaptureEnabled", true }, { "alwaysAllowedApps", new List<object>() },
                { "hiddenToolbarItems", new List<object>() }, { "aspectRatio", "custom" }, { "appearance", "system" },
                { "recentShots", new List<object>() }, { "autoUpdate", true },
            };
        }

        static Dictionary<string, object> Read()
        {
            var all = Defaults();
            try
            {
                var saved = Json.Obj(Json.Parse(File.ReadAllText(FilePath)));
                if (saved != null) foreach (var kv in saved) all[kv.Key] = kv.Value;
            }
            catch { }
            return all;
        }

        static void Write(Dictionary<string, object> all)
        {
            Directory.CreateDirectory(DataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, Json.Pretty(all));
            if (File.Exists(FilePath)) File.Delete(FilePath);
            File.Move(tmp, FilePath);
        }

        public static object Get(string key) { lock (Gate) { object v; return Read().TryGetValue(key, out v) ? v : null; } }
        public static bool Bool(string key) { var v = Get(key); return v is bool && (bool)v; }
        public static string Str(string key) { return Convert.ToString(Get(key)); }
        public static List<string> List(string key) { return Json.Strings(Get(key)); }

        public static void Set(string key, object value)
        {
            lock (Gate) { var all = Read(); all[key] = value; Write(all); }
            var h = Changed; if (h != null) h(key);
        }

        public static void SetList(string key, IEnumerable<string> items) { Set(key, items.Cast<object>().ToList()); }

        public static string SaveFolder
        {
            get
            {
                var v = Get("saveFolder") as string;
                return string.IsNullOrEmpty(v) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures", "CopyVista") : v;
            }
        }

        /// <summary>"C:\Users\me\Pictures\CopyVista" shown as "~\Pictures\CopyVista".</summary>
        public static string FolderDisplay
        {
            get
            {
                var f = SaveFolder; var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return f.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + f.Substring(home.Length) : f;
            }
        }

        public class Recent { public string Path; public DateTime Date; }

        public static void AddRecent(string path)
        {
            lock (Gate)
            {
                var all = Read();
                var list = Json.Arr(all["recentShots"]) ?? new List<object>();
                list = list.Where(o => Json.Str(Json.Obj(o), "path") != path).ToList();
                list.Insert(0, new Dictionary<string, object> { { "path", path }, { "date", DateTime.UtcNow.ToString("o") } });
                all["recentShots"] = list.Take(5).ToList();
                Write(all);
            }
            var h = Changed; if (h != null) h("recentShots");
        }

        public static List<Recent> Recents()
        {
            var res = new List<Recent>();
            foreach (var o in Json.Arr(Get("recentShots")) ?? new List<object>())
            {
                var d = Json.Obj(o); var p = Json.Str(d, "path");
                if (p == null || !File.Exists(p)) continue;
                DateTime dt; if (!DateTime.TryParse(Json.Str(d, "date"), null, System.Globalization.DateTimeStyles.RoundtripKind, out dt)) dt = DateTime.UtcNow;
                res.Add(new Recent { Path = p, Date = dt });
            }
            return res;
        }
    }

    public class ToolbarItem
    {
        public string Id, Title, Group; public bool Required;
        public static readonly List<ToolbarItem> All = new List<ToolbarItem>
        {
            new ToolbarItem { Id = "pointer", Title = "Pointer", Group = "tools", Required = true },
            new ToolbarItem { Id = "rectangle", Title = "Rectangle", Group = "tools" },
            new ToolbarItem { Id = "ellipse", Title = "Ellipse", Group = "tools" },
            new ToolbarItem { Id = "arrow", Title = "Arrow", Group = "tools" },
            new ToolbarItem { Id = "line", Title = "Line", Group = "tools" },
            new ToolbarItem { Id = "pen", Title = "Pen", Group = "tools" },
            new ToolbarItem { Id = "marker", Title = "Marker", Group = "tools" },
            new ToolbarItem { Id = "magnifier", Title = "Magnifier", Group = "tools" },
            new ToolbarItem { Id = "pixelate", Title = "Pixelate", Group = "tools" },
            new ToolbarItem { Id = "text", Title = "Text", Group = "tools" },
            new ToolbarItem { Id = "color", Title = "Colours", Group = "tools" },
            new ToolbarItem { Id = "aspect", Title = "Aspect ratio", Group = "tools" },
            new ToolbarItem { Id = "undo", Title = "Undo", Group = "actions" },
            new ToolbarItem { Id = "cutOut", Title = "Cut out", Group = "actions" },
            new ToolbarItem { Id = "copyText", Title = "Copy text", Group = "actions" },
            new ToolbarItem { Id = "copy", Title = "Copy", Group = "actions" },
            new ToolbarItem { Id = "save", Title = "Save", Group = "actions" },
            new ToolbarItem { Id = "close", Title = "Close", Group = "actions" },
        };
        public static bool Shown(string id) { return id == "pointer" || !Prefs.List("hiddenToolbarItems").Contains(id); }
    }

    /// <summary>Runs a child process with a timeout, no window, output captured.</summary>
    public static class Proc
    {
        public static string Run(string file, string args, int timeoutMs, out string error)
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            using (var p = Process.Start(psi))
            {
                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } error = "timed out"; return ""; }
                error = e.Result.Trim();
                return o.Result.Trim();
            }
        }

        public static Task<string> PowerShell(string scriptFile, string args, int timeoutMs = 60000)
        {
            return Task.Run(() =>
            {
                string err;
                var o = Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + scriptFile + "\" " + args, timeoutMs, out err);
                if (string.IsNullOrEmpty(o) && !string.IsNullOrEmpty(err)) throw new Exception(err.Split('\n')[0].Trim());
                return o;
            });
        }
    }

    /// <summary>Text recognition with Windows' built-in on-device OCR (Windows.Media.Ocr), through a small embedded PowerShell script.</summary>
    public static class Ocr
    {
        public class Word { public string T; public double X, Y, W, H; }
        public class Line { public string Text; public List<Word> Words = new List<Word>(); }
        public class Result { public List<Line> Lines = new List<Line>(); public int Width, Height; public string Lang, Error; }

        static string script;
        static readonly object Gate = new object();

        static string ScriptPath()
        {
            lock (Gate)
            {
                if (script != null && File.Exists(script)) return script;
                var dir = StorePackage.SharedDir("bin", Path.Combine(Prefs.DataDir, "bin"));
                var path = Path.Combine(dir, "ocr.ps1");
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ocr.ps1"))
                using (var r = new StreamReader(s, Encoding.UTF8))
                {
                    var text = r.ReadToEnd();
                    if (!File.Exists(path) || File.ReadAllText(path) != text) File.WriteAllText(path, text, new UTF8Encoding(true));
                }
                return script = path;
            }
        }

        public static string TempFile(string ext) { return Path.Combine(StorePackage.SharedDir("temp", Path.GetTempPath()), "copyvista-" + Guid.NewGuid().ToString("N").Substring(0, 12) + "." + ext); }

        /// <summary>Never throws; Lines is empty and Error set on failure.</summary>
        public static async Task<Result> RecognizeFile(string pngPath)
        {
            var res = new Result();
            try
            {
                var o = await Proc.PowerShell(ScriptPath(), "-Path \"" + pngPath + "\"");
                var d = Json.Obj(Json.Parse(o));
                if (d == null) throw new Exception("no OCR output");
                res.Width = (int)(Json.Num(d, "width") ?? 0); res.Height = (int)(Json.Num(d, "height") ?? 0); res.Lang = Json.Str(d, "lang");
                object linesObj; d.TryGetValue("lines", out linesObj);
                var lines = Json.Arr(linesObj) ?? (linesObj != null ? new List<object> { linesObj } : new List<object>());
                foreach (var lo in lines)
                {
                    var ld = Json.Obj(lo); if (ld == null) continue;
                    var line = new Line { Text = Json.Str(ld, "text") ?? "" };
                    object wo; ld.TryGetValue("words", out wo);
                    foreach (var w in Json.Arr(wo) ?? (wo != null ? new List<object> { wo } : new List<object>()))
                    {
                        var wd = Json.Obj(w); if (wd == null) continue;
                        line.Words.Add(new Word { T = Json.Str(wd, "t") ?? "", X = Json.Num(wd, "x") ?? 0, Y = Json.Num(wd, "y") ?? 0, W = Json.Num(wd, "w") ?? 0, H = Json.Num(wd, "h") ?? 0 });
                    }
                    res.Lines.Add(line);
                }
            }
            catch (Exception e) { res.Error = e.Message; }
            return res;
        }

        public static async Task<Result> Recognize(byte[] png)
        {
            var f = TempFile("png");
            File.WriteAllBytes(f, png);
            try { return await RecognizeFile(f); } finally { try { File.Delete(f); } catch { } }
        }

        public static string TextOf(Result r)
        {
            var t = string.Join("\n", r.Lines.Select(l => l.Text));
            return t.Length > 4000 ? t.Substring(0, 4000) : t;
        }

        static Task<string> statusTask;
        /// <summary>One line for Settings: is Windows text recognition available?</summary>
        public static Task<string> Status()
        {
            if (statusTask == null)
                statusTask = Proc.PowerShell(ScriptPath(), "-Check", 20000).ContinueWith(t =>
                {
                    try
                    {
                        var d = Json.Obj(Json.Parse(t.Result));
                        return Json.Bool(d, "ok") == true ? "Windows text recognition ready" : "No Windows OCR language installed - names come from the app only";
                    }
                    catch { return "Windows text recognition unavailable - names come from the app only"; }
                });
            return statusTask;
        }
    }

    /// <summary>Names a screenshot from its on-screen text and the app it came from, and picks a folder category.</summary>
    public static class Namer
    {
        public static readonly string[] Categories = { "Code", "Design", "Web", "Chat", "Documents", "Photos", "Video", "Games", "Finance", "Errors", "Other" };

        static readonly KeyValuePair<System.Text.RegularExpressions.Regex, string>[] AppRules =
        {
            R(@"code|studio|devenv|idea|pycharm|webstorm|rider|clion|sublime|notepad\+\+|terminal|powershell|cmd|bash|wsl|git|xcode|vim|emacs|cursor|windsurf", "Code"),
            R(@"figma|photoshop|illustrator|sketch|canva|gimp|inkscape|blender|affinity|xd|lightroom", "Design"),
            R(@"chrome|edge|firefox|brave|opera|vivaldi|safari|arc", "Web"),
            R(@"slack|teams|discord|telegram|whatsapp|signal|messenger|outlook|mail|thunderbird|zoom|skype", "Chat"),
            R(@"word|excel|powerpoint|onenote|acrobat|reader|pdf|notion|obsidian|evernote|libreoffice|writer|calc|sheets|docs|notepad$", "Documents"),
            R(@"photos|paint|snip", "Photos"),
            R(@"vlc|media|netflix|youtube|spotify|obs|premiere|resolve|davinci|capcut|clipchamp", "Video"),
            R(@"steam|epic|game|xbox|minecraft|riot|battle\.net|origin", "Games"),
            R(@"quicken|ynab|bank|invoice|quickbooks|wallet|coinbase|binance|paypal|stripe", "Finance"),
        };
        static readonly KeyValuePair<System.Text.RegularExpressions.Regex, string>[] TextRules =
        {
            R(@"\b(error|exception|failed|failure|fatal|traceback|stack trace|cannot|can't|unable to|not found|0x[0-9a-f]{4,}|segmentation fault|undefined)\b", "Errors"),
            R(@"\b(invoice|total due|amount due|receipt|balance|payment|subtotal|tax)\b|\$\s?\d", "Finance"),
            R(@"\b(function|const |import |class |def |return |npm |git |commit|compiler|console\.log|exit code)\b", "Code"),
        };

        static KeyValuePair<System.Text.RegularExpressions.Regex, string> R(string pattern, string cat)
        {
            return new KeyValuePair<System.Text.RegularExpressions.Regex, string>(
                new System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase), cat);
        }

        public static string CategoryFor(string text, string app)
        {
            text = text ?? "";
            var hit = TextRules.Where(r => r.Key.IsMatch(text)).Select(r => r.Value).FirstOrDefault();
            if (hit == "Errors") return "Errors"; // an error dialog in a browser is still an error
            var byApp = AppRules.Where(r => r.Key.IsMatch(app ?? "")).Select(r => r.Value).FirstOrDefault();
            return byApp ?? hit ?? "Other";
        }

        static string BestLine(string text)
        {
            var ok = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Where(l =>
            {
                int letters = l.Count(char.IsLetter);
                return letters >= 6 && letters * 2 >= l.Length;
            }).ToList();
            return ok.Count == 0 ? null : ok.Aggregate((a, b) => b.Length > a.Length ? b : a);
        }

        public static void Analyze(string text, string app, out string name, out string category)
        {
            var line = BestLine(text ?? "");
            var b = line != null ? string.Join(" ", line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Take(6)) : "Screenshot";
            if (!string.IsNullOrEmpty(app) && b.IndexOf(app, StringComparison.OrdinalIgnoreCase) < 0) b = app + " - " + b;
            name = b; category = CategoryFor(text, app);
        }
    }

    public static class Saver
    {
        static readonly System.Text.RegularExpressions.Regex Reserved = new System.Text.RegularExpressions.Regex(@"^(con|prn|aux|nul|com[1-9]|lpt[1-9])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        public static string TimestampName(DateTime? d = null)
        {
            var t = d ?? DateTime.Now;
            return string.Format("Screenshot {0:yyyy-MM-dd} at {0:HH.mm.ss}", t);
        }

        /// <summary>Strips characters Windows doesn't allow in file names and keeps the name a sensible length.</summary>
        public static string Sanitize(string s)
        {
            var sb = new StringBuilder();
            foreach (var c in s ?? "") sb.Append("\\/:?%*|\"<>".IndexOf(c) >= 0 || c < 32 ? ' ' : c);
            var parts = sb.ToString().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var o = string.Join(" ", parts).Trim('.', ' ', '-');
            if (o.Length > 70) o = o.Substring(0, 70).Trim();
            if (Reserved.IsMatch(o)) o += " file";
            return o;
        }

        public static string Write(byte[] png, string name, string category)
        {
            var dir = Prefs.SaveFolder;
            if (!string.IsNullOrEmpty(category) && Prefs.Bool("sortByCategory"))
            {
                var c = Sanitize(category);
                if (c.Length > 0) dir = Path.Combine(dir, c);
            }
            Directory.CreateDirectory(dir);
            var b = Sanitize(name); if (b.Length == 0) b = TimestampName();
            var file = Path.Combine(dir, b + ".png");
            for (int n = 2; File.Exists(file); n++) file = Path.Combine(dir, b + " " + n + ".png");
            var tmp = file + ".tmp";
            File.WriteAllBytes(tmp, png);
            File.Move(tmp, file);
            return file;
        }
    }

    /// <summary>A JSON index of saved screenshots (index.json). The app adds to it on every save; the MCP server reads it without the app running.</summary>
    public static class Index
    {
        public class Entry
        {
            public string Id, Path, Name, Category, App, Text; public DateTime Date; public int Width, Height;
            public Dictionary<string, object> ToDict()
            {
                return new Dictionary<string, object> { { "id", Id }, { "path", Path }, { "name", Name }, { "category", Category ?? "" }, { "app", App },
                    { "date", Date.ToString("o") }, { "width", Width }, { "height", Height }, { "text", Text ?? "" } };
            }
        }
        public class Hit { public Entry Entry; public int Score; public string Snippet; }

        static readonly string FilePath = System.IO.Path.Combine(Prefs.DataDir, "index.json");
        static readonly object Gate = new object();

        public static List<Entry> Load()
        {
            lock (Gate)
            {
                var list = new List<Entry>();
                try
                {
                    foreach (var o in Json.Arr(Json.Parse(File.ReadAllText(FilePath))) ?? new List<object>())
                    {
                        var d = Json.Obj(o); if (d == null) continue;
                        DateTime dt; DateTime.TryParse(Json.Str(d, "date"), null, System.Globalization.DateTimeStyles.RoundtripKind, out dt);
                        list.Add(new Entry { Id = Json.Str(d, "id"), Path = Json.Str(d, "path"), Name = Json.Str(d, "name") ?? "", Category = Json.Str(d, "category") ?? "",
                            App = Json.Str(d, "app"), Text = Json.Str(d, "text") ?? "", Date = dt, Width = (int)(Json.Num(d, "width") ?? 0), Height = (int)(Json.Num(d, "height") ?? 0) });
                    }
                }
                catch { }
                return list;
            }
        }

        public static void Save(List<Entry> entries)
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Prefs.DataDir);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, Json.Stringify(entries.Select(e => e.ToDict()).Cast<object>().ToList()));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
        }

        static string NewId() { return Guid.NewGuid().ToString("N").Substring(0, 8); }

        public static Entry Add(string path, string name, string category, string app, int width, int height, string text)
        {
            var entries = Load().Where(e => !string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)).ToList();
            var entry = new Entry { Id = NewId(), Path = path, Name = name, Category = category ?? "", App = app, Date = DateTime.UtcNow, Width = width, Height = height, Text = text ?? "" };
            entries.Add(entry);
            Save(entries);
            return entry;
        }

        static IEnumerable<string> Walk(string dir)
        {
            IEnumerable<string> files = new string[0], dirs = new string[0];
            try { files = Directory.GetFiles(dir, "*.png"); dirs = Directory.GetDirectories(dir); } catch { }
            foreach (var f in files) yield return f;
            foreach (var d in dirs) foreach (var f in Walk(d)) yield return f;
        }

        /// <summary>Drops entries whose files are gone and reads screenshots in the save folder that were never indexed (at most <paramref name="limit"/> per call).</summary>
        public static async Task<List<Entry>> Sync(string saveFolder, int limit = 25)
        {
            var entries = Load(); bool changed = false;
            int before = entries.Count;
            entries = entries.Where(e => File.Exists(e.Path)).ToList();
            if (entries.Count != before) changed = true;
            var known = new HashSet<string>(entries.Select(e => e.Path.ToLowerInvariant()));
            int added = 0;
            foreach (var p in Walk(saveFolder))
            {
                if (known.Contains(p.ToLowerInvariant())) continue;
                if (added >= limit) break;
                int w = 0, h = 0;
                try { using (var img = System.Drawing.Image.FromFile(p)) { w = img.Width; h = img.Height; } } catch { continue; }
                var reading = await Ocr.RecognizeFile(p);
                var parent = System.IO.Path.GetDirectoryName(p);
                var cat = string.Equals(System.IO.Path.GetFullPath(parent).TrimEnd('\\'), System.IO.Path.GetFullPath(saveFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "" : System.IO.Path.GetFileName(parent);
                entries.Add(new Entry { Id = NewId(), Path = p, Name = System.IO.Path.GetFileNameWithoutExtension(p), Category = cat, App = null,
                    Date = File.GetCreationTimeUtc(p), Width = w, Height = h, Text = Ocr.TextOf(reading) });
                added++; changed = true;
            }
            if (changed) Save(entries);
            return entries;
        }

        static string[] Words(string q)
        {
            return System.Text.RegularExpressions.Regex.Split((q ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0).ToArray();
        }

        static string Snippet(string text, string[] ws)
        {
            if (ws.Length == 0) return null;
            int i = text.IndexOf(ws[0], StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            int s = Math.Max(0, i - 40), e = Math.Min(text.Length, i + ws[0].Length + 80);
            return text.Substring(s, e - s).Replace("\n", " ");
        }

        /// <summary>Every word of the query must appear in the name, folder, app or text. An empty query returns the newest.</summary>
        public static List<Hit> Search(List<Entry> entries, string query, string app, string category, int? days, int limit)
        {
            var ws = Words(query);
            DateTime? cutoff = days.HasValue ? DateTime.UtcNow.AddDays(-days.Value) : (DateTime?)null;
            var hits = new List<Hit>();
            foreach (var e in entries)
            {
                if (!string.IsNullOrEmpty(app) && (e.App ?? "").IndexOf(app, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!string.IsNullOrEmpty(category) && (e.Category ?? "").IndexOf(category, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (cutoff.HasValue && e.Date < cutoff.Value) continue;
                string name = e.Name.ToLowerInvariant(), meta = ((e.Category ?? "") + " " + (e.App ?? "")).ToLowerInvariant(), text = (e.Text ?? "").ToLowerInvariant();
                int score = 0; bool matched = true;
                foreach (var w in ws)
                {
                    int s = 0;
                    if (name.Contains(w)) s += 5;
                    if (meta.Contains(w)) s += 3;
                    if (text.Contains(w)) s += 1;
                    if (s == 0) { matched = false; break; }
                    score += s;
                }
                if (matched) hits.Add(new Hit { Entry = e, Score = score, Snippet = Snippet(e.Text ?? "", ws) });
            }
            return hits.OrderByDescending(h => h.Score).ThenByDescending(h => h.Entry.Date).Take(limit).ToList();
        }
    }

    /// <summary>A named look for window captures, so every screenshot in a set of docs matches.</summary>
    public class Preset
    {
        public string Background; public int? Padding; public bool? Shadow; public int? Scale; public List<string> Redact;

        public string Summary()
        {
            var p = new List<string>();
            if (Background != null) p.Add("background " + Background);
            if (Padding.HasValue) p.Add("padding " + Padding);
            if (Shadow.HasValue) p.Add(Shadow.Value ? "shadow" : "no shadow");
            if (Scale.HasValue) p.Add(Scale + "x");
            if (Redact != null && Redact.Count > 0) p.Add("redact " + string.Join("+", Redact));
            return p.Count == 0 ? "(no settings)" : string.Join(", ", p);
        }

        public Dictionary<string, object> ToDict()
        {
            var d = new Dictionary<string, object>();
            if (Background != null) d["background"] = Background;
            if (Padding.HasValue) d["padding"] = Padding.Value;
            if (Shadow.HasValue) d["shadow"] = Shadow.Value;
            if (Scale.HasValue) d["scale"] = Scale.Value;
            if (Redact != null) d["redact"] = Redact.Cast<object>().ToList();
            return d;
        }

        public static Preset From(Dictionary<string, object> d)
        {
            var p = new Preset { Background = Json.Str(d, "background") };
            var pad = Json.Num(d, "padding"); if (pad.HasValue) p.Padding = (int)pad.Value;
            p.Shadow = Json.Bool(d, "shadow");
            var sc = Json.Num(d, "scale"); if (sc.HasValue) p.Scale = (int)sc.Value;
            if (d.ContainsKey("redact")) p.Redact = Json.Strings(d["redact"]);
            return p;
        }
    }

    public static class Presets
    {
        public static readonly Dictionary<string, Preset> BuiltIn = new Dictionary<string, Preset>
        {
            { "docs-light", new Preset { Background = "#f4f1ea", Padding = 64, Shadow = true } },
            { "docs-dark", new Preset { Background = "#1a1b26", Padding = 64, Shadow = true } },
        };
        static readonly string FilePath = Path.Combine(Prefs.DataDir, "presets.json");

        public static Dictionary<string, Preset> Custom()
        {
            var res = new Dictionary<string, Preset>();
            try
            {
                var d = Json.Obj(Json.Parse(File.ReadAllText(FilePath)));
                if (d != null) foreach (var kv in d) { var o = Json.Obj(kv.Value); if (o != null) res[kv.Key] = Preset.From(o); }
            }
            catch { }
            return res;
        }

        public static Dictionary<string, Preset> All()
        {
            var all = new Dictionary<string, Preset>(BuiltIn);
            foreach (var kv in Custom()) all[kv.Key] = kv.Value;
            return all;
        }

        public static string Key(string name)
        {
            var s = (name ?? "").ToLowerInvariant().Trim().Replace(' ', '-');
            var sb = new StringBuilder();
            foreach (var c in s) if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_') sb.Append(c);
            return sb.Length > 32 ? sb.ToString(0, 32) : sb.ToString();
        }

        public static KeyValuePair<string, Preset>? Find(string name)
        {
            var k = Key(name); Preset p;
            return k.Length > 0 && All().TryGetValue(k, out p) ? new KeyValuePair<string, Preset>(k, p) : (KeyValuePair<string, Preset>?)null;
        }

        public static List<string> Names() { return All().Keys.OrderBy(k => k, StringComparer.Ordinal).ToList(); }
        public static bool IsBuiltIn(string key) { return BuiltIn.ContainsKey(key) && !Custom().ContainsKey(key); }

        static void WriteAll(Dictionary<string, Preset> saved)
        {
            Directory.CreateDirectory(Prefs.DataDir);
            var d = new Dictionary<string, object>();
            foreach (var k in saved.Keys.OrderBy(k => k, StringComparer.Ordinal)) d[k] = saved[k].ToDict();
            File.WriteAllText(FilePath, Json.Pretty(d));
        }

        public static string Save(string name, Preset preset)
        {
            var k = Key(name);
            if (k.Length == 0) throw new Exception("A preset name needs letters, digits, - or _ (up to 32 characters).");
            var saved = Custom(); saved[k] = preset; WriteAll(saved);
            return k;
        }

        /// <summary>Removes a saved preset. A built-in comes back if it had been replaced. False if nothing was saved under that name.</summary>
        public static bool Remove(string name)
        {
            var k = Key(name); var saved = Custom();
            if (!saved.Remove(k)) return false;
            WriteAll(saved); return true;
        }

        /// <summary>Fills the keys the request left out from the named preset. Returns the preset that was applied.</summary>
        public static string Apply(string name, Dictionary<string, object> request)
        {
            var found = string.IsNullOrEmpty(name) ? null : Find(name);
            if (found == null) return null;
            var p = found.Value.Value;
            if (!request.ContainsKey("background") && p.Background != null) request["background"] = p.Background;
            if (!request.ContainsKey("padding") && p.Padding.HasValue) request["padding"] = p.Padding.Value;
            if (!request.ContainsKey("shadow") && p.Shadow.HasValue) request["shadow"] = p.Shadow.Value;
            if (!request.ContainsKey("scale") && p.Scale.HasValue) request["scale"] = p.Scale.Value;
            if (!request.ContainsKey("redact") && p.Redact != null) request["redact"] = p.Redact.Cast<object>().ToList();
            return found.Value.Key;
        }
    }
}
