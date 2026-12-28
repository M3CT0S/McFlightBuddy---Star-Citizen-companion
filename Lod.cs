// MEKTOS – zalozka Lod a tipy, jak s lodi zachazet; zapis mista "stanice > planeta > system".
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Mektos
{
    // ---------- Misto: nazev > planeta nebo mesic > system ----------
    class Loc : IComparable
    {
        public string Name = "", Body = "", Sys = "";
        public override string ToString() { return Join(Name, Body, Sys); }
        static string Join(string a, string b, string c) { string o = a; if (b != "" && b != a) o += (o == "" ? "" : " > ") + b; if (c != "" && c != a) o += (o == "" ? "" : " > ") + c; return o; }
        public int CompareTo(object x) { return string.Compare(ToString(), x == null ? "" : x.ToString(), StringComparison.CurrentCultureIgnoreCase); }
        // kdyz se cele nevejde: nejdriv vypadne planeta, pak se zkrati nazev; system zustane vzdy
        public string Fit(Func<string, int> width, int max)
        {
            string s = ToString(); if (width(s) <= max) return s; s = Join(Name, "", Sys); if (width(s) <= max || Sys == "") return s; for (int n = Name.Length - 1; n > 2; n--) { s = Name.Substring(0, n).TrimEnd(new[] { ' ', '-' }) + "… > " + Sys; if (width(s) <= max) return s; } return Sys;
        }
        // z telemetrie: "Pyro System › Pyro › Bloom › Jackson's Swap"
        public static string From(string place)
        {
            if (place == "" || place.IndexOf('›') < 0) return Full(place); var f = place.Split(new[] { '›' }); for (int i = 0; i < f.Length; i++) f[i] = f[i].Trim(); var l = new Loc { Sys = f[0].Replace(" System", "") }; for (int i = 1; i < f.Length; i++) if (f[i] != l.Sys && GameLog.IsBody(f[i])) l.Body = f[i]; string n = f[f.Length - 1]; l.Name = n == l.Sys || n == f[0] ? "" : n; return l.ToString();
        }
        static readonly string[] known = { "Checkmate", "Pyro", "Orbituary", "Pyro", "Ruin Station", "Pyro", "Patch City", "Pyro", "Starlight Service Station", "Pyro", "Gaslight", "Pyro", "Endgame", "Pyro", "Megumi Refueling", "Pyro", "Rod's Fuel 'N Supplies", "Pyro", "Rat's Nest", "Pyro", "Dudley & Daughters", "Pyro", "Levski", "Delamar > Nyx",
            "Everus Harbor", "Hurston > Stanton", "Seraphim Station", "Crusader > Stanton", "Baijini Point", "ArcCorp > Stanton", "Port Tressler", "microTech > Stanton", "New Babbage", "microTech > Stanton", "Area18", "ArcCorp > Stanton", "Lorville", "Hurston > Stanton", "Orison", "Crusader > Stanton" };
        // samotny nazev z logu hry: doplni, co je jiste
        public static string Full(string n) { if (n.IndexOf('>') >= 0) return n; for (int i = 0; i < known.Length; i += 2) if (string.Equals(known[i], n, StringComparison.OrdinalIgnoreCase)) return n + " > " + known[i + 1]; var m = System.Text.RegularExpressions.Regex.Match(n, "^(HUR|CRU|ARC|MIC|P[1-6]|PYR[1-6])-L[1-5]"); return !m.Success ? n : n + " > " + (m.Groups[1].Value[0] == 'P' ? "Pyro" : "Stanton"); }
        // terminaly z UEX
        public static Dictionary<int, Loc> Terminals(string json)
        {
            var o = new Dictionary<int, Loc>(); foreach (var x in Json.List(Json.Parse(json), "data")) { string b = Json.Str(x, "moon_name"); if (b == "") b = Json.Str(x, "planet_name"); if (Json.Str(x, "space_station_name") != "" && Json.Str(x, "orbit_name").IndexOf("Lagrange", StringComparison.OrdinalIgnoreCase) >= 0) b = ""; o[(int)Json.Num(x, "id")] = new Loc { Name = Json.Str(x, "name"), Body = b, Sys = Json.Str(x, "star_system_name") }; } return o;
        }
    }

    // ---------- Letove vlastnosti lodi (Star Citizen Wiki) a tipy z nich ----------
    class Ship
    {
        public string Class = "", Name = "", Role = ""; public double Scm, Max, Boost, ToScm, Stop, Pitch, Yaw, Roll, Turn, Main, Refill, Shield, Hull, Mass, Size, Hydro, Quant, Range;
        public static Ship Read(string json)
        {
            var m = Json.At(Json.Parse(json), "data"); if (m is List<object>) m = ((List<object>)m).Count > 0 ? ((List<object>)m)[0] : null; object v = Json.At(m, "speed"), a = Json.At(m, "agility"), b = Json.At(m, "afterburner");
            var s = new Ship { Class = Json.Str(m, "class_name"), Name = Json.Str(m, "game_name"), Role = Json.Str(m, "role"), Scm = Json.Num(v, "scm"), Max = Json.Num(v, "max"), Boost = Json.Num(v, "boost_forward"), ToScm = Json.Num(v, "zero_to_scm"), Stop = Json.Num(v, "scm_to_zero"), Pitch = Json.Num(a, "pitch"), Yaw = Json.Num(a, "yaw"), Roll = Json.Num(a, "roll"), Turn = Json.Num(b, "pitch_boost_multiplier"), Refill = Json.Num(b, "regen_time"), Shield = Json.Num(m, "shield_hp"), Hull = Json.Num(m, "health"), Mass = Json.Num(m, "mass_total"), Size = Json.Num(m, "size_class"), Hydro = Json.Num(Json.At(m, "fuel"), "capacity"), Quant = Json.Num(Json.At(m, "quantum"), "quantum_fuel_capacity"), Range = Json.Num(Json.At(m, "quantum"), "quantum_range") };
            if (s.Name == "") s.Name = Json.Str(m, "name"); if (s.Hull == 0) s.Hull = Json.Num(m, "health_total"); object t = Json.At(Json.At(m, "propulsion"), "thrusters"); var l = t as List<object>; if (l != null) foreach (var x in l) { var d = x as Dictionary<string, object>; if (d != null) foreach (var k in d.Values) if (string.Equals(k as string, "Main", StringComparison.OrdinalIgnoreCase)) { s.Main = Json.Num(x, "g"); break; } } else { s.Main = Json.Num(Json.At(t, "Main"), "g"); if (s.Main == 0) s.Main = Json.Num(Json.At(t, "main"), "g"); } return s;
        }
        // srovnavaci lode, hodnoty ze Star Citizen Wiki (listopad a prosinec 2026)
        public static readonly Ship[] Others = { new Ship { Name = "Gladius", Scm = 226, Boost = 520, ToScm = 2.36, Pitch = 68, Yaw = 52, Roll = 200, Main = 9.76, Shield = 6336, Hull = 6110 }, new Ship { Name = "Arrow", Scm = 229, Boost = 515, ToScm = 1.53, Stop = 4.6, Pitch = 75, Yaw = 57, Roll = 205, Main = 15.24, Shield = 3707, Hull = 7130 }, new Ship { Name = "F7A Hornet", Scm = 220, Boost = 479, ToScm = 1.61, Stop = 4.48, Pitch = 50, Yaw = 40, Roll = 143, Main = 13.91, Shield = 6336, Hull = 13453 }, new Ship { Name = "Cutlass", Scm = 217, Boost = 465, ToScm = 2.79, Stop = 17.99, Pitch = 39, Yaw = 35, Roll = 110, Main = 7.93, Shield = 7200, Hull = 29760 } };
        public bool Known { get { return Pitch > 0 && Scm > 0; } }
        // hlavni rada a k ni duvody, vse jen z cisel
        public string Style()
        {
            double turn = (Pitch + Yaw) / 2; if (!Known) return "Data nejsou"; if (Size >= 4 || turn < 26) return "Velká loď: drž odstup"; bool fast = Main >= 12.5, quick = turn >= 52, slow = turn < 42;
            return fast && slow ? "Přepad a odlet (run and gun)" : fast && quick ? "Dogfight i přepad" : quick ? "Dogfight zblízka" : fast ? "Univerzální bojovník" : slow && Main < 9 ? "Nehoň se s menšími" : "Všestranná loď";
        }
        public List<string> Tips()
        {
            var o = new List<string>(); if (!Known) return o; double turn = (Pitch + Yaw) / 2; string st = Style();
            if (st.StartsWith("Přepad")) o.Add("Nalétni rychle, vystřel a odleť. Do zatáček se zatáhnout nenech, v těch prohraješ."); else if (st == "Dogfight i přepad") o.Add("Zvládne točivý boj i rychlý odlet. Vzdálenost si určuješ ty."); else if (st.StartsWith("Dogfight")) o.Add("Drž se soupeři za zádí a blízko, v zatáčkách máš navrch."); else if (st.StartsWith("Velká")) o.Add("Otáčí se pomalu. Drž soupeře daleko, nech pracovat věže a včas odskoč."); else if (st.StartsWith("Nehoň")) o.Add("Menší stíhače neutočíš. Bojuj čelem, a když jde do tuhého, odleť."); else if (st.StartsWith("Univerz")) o.Add("Dopředu táhne dobře a točí průměrně. Vybírej si boje, kde máš rychlost navíc."); else o.Add("V ničem nevyčnívá ani nepropadá. Rozhoduje výzbroj a vzdálenost.");
            if (Main >= 12.5) o.Add("Dopředu zrychluje velmi dobře (" + Main.ToString("0.0") + " g), toho využij k úniku i přepadu."); else if (Main > 0 && Main < 7) o.Add("Zrychluje slabě (" + Main.ToString("0.0") + " g), rozjížděj se s předstihem.");
            if (turn < 42) o.Add("Zatáčí pomalu: náklon " + Pitch.ToString("0") + " °/s, Gladius má 68. Miř dopředu, ne za cílem."); else if (turn >= 60) o.Add("Zatáčí velmi rychle (" + Pitch.ToString("0") + " °/s), pozor na přestřelení cíle.");
            if (Yaw > 0 && Pitch >= Yaw * 1.2 && Roll > 80) o.Add("Do stran je pomalejší než nahoru. Převal se a přitáhni."); if (Stop >= 5.5 && Stop < 60) o.Add("Brzdi s předstihem: z bojové rychlosti stojí až za " + Stop.ToString("0") + " s.");
            if (Boost > 0) o.Add("Boost: až " + Boost.ToString("0") + " m/s" + (Turn > 1.01 ? ", zatáčí o " + ((Turn - 1) * 100).ToString("0") + " % rychleji" : "") + (Refill > 1 ? ". Prázdný se dobíjí " + Refill.ToString("0") + " s, neplýtvej" : "") + ".");
            if (Size <= 3 && Shield >= 14000) o.Add("Na svou velikost má silné štíty (" + Shield.ToString("N0") + "). První nálet ustojíš."); else if (Size <= 2 && Shield > 0 && Shield < 4500) o.Add("Štíty jsou slabé (" + Shield.ToString("N0") + "). Spoléhej na pohyb, ne na výdrž."); return o;
        }
    }
    class Ships
    {
        readonly Dictionary<string, Ship> done = new Dictionary<string, Ship>(); readonly Dictionary<string, DateTime> tried = new Dictionary<string, DateTime>(); public event Action Loaded;
        static string Slug(string cls) { return cls.ToLowerInvariant().Replace('_', '-'); }
        public Ship Get(string cls, DateTime now)
        {
            if (cls == "" || !System.Text.RegularExpressions.Regex.IsMatch(cls, "^[A-Za-z0-9_]{3,60}$")) return null; string k = Slug(cls); lock (done) { Ship s; if (done.TryGetValue(k, out s)) return s; DateTime t; if (tried.TryGetValue(k, out t) && (now - t).TotalMinutes < 10) return null; tried[k] = now; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { string f = "lod-" + k + ".json", p = Net.Cache(f), t; if (File.Exists(p) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(p)).TotalDays < 14) t = File.ReadAllText(p, Encoding.UTF8); else { t = Net.Get("https://api.star-citizen.wiki/api/vehicles/" + k); if (Ship.Read(t).Known) Net.Keep(f, t); } var s = Ship.Read(t); lock (done) done[k] = s; var h = Loaded; if (h != null) h(); }
                catch (Exception ex) { Program.Trace("lod v databazi: " + ex.Message); }
            }); return null;
        }
    }

    // ---------- Zalozka Lod ----------
    class ShipPage : System.Windows.Forms.Panel
    {
        readonly Ships ships; public string Class = "", Shown = ""; readonly string path; readonly Font big = new Font("Segoe UI", 16f, FontStyle.Bold), mid = new Font("Segoe UI", 12f, FontStyle.Bold), txt = new Font("Segoe UI", 9.5f), bold = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        public ShipPage(Ships s, string file) { ships = s; path = file; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); try { if (File.Exists(path)) { var l = File.ReadAllLines(path, Encoding.UTF8); if (l.Length > 1) { Class = l[0]; Shown = l[1]; } } } catch (IOException) { } }
        public void Set(string cls, string name) { if (cls == "" || cls == Class) return; Class = cls; Shown = name; Net.Keep(Path.GetFileName(path), cls + "\n" + name); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Back); const TextFormatFlags one = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter, wrap = TextFormatFlags.NoPadding | TextFormatFlags.WordBreak; int w = Width - 48, y = 16;
            Action<string, Font, int, int, int, int, Color, TextFormatFlags> T = delegate(string t, Font f, int x, int yy, int ww, int h, Color c, TextFormatFlags fl) { TextRenderer.DrawText(g, t, f, new Rectangle(x, yy, ww, h), c, fl); };
            if (Class == "") { T("Nasedni do lodi a ukáže se tu, jak s ní zacházet.", txt, 24, y, w, 24, Theme.Dim, one); return; } var s = ships.Get(Class, DateTime.UtcNow);
            if (s == null || !s.Known) { T(Shown == "" ? Class.Replace('_', ' ') : Shown, big, 24, y, w, 32, Theme.Text, one); T(s == null ? "Hledám data ve Star Citizen Wiki…" : "Tuhle loď databáze nezná.", txt, 24, y + 36, w, 24, Theme.Dim, one); return; }
            T(s.Name + (s.Role == "" ? "" : "  ·  " + s.Role), big, 24, y, w, 32, Theme.Text, one); y += 36; T(s.Style(), mid, 24, y, w, 26, Color.FromArgb(147, 197, 253), one); y += 34;
            foreach (var t in s.Tips()) { int h = TextRenderer.MeasureText(g, t, txt, new Size(w - 18, 500), wrap).Height; T("•", txt, 24, y, 14, 18, Theme.Accent, one); T(t, txt, 40, y, w - 18, h + 2, Theme.Text, wrap); y += h + 7; }
            y += 10; using (var p = new Pen(Color.FromArgb(30, 41, 59))) g.DrawLine(p, 24, y, Width - 24, y); y += 10; int c0 = 24, lab = 190, cw = Math.Max(70, (w - lab - 130) / 5), bx = c0 + lab; T("Srovnání", bold, c0, y, lab, 20, Theme.Dim, one); T("Tvoje", bold, bx + 130, y, cw, 20, Theme.Text, one); for (int i = 0; i < Ship.Others.Length; i++) T(Ship.Others[i].Name, bold, bx + 130 + cw * (i + 1), y, cw - 4, 20, Theme.Dim, one); y += 26;
            var rows = new List<KeyValuePair<string, Func<Ship, double>>>(); Action<string, Func<Ship, double>> add = delegate(string n, Func<Ship, double> f) { rows.Add(new KeyValuePair<string, Func<Ship, double>>(n, f)); }; add("Zrychlení dopředu (g)", x => x.Main); add("Náklon (°/s)", x => x.Pitch); add("Do stran (°/s)", x => x.Yaw); add("Převal (°/s)", x => x.Roll); add("Bojová rychlost (m/s)", x => x.Scm); add("S boostem (m/s)", x => x.Boost); add("Štíty", x => x.Shield); add("Trup", x => x.Hull);
            foreach (var r in rows)
            {
                if (y + 22 > Height - 26) break; double me = r.Value(s), max = me, sum = 0; foreach (var o in Ship.Others) { max = Math.Max(max, r.Value(o)); sum += r.Value(o); } double avg = sum / Ship.Others.Length; Color c = me >= avg * 1.12 ? Theme.Good : me <= avg * 0.85 ? Theme.Warn : Color.FromArgb(147, 197, 253); Func<double, string> n = delegate(double v) { return v <= 0 ? "–" : v < 30 && v != Math.Floor(v) ? v.ToString("0.0") : v.ToString("N0"); };
                T(r.Key, txt, c0, y, lab, 20, Theme.Text, one); using (var b = new SolidBrush(Color.FromArgb(30, 41, 59))) g.FillRectangle(b, bx, y + 8, 116, 5); using (var b = new SolidBrush(c)) g.FillRectangle(b, bx, y + 8, (int)(116 * (max <= 0 ? 0 : me / max)), 5); T(n(me), bold, bx + 130, y, cw, 20, c, one); for (int i = 0; i < Ship.Others.Length; i++) T(n(r.Value(Ship.Others[i])), txt, bx + 130 + cw * (i + 1), y, cw - 4, 20, Theme.Dim, one); y += 24;
            }
            T("Čísla ze Star Citizen Wiki platí pro základní výbavu. Tipy z nich počítá program, ber je jako doporučení.", txt, 24, Height - 24, w, 20, Theme.Dim, one);
        }
        protected override void Dispose(bool all) { if (all) { big.Dispose(); mid.Dispose(); txt.Dispose(); bold.Dispose(); } base.Dispose(all); }
    }
}
