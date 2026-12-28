// MEKTOS – domovska obrazovka, casovace pres hru, cyklus hangaru, cteni logu hry, komodity, blueprinty a uvodni animace.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace Mektos
{
    // ---------- Maly ctec JSONu (objekt = Dictionary, pole = List, cislo = double) ----------
    class Json
    {
        readonly string s; int i;
        Json(string t) { s = t; }
        public static object Parse(string t) { var j = new Json(t); object v = j.Value(0); j.Space(); if (j.i != t.Length) throw new FormatException("JSON"); return v; }
        void Space() { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
        char Next() { Space(); if (i >= s.Length) throw new FormatException("JSON"); return s[i]; }
        object Value(int depth)
        {
            if (depth > 60) throw new FormatException("JSON"); char c = Next();
            if (c == '{')
            {
                var d = new Dictionary<string, object>(); i++; if (Next() == '}') { i++; return d; }
                while (true) { if (Next() != '"') throw new FormatException("JSON"); string k = Text(); if (Next() != ':') throw new FormatException("JSON"); i++; d[k] = Value(depth + 1); c = Next(); i++; if (c == '}') return d; if (c != ',') throw new FormatException("JSON"); }
            }
            if (c == '[')
            {
                var l = new List<object>(); i++; if (Next() == ']') { i++; return l; }
                while (true) { l.Add(Value(depth + 1)); c = Next(); i++; if (c == ']') return l; if (c != ',') throw new FormatException("JSON"); }
            }
            if (c == '"') return Text();
            int a = i; while (i < s.Length && ",]} \t\r\n".IndexOf(s[i]) < 0) i++; string w = s.Substring(a, i - a);
            if (w == "null") return null; if (w == "true") return true; if (w == "false") return false;
            return double.Parse(w, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        string Text()
        {
            var b = new StringBuilder(); i++;
            while (true)
            {
                if (i >= s.Length) throw new FormatException("JSON"); char c = s[i++]; if (c == '"') return b.ToString(); if (c != '\\') { b.Append(c); continue; }
                if (i >= s.Length) throw new FormatException("JSON"); c = s[i++];
                if (c == 'u') { if (i + 4 > s.Length) throw new FormatException("JSON"); b.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; }
                else b.Append(c == 'n' ? '\n' : c == 't' ? '\t' : c == 'r' ? '\r' : c == 'b' ? '\b' : c == 'f' ? '\f' : c);
            }
        }
        public static object At(object o, string k) { var d = o as Dictionary<string, object>; object v; return d != null && d.TryGetValue(k, out v) ? v : null; }
        public static string Str(object o, string k) { return At(o, k) as string ?? ""; }
        public static double Num(object o, string k) { object v = At(o, k); return v is double ? (double)v : 0; }
        public static List<object> List(object o, string k) { return At(o, k) as List<object> ?? new List<object>(); }
    }

    // ---------- Stazeni verejnych dat s ulozenou kopii ----------
    static class Net
    {
        public static string Get(string url)
        {
            System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072; // TLS 1.2
            using (var w = new System.Net.WebClient { Encoding = Encoding.UTF8 }) { w.Headers["User-Agent"] = "MEKTOS/" + Updater.Mine.ToString(3); w.Headers["Accept"] = "application/json"; return w.DownloadString(url); }
        }
        public static string Cache(string name) { return Path.Combine(Program.DataDir, name); }
        public static void Keep(string name, string text) { try { Directory.CreateDirectory(Program.DataDir); File.WriteAllText(Cache(name), text, Encoding.UTF8); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    // ---------- Cas cesky ----------
    static class When
    {
        public static string Day(DateTime utc, DateTime nowUtc)
        {
            DateTime t = utc.ToLocalTime(), n = nowUtc.ToLocalTime(); int d = (n.Date - t.Date).Days; string h = t.ToString("H:mm");
            return d == 0 ? "dnes v " + h : d == 1 ? "včera v " + h : d == -1 ? "zítra v " + h : t.Day + ". " + t.Month + ". v " + h;
        }
    }

    // ---------- Executive Hangar v Pyru: 65 minut otevreny, 120 zavreny, pro vsechny servery stejne ----------
    // Vychozi cas a delky zverejnuje exec.xyxyll.com (licence MIT). Po patchi se muze posunout: opravi se souborem hangar.txt na GitHubu nebo tlacitkem.
    class Hangar
    {
        public DateTime Anchor = new DateTime(2026, 12, 23, 23, 49, 17, 924, DateTimeKind.Utc); public double OpenMs = 3900098, ClosedMs = 7200181; public bool Mine;
        public bool Open(DateTime now, out TimeSpan left, out int lights)
        {
            double cycle = OpenMs + ClosedMs, t = (now - Anchor).TotalMilliseconds % cycle; if (t < 0) t += cycle; bool o = t < OpenMs;
            left = TimeSpan.FromMilliseconds(o ? OpenMs - t : cycle - t); lights = o ? Math.Max(0, 5 - (int)(t / 720000)) : Math.Min(4, (int)((t - OpenMs) / (ClosedMs / 5))); return o;
        }
        // hangar.txt: 1. radek cas otevreni v UTC, 2. ms otevreno, 3. ms zavreno; plati novejsi udaj
        public bool Read(string text)
        {
            var l = text.Replace("\r", "").Split(new[] { '\n' }); DateTime a; double o, c;
            if (l.Length < 3 || !DateTime.TryParse(l[0].Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out a)) return false;
            if (!double.TryParse(l[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out o) || !double.TryParse(l[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out c) || o < 60000 || c < 60000 || o + c > 864e5) return false;
            if (Mine && a <= Anchor) return false; Anchor = a; OpenMs = o; ClosedMs = c; Mine = false; return true;
        }
        public void Sync(DateTime opened) { Anchor = opened; Mine = true; Save(); }
        public void Reset() { var d = new Hangar(); Anchor = d.Anchor; OpenMs = d.OpenMs; ClosedMs = d.ClosedMs; Mine = false; Save(); }
        public void Save() { Net.Keep("hangar.txt", Anchor.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) + "\n" + OpenMs.ToString("0", CultureInfo.InvariantCulture) + "\n" + ClosedMs.ToString("0", CultureInfo.InvariantCulture) + "\n" + (Mine ? "moje" : "")); }
        public void Load() { try { string f = Net.Cache("hangar.txt"); if (File.Exists(f)) { string t = File.ReadAllText(f, Encoding.UTF8); if (Read(t)) Mine = t.TrimEnd(new[] { '\r', '\n', ' ' }).EndsWith("moje"); } } catch (IOException) { } }
        public string Text(DateTime now) { TimeSpan l; int n; bool o = Open(now, out l, out n); return (o ? "otevřený, zavře se za " : "zavřený, otevře se za ") + JumpTime.Clock(l.TotalSeconds); }
    }

    // ---------- Log hry (Game.log): jen cteni ----------
    // Hra sem sama pise, proc skoncilo spojeni, ktere blueprinty hrac dostal a kdy dobehla rafinerie.
    class GameLog
    {
        public class Item { public string Name; public DateTime At; }
        public readonly List<Item> Prints = new List<Item>(), Refined = new List<Item>(); readonly HashSet<string> done = new HashSet<string>();
        public string ExitKind = "", ExitWhy = "", Station = "", Place = ""; public DateTime ExitAt, StationAt, PlaceAt, Closed; public volatile bool Running, Busy; public volatile int Left;
        public Action Ready; public event Action<string, Item> News; // jen z prave psaneho logu
        public bool HelmetOff; public readonly Dictionary<string, int> Hurt = new Dictionary<string, int>(); bool inPu, live, dirty; DateTime last; readonly string path;

        public GameLog(string state)
        {
            path = state; if (path == null || !File.Exists(path)) return;
            var lines = File.ReadAllLines(path, Encoding.UTF8); bool v2 = Array.IndexOf(lines, "verze\t2") >= 0; // starsi zaznam neznal kontrakty, logy se jednou projdou znovu
            foreach (var x in lines)
            {
                var f = x.Split(new[] { '\t' }); long t = 0; if (f[0] == "verze") continue; if (f[0] == "kon" && f.Length == 8) { long e; if (long.TryParse(f[1], out t) && long.TryParse(f[7], out e) && t >= 0 && e >= 0 && t < DateTime.MaxValue.Ticks && e < DateTime.MaxValue.Ticks) Deals.Add(new Deal { At = new DateTime(t, DateTimeKind.Utc), Id = f[2], Title = f[3], Def = f[4], Goal = f[5], State = f[6], End = new DateTime(e, DateTimeKind.Utc) }); continue; } if (f.Length > 1) long.TryParse(f[1], out t); if (t < 0 || t > DateTime.MaxValue.Ticks) continue; var at = new DateTime(t, DateTimeKind.Utc);
                if (f[0] == "soubor" && f.Length == 2) { if (v2) done.Add(f[1]); } else if (f.Length < 3) { if (f[0] == "zavreno") Closed = at; }
                else if (f[0] == "bp") Prints.Add(new Item { Name = f[2], At = at }); else if (f[0] == "raf") Refined.Add(new Item { Name = f[2], At = at });
                else if (f[0] == "stanice") { Station = Loc.Full(f[2]); StationAt = at; } else if (f[0] == "misto") { Place = f[2]; PlaceAt = at; }
                else if (f[0] == "konec" && f.Length == 4) { ExitAt = at; ExitKind = f[2]; ExitWhy = f[3]; }
            }
        }
        public void Save(DateTime now)
        {
            if (path == null) return; var o = new List<string>();
            lock (this)
            {
                Func<string, string> c = delegate(string x) { return x.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); };
                o.Add("verze\t2"); foreach (var d in Deals) o.Add("kon\t" + d.At.Ticks + "\t" + d.Id + "\t" + c(d.Title) + "\t" + d.Def + "\t" + c(d.Goal) + "\t" + d.State + "\t" + d.End.Ticks);
                foreach (var d in done) o.Add("soubor\t" + d); foreach (var p in Prints) o.Add("bp\t" + p.At.Ticks + "\t" + c(p.Name)); foreach (var p in Refined) o.Add("raf\t" + p.At.Ticks + "\t" + c(p.Name));
                if (Station != "") o.Add("stanice\t" + StationAt.Ticks + "\t" + c(Station)); if (Place != "") o.Add("misto\t" + PlaceAt.Ticks + "\t" + c(Place)); if (ExitKind != "") o.Add("konec\t" + ExitAt.Ticks + "\t" + ExitKind + "\t" + c(ExitWhy));
                o.Add("zavreno\t" + now.Ticks); dirty = false;
                try { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllLines(path, o.ToArray(), Encoding.UTF8); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        static string Between(string l, string a, string b) { int i = l.IndexOf(a, StringComparison.Ordinal); if (i < 0) return ""; i += a.Length; int j = l.IndexOf(b, i, StringComparison.Ordinal); return j < 0 ? "" : l.Substring(i, j - i); }
        static bool Stamp(string l, out DateTime t) { t = DateTime.MinValue; return l.Length > 25 && l[0] == '<' && l[1] == '2' && DateTime.TryParseExact(l.Substring(1, 19), "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out t); }
        public class Deal { public string Id, Title, Def = "", Goal = "", State = ""; public DateTime At, End; public Deal Copy() { return (Deal)MemberwiseClone(); } }
        public readonly List<Deal> Deals = new List<Deal>(); // State "" = aktivni
        Deal Of(string id) { return Deals.Find(x => x.Id == id); }
        public void Forget(string id) { lock (this) { Deals.RemoveAll(x => x.Id == id); dirty = true; } }
        // telemetrie zna druh sledovaneho kontraktu, i kdyz ho log nezminil
        public void Match(string title, string def) { if (title == "" || def == "") return; lock (this) { var d = Deals.Find(x => x.State == "" && x.Def == "" && x.Title == title); if (d != null) { d.Def = def; dirty = true; } } }
        void Finish1(string id, string state, DateTime t) { lock (this) { var d = Of(id); if (d == null || d.State != "" && d.State != "LOST") return; d.State = state; d.End = t; dirty = true; var old = Deals.FindAll(x => x.State != ""); if (old.Count > 60) { old.Sort((a, b) => a.End.CompareTo(b.End)); Deals.Remove(old[0]); } } }
        public void Begin() { inPu = false; HelmetOff = false; lock (this) Hurt.Clear(); }
        public void Line(string l)
        {
            DateTime t; if (!Stamp(l, out t)) return; last = t;
            if (l.IndexOf("<Join PU>", StringComparison.Ordinal) >= 0) {
                // po pripojeni hra znovu vypise kontrakty, ktere hrac porad ma; ostatni mezitim zanikly
                inPu = true; lock (this) foreach (var x in Deals) if (x.State == "") { x.State = "LOST"; x.End = t; } return;
            }
            if (l.IndexOf("<MissionEnded>", StringComparison.Ordinal) >= 0) { Finish1(Between(l, "mission_id ", " "), Between(l + " ", "MISSION_STATE_", " "), t); return; }
            if (l.IndexOf("::CreateMarker>", StringComparison.Ordinal) >= 0) { string mi = Between(l, "missionId [", "]"), df = Between(l, "contractDefinitionId[", "]"); if (df != "") lock (this) { var x = Of(mi); if (x != null && x.Def != df) { x.Def = df; dirty = true; } } return; }
            if (l.IndexOf("<Channel Disconnected>", StringComparison.Ordinal) >= 0)
            {
                if (!inPu || Between(l, "gamerules=\"", "\"") != "SC_Default" || l.IndexOf("eCVS_InGame", StringComparison.Ordinal) < 0) return;
                string c = Between(l, "cause=", " "), why = Between(l, "reason=\"", "\"").Replace("Remote Disconnect - ", ""); inPu = false; Exit(t, c == "30028" ? "afk" : c == "30016" ? "sam" : "spojeni", c + " " + why); return;
            }
            if (l.IndexOf("<SystemQuit>", StringComparison.Ordinal) >= 0) { if (inPu) { inPu = false; Exit(t, "zavreno", Between(l, "reason=", ",")); } return; }
            if (l.IndexOf("<RequestLocationInventory>", StringComparison.Ordinal) >= 0) { string p = Loc.Full(Nice(Between(l, "inventory for Location[", "]"))); if (p != "" && t >= StationAt) lock (this) { Station = p; StationAt = t; dirty = true; } return; }
            // helma: na hlave = Armor_Helmet, jinak ji drzi ruka nebo opasek
            if (l.IndexOf("<AttachmentReceived>", StringComparison.Ordinal) >= 0)
            {
                string it = Between(l, "Attachment[", "]"), port = Between(l, "Port[", "]"); if (it.StartsWith("Inventory_LocalAttach")) return;
                if (port == "Armor_Helmet") HelmetOff = false; else if (it.IndexOf("_helmet", StringComparison.OrdinalIgnoreCase) >= 0 && (port == "helmethook_attach" || port.StartsWith("weapon_attach_hand"))) HelmetOff = true; return;
            }
            int a = l.IndexOf("Added notification \"", StringComparison.Ordinal); if (a < 0) return; if (l.IndexOf("Medical Bed: The bed has restored", a, StringComparison.Ordinal) > 0) { lock (this) Hurt.Clear(); return; } int b = l.IndexOf(": \" [", a, StringComparison.Ordinal); if (b < 0) return; string n = l.Substring(a + 20, b - a - 20);
            string ms = Between(l, "MissionId: [", "]");
            if (n.StartsWith("Contract Accepted:")) { lock (this) { var x = Of(ms); if (x == null) Deals.Add(x = new Deal { Id = ms, At = t }); x.Title = n.Substring(18).Trim(); x.State = ""; dirty = true; } return; }
            if (n.StartsWith("Contract Complete:")) { Finish1(ms, "COMPLETED", t); return; } if (n.StartsWith("Contract Failed:")) { Finish1(ms, "FAILED", t); return; } if (n.StartsWith("Contract Withdrawn:")) { Finish1(ms, "WITHDRAWN", t); return; }
            if (n.StartsWith("New Objective:")) { lock (this) { var x = Of(ms); if (x != null) { x.Goal = Sources.Clean(n.Substring(14)); dirty = true; } } return; }
            var im = hurt.Match(n); if (im.Success) { lock (this) Hurt[Injury.Limb(im.Groups[1].Value)] = int.Parse(im.Groups[2].Value); return; } if (n.StartsWith("Received Blueprint: ")) Add(Prints, "bp", n.Substring(20), t); else if (n.StartsWith("A Refinery Work Order has been Completed at ")) Add(Refined, "raf", n.Substring(44), t);
        }
        static readonly Regex hurt = new Regex("^\\w+ Injury Detected - (.+?) - Tier ([1-3])");
        void Exit(DateTime t, string kind, string why) { if (t < ExitAt) return; lock (this) { ExitAt = t; ExitKind = kind; ExitWhy = why; dirty = true; } }
        void Add(List<Item> l, string kind, string name, DateTime t)
        {
            var x = new Item { Name = name.Trim(), At = t }; lock (this) { if (l.Exists(y => y.At == t && y.Name == x.Name)) return; l.Add(x); dirty = true; }
            var h = News; if (live && h != null) h(kind, x);
        }
        // soubor skoncil a hra nebezi: kdyz chybi ohlaseny konec, hra spadla
        public void Finish() { if (inPu) { inPu = false; Exit(last, "pad", ""); } }
        // misto z telemetrie; zona primeri mimo vesmirne teleso = stanice nebo mesto
        static readonly Regex body = new Regex("^(Stanton|Pyro|Nyx|Castra|Magnus|Terra)( System)?$|^(Hurston|Crusader|ArcCorp|microTech|Arial|Aberdeen|Magda|Ita|Cellin|Daymar|Yela|Lyria|Wala|Calliope|Clio|Euterpe|Pyro [IV]+|Monox|Bloom|Terminus|Ignis|Vatra|Adir|Fairo|Fuego|Vuur|Delamar)$", RegexOptions.IgnoreCase);
        public static bool IsBody(string n) { return body.IsMatch(n) && !Regex.IsMatch(n, "^(Stanton|Pyro|Nyx|Castra|Magnus|Terra)( System)?$", RegexOptions.IgnoreCase); }
        public void See(Snap s, DateTime now)
        {
            if (!s.InGame || s.Place == "") return; var f = s.Place.Split(new[] { '›' }); string n = f[f.Length - 1].Trim();
            lock (this) { if (s.Place != Place) dirty = true; Place = s.Place; PlaceAt = now; if (s.Armistice && n != "" && !body.IsMatch(n)) { n = Loc.From(s.Place); if (n != Station) dirty = true; Station = n; StationAt = now; } }
        }
        static readonly string[] names = { "RR_P2_L4", "Checkmate", "RR_P3_LEO", "Orbituary", "RR_P6_LEO", "Ruin Station", "RR_HUR_LEO", "Everus Harbor", "RR_CRU_LEO", "Seraphim Station", "RR_ARC_LEO", "Baijini Point", "RR_MIC_LEO", "Port Tressler", "Stanton4_NewBabbage", "New Babbage", "Stanton3_Area18", "Area18" };
        public static string Nice(string code)
        {
            if (code == "" || code.StartsWith("INVALID")) return ""; for (int i = 0; i < names.Length; i += 2) if (names[i] == code) return names[i + 1];
            var m = Regex.Match(code, "^RR_JP_([A-Z][a-z]+)([A-Z][a-z]+)$"); if (m.Success) return m.Groups[2].Value + " Gateway > " + m.Groups[1].Value;
            m = Regex.Match(code, "^RR_([A-Z0-9]+)_L([0-9])$"); if (m.Success) return m.Groups[1].Value + "-L" + m.Groups[2].Value;
            m = Regex.Match(code, "^(Stanton[0-9]?|Nyx|Pyro[0-9]?)_(.+)$"); return (m.Success ? m.Groups[2].Value : code).Replace('_', ' ');
        }

        // ---- cteni souboru na pozadi ----
        static FileStream Open(string f) { return new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16); }
        public static string LiveDir(string client) { try { return client == null ? null : Path.GetFullPath(Path.Combine(client, "..", "..", "..")); } catch (ArgumentException) { return null; } }
        public void ReadOld(string dir)
        {
            string b = Path.Combine(dir, "logbackups"); if (!Directory.Exists(b)) return; var l = new List<FileInfo>(); foreach (var f in new DirectoryInfo(b).GetFiles("Game Build*.log")) if (!done.Contains(f.Name)) l.Add(f);
            if (l.Count == 0) return; l.Sort((x, y) => x.LastWriteTimeUtc.CompareTo(y.LastWriteTimeUtc)); Left = l.Count; bool pu = inPu, lv = live, hel = HelmetOff; var la = last; live = false; Dictionary<string, int> hu; lock (this) hu = new Dictionary<string, int>(Hurt);
            foreach (var f in l)
            {
                try { Begin(); using (var r = new StreamReader(Open(f.FullName), Encoding.UTF8)) { string x; while ((x = r.ReadLine()) != null) Line(x); } Finish(); } catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
                lock (this) { done.Add(f.Name); dirty = true; } Left--;
            }
            inPu = pu; live = lv; last = la; HelmetOff = hel; lock (this) { Hurt.Clear(); foreach (var x in hu) Hurt[x.Key] = x.Value; }
        }
        long pos; string sign = ""; string rest = "";
        // precte, co do logu pribylo od minula
        public void Follow(string file)
        {
            if (!File.Exists(file)) return;
            using (var s = Open(file))
            {
                var h = new byte[48]; int n = s.Read(h, 0, 48); if (n < 48) return; string sg = Convert.ToBase64String(h);
                if (s.Length < pos || pos > 0 && sg != sign) { Finish(); pos = 0; rest = ""; } // hra zacala novy log
                if (pos == 0) { Begin(); sign = sg; }
                s.Position = pos; var b = new byte[1 << 16]; var d = Encoding.UTF8.GetDecoder(); var c = new char[(1 << 16) + 4]; var t = new StringBuilder(rest);
                while ((n = s.Read(b, 0, b.Length)) > 0)
                {
                    pos += n; int k = d.GetChars(b, 0, n, c, 0); t.Append(c, 0, k); string all = t.ToString(); int from = 0, e;
                    while ((e = all.IndexOf('\n', from)) >= 0) { Line(all.Substring(from, e - from).TrimEnd(new[] { '\r', ' ' })); from = e + 1; }
                    t.Length = 0; t.Append(all, from, all.Length - from);
                }
                rest = t.ToString();
            }
        }
        public void Start(Func<string> client, Func<bool> on, string process)
        {
            string exe = Path.GetFileNameWithoutExtension(process);
            new Thread(delegate()
            {
                int n = 0;
                while (true)
                {
                    try
                    {
                        try { var p = Process.GetProcessesByName(exe); Running = p.Length > 0; foreach (var x in p) x.Dispose(); } catch (InvalidOperationException) { }
                        string dir = on() ? LiveDir(client()) : null;
                        if (dir != null && Directory.Exists(dir))
                        {
                            if (n == 0) { Busy = true; ReadOld(dir); Busy = false; } else if (n % 900 == 0) ReadOld(dir);
                            Follow(Path.Combine(dir, "Game.log")); if (!Running) Finish(); live = true;
                        }
                        n++; if (dirty || n % 80 == 0) Save(DateTime.UtcNow); var rd = Ready; if (rd != null) { Ready = null; rd(); }
                    }
                    catch (IOException) { } catch (UnauthorizedAccessException) { } catch (Exception ex) { Program.Trace("log hry: " + ex); Busy = false; return; }
                    Thread.Sleep(Running ? 700 : 3000);
                }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
        }

        public static string Say(string kind, string why)
        {
            if (kind == "afk") return "Hra tě odpojila pro nečinnost (AFK)"; if (kind == "sam") return "Odhlásil ses sám"; if (kind == "zavreno") return "Zavřel jsi hru rovnou ze světa"; if (kind == "pad") return "Hra spadla";
            if (kind == "spojeni") return "Vypadlo spojení se serverem" + (why == "" ? "" : " (" + why + ")"); return "";
        }
        public static string Guess(string kind, string station)
        {
            if (station == "") return "Kde se objevíš, zatím neodhadnu. Stačí jednou navštívit stanici se spuštěným programem.";
            return kind == "pad" || kind == "spojeni" ? "Když se vrátíš hned, můžeš být tam, kde jsi skončil. Jinak nejspíš " + station + "." : "Nejspíš se objevíš na: " + station;
        }
    }

    // ---------- Casovace v okenku pres hru ----------
    class TimeBoard
    {
        public class Line { public string Name, Time; public double Done; public bool Ready; }
        // nejblizsi casovace, hotove zustanou jeste 5 minut
        public static List<Line> Pick(Timers t, Hangar h, bool withHangar, DateTime now)
        {
            var l = new List<Line>();
            lock (t.All) foreach (var x in t.All)
            {
                double s = (x.End - now).TotalSeconds; if (s < -300 || l.Count >= 6) continue; double all = Math.Max(1, x.Total * 60);
                l.Add(new Line { Name = x.Name, Time = s <= 0 ? "hotovo" : JumpTime.Clock(s), Ready = s <= 0, Done = s <= 0 ? 1 : 1 - s / all });
            }
            if (withHangar) { TimeSpan left; int n; bool o = h.Open(now, out left, out n); l.Add(new Line { Name = o ? "Hangár otevřený" : "Hangár otevře za", Time = JumpTime.Clock(left.TotalSeconds), Ready = o, Done = 1 - left.TotalMilliseconds / (o ? h.OpenMs : h.ClosedMs) }); }
            return l;
        }
    }

    // ---------- Domovska obrazovka ----------
    class HomeView : System.Windows.Forms.Panel
    {
        readonly Avionics av; readonly GameLog log; readonly Hangar hangar; public readonly List<string> Away = new List<string>(); public Deaths Deaths; readonly Font h1 = new Font("Segoe UI", 9f, FontStyle.Bold), big = new Font("Segoe UI", 13f, FontStyle.Bold), huge = new Font("Segoe UI", 22f, FontStyle.Bold), txt = new Font("Segoe UI", 9.5f);
        public readonly Button Card = new Button { Text = "+ Tisk karty (30 min)" }, Ref = new Button { Text = "+ Rafinerie" }, Sync = new Button { Text = "Hangár se právě otevřel" }, Place = new Button { Text = "Upravit overlay…" }; public readonly TextBox Name1 = new TextBox { Text = "Stileron" }, Time1 = new TextBox { Text = "1:30" };
        readonly List<KeyValuePair<Rectangle, int>> dels = new List<KeyValuePair<Rectangle, int>>(); readonly ToolTip tip = new ToolTip();
        public HomeView(Avionics a, GameLog l, Hangar h)
        {
            av = a; log = l; hangar = h; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); AutoScroll = false;
            Controls.AddRange(new Control[] { Name1, Time1, Ref, Card, Sync, Place }); tip.SetToolTip(Time1, "Doba jako hodiny:minuty, třeba 1:30, nebo jen minuty"); tip.SetToolTip(Sync, "Klikni ve chvíli, kdy v hangáru zezelená poslední světlo. Hodí se po patchi, když čas nesedí."); tip.SetToolTip(Place, "Co a kde se ukazuje přes hru");
        }
        Rectangle A, B, C, D;
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e); if (Place == null || Name1 == null) return; int w = (Width - 36) / 2, r = 24 + w; A = new Rectangle(12, 12, w, 214); B = new Rectangle(r, 12, w, 214); int y = 238, h = Math.Max(250, Height - y - 12); C = new Rectangle(12, y, w, h); D = new Rectangle(r, y, w, h);
            Name1.SetBounds(C.X + 14, C.Y + 36, Math.Max(60, w - 206), 24); Time1.SetBounds(C.Right - 186, C.Y + 36, 56, 24); Ref.SetBounds(C.Right - 124, C.Y + 34, 110, 28); Card.SetBounds(C.X + 14, C.Y + 68, 170, 28); Place.SetBounds(C.Right - 154, C.Y + 68, 140, 28); Sync.SetBounds(B.X + 14, B.Bottom - 40, 190, 28);
        }
        const TextFormatFlags One = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter, Wrap = TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis;
        void Box(Graphics g, Rectangle r, string t)
        {
            using (var b = new SolidBrush(Theme.Card)) g.FillRectangle(b, r); using (var p = new Pen(Color.FromArgb(30, 41, 59))) { g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1); g.DrawLine(p, r.X + 14, r.Y + 28, r.Right - 14, r.Y + 28); } Theme.Corners(g, r);
            TextRenderer.DrawText(g, t.ToUpper(), h1, new Rectangle(r.X + 14, r.Y + 6, r.Width - 28, 20), Theme.Dim, One);
        }
        static void T(Graphics g, string t, Font f, int x, int y, int w, int h, Color c, TextFormatFlags fl) { TextRenderer.DrawText(g, t, f, new Rectangle(x, y, w, h), c, fl); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Back); var now = DateTime.UtcNow; int x = A.X + 14, w = A.Width - 28, y = A.Y + 36; var s = av.Now;
            if (s.InGame)
            {
                Box(g, A, "Právě ve hře"); T(g, s.Ship ? s.Name : "Pěšky", big, x, y, w, 26, Theme.Good, One); T(g, s.Place == "" ? "Místo hra neposlala" : Loc.From(s.Place), txt, x, y + 30, w, 20, Theme.Text, One);
                T(g, s.Contract == "" ? "Bez sledovaného úkolu" : s.Contract + (s.Objective == "" ? "" : "\n" + s.Objective), txt, x, y + 56, w, 40, Theme.Dim, Wrap); T(g, "Zůstatek " + s.Uec.ToString("N0") + " aUEC" + (double.IsNaN(av.Log.PerHour) ? "" : ", bilance " + av.Log.PerHour.ToString("N0") + " za hodinu"), txt, x, y + 104, w, 20, Theme.Text, One);
            }
            else lock (log)
            {
                Box(g, A, "Naposledy ve hře");
                if (log.ExitKind == "") T(g, log.Busy ? "Procházím starší záznamy hry, zbývá " + log.Left + "…" : "Zatím nemám žádný záznam. Doplní se po první hře se spuštěným programem.", txt, x, y, w, 60, Theme.Dim, Wrap);
                else
                {
                    T(g, GameLog.Say(log.ExitKind, log.ExitWhy), big, x, y, w, 26, log.ExitKind == "sam" || log.ExitKind == "zavreno" ? Theme.Text : Theme.Warn, One); T(g, When.Day(log.ExitAt, now) + (log.Place != "" && Math.Abs((log.PlaceAt - log.ExitAt).TotalMinutes) < 15 ? "  ·  " + Loc.From(log.Place) : ""), txt, x, y + 28, w, 20, Theme.Dim, One);
                    T(g, GameLog.Guess(log.ExitKind, log.Station), txt, x, y + 56, w, 38, Color.FromArgb(147, 197, 253), Wrap); T(g, "Je to odhad. Když ses odhlásil v posteli lodi, probudíš se v ní.", txt, x, y + 98, w, 36, Theme.Dim, Wrap);
                }
                T(g, "Přihlas se do hry pro více informací.", txt, x, A.Bottom - 30, w, 20, Theme.Text, One);
            }
            // hangar
            string sy = hangar.Mine ? "Vrátit výchozí čas" : "Hangár se právě otevřel"; if (Sync.Text != sy) Sync.Text = sy;
            Box(g, B, "Executive Hangar (Pyro)"); x = B.X + 14; w = B.Width - 28; y = B.Y + 36; TimeSpan left; int n; bool open = hangar.Open(now, out left, out n);
            T(g, open ? "Otevřený, zavře se za" : "Zavřený, otevře se za", txt, x, y, w, 20, open ? Theme.Good : Theme.Text, One); T(g, JumpTime.Clock(left.TotalSeconds), huge, x, y + 20, 190, 42, open ? Theme.Good : Color.FromArgb(147, 197, 253), One);
            g.SmoothingMode = SmoothingMode.AntiAlias; for (int i = 0; i < 5; i++) using (var b = new SolidBrush(i < n ? Color.FromArgb(70, 220, 95) : open ? Color.FromArgb(48, 51, 56) : Color.FromArgb(200, 45, 40))) g.FillEllipse(b, B.Right - 130 + i * 23, y + 34, 16, 16); g.SmoothingMode = SmoothingMode.None;
            var next = now + left; if (open) next = next.AddMilliseconds(hangar.ClosedMs); T(g, "Příští otevření " + When.Day(next, now) + ", pak " + next.AddMilliseconds(hangar.OpenMs + hangar.ClosedMs).ToLocalTime().ToString("H:mm") + " a " + next.AddMilliseconds(2 * (hangar.OpenMs + hangar.ClosedMs)).ToLocalTime().ToString("H:mm"), txt, x, y + 72, w, 20, Theme.Text, One);
            T(g, hangar.Mine ? "Srovnáno podle tebe " + When.Day(hangar.Anchor, now) + "." : "Čas podle exec.xyxyll.com, po patchi se může posunout.", txt, x, y + 96, w, 20, Theme.Dim, One);
            // casovace
            Box(g, C, "Časovače"); dels.Clear(); y = C.Y + 108; x = C.X + 14; w = C.Width - 28;
            lock (av.Refinery.All)
            {
                if (av.Refinery.All.Count == 0) T(g, "Nic neběží. Časovače se ukazují i přes hru a přežijí vypnutí hry i programu.", txt, x, y, w, 40, Theme.Dim, Wrap);
                foreach (var t in av.Refinery.All)
                {
                    if (y + 34 > C.Bottom) break; double sec = (t.End - now).TotalSeconds; bool ok = sec <= 0; T(g, t.Name, txt, x, y, w - 190, 22, Theme.Text, One); T(g, ok ? "hotovo " + When.Day(t.End, now) : JumpTime.Clock(sec), ok ? txt : h1, x + w - 186, y, 156, 22, ok ? Theme.Good : Color.FromArgb(147, 197, 253), One | TextFormatFlags.Right);
                    var d = new Rectangle(x + w - 22, y, 22, 22); T(g, "×", big, d.X, d.Y - 1, 22, 22, Theme.Dim, One | TextFormatFlags.HorizontalCenter); dels.Add(new KeyValuePair<Rectangle, int>(d, t.Id));
                    using (var b = new SolidBrush(Color.FromArgb(30, 41, 59))) g.FillRectangle(b, x, y + 24, w, 3); using (var b = new SolidBrush(ok ? Theme.Good : Theme.Accent)) g.FillRectangle(b, x, y + 24, (int)(w * (ok ? 1 : Math.Max(0, Math.Min(1, 1 - sec / Math.Max(1, t.Total * 60.0))))), 3); y += 34;
                }
            }
            // co se stalo mezitim
            Box(g, D, "Zatímco jsi tu nebyl"); y = D.Y + 38; x = D.X + 14; w = D.Width - 28; if (Away.Count == 0) T(g, "Nic nedoběhlo.", txt, x, y, w, 20, Theme.Dim, One);
            var dd = Deaths == null ? null : Deaths.Last; int end = D.Bottom - (dd == null ? 34 : 136);
            if (dd != null) { using (var p = new Pen(Color.FromArgb(30, 41, 59))) g.DrawLine(p, x, end, x + w, end); T(g, "POSLEDNÍ SMRT", h1, x, end + 8, w, 20, Theme.Dim, One); T(g, dd.Place == "" ? "Místo hra neposlala" : Loc.From(dd.Place), txt, x, end + 32, w, 20, Theme.Text, One); T(g, When.Day(dd.At, now) + ", " + dd.What + (dd.Contract == "" ? "" : ", kontrakt " + dd.Contract), txt, x, end + 54, w, 20, Theme.Dim, One); }
            foreach (var a in Away) { if (y + 22 > end) break; T(g, "• " + a, txt, x, y, w, 20, Theme.Text, One); y += 23; }
            int bp; lock (log) bp = log.Prints.Count; T(g, "Blueprintů v záznamech hry: " + bp + (log.Busy ? "  (ještě procházím " + log.Left + " souborů)" : ""), txt, x, D.Bottom - 28, w, 20, Theme.Dim, One);
        }
        int Hit(Point p) { foreach (var d in dels) if (d.Key.Contains(p)) return d.Value; return -1; }
        protected override void OnMouseMove(MouseEventArgs e) { Cursor = Hit(e.Location) >= 0 ? Cursors.Hand : Cursors.Default; base.OnMouseMove(e); }
        protected override void OnMouseClick(MouseEventArgs e) { int i = Hit(e.Location); if (i >= 0) { av.Refinery.Remove(i); Invalidate(); } base.OnMouseClick(e); }
        protected override void Dispose(bool all) { if (all) { h1.Dispose(); big.Dispose(); huge.Dispose(); txt.Dispose(); tip.Dispose(); } base.Dispose(all); }
    }

    // ---------- Spolecny zaklad stranek s tabulkou ----------
    abstract class TablePage : System.Windows.Forms.Panel
    {
        protected readonly TextBox find = new TextBox(); protected readonly Label info = new Label(); protected readonly DataGridView grid = new DataGridView(); protected readonly Button again = new Button { Text = "Stáhnout znovu" }; protected readonly System.Windows.Forms.Panel top = new System.Windows.Forms.Panel { Dock = DockStyle.Top, Height = 66 }; protected bool loading, started;
        protected TablePage(string hint, string[] heads, float[] weight)
        {
            var l = new Label { Text = hint }; l.SetBounds(12, 12, 50, 20); find.SetBounds(64, 8, 230, 24); find.TextChanged += delegate { Fill(); }; again.SetBounds(0, 6, 124, 28); again.Anchor = AnchorStyles.Top | AnchorStyles.Right; again.Left = top.Width - 136; again.Click += delegate { Again(); }; info.SetBounds(12, 40, 600, 20); info.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; info.Width = top.Width - 24; info.AutoEllipsis = true;
            top.Controls.AddRange(new Control[] { l, find, again, info }); Setup(grid, heads, weight); grid.Dock = DockStyle.Fill; Controls.Add(grid); Controls.Add(top);
        }
        protected static void Setup(DataGridView g, string[] heads, float[] weight)
        {
            g.AllowUserToAddRows = g.AllowUserToDeleteRows = g.AllowUserToResizeRows = g.RowHeadersVisible = g.MultiSelect = false; g.ReadOnly = true; g.ScrollBars = ScrollBars.Vertical; g.SelectionMode = DataGridViewSelectionMode.FullRowSelect; g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            for (int i = 0; i < heads.Length; i++) g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = heads[i], FillWeight = weight[i], SortMode = DataGridViewColumnSortMode.Automatic });
        }
        // stranka se nacte, az kdyz ji hrac otevre
        public void Enter1() { if (started) { Fill(); return; } started = true; Load(false); }
        protected virtual void Again() { Load(true); }
        protected abstract string Fetch(bool fresh); protected abstract void Fill(); protected abstract string About();
        protected void Load(bool fresh)
        {
            if (loading) return; loading = true; again.Enabled = false; info.Text = "Stahuji data…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err; try { err = Fetch(fresh); } catch (Exception ex) { err = "Data se nepodařilo načíst: " + ex.Message; Program.Trace("data: " + ex); }
                try { BeginInvoke(new MethodInvoker(delegate { loading = false; again.Enabled = true; Fill(); info.Text = err == "" ? About() : err; })); } catch (InvalidOperationException) { }
            });
        }
        protected bool Has(string s) { return find.Text.Trim() == "" || s.IndexOf(find.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0; }
    }

    // ---------- Komodity z UEX ----------
    class Uex
    {
        public class P { public Loc L; public int Terminal; public string What, Where; public double Buy, Sell, Stock, Want; public DateTime At; }
        public class Sum { public string What; public P Buy, Sell; public double Gain { get { return Buy == null || Sell == null ? double.NaN : Sell.Sell - Buy.Buy; } } }
        public static List<P> Read(string json)
        {
            var o = new List<P>(); foreach (var x in Json.List(Json.Parse(json), "data"))
            {
                var p = new P { Terminal = (int)Json.Num(x, "id_terminal"), What = Json.Str(x, "commodity_name"), Where = Json.Str(x, "terminal_name"), Buy = Json.Num(x, "price_buy"), Sell = Json.Num(x, "price_sell"), Stock = Json.Num(x, "scu_buy"), Want = Json.Num(x, "scu_sell"), At = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(Math.Max(0, Json.Num(x, "date_modified"))) };
                if (p.What != "" && p.Where != "" && (p.Buy > 0 || p.Sell > 0)) o.Add(p);
            }
            return o;
        }
        // nejlevnejsi nakup (nejdriv tam, kde je zbozi skladem) a nejdrazsi prodej
        public static List<Sum> Best(List<P> l)
        {
            var d = new Dictionary<string, Sum>(); foreach (var p in l)
            {
                Sum s; if (!d.TryGetValue(p.What, out s)) d[p.What] = s = new Sum { What = p.What };
                if (p.Buy > 0 && (s.Buy == null || (p.Stock > 0) != (s.Buy.Stock > 0) ? s.Buy == null || p.Stock > 0 : p.Buy < s.Buy.Buy)) s.Buy = p; if (p.Sell > 0 && (s.Sell == null || p.Sell > s.Sell.Sell)) s.Sell = p;
            }
            var o = new List<Sum>(d.Values); o.Sort((a, b) => { double x = double.IsNaN(a.Gain) ? -1e18 : a.Gain, y = double.IsNaN(b.Gain) ? -1e18 : b.Gain; return y.CompareTo(x); }); return o;
        }
    }
    class GoodsPage : TablePage
    {
        volatile List<Uex.P> all = new List<Uex.P>(); DateTime got; readonly DataGridView more = new DataGridView();
        public GoodsPage() : base("Hledat:", new[] { "Komodita", "Nejlevněji koupíš", "Cena", "Skladem", "Nejdráž prodáš", "Cena", "Rozdíl na SCU" }, new[] { 95f, 170f, 45f, 48f, 170f, 45f, 62f })
        {
            Setup(more, new[] { "Terminál", "Koupíš za", "Skladem SCU", "Prodáš za", "Poptávka SCU", "Údaj z" }, new[] { 210f, 55f, 60f, 55f, 66f, 74f }); more.Dock = DockStyle.Bottom; more.Height = 210; Controls.Add(more); Controls.SetChildIndex(more, 1);
            grid.CellFormatting += Shorten; more.CellFormatting += Shorten; grid.SelectionChanged += delegate { Detail(); };
        }
        protected override string Fetch(bool fresh)
        {
            string f = Net.Cache("uex.json"); bool has = File.Exists(f); var age = has ? DateTime.UtcNow - File.GetLastWriteTimeUtc(f) : TimeSpan.MaxValue; string err = "";
            if (!has || age.TotalMinutes > (fresh ? 5 : 60)) try { string t = Net.Get("https://api.uexcorp.uk/2.0/commodities_prices_all"); if (Uex.Read(t).Count == 0) throw new FormatException("prázdná odpověď"); Net.Keep("uex.json", t); } catch (Exception ex) { if (!has) throw; err = "UEX teď neodpovídá (" + ex.Message + "), ukazuji starší data."; }
            var l = Uex.Read(File.ReadAllText(f, Encoding.UTF8)); Dictionary<int, Loc> t1 = null; try { t1 = Loc.Terminals(Places.Get("uex-terminaly.json", "https://api.uexcorp.uk/2.0/terminals", 72)); } catch (Exception ex) { Program.Trace("terminaly: " + ex.Message); }
            foreach (var p in l) { Loc w; p.L = t1 != null && t1.TryGetValue(p.Terminal, out w) ? new Loc { Name = p.Where, Body = w.Body, Sys = w.Sys } : new Loc { Name = p.Where }; } all = l; got = File.GetLastWriteTimeUtc(f); return err;
        }
        protected override string About() { return "Data: UEX (uexcorp.space), hlásí je hráči, takže nemusí sedět přesně. Staženo " + When.Day(got, DateTime.UtcNow) + ". Ceny jsou v aUEC za SCU."; }
        static void Shorten(object o, DataGridViewCellFormattingEventArgs e)
        {
            var l = e.Value as Loc; if (l == null) return; var g = (DataGridView)o; int w = g.Columns[e.ColumnIndex].Width - 10; e.Value = l.Fit(t => TextRenderer.MeasureText(t, g.Font, Size.Empty, TextFormatFlags.NoPadding).Width, w); e.FormattingApplied = true; g.Rows[e.RowIndex].Cells[e.ColumnIndex].ToolTipText = l.ToString();
        }
        static object N(double v) { return v <= 0 ? null : (object)Math.Round(v); }
        protected override void Fill()
        {
            var l = all; var rows = new List<DataGridViewRow>();
            foreach (var s in Uex.Best(l)) { if (!Has(s.What) && !(find.Text.Trim().Length > 2 && l.Exists(p => p.What == s.What && Has(p.L.ToString())))) continue; var r = new DataGridViewRow(); r.CreateCells(grid, s.What, s.Buy == null ? null : s.Buy.L, s.Buy == null ? null : N(s.Buy.Buy), s.Buy == null ? null : N(s.Buy.Stock), s.Sell == null ? null : s.Sell.L, s.Sell == null ? null : N(s.Sell.Sell), double.IsNaN(s.Gain) ? null : (object)Math.Round(s.Gain)); rows.Add(r); }
            grid.Rows.Clear(); grid.Rows.AddRange(rows.ToArray()); foreach (int c in new[] { 2, 3, 5, 6 }) { grid.Columns[c].DefaultCellStyle.Format = "N0"; grid.Columns[c].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight; } Detail();
        }
        void Detail()
        {
            more.Rows.Clear(); if (grid.CurrentRow == null) return; string w = grid.CurrentRow.Cells[0].Value as string; var l = all.FindAll(p => p.What == w); l.Sort((a, b) => (b.Sell > 0 ? b.Sell : -1e12 + b.Buy).CompareTo(a.Sell > 0 ? a.Sell : -1e12 + a.Buy));
            foreach (var p in l) more.Rows.Add(p.L, N(p.Buy), N(p.Stock), N(p.Sell), N(p.Want), When.Day(p.At, DateTime.UtcNow)); for (int c = 1; c < 5; c++) { more.Columns[c].DefaultCellStyle.Format = "N0"; more.Columns[c].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight; }
        }
    }

    // ---------- Blueprinty: seznam ze Star Citizen Wiki, vlastnene z logu hry ----------
    class Blue
    {
        public class B { public string Uuid = ""; public List<Hunt.Mat> Mats = new List<Hunt.Mat>(); public string Name, Kind, Time, Needs; public bool Free; }
        public static void Read(string json, List<B> into)
        {
            foreach (var x in Json.List(Json.Parse(json), "data"))
            {
                var need = new List<string>(); var mats = new List<Hunt.Mat>(); foreach (var i in Json.List(x, "ingredients")) { double q = Json.Num(i, "quantity_scu"), c = Json.Num(i, "quantity"); mats.Add(new Hunt.Mat { Name = Json.Str(i, "name"), Scu = q, Count = c }); need.Add(Json.Str(i, "name") + (q > 0 ? " " + q.ToString("0.##") + " SCU" : c > 0 ? " " + c.ToString("0") + "×" : "")); }
                int s = (int)Json.Num(x, "craft_time_seconds"); string n = Json.Str(x, "output_name"); if (n == "") continue;
                into.Add(new B { Uuid = Json.Str(x, "uuid"), Mats = mats, Name = n, Kind = Json.Str(Json.At(x, "output"), "type_label"), Time = s <= 0 ? "" : JumpTime.Clock(s), Needs = string.Join(", ", need.ToArray()), Free = true.Equals(Json.At(x, "is_available_by_default")) });
            }
        }
    }
    class BluePage : TablePage
    {
        volatile List<Blue.B> all = new List<Blue.B>(); DateTime got; readonly GameLog log; readonly ComboBox show = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; int own, total; readonly Hunt hunt; readonly Missions missions; readonly Sources src = new Sources(); readonly CheckedListBox mats = new CheckedListBox { CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle }; readonly ListBox mis = new ListBox { IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle }; readonly Button star = new Button(); readonly Label what = new Label(), sum = new Label(); bool busyMats; readonly System.Windows.Forms.Timer late = new System.Windows.Forms.Timer { Interval = 1500 };
        public BluePage(GameLog l, Hunt h, Missions m) : base("Hledat:", new[] { "", "★", "Blueprint", "Druh", "Výroba", "Materiál", "Získáno" }, new[] { 14f, 14f, 130f, 70f, 45f, 190f, 80f })
        {
            hunt = h; missions = m; var box = new System.Windows.Forms.Panel { Dock = DockStyle.Bottom, Height = 214 }; Controls.Add(box); Controls.SetChildIndex(box, 1);
            what.SetBounds(12, 8, 560, 20); what.AutoEllipsis = true; star.SetBounds(12, 32, 130, 28); sum.AutoEllipsis = true; var l1 = new Label { Text = "Materiál (zaškrtni, co už máš)" }; l1.SetBounds(12, 68, 260, 18); mats.SetBounds(12, 88, 270, 90); var l2 = new Label { Text = "Které mise ho dávají" }; l2.SetBounds(294, 40, 300, 18); mis.SetBounds(294, 60, 400, 118); sum.SetBounds(12, 186, 600, 20); box.Controls.AddRange(new Control[] { what, star, l1, mats, l2, mis, sum });
            box.Resize += delegate { mis.Width = Math.Max(100, box.Width - 306); what.Width = sum.Width = Math.Max(100, box.Width - 24); };
            star.Click += delegate { var b = Cur(); if (b != null) { hunt.Toggle(b); Fill(); } }; grid.CellClick += delegate(object o, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0 && e.ColumnIndex == 1) { var b = Cur(); if (b != null) { hunt.Toggle(b); Fill(); } } }; grid.SelectionChanged += delegate { if (!busyMats) Detail(); };
            mats.ItemCheck += delegate(object o, ItemCheckEventArgs e) { if (busyMats) return; var b = Cur(); if (b == null) return; var i = hunt.Find(b.Name); if (i == null) { hunt.Toggle(b); i = hunt.Find(b.Name); } if (e.Index < i.Mats.Count) i.Mats[e.Index].Got = e.NewValue == CheckState.Checked; hunt.Save(); BeginInvoke(new MethodInvoker(delegate { Detail(); var r = grid.CurrentRow; if (r != null) r.Cells[1].Value = "★"; })); };
            late.Tick += delegate { late.Stop(); if (Visible) Detail(); }; Disposed += delegate { late.Dispose(); };
            log = l; show.Items.AddRange(new object[] { "Všechny", "Jen mám", "Jen chybí", "Lovím" }); show.SelectedIndex = 0; show.SetBounds(306, 8, 120, 24); show.SelectedIndexChanged += delegate { Fill(); info.Text = About(); }; top.Controls.Add(show);
        }
        protected override string Fetch(bool fresh)
        {
            string f = Net.Cache("blueprinty.json"); bool has = File.Exists(f); string err = "";
            if (!has || (DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalDays > (fresh ? 0.01 : 7)) try
            {
                // po strankach, at server zbytecne nezatezujeme
                var pages = new List<string>(); string url = "https://api.star-citizen.wiki/api/blueprints?page[size]=200";
                for (int i = 0; i < 120 && url != ""; i++) { string t = Net.Get(url); pages.Add(t); url = Json.Str(Json.At(Json.Parse(t), "links"), "next"); if (!url.StartsWith("https://api.star-citizen.wiki/")) url = ""; if (url != "") Thread.Sleep(250); }
                var test = new List<Blue.B>(); foreach (var p in pages) Blue.Read(p, test); if (test.Count == 0) throw new FormatException("prázdná odpověď"); Net.Keep("blueprinty.json", string.Join("\n\u0001\n", pages.ToArray()));
            }
            catch (Exception ex) { if (!has) { all = new List<Blue.B>(); return "Seznam všech blueprintů se nepodařilo stáhnout (" + ex.Message + "). Ukazuji jen ty, které máš v záznamech hry."; } err = "Databáze teď neodpovídá (" + ex.Message + "), ukazuji starší data."; }
            var o = new List<Blue.B>(); foreach (var p in File.ReadAllText(f, Encoding.UTF8).Split(new[] { "\n\u0001\n" }, StringSplitOptions.RemoveEmptyEntries)) Blue.Read(p, o); o.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase)); all = o; got = File.GetLastWriteTimeUtc(f); return err;
        }
        Blue.B Cur() { return grid.CurrentRow == null ? null : grid.CurrentRow.Tag as Blue.B; }
        void Detail()
        {
            var b = Cur(); string left = hunt.Left(); sum.Text = hunt.All.Count == 0 ? "Zatím nic nelovíš. Klikni na hvězdičku u blueprintu." : "Lovíš " + hunt.All.Count + ". Zbývá sehnat: " + (left == "" ? "nic, materiál máš" : left); star.Enabled = b != null; busyMats = true; mats.Items.Clear(); mis.Items.Clear();
            if (b == null) { what.Text = ""; star.Text = "★ Lovit"; busyMats = false; return; } var i = hunt.Find(b.Name); star.Text = i == null ? "★ Lovit" : "Přestat lovit"; what.Text = b.Name + (b.Kind == "" ? "" : "  ·  " + b.Kind) + (b.Time == "" ? "" : "  ·  výroba " + b.Time); foreach (var m in i == null ? b.Mats : i.Mats) mats.Items.Add(m.Text, i != null && m.Got); busyMats = false;
            string u = b.Uuid; if (u == "") { mis.Items.Add("V databázi není."); return; } var l = src.Get(u, delegate { try { BeginInvoke(new MethodInvoker(delegate { var c = Cur(); if (c != null && c.Uuid == u) Detail(); })); } catch (InvalidOperationException) { } }); if (l == null) { mis.Items.Add("Hledám…"); return; }
            if (l.Count == 0) mis.Items.Add(b.Free ? "Máš ho od začátku." : "Žádná mise ho nedává."); int n = 0; bool wait = false; foreach (var m in l) { if (n++ == 40) break; var w = n <= 8 ? missions.Get(m.Id, DateTime.UtcNow) : missions.Known(m.Id); if (w == null && n <= 8) wait = true; mis.Items.Add(m.Title + (m.Count > 1 ? " (" + m.Count + " druhů)" : "") + (m.Chance > 0 && m.Chance < 1 ? "  " + (m.Chance * 100).ToString("0") + " %" : "") + (w == null || w.Who == "" ? "" : "  –  " + w.Who)); } if (wait) { late.Stop(); late.Start(); }
        }
        protected override string About() { return "Máš " + own + (all.Count > 0 ? " z " + total : "") + ". Získané čtu z logů hry, seznam je ze Star Citizen Wiki" + (all.Count > 0 ? ", staženo " + When.Day(got, DateTime.UtcNow) : "") + "."; }
        protected override void Fill()
        {
            var have = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase); lock (log) foreach (var p in log.Prints) { DateTime t; if (!have.TryGetValue(p.Name, out t) || p.At < t) have[p.Name] = p.At; }
            var l = new List<Blue.B>(all); var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (var b in l) known.Add(b.Name); foreach (var k in have.Keys) if (!known.Contains(k)) l.Add(new Blue.B { Name = k, Kind = "", Time = "", Needs = "" });
            own = 0; total = l.Count; var rows = new List<DataGridViewRow>();
            foreach (var b in l)
            {
                DateTime t; bool got1 = have.TryGetValue(b.Name, out t), ok = got1 || b.Free; if (ok) own++; if (show.SelectedIndex == 1 && !ok || show.SelectedIndex == 2 && ok || show.SelectedIndex == 3 && hunt.Find(b.Name) == null || !Has(b.Name + " " + b.Kind + " " + b.Needs)) continue;
                var r = new DataGridViewRow { Tag = b }; r.CreateCells(grid, ok ? "✓" : "", hunt.Find(b.Name) == null ? "☆" : "★", b.Name, b.Kind, b.Time, b.Needs, got1 ? t.ToLocalTime().ToString("yyyy-MM-dd") : b.Free ? "od začátku" : ""); rows.Add(r);
            }
            string keep = Cur() == null ? "" : Cur().Name; int top1 = grid.FirstDisplayedScrollingRowIndex; busyMats = true; grid.Rows.Clear(); grid.Rows.AddRange(rows.ToArray()); foreach (DataGridViewRow r in grid.Rows) if (((Blue.B)r.Tag).Name == keep) { grid.CurrentCell = r.Cells[2]; break; } try { if (top1 > 0 && top1 < grid.Rows.Count) grid.FirstDisplayedScrollingRowIndex = top1; } catch (InvalidOperationException) { } busyMats = false; info.Text = loading ? info.Text : About(); Detail();
        }
    }

    // ---------- Uvodni animace: objevi se MEKT, vyjede z nej OS a prebehne odlesk (1,7 s) ----------
    class Splash : Form
    {
        public const double Length = 1.75; readonly Bitmap pic, lit; readonly Stopwatch clock = new Stopwatch(); readonly System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer { Interval = 15 }; const int Cut = 324; // kde ve znacce zacina OS
        public Splash(Bitmap b)
        {
            // odlesk nesmi rozsvitit stin pod pismeny
            lit = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppArgb); for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) { var c = b.GetPixel(x, y); if (c.R + c.G + c.B > 60 && c.A > 40) lit.SetPixel(x, y, c); }
            pic = b; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; AutoScaleMode = AutoScaleMode.None; StartPosition = FormStartPosition.CenterScreen; Size = new Size(pic.Width + 120, pic.Height + 110); BackColor = Theme.Back; Text = Program.Title; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            tm.Tick += delegate { if (clock.Elapsed.TotalSeconds >= Length) { tm.Stop(); Close(); } else Invalidate(); }; Shown += delegate { clock.Start(); tm.Start(); }; Click += delegate { Close(); }; KeyDown += delegate { Close(); }; FormClosed += delegate { tm.Dispose(); };
        }
        static double Ease(double x) { x = Math.Max(0, Math.Min(1, x)); return 1 - Math.Pow(1 - x, 3); }
        static ImageAttributes Look(float white, float alpha) { var a = new ImageAttributes(); a.SetColorMatrix(new ColorMatrix(new[] { new[] { 1f, 0, 0, 0, 0 }, new[] { 0, 1f, 0, 0, 0 }, new[] { 0, 0, 1f, 0, 0 }, new[] { 0, 0, 0, alpha, 0 }, new[] { white, white, white, 0, 1f } })); return a; }
        void Part(Graphics g, int x, int y, int from, int width, float white, float alpha) { using (var a = Look(white, alpha)) g.DrawImage(white > 0 ? lit : pic, new Rectangle(x, y, width, pic.Height), from, 0, width, pic.Height, GraphicsUnit.Pixel, a); }
        public static void Draw(Splash s, Graphics g, double t)
        {
            g.Clear(Theme.Back); int os = s.pic.Width - Cut, x = 60, y = 55; double slide = Ease((t - 0.35) / 0.5); int cx = (int)(os / 2.0 * (1 - slide)); // MEKT zacina uprostred a uhne OS
            float fade = (float)Ease(t / 0.3); if (t > 0.35) { var clip = g.Save(); g.SetClip(new Rectangle(x + cx + Cut, 0, os + 60, s.Height)); s.Part(g, x + cx + Cut - (int)(os * (1 - slide)), y, Cut, os, 0, 1); g.Restore(clip); }
            s.Part(g, x + cx, y, 0, Cut, 0, fade);
            double k = (t - 0.95) / 0.42;
            if (k > 0 && k < 1) { int w = s.pic.Width, px = x - 70 + (int)((w + 140) * k); foreach (int half in new[] { 34, 20, 8 }) { var st = g.Save(); using (var p = new GraphicsPath()) { p.AddPolygon(new[] { new Point(px - half + 24, y), new Point(px + half + 24, y), new Point(px + half - 24, y + s.pic.Height), new Point(px - half - 24, y + s.pic.Height) }); g.SetClip(p); s.Part(g, x, y, 0, w, half == 34 ? .22f : half == 20 ? .45f : .8f, 1); } g.Restore(st); } }
            using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, x, s.Height - 26, (int)((s.Width - 120) * Math.Min(1, t / Length)), 2); Theme.Corners(g, new Rectangle(0, 0, s.Width, s.Height));
        }
        protected override void OnPaint(PaintEventArgs e) { Draw(this, e.Graphics, clock.Elapsed.TotalSeconds); }
        // bezi ve vlastnim vlakne, hlavni okno se mezitim pripravuje
        public static Thread Run()
        {
            var b = Program.Data("znacka.png"); if (b == null) return null;
            var t = new Thread(delegate() { try { using (var m = new Bitmap(new MemoryStream(b))) using (var s = new Splash(m)) Application.Run(s); } catch (Exception ex) { Program.Trace("animace: " + ex.Message); } }) { IsBackground = true }; t.SetApartmentState(ApartmentState.STA); t.Start(); return t;
        }
    }
}
