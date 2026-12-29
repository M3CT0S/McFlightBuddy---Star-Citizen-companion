// MEKTOS – overlay: prvky pres hru, jejich editor, udaje o cili skoku, vzduch a zraneni.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Mektos
{
    // ---------- Helma a vzduch ----------
    // Hra stav helmy neposila. Kde helma je, rika log (hlava, ruka, opasek); zaloha je klesajici kyslik v nedychatelnem prostredi.
    class Air
    {
        public bool Alarm { get; private set; } DateTime since = DateTime.MinValue, at = DateTime.MinValue, better = DateTime.MinValue; double was = double.NaN, last = double.NaN; bool falling;
        public void Tick(Snap s, bool helmetOff, DateTime now)
        {
            if (!s.Actor || !s.InGame || s.Breath != false || s.Health <= 0) { Alarm = falling = false; since = DateTime.MinValue; was = double.NaN; return; }
            // jednou za vterinu smer kysliku
            if (double.IsNaN(was)) { was = s.Oxygen; at = now; } else if ((now - at).TotalSeconds >= 1) { falling = s.Oxygen < 0.97 && s.Oxygen < was - 0.004; if (s.Oxygen > was + 0.004) better = now; was = s.Oxygen; at = now; }
            bool bad = falling || helmetOff && !s.Seated;
            if (Alarm) { if (!bad && (!helmetOff || s.Seated) && ((now - better).TotalSeconds < 2 || s.Oxygen > 0.97)) { Alarm = false; since = DateTime.MinValue; } return; }
            if (!bad) since = DateTime.MinValue; else if (since == DateTime.MinValue) since = now; else if ((now - since).TotalSeconds >= 0.8) Alarm = true;
        }
    }

    // ---------- Zraneni ----------
    static class Injury
    {
        static readonly string[] limbs = { "left arm", "Levá ruka", "right arm", "Pravá ruka", "left leg", "Levá noha", "right leg", "Pravá noha", "head", "Hlava", "torso", "Trup", "chest", "Trup", "body", "Trup" };
        public static string Limb(string en) { string l = en.Trim().ToLowerInvariant(); for (int i = 0; i < limbs.Length; i += 2) if (l == limbs[i]) return limbs[i + 1]; return en.Trim(); }
        // postihy popisuje hra jen slovne, procenta CIG nezverejnuje
        public static string Effect(string limb, int tier)
        {
            string a = limb.EndsWith("ruka") ? tier == 1 ? "zbraň skoro neudržíš" : tier == 2 ? "silně se třese mířidlo, neházíš" : "víc se třese mířidlo, slabší úder" : limb.EndsWith("noha") ? tier == 1 ? "skoro nechodíš" : tier == 2 ? "výrazně pomalejší chůze" : "pomalejší chůze" : limb == "Hlava" ? tier == 1 ? "silně rozmazané vidění, motá se ti chůze" : "rozmazané vidění, tlumený zvuk" : limb == "Trup" ? tier == 3 ? "méně výdrže, sípání" : "mnohem méně výdrže, kašel" : "";
            return a;
        }
        public static string Bed(int tier) { return tier == 1 ? "lůžko T1" : tier == 2 ? "lůžko T1–T2" : "kterékoli lůžko"; }
    }

    // ---------- Prostredi planet a mesicu ----------
    // Cisla si program zmeri sam z telemetrie, kdyz tam hrac vystoupi. Nejnizsi tlak = venku (uvnitr lodi a budov je umely vzduch).
    class Worlds
    {
        class W { public double G, P, Lo, Hi; public bool Air; }
        readonly Dictionary<string, W> all = new Dictionary<string, W>(StringComparer.OrdinalIgnoreCase); readonly string path; DateTime saved = DateTime.MinValue; bool dirty;
        static readonly string[] known = { "Hurston", "dýchatelné, silně znečištěné", "Crusader", "plynný obr, v Orisonu se dýchá", "ArcCorp", "dýchatelné, celá planeta je město", "microTech", "dýchatelné, mráz a sněhové bouře", "Bloom", "dýchatelné, ledový svět", "Monox", "nedýchatelné, jedovatý oxid uhelnatý", "Terminus", "mráz, dýchat jde, ale dlouhodobě škodí",
            "Arial", "nedýchatelné", "Aberdeen", "nedýchatelné", "Magda", "nedýchatelné", "Ita", "nedýchatelné", "Cellin", "nedýchatelné", "Daymar", "nedýchatelné", "Yela", "nedýchatelné", "Lyria", "nedýchatelné", "Wala", "nedýchatelné", "Calliope", "nedýchatelné", "Clio", "nedýchatelné", "Euterpe", "nedýchatelné" };
        public Worlds(string p)
        {
            path = p; if (p == null || !File.Exists(p)) return; var ci = CultureInfo.InvariantCulture;
            foreach (var l in File.ReadAllLines(p, Encoding.UTF8)) { var f = l.Split(new[] { '\t' }); double g, q, a, b; if (f.Length == 6 && double.TryParse(f[1], NumberStyles.Float, ci, out g) && double.TryParse(f[2], NumberStyles.Float, ci, out q) && double.TryParse(f[3], NumberStyles.Float, ci, out a) && double.TryParse(f[4], NumberStyles.Float, ci, out b)) all[f[0]] = new W { G = g, P = q, Lo = a, Hi = b, Air = f[5] == "1" }; }
        }
        public void See(Snap s, DateTime now)
        {
            if (!s.OnFoot || !s.InGame || s.Breath == null || s.Gravity <= 0.01 || double.IsNaN(s.Pressure) || double.IsNaN(s.Outside)) return;
            string n = null; foreach (var h in s.Place.Split(new[] { '›' })) if (GameLog.IsBody(h.Trim())) n = h.Trim(); if (n == null) return;
            W w; if (!all.TryGetValue(n, out w) || s.Pressure < w.P - 0.03) { all[n] = new W { G = s.Gravity, P = s.Pressure, Lo = s.Outside, Hi = s.Outside, Air = s.Breath == true }; dirty = true; }
            else if (Math.Abs(s.Pressure - w.P) <= 0.03 && Math.Abs(s.Gravity - w.G) < 0.05) { if (s.Outside < w.Lo) { w.Lo = s.Outside; dirty = true; } if (s.Outside > w.Hi) { w.Hi = s.Outside; dirty = true; } }
            if (dirty && (now - saved).TotalSeconds > 30) { saved = now; Save(); }
        }
        public void Save()
        {
            if (path == null || !dirty) return; dirty = false; var o = new List<string>(); var ci = CultureInfo.InvariantCulture; foreach (var k in all) o.Add(k.Key + "\t" + k.Value.G.ToString("0.000", ci) + "\t" + k.Value.P.ToString("0.000", ci) + "\t" + k.Value.Lo.ToString("0.0", ci) + "\t" + k.Value.Hi.ToString("0.0", ci) + "\t" + (k.Value.Air ? "1" : "0"));
            try { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllLines(path, o.ToArray(), Encoding.UTF8); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        public string Text(string body)
        {
            string b = body.Trim(), k = ""; for (int i = 0; i < known.Length; i += 2) if (string.Equals(known[i], b, StringComparison.OrdinalIgnoreCase)) k = known[i + 1];
            W w; if (!all.TryGetValue(b, out w)) return k; if (k == "") k = w.Air ? "dýchatelné" : "nedýchatelné";
            string t = Math.Round(w.Lo) == Math.Round(w.Hi) ? w.Lo.ToString("0") + " °C" : w.Lo.ToString("0") + " až " + w.Hi.ToString("0") + " °C"; return k + "; naměřeno " + w.G.ToString("0.00") + " G, " + w.P.ToString("0.00") + " atm, " + t;
        }
    }

    // ---------- Co je v cili skoku (UEX) ----------
    class Places
    {
        public class Info { public string Name = "", Where = "", Services = "", Parts = "", Buy = "", Sell = ""; }
        volatile Dictionary<string, Info> map = new Dictionary<string, Info>(); int busy; DateTime tried = DateTime.MinValue;
        static readonly string[] flags = { "has_refinery", "rafinerie", "has_cargo_center", "nákladové centrum", "has_clinic", "klinika", "has_refuel", "tankování", "has_repair", "opravy", "has_shops", "obchody" };
        static readonly string[] tflags = { "is_refinery", "rafinerie", "is_cargo_center", "nákladové centrum", "is_medical", "klinika", "is_refuel", "tankování", "is_repair", "opravy" };
        static readonly int[] catId = { 19, 21, 22, 23, 32, 33, 34, 83, 29, 86 }; static readonly string[] catName = { "chladiče", "generátory energie", "kvantové pohony", "štíty", "zbraně", "raketové držáky", "rakety", "radary", "těžební lasery", "skokové moduly" };
        public static string Key(string n) { var b = new StringBuilder(); foreach (char c in n.ToLowerInvariant().Replace(" station", "")) if (char.IsLetterOrDigit(c) || c == '-') b.Append(c); return b.ToString(); }
        public Info Find(string dest)
        {
            var m = map; string k = Key(dest); Info i; if (k == "") return null; if (m.TryGetValue(k, out i)) return i;
            foreach (var x in m) if (k.Length > 5 && x.Key.Length > 5 && (x.Key.StartsWith(k) || k.StartsWith(x.Key))) return x.Value; return null;
        }
        public static Dictionary<string, Info> Build(string terminals, string stations, string prices, string items)
        {
            var o = new Dictionary<string, Info>(); var home = new Dictionary<int, string>(); var sv = new Dictionary<string, List<string>>(); var names = new Dictionary<string, Info>();
            Func<string, string, Info> get = delegate(string n, string where) { string k = Key(n); Info i; if (!o.TryGetValue(k, out i)) { o[k] = i = new Info { Name = n, Where = where }; sv[k] = new List<string>(); } return i; };
            foreach (var x in Json.List(Json.Parse(stations), "data")) { string n = Json.Str(x, "name"); if (n == "") continue; get(n, Json.Str(x, "star_system_name") + (Json.Str(x, "orbit_name") == "" || Json.Str(x, "orbit_name") == n ? "" : ", " + Json.Str(x, "orbit_name"))); for (int i = 0; i < flags.Length; i += 2) if (Json.Num(x, flags[i]) == 1) sv[Key(n)].Add(flags[i + 1]); }
            foreach (var x in Json.List(Json.Parse(terminals), "data"))
            {
                string n = Json.Str(x, "space_station_name"); if (n == "") n = Json.Str(x, "city_name"); if (n == "") n = Json.Str(x, "outpost_name"); if (n == "") continue;
                string body = Json.Str(x, "moon_name"); if (body == "") body = Json.Str(x, "planet_name"); get(n, Json.Str(x, "star_system_name") + (body == "" ? "" : ", " + body)); string k = Key(n); home[(int)Json.Num(x, "id")] = k; for (int i = 0; i < tflags.Length; i += 2) if (Json.Num(x, tflags[i]) == 1 && !sv[k].Contains(tflags[i + 1])) sv[k].Add(tflags[i + 1]);
            }
            foreach (var k in sv) o[k.Key].Services = string.Join(", ", k.Value.ToArray());
            // komodity: co se tu vyplati koupit (podle nejlepsiho vykupu jinde) a co prodat (podle toho, jak blizko je zdejsi cena nejlepsi)
            var l = Uex.Read(prices); var best = new Dictionary<string, Uex.Sum>(); foreach (var s in Uex.Best(l)) best[s.What] = s; var buy = new Dictionary<string, List<KeyValuePair<double, string>>>(); var sell = new Dictionary<string, List<KeyValuePair<double, string>>>();
            foreach (var p in l)
            {
                string k; if (!home.TryGetValue(p.Terminal, out k)) continue; var b = best[p.What];
                if (p.Buy > 0 && b.Sell != null && b.Sell.Sell > p.Buy) Put(buy, k, b.Sell.Sell - p.Buy, p.What + " " + p.Buy.ToString("N0")); if (p.Sell > 0 && b.Sell != null) Put(sell, k, p.Sell / b.Sell.Sell, p.What + " " + p.Sell.ToString("N0"));
            }
            foreach (var k in buy) o[k.Key].Buy = Top(k.Value); foreach (var k in sell) o[k.Key].Sell = Top(k.Value);
            var parts = new Dictionary<string, HashSet<int>>(); foreach (var x in Json.List(Json.Parse(items), "data")) { string k; int c = Array.IndexOf(catId, (int)Json.Num(x, "id_category")); if (c < 0 || Json.Num(x, "price_buy") <= 0 || !home.TryGetValue((int)Json.Num(x, "id_terminal"), out k)) continue; HashSet<int> h; if (!parts.TryGetValue(k, out h)) parts[k] = h = new HashSet<int>(); h.Add(c); }
            foreach (var k in parts) { var n = new List<string>(); for (int i = 0; i < catId.Length; i++) if (k.Value.Contains(i)) n.Add(catName[i]); o[k.Key].Parts = string.Join(", ", n.ToArray()); }
            return o;
        }
        static void Put(Dictionary<string, List<KeyValuePair<double, string>>> d, string k, double v, string t) { List<KeyValuePair<double, string>> l; if (!d.TryGetValue(k, out l)) d[k] = l = new List<KeyValuePair<double, string>>(); l.Add(new KeyValuePair<double, string>(v, t)); }
        static string Top(List<KeyValuePair<double, string>> l) { l.Sort((a, b) => b.Key.CompareTo(a.Key)); var o = new List<string>(); foreach (var x in l) { if (o.Count == 4) break; if (!o.Contains(x.Value)) o.Add(x.Value); } return string.Join(", ", o.ToArray()); }
        public static string Get(string name, string url, double hours)
        {
            string f = Net.Cache(name); bool has = File.Exists(f); if (has && (DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalHours < hours) return File.ReadAllText(f, Encoding.UTF8);
            try { string t = Net.Get(url); if (Json.List(Json.Parse(t), "data").Count == 0) throw new FormatException("prázdná odpověď"); Net.Keep(name, t); return t; } catch (Exception) { if (!has) throw; return File.ReadAllText(f, Encoding.UTF8); }
        }
        // na pozadi, nejvys jednou za 6 hodin (po chybe za 10 minut)
        public void Load(DateTime now)
        {
            if ((now - tried).TotalMinutes < (map.Count > 0 ? 360 : 10) || Interlocked.Exchange(ref busy, 1) == 1) return; tried = now;
            new Thread(delegate()
            {
                try { const string u = "https://api.uexcorp.uk/2.0/"; map = Build(Get("uex-terminaly.json", u + "terminals", 72), Get("uex-stanice.json", u + "space_stations", 72), Get("uex.json", u + "commodities_prices_all", 6), Get("uex-zbozi.json", u + "items_prices_all", 72)); Program.Trace("udaje o cilech: " + map.Count); }
                catch (Exception ex) { Program.Trace("udaje o cilech: " + ex.Message); } finally { Interlocked.Exchange(ref busy, 0); }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
        }
    }

    // ---------- Odmeny kontraktu (Star Citizen Wiki) ----------
    // Hra posila cislo druhu kontraktu, databaze k nemu zna reputaci, predmety, blueprinty a nekdy i pevnou castku.
    class Missions
    {
        public class Info { public string Who = "", Money = "", Rep = "", Items = "", Foes = ""; public List<string> Prints = new List<string>(); }
        readonly Dictionary<string, Info> done = new Dictionary<string, Info>(); readonly Dictionary<string, DateTime> tried = new Dictionary<string, DateTime>();
        static readonly System.Text.RegularExpressions.Regex guid = new System.Text.RegularExpressions.Regex("^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static void Names(object o, List<string> into)
        {
            var l = o as List<object>; if (l != null) { foreach (var x in l) Names(x, into); return; } var d = o as Dictionary<string, object>; if (d == null) return;
            foreach (var k in d) { string s = k.Value as string; if (s != null) { if ((k.Key == "name" || k.Key == "output_name") && s != "" && s.IndexOf('_') < 0 && !into.Contains(s)) into.Add(s); } else Names(k.Value, into); }
        }
        static string Span(double a, double b) { return b > a && a > 0 ? a.ToString("N0") + " až " + b.ToString("N0") : Math.Max(a, b).ToString("N0"); }
        public static Info Read(string json)
        {
            var m = Json.At(Json.Parse(json), "data"); var i = new Info(); double a = Json.Num(m, "reward_min"), b = Json.Num(m, "reward_max"); if (a > 0 || b > 0) i.Money = Span(a, b) + " aUEC";
            var p = new List<string>(); foreach (var x in Json.List(m, "reputation_gained")) if (Json.Num(x, "amount") > 0) p.Add("+" + Json.Num(x, "amount").ToString("N0") + " " + Json.Str(x, "faction")); i.Rep = string.Join(", ", p.ToArray()); p.Clear();
            foreach (var x in Json.List(m, "reward_items")) { var n = new List<string>(); Names(x, n); if (n.Count > 0) p.Add(Math.Max(1, Json.Num(x, "amount")).ToString("0") + "× " + n[0]); } i.Items = string.Join(", ", p.ToArray());
            a = Json.Num(m, "enemy_count_min"); b = Json.Num(m, "enemy_count_max"); if (a > 0 || b > 0) i.Foes = Span(a, b); Names(Json.At(m, "blueprints"), i.Prints);
            string g = Json.Str(m, "mission_giver"); if (g == "") { p.Clear(); Names(Json.At(m, "mission_giver"), p); if (p.Count == 0) Names(Json.At(m, "faction"), p); g = p.Count > 0 ? p[0] : ""; } var sy = new List<string>(); foreach (var x in Json.List(m, "star_systems")) { string t = x as string ?? Json.Str(x, "name"); if (t != "") sy.Add(t.Replace(" System", "")); }
            p.Clear(); Names(Json.At(m, "min_standing"), p); i.Who = g + (sy.Count > 0 ? ", " + string.Join(" a ", sy.ToArray()) : "") + (p.Count > 0 ? ", od hodnosti " + p[0] : ""); return i;
        }
        public Info Known(string id) { Info i; lock (done) return done.TryGetValue((id ?? "").ToLowerInvariant(), out i) ? i : null; }
        public Info Get(string id, DateTime now)
        {
            if (!guid.IsMatch(id ?? "")) return null; id = id.ToLowerInvariant();
            lock (done) { Info i; if (done.TryGetValue(id, out i)) return i; DateTime t; if (tried.TryGetValue(id, out t) && (now - t).TotalMinutes < 10) return null; tried[id] = now; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string f = "mise-" + id + ".json", p = Net.Cache(f), t; if (File.Exists(p) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(p)).TotalDays < 14) t = File.ReadAllText(p, Encoding.UTF8); else { t = Net.Get("https://api.star-citizen.wiki/api/missions/" + id); Read(t); Net.Keep(f, t); }
                    var i = Read(t); lock (done) done[id] = i;
                }
                catch (Exception ex) { Program.Trace("kontrakt: " + ex.Message); }
            });
            return null;
        }
        // blueprinty: kolik jich muze padnout a kolik z nich hraci chybi
        public static List<string[]> Lines(Info i, ICollection<string> have, Hunt hunt = null)
        {
            var o = new List<string[]>(); if (i == null) return o; if (hunt != null) { var hot = hunt.Among(i.Prints); if (hot.Count > 0) o.Add(new[] { "★ Lovíš", string.Join(", ", hot.ToArray()) }); } o.Add(new[] { "Odměna", i.Money == "" ? "částku ukáže mobiGlas" : i.Money }); if (i.Items != "") o.Add(new[] { "Předměty", i.Items }); if (i.Rep != "") o.Add(new[] { "Reputace", i.Rep }); if (i.Foes != "") o.Add(new[] { "Nepřátel", i.Foes });
            if (i.Prints.Count > 0) { var miss = new List<string>(); foreach (var p in i.Prints) if (!have.Contains(p)) miss.Add(p); o.Add(new[] { "Blueprint", "možných " + i.Prints.Count + (miss.Count == 0 ? ", máš všechny" : ", chybí ti " + miss.Count + ": " + string.Join(", ", miss.GetRange(0, Math.Min(3, miss.Count)).ToArray()) + (miss.Count > 3 ? "…" : "")) }); } return o;
        }
    }

    // ---------- Co overlay prave ukazuje ----------
    class HudData
    {
        public string JDest = "", JTime = "", JDist = "", JSpeed = ""; public double JDone; public bool Jump;
        public List<TimeBoard.Line> Timers = new List<TimeBoard.Line>();
        public bool Alt; public double Height, Climb; public string Sea = ""; public bool Danger; public int Leds; public bool Air, Blink;
        public List<string[]> Hurt = new List<string[]>(); // kde, tier, postih
        public string Contract = "", Giver = "", Goal = "", Count = "", Ends = ""; public List<string[]> CLines = new List<string[]>(); public List<string[]> Deals = new List<string[]>(), HuntL = new List<string[]>(); public string HuntSum = ""; public string Ride = "", Style = ""; public List<string> Tips = new List<string>(); public List<string[]> Radio = new List<string[]>(); /* frekvence, kdo, tx/rx/bad */ public string[] Death; public string DName = ""; public List<string[]> DLines = new List<string[]>();
        public static HudData Sample()
        {
            var d = new HudData { Radio = { new[] { "Velení", "vysíláš", "tx" }, new[] { "Letka", "Bravo, Žluťoučký", "rx" } }, Jump = true, JDest = "MIC-L1 Shallow Frontier Station", JTime = "2:44", JDist = "12,5 Gm", JSpeed = "283 Mm/s", JDone = .35, Alt = true, Height = 1240, Climb = -34, Sea = "od moře 2 480 m", Leds = 1 | 2 | 16 | 4, Air = true, Blink = true, Contract = "Protection against Radcliff", Giver = "Citizens for Prosperity", Goal = "Defeat Hostile Ships", Count = "1 / 3", Ends = "zbývá 42:10", DName = "MIC-L1 Shallow Frontier Station" };
            d.Timers.Add(new TimeBoard.Line { Name = "Tisk karty", Time = "12:34", Done = .6 }); d.Timers.Add(new TimeBoard.Line { Name = "Stileron", Time = "hotovo", Done = 1, Ready = true }); d.Hurt.Add(new[] { "Pravá ruka", "T3", "víc se třese mířidlo, slabší úder · kterékoli lůžko" }); d.Hurt.Add(new[] { "Strop zdraví", "−20 %", "nejvýš 80 z 100" });
            d.CLines.Add(new[] { "Odměna", "částku ukáže mobiGlas" }); d.CLines.Add(new[] { "Předměty", "4× MG Scrip" }); d.CLines.Add(new[] { "Reputace", "+200 Foxwell Enforcement" }); d.CLines.Add(new[] { "Nepřátel", "15 až 21" }); d.CLines.Add(new[] { "Blueprint", "možných 23, chybí ti 21: Frost-Star SL, Frost-Star, Fridan…" });
            d.Deals.Add(new[] { "Protection against Kimoto", "Eliminate Kimoto", "+75 Citizens For Prosperity" }); d.Deals.Add(new[] { "Master Rank - Large Cargo Haul", "Deliver 12/40 SCU of Organics", "★ Frost-Star" }); d.HuntL.Add(new[] { "Frost-Star", "Agricium 0,36 SCU, Hadanite 7×" }); d.HuntL.Add(new[] { "Omnisky III Cannon", "materiál máš" }); d.Death = new[] { "Jackson's Swap > Bloom > Pyro", "před 4 min, pěšky" };
            d.Ride = "Origin M80"; d.Style = "Přepad a odlet (run and gun)"; d.Tips.Add("Nalétni rychle, vystřel a odleť. Do zatáček se zatáhnout nenech, v těch prohraješ."); d.Tips.Add("Zatáčí pomalu: náklon 38 °/s, Gladius má 68."); d.Tips.Add("Boost: prázdný se dobíjí 27 s, neplýtvej.");
            d.DLines.Add(new[] { "Kde", "Stanton, microTech Lagrange Point 1" }); d.DLines.Add(new[] { "Služby", "rafinerie, klinika, tankování, opravy" }); d.DLines.Add(new[] { "Součástky", "chladiče, štíty, kvantové pohony" }); d.DLines.Add(new[] { "Koupíš", "Agricium 2 310, Gold 5 820" }); d.DLines.Add(new[] { "Vykupují", "Stileron 9 400, Titanium 8 300" }); return d;
        }
    }

    // ---------- Prvky overlaye ----------
    class HudItem
    {
        public string Id, Opt, Name; public int W; public double X, Y; public Func<HudData, int, int> H; public Func<HudData, bool> Live; public Func<HudData, string> Key; public Action<Graphics, HudData, int, int> Paint;
        static readonly Color blue = Color.FromArgb(147, 197, 253), line = Color.FromArgb(30, 41, 59), red = Color.FromArgb(255, 82, 74);
        static readonly Graphics ruler = Graphics.FromImage(new Bitmap(1, 1));
        static void T(Graphics g, string t, float size, bool bold, Color c, float x, float y, float w, float h, int align, bool wrap)
        {
            using (var f = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel)) using (var b = new SolidBrush(c)) using (var s = new StringFormat(wrap ? 0 : StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, Alignment = align == 0 ? StringAlignment.Near : align == 1 ? StringAlignment.Center : StringAlignment.Far, LineAlignment = wrap ? StringAlignment.Near : StringAlignment.Center }) g.DrawString(t, f, b, new RectangleF(x, y, w, h), s);
        }
        // vyska textu zalomeneho do dane sirky, nejvys par radku
        static int Tall(string t, float size, bool bold, int w, int max) { using (var f = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel)) { float one = ruler.MeasureString("Mg", f).Height, all = ruler.MeasureString(t == "" ? "M" : t, f, Math.Max(20, w)).Height; return (int)Math.Ceiling(Math.Min(all, one * max)) + 1; } }
        static void Bar(Graphics g, float x, float y, float w, double part, Color c) { using (var b = new SolidBrush(line)) g.FillRectangle(b, x, y, w, 4); using (var b = new SolidBrush(c)) g.FillRectangle(b, x, y, (float)(w * Math.Max(0, Math.Min(1, part))), 4); }
        static void Helmet(Graphics g, float x, float y, float k, Color c)
        {
            using (var p = new GraphicsPath()) using (var b = new SolidBrush(c)) { p.AddArc(x, y, 36 * k, 36 * k, 180, 180); p.AddLine(x + 36 * k, y + 18 * k, x + 36 * k, y + 30 * k); p.AddLine(x + 30 * k, y + 38 * k, x + 6 * k, y + 38 * k); p.AddLine(x + 6 * k, y + 38 * k, x, y + 30 * k); p.CloseFigure(); g.FillPath(b, p); }
            using (var v = new SolidBrush(Color.FromArgb(24, 8, 10))) g.FillRectangle(v, x + 7 * k, y + 13 * k, 22 * k, 11 * k); using (var pen = new Pen(c, 2 * k)) g.DrawLine(pen, x + 10 * k, y + 22 * k, x + 24 * k, y + 14 * k);
        }
        // popisek a hodnota: na sirku vedle sebe, na vysku pod sebou. g = null jen zmeri
        static int Rows(Graphics g, List<string[]> l, int w, int y)
        {
            bool tall = w < 240; int vx = tall ? 12 : 86, vw = w - vx - 10;
            foreach (var x in l) { if (tall) { if (g != null) T(g, x[0], 11, false, Theme.Dim, 12, y, w - 24, 16, 0, false); y += 16; } else if (g != null) T(g, x[0], 12, false, Theme.Dim, 12, y, 74, 17, 0, true); int h = Tall(x[1], 12, false, vw, 4); if (g != null) T(g, x[1], 12, false, Theme.Text, vx, y, vw, h, 0, true); y += h + 3; } return y;
        }
        static int Contract(Graphics g, HudData d, int w)
        {
            bool tall = w < 240; int y = 7, h = Tall(d.Contract, 14, true, w - 24, tall ? 3 : 1); if (g != null) T(g, d.Contract, 14, true, Theme.Text, 12, y, w - 24, h, 0, true); y += h + 1; h = Tall(d.Goal, 13, false, w - 24, tall ? 4 : 2); if (g != null) T(g, d.Goal, 13, false, blue, 12, y, w - 24, h, 0, true); y += h + 3; string e = d.Count + (d.Ends == "" ? "" : "   " + d.Ends);
            if (tall) { if (g != null) { T(g, d.Giver, 12, false, Theme.Dim, 12, y, w - 24, 18, 0, false); T(g, e.Trim(), 12, true, Theme.Text, 12, y + 18, w - 24, 18, 0, false); } y += 40; } else { if (g != null) { T(g, d.Giver, 12, false, Theme.Dim, 12, y, w - 160, 20, 0, false); T(g, e, 12, true, Theme.Text, w - 152, y, 140, 20, 2, false); } y += 24; }
            if (d.CLines.Count == 0) return y + 4; if (g != null) using (var p = new Pen(line)) g.DrawLine(p, 12, y, w - 12, y); return Rows(g, d.CLines, w, y + 5) + 4;
        }
        // seznam: tucny radek a pod nim dva drobnejsi
        static int Listing(Graphics g, string head, List<string[]> l, int w, bool hunt)
        {
            if (g != null) T(g, head, 12, false, Theme.Dim, 12, 5, w - 24, 18, 0, false); int y = 26, n = 0, m = w < 240 ? 3 : 1;
            foreach (var x in l)
            {
                if (n++ == 6) break; string a = hunt ? "★ " + x[0] : x[0]; int h = Tall(a, 13, true, w - 24, m); if (g != null) T(g, a, 13, true, hunt ? Theme.Warn : Theme.Text, 12, y, w - 24, h, 0, true); y += h;
                if (x[1] != "") { h = Tall(x[1], 12, false, w - 24, hunt ? 3 : m); if (g != null) T(g, x[1], 12, false, hunt ? x[1] == "materiál máš" ? Theme.Good : Theme.Text : blue, 12, y, w - 24, h, 0, true); y += h; }
                if (x.Length > 2 && x[2] != "") { h = Tall(x[2], 11, false, w - 24, m); if (g != null) T(g, x[2], 11, false, x[2].StartsWith("★") ? Theme.Warn : Theme.Dim, 12, y, w - 24, h, 0, true); y += h; } y += 5;
            }
            return y + 3;
        }
        static int Hurts(Graphics g, HudData d, int w) { int y = 5; foreach (var x in d.Hurt) { int h = Tall(x[2], 12, false, w - 24, 5); if (g != null) { T(g, x[0], 14, true, Theme.Text, 12, y, w - 70, 22, 0, false); T(g, x[1], 14, true, x[1] == "T3" ? Theme.Warn : red, w - 72, y, 60, 22, 2, false); T(g, x[2], 12, false, red, 12, y + 21, w - 24, h, 0, true); } y += 21 + h + 4; } return y + 3; }
        static int Dead(Graphics g, HudData d, int w) { string[] x = d.Death ?? new[] { "", "" }; int h = Tall(x[0], 14, true, w - 24, w < 200 ? 4 : 2), y = 24; if (g != null) { T(g, "Poslední smrt", 12, false, Theme.Dim, 12, 5, w - 24, 18, 0, false); T(g, x[0], 14, true, Theme.Text, 12, y, w - 24, h, 0, true); } y += h; h = Tall(x[1], 12, false, w - 24, 3); if (g != null) T(g, x[1], 12, false, Theme.Dim, 12, y, w - 24, h, 0, true); return y + h + 6; }
        static int Advice(Graphics g, HudData d, int w)
        {
            int y = 7, h = Tall(d.Ride, 12, false, w - 24, 2); if (g != null) T(g, d.Ride, 12, false, Theme.Dim, 12, y, w - 24, h, 0, true); y += h; h = Tall(d.Style, 15, true, w - 24, 3); if (g != null) T(g, d.Style, 15, true, blue, 12, y, w - 24, h, 0, true); y += h + 3;
            foreach (var t in d.Tips) { h = Tall(t, 12, false, w - 36, 7); if (g != null) { T(g, "•", 12, false, blue, 12, y, 12, 17, 0, true); T(g, t, 12, false, Theme.Text, 24, y, w - 36, h, 0, true); } y += h + 3; } return y + 4;
        }
        static int Goal(Graphics g, HudData d, int w) { int h = Tall(d.DName, 15, true, w - 24, w < 240 ? 3 : 1); if (g != null) T(g, d.DName, 15, true, blue, 12, 7, w - 24, h, 0, true); return Rows(g, d.DLines, w, 11 + h) + 4; }
        // na vysku frekvence nad jmenem, na sirku vedle sebe; oranzova = vysilas, zelena = slysis
        static int Talkers(Graphics g, HudData d, int w)
        {
            bool tall = w < 170; int y = 5; foreach (var x in d.Radio)
            {
                var c = x[2] == "tx" ? Theme.Warn : x[2] == "rx" ? Theme.Good : red; if (g != null) { using (var b = new SolidBrush(c)) g.FillEllipse(b, 12, y + (tall ? 4 : 8), 9, 9); T(g, x[0], 12, false, Theme.Dim, 26, y, tall ? w - 32 : 52, tall ? 17 : 25, 0, false); if (tall) T(g, x[1], 14, true, c, 12, y + 17, w - 20, 22, 0, false); else T(g, x[1], 14, true, c, 80, y, w - 90, 25, 0, false); } y += tall ? 41 : 26;
            } return y + 4;
        }
        static string Join(List<string[]> l) { string k = ""; foreach (var x in l) k += string.Join("/", x) + "|"; return k; }
        public static readonly HudItem[] All = {
            new HudItem { Id = "q", Opt = "qtime", Name = "Kvantový skok", W = 320, X = .5, Y = .09, H = (d, w) => w < 240 ? 138 : 88, Live = d => d.Jump, Key = d => d.JDest + d.JTime + d.JDist + d.JSpeed + (int)(d.JDone * 300), Paint = delegate(Graphics g, HudData d, int w, int h) {
                string n = d.JDest == "" ? "Kvantový skok" : d.JDest;
                if (w < 240) { T(g, n, 13, false, Theme.Dim, 12, 6, w - 24, 20, 0, false); T(g, d.JTime, w < 150 ? 26 : 34, true, blue, 12, 28, w - 20, 42, 0, false); T(g, d.JDist, 16, true, Theme.Text, 12, 72, w - 24, 22, 0, false); T(g, d.JSpeed, 14, false, Theme.Dim, 12, 94, w - 24, 20, 0, false); }
                else { T(g, n, 13, false, Theme.Dim, 12, 6, w - 24, 20, 0, false); T(g, d.JTime, 34, true, blue, 12, 28, w - 140, 42, 0, false); T(g, d.JDist, 16, true, Theme.Text, w - 142, 28, 130, 20, 2, false); T(g, d.JSpeed, 14, false, Theme.Dim, w - 142, 50, 130, 20, 2, false); } Bar(g, 14, h - 11, w - 28, d.JDone, blue); } },
            new HudItem { Id = "t", Opt = "board", Name = "Časovače", W = 250, X = .985, Y = .2, H = (d, w) => 10 + (w < 190 ? 54 : 34) * Math.Max(1, d.Timers.Count), Live = d => d.Timers.Count > 0, Key = delegate(HudData d) { string k = ""; foreach (var x in d.Timers) k += x.Name + x.Time + (int)(x.Done * 200); return k; }, Paint = delegate(Graphics g, HudData d, int w, int h) {
                int y = 6; bool tall = w < 190; foreach (var x in d.Timers) { var c = x.Ready ? Theme.Good : blue; if (tall) { T(g, x.Name, 12, false, Theme.Text, 12, y, w - 24, 18, 0, false); T(g, x.Time, 17, true, c, 12, y + 19, w - 24, 24, 0, false); Bar(g, 14, y + 45, w - 28, x.Done, c); y += 54; } else { T(g, x.Name, 13, false, Theme.Text, 12, y, w - 104, 24, 0, false); T(g, x.Time, 16, true, c, w - 104, y, 92, 24, 2, false); Bar(g, 14, y + 26, w - 28, x.Done, c); y += 34; } } } },
            new HudItem { Id = "alt", Opt = "hudalt", Name = "Výška a klesání", W = 230, X = .74, Y = .5, H = (d, w) => w < 210 ? 116 : 98, Live = d => d.Alt, Key = d => (int)d.Height + "/" + (int)d.Climb + d.Sea + d.Danger, Paint = delegate(Graphics g, HudData d, int w, int h) {
                var c = d.Danger ? red : Theme.Text; T(g, "Nad terénem", 12, false, Theme.Dim, 12, 5, w - 24, 18, 0, false); T(g, d.Height >= 10000 ? (d.Height / 1000).ToString("0.0") + " km" : d.Height.ToString("N0") + " m", w < 125 ? 20 : w < 150 ? 24 : 32, true, c, 12, 22, w - 20, 40, 0, false);
                T(g, Math.Abs(d.Climb) < 0.5 ? "0 m/s" : (d.Climb < 0 ? "▼ " : "▲ ") + Math.Abs(d.Climb).ToString("N0") + " m/s", 18, true, d.Danger ? red : d.Climb < -0.5 ? Theme.Warn : d.Climb > 0.5 ? Theme.Good : Theme.Dim, 12, 64, w < 210 ? w - 20 : 96, 26, 0, false); if (w < 210) T(g, w < 125 ? d.Sea.Replace("od moře ", "moře ") : d.Sea, w < 125 ? 10 : 11, false, Theme.Dim, 12, 90, w - 16, 20, 0, false); else T(g, d.Sea, 11, false, Theme.Dim, 104, 66, w - 114, 24, 2, false); } },
            new HudItem { Id = "led", Opt = "hudled", Name = "Kontrolky", W = 200, X = .5, Y = .015, H = (d, w) => w < 110 ? 124 : 40, Live = d => true, Key = d => d.Leds.ToString(), Paint = delegate(Graphics g, HudData d, int w, int h) {
                int[] led = { 2, 1, 4 }; string[] n = { "L", "N", "R" }; bool tall = w < 110; for (int i = 0; i < 3; i++) { string s = LedView.Name(d.Leds, led[i]); bool off = s == "zhasnuta"; Color c = s == "zelena" ? Color.FromArgb(70, 220, 95) : s == "cervena" ? Color.FromArgb(255, 60, 50) : s == "oranzova" ? Color.FromArgb(255, 160, 30) : Color.FromArgb(48, 51, 56); int x = tall ? w / 2 - 11 : 24 + i * (w - 70) / 2, y = tall ? 12 + i * 39 : 9; using (var b = new SolidBrush(c)) g.FillEllipse(b, x, y, 22, 22); T(g, n[i], 12, true, off ? Theme.Dim : Color.Black, x - 4, y, 30, 22, 1, false); } } },
            new HudItem { Id = "air", Opt = "hudair", Name = "Dusíš se bez helmy", W = 190, X = .5, Y = .2, H = (d, w) => w < 160 ? 100 : 54, Live = d => d.Air, Key = d => d.Blink.ToString(), Paint = delegate(Graphics g, HudData d, int w, int h) {
                bool tall = w < 160; Helmet(g, tall ? w / 2 - 18 : 12, 8, 1, d.Blink ? red : Color.FromArgb(90, 30, 32)); if (tall) { T(g, "Dusíš se", 16, true, red, 4, 50, w - 8, 22, 1, false); T(g, "Nasaď helmu", 12, false, Theme.Text, 4, 72, w - 8, 20, 1, false); } else { T(g, "Dusíš se", 17, true, red, 58, 6, w - 66, 22, 0, false); T(g, "Nasaď helmu", 13, false, Theme.Text, 58, 27, w - 66, 20, 0, false); } } },
            new HudItem { Id = "inj", Opt = "hudinj", Name = "Zranění", W = 330, X = .015, Y = .72, H = (d, w) => Hurts(null, d, w), Live = d => d.Hurt.Count > 0, Key = d => Join(d.Hurt), Paint = delegate(Graphics g, HudData d, int w, int h) { Hurts(g, d, w); } },
            new HudItem { Id = "con", Opt = "hudcon", Name = "Sledovaný kontrakt", W = 320, X = .985, Y = .5, H = (d, w) => Contract(null, d, w), Live = d => d.Contract != "", Key = d => d.Contract + d.Goal + d.Count + d.Ends + Join(d.CLines), Paint = delegate(Graphics g, HudData d, int w, int h) { Contract(g, d, w); } },
            new HudItem { Id = "all", Opt = "huddeals", Name = "Přijaté kontrakty", W = 320, X = .985, Y = .8, H = (d, w) => Listing(null, "", d.Deals, w, false), Live = d => d.Deals.Count > 0, Key = d => Join(d.Deals), Paint = delegate(Graphics g, HudData d, int w, int h) { Listing(g, "Přijaté kontrakty: " + d.Deals.Count, d.Deals, w, false); } },
            new HudItem { Id = "hunt", Opt = "hudhunt", Name = "Lov blueprintů", W = 300, X = .015, Y = .5, H = (d, w) => Listing(null, "", d.HuntL, w, true), Live = d => d.HuntL.Count > 0, Key = d => Join(d.HuntL), Paint = delegate(Graphics g, HudData d, int w, int h) { Listing(g, "Lovíš", d.HuntL, w, true); } },
            new HudItem { Id = "dead", Opt = "huddeath", Name = "Místo poslední smrti", W = 280, X = .015, Y = .9, H = (d, w) => Dead(null, d, w), Live = d => d.Death != null, Key = d => d.Death[0] + d.Death[1], Paint = delegate(Graphics g, HudData d, int w, int h) { Dead(g, d, w); } },
            new HudItem { Id = "ship", Opt = "hudship", Name = "Tipy k lodi (minuta po nasednutí)", W = 330, X = .985, Y = .95, H = (d, w) => Advice(null, d, w), Live = d => d.Tips.Count > 0, Key = d => d.Ride + string.Join("|", d.Tips.ToArray()), Paint = delegate(Graphics g, HudData d, int w, int h) { Advice(g, d, w); } },
            new HudItem { Id = "dest", Opt = "huddest", Name = "Co je v cíli skoku", W = 360, X = .015, Y = .3, H = (d, w) => Goal(null, d, w), Live = d => d.DLines.Count > 0, Key = d => d.DName + Join(d.DLines), Paint = delegate(Graphics g, HudData d, int w, int h) { Goal(g, d, w); } },
            new HudItem { Id = "radio", Opt = "hudradio", Name = "Rádio: kdo mluví", W = 240, X = .985, Y = .35, H = (d, w) => Talkers(null, d, w), Live = d => d.Radio.Count > 0, Key = d => Join(d.Radio), Paint = delegate(Graphics g, HudData d, int w, int h) { Talkers(g, d, w); } } };
    }
    class HudPos
    {
        public double X, Y; public int Size = 100, Wide = 100, Alpha, Snap = 7; // Alpha 0 = spolecne kryti; Snap: 1 obrazovka, 2 prvky, 4 mrizka, 8 vypnuto
        public int Width(HudItem i) { return Math.Max(80, i.W * Wide / 100); }
        public double Cover(Settings c) { return (Alpha > 0 ? Alpha : c.HudAlpha) / 100.0; }
    }

    // ---------- Jedno okenko overlaye ----------
    class HudWindow : Form
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        // hra zustava videt, i kdyz hrac kouka na druhy monitor
        public static bool OtherMonitor() { RECT r; IntPtr h = GetForegroundWindow(); return h != IntPtr.Zero && GetWindowRect(h, out r) && !Screen.PrimaryScreen.Bounds.Contains(new Point((r.L + r.R) / 2, (r.T + r.B) / 2)); }

        public readonly HudItem Item; public readonly HudPos Pos; readonly bool edit; HudData d; string key = ""; Point grab; public bool Selected; public event Action<HudWindow> Picked; public event Action<HudWindow, int> Resized; public event Action Stretched; int side; Rectangle from; Point down; public Func<HudWindow, Point, Point> Snap; public event Action Dropped;
        public HudWindow(HudItem i, HudPos p, bool editing, double opacity)
        {
            Item = i; Pos = p; edit = editing; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; BackColor = Theme.Back; Text = i.Name; Opacity = opacity;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); if (edit) Cursor = Cursors.SizeAll;
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var c = base.CreateParams; c.ExStyle |= 0x8 | 0x80 | 0x08000000 | 0x80000 | (edit ? 0 : 0x20); return c; } }
        // poloha je podil volneho mista: 0 = levy (horni) okraj, 1 = pravy (dolni); sedi i po zmene rozliseni a velikosti
        public static Rectangle Area(HudItem i, HudPos p, HudData d, Rectangle s) { int n = p.Width(i), w = n * p.Size / 100, h = i.H(d, n) * p.Size / 100; return new Rectangle(s.X + (int)Math.Round((s.Width - w) * p.X), s.Y + (int)Math.Round((s.Height - h) * p.Y), w, h); }
        public void Put() { Bounds = Area(Item, Pos, d, Screen.PrimaryScreen.Bounds); }
        public void Set(HudData x) { d = x; string k = Item.Key(x); if (k == key) return; key = k; var r = Area(Item, Pos, x, Screen.PrimaryScreen.Bounds); if (r != Bounds) Bounds = r; Invalidate(); }
        public void Moved() { var s = Screen.PrimaryScreen.Bounds; Pos.X = s.Width == Width ? 0 : Math.Max(0, Math.Min(1, (Left - s.X) / (double)(s.Width - Width))); Pos.Y = s.Height == Height ? 0 : Math.Max(0, Math.Min(1, (Top - s.Y) / (double)(s.Height - Height))); }
        // okraj pod mysi: 1 vlevo, 2 vpravo, 4 nahore, 8 dole
        int Side(Point p) { return (p.X < 8 ? 1 : p.X >= Width - 8 ? 2 : 0) | (p.Y < 8 ? 4 : p.Y >= Height - 8 ? 8 : 0); }
        // velikost po tazeni za okraj, roh, horni a dolni okraj meni meritko, bocni okraj sirku
        public static int Stretch(int size, Size was, int side, int dx, int dy) { double k = 0; if ((side & 3) != 0) k = (was.Width + ((side & 1) != 0 ? -dx : dx)) / (double)was.Width; if ((side & 12) != 0) k = Math.Max(k, (was.Height + ((side & 4) != 0 ? -dy : dy)) / (double)was.Height); return Math.Max(50, Math.Min(250, (int)Math.Round(size * k))); }
        int sizeWas, wideWas;
        protected override void OnMouseDown(MouseEventArgs e) { if (!edit) return; grab = e.Location; side = Side(e.Location); from = Bounds; down = PointToScreen(e.Location); sizeWas = Pos.Size; wideWas = Pos.Wide; var h = Picked; if (h != null) h(this); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!edit) return; if (e.Button != MouseButtons.Left) { int q = Side(e.Location); Cursor = q == 0 ? Cursors.SizeAll : q == 5 || q == 10 ? Cursors.SizeNWSE : q == 6 || q == 9 ? Cursors.SizeNESW : q < 4 ? Cursors.SizeWE : Cursors.SizeNS; return; }
            if (side != 0)
            {
                var m = PointToScreen(e.Location); if (side < 4) { int k = Math.Max(30, Math.Min(250, (int)Math.Round(wideWas * (from.Width + (side == 1 ? down.X - m.X : m.X - down.X)) / (double)from.Width))); if (k == Pos.Wide) return; Pos.Wide = k; }
                else { int n = Stretch(sizeWas, from.Size, side, m.X - down.X, m.Y - down.Y); if (n == Pos.Size) return; Pos.Size = n; } var a = Area(Item, Pos, d, Screen.PrimaryScreen.Bounds);
                Bounds = new Rectangle((side & 1) != 0 ? from.Right - a.Width : from.X, (side & 4) != 0 ? from.Bottom - a.Height : from.Y, a.Width, a.Height); Moved(); Invalidate(); var sh = Stretched; if (sh != null) sh(); return;
            } var p = new Point(Left + e.X - grab.X, Top + e.Y - grab.Y); if (Snap != null) p = Snap(this, p); if (p != Location) { Location = p; Moved(); }
        }
        protected override void OnMouseUp(MouseEventArgs e) { var h = Dropped; if (edit && h != null) h(); }
        protected override void OnMouseWheel(MouseEventArgs e) { var h = Resized; if (edit && h != null) h(this, e.Delta > 0 ? 5 : -5); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); if (d == null) return; float k = Pos.Size / 100f; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; var s = g.Save(); g.ScaleTransform(k, k); int iw = Pos.Width(Item); Item.Paint(g, d, iw, Item.H(d, iw)); g.Restore(s); g.SmoothingMode = SmoothingMode.None;
            Theme.Corners(g, new Rectangle(0, 0, Width, Height)); if (edit) using (var p = new Pen(Selected ? Theme.Accent : Color.FromArgb(71, 85, 105), Selected ? 2 : 1)) g.DrawRectangle(p, Selected ? 1 : 0, Selected ? 1 : 0, Width - (Selected ? 2 : 1), Height - (Selected ? 2 : 1));
        }
    }

    // ---------- Overlay za behu ----------
    class Overlay
    {
        readonly Settings cfg; readonly Dictionary<string, HudWindow> open = new Dictionary<string, HudWindow>(); public bool Editing;
        public Overlay(Settings c) { cfg = c; foreach (var i in HudItem.All) Pos(cfg, i); Old("q", ref cfg.TimeAt, 300); Old("t", ref cfg.BoardAt, 250); }
        void Old(string id, ref Point p, int w) { if (p == Point.Empty) return; var s = Screen.PrimaryScreen.Bounds; if (s.Contains(p)) { cfg.Hud[id].X = Math.Min(1, (p.X - s.X) / (double)Math.Max(1, s.Width - w)); cfg.Hud[id].Y = Math.Min(1, (p.Y - s.Y) / (double)Math.Max(1, s.Height - 82)); } p = Point.Empty; }
        public static HudPos Pos(Settings c, HudItem i) { HudPos p; if (!c.Hud.TryGetValue(i.Id, out p)) c.Hud[i.Id] = p = new HudPos { X = i.X, Y = i.Y }; return p; }
        public void Show(HudData d, bool visible)
        {
            foreach (var i in HudItem.All)
            {
                HudWindow w; open.TryGetValue(i.Id, out w); bool on = visible && !Editing && cfg.On(i.Opt) && i.Live(d);
                if (!on) { if (w != null) { open.Remove(i.Id); w.Dispose(); } continue; }
                if (w == null) { open[i.Id] = w = new HudWindow(i, cfg.Hud[i.Id], false, cfg.Hud[i.Id].Cover(cfg)); w.Set(d); w.Show(); w.Put(); } else w.Set(d);
            }
        }
        public void Close() { Show(new HudData(), false); }
    }

    // ---------- Upravit overlay ----------
    class ToolBar1 : Form
    {
        public Func<Keys, bool> Key; public bool End; public Action Shut;
        public ToolBar1(string t) { FormBorderStyle = FormBorderStyle.FixedToolWindow; Text = t; TopMost = true; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Font = new Font("Segoe UI", 9f); AutoScaleMode = AutoScaleMode.None; }
        protected override bool ProcessCmdKey(ref Message m, Keys k) { return Key != null && !(ActiveControl is TrackBar || ActiveControl is ComboBox) && Key(k) || k == Keys.Escape && Key != null && Key(k) || base.ProcessCmdKey(ref m, k); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (!End && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; if (Shut != null) BeginInvoke(new MethodInvoker(Shut)); } base.OnFormClosing(e); }
    }
    class OverlayEditor : Form
    {
        readonly Settings cfg; readonly Action save; readonly HudData sample = HudData.Sample(); readonly Dictionary<string, HudWindow> win = new Dictionary<string, HudWindow>(); readonly ToolBar1 bar = new ToolBar1("Upravit overlay"), one = new ToolBar1(""); HudWindow sel; int gx = -1, gy = -1; readonly Dictionary<string, CheckBox> boxes = new Dictionary<string, CheckBox>(); bool filling, closing;
        readonly TrackBar tsize = new TrackBar { Minimum = 50, Maximum = 250 }, talpha = new TrackBar { Minimum = 30, Maximum = 100 }, twide = new TrackBar { Minimum = 30, Maximum = 250 }; readonly Label lsize = new Label(), lwide = new Label(), lalpha = new Label(); readonly CheckBox snap = new CheckBox { Text = "Přichytávat tento prvek" }, sEdge = new CheckBox { Text = "k okrajům a středu obrazovky" }, sItem = new CheckBox { Text = "k ostatním prvkům" }, sGrid = new CheckBox { Text = "k mřížce" };
        static readonly int[] steps = { 5, 10, 20, 40, 80 };
        public OverlayEditor(Settings c, Action saved)
        {
            cfg = c; save = saved; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Bounds = Screen.PrimaryScreen.Bounds; TopMost = true; BackColor = Color.FromArgb(5, 8, 14); Opacity = 0.62; Text = "Upravit overlay"; AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); MouseDown += delegate { Pick(null); };
            BuildBar(); BuildOne(); Shown += delegate { foreach (var i in HudItem.All) Toggle(i, cfg.On(i.Opt)); bar.Show(this); bar.BringToFront(); }; FormClosed += delegate { save(); };
        }
        void BuildBar()
        {
            int y = 10; foreach (var it in HudItem.All) { var i = it; var cb = new CheckBox { Text = i.Name, Checked = cfg.On(i.Opt) }; cb.SetBounds(12, y, 250, 24); cb.CheckedChanged += delegate { if (filling) return; cfg.Opt[i.Opt] = cb.Checked; Toggle(i, cb.Checked); HudWindow w; if (win.TryGetValue(i.Id, out w)) Pick(w); }; boxes[i.Id] = cb; bar.Controls.Add(cb); y += 25; }
            y += 8; var gr = new CheckBox { Text = "Mřížka", Checked = cfg.Opt["hudgrid"] }; gr.SetBounds(12, y, 80, 24); var st = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; st.Items.AddRange(new object[] { "5 px", "10 px", "20 px", "40 px", "80 px" }); st.SelectedIndex = Math.Max(0, Array.IndexOf(steps, cfg.HudGrid)); st.SetBounds(186, y, 76, 24); y += 27;
            var sn = new CheckBox { Text = "Přichytávání (celkově)", Checked = cfg.Opt["hudsnap"] }; sn.SetBounds(12, y, 250, 24); y += 30; gr.CheckedChanged += delegate { cfg.Opt["hudgrid"] = gr.Checked; Invalidate(); }; sn.CheckedChanged += delegate { cfg.Opt["hudsnap"] = sn.Checked; }; st.SelectedIndexChanged += delegate { cfg.HudGrid = steps[st.SelectedIndex]; Invalidate(); };
            var hint = new Label { Text = "Klikni na prvek, ukáže se jeho nastavení. Bok mění šířku, roh velikost. Šipky posouvají o 1 px, se Shiftem o 10." }; hint.SetBounds(12, y, 252, 52); y += 58;
            var df = new Button { Text = "Vše výchozí" }; df.SetBounds(12, y, 120, 30); df.Click += delegate { foreach (var i in HudItem.All) Default(i); Refill(); }; var ok = new Button { Text = "Hotovo" }; ok.SetBounds(142, y, 120, 30); ok.Click += delegate { Done(); };
            bar.Controls.AddRange(new Control[] { gr, st, sn, hint, df, ok }); bar.ClientSize = new Size(274, y + 42); var s = Screen.PrimaryScreen.Bounds; bar.Location = new Point(s.X + (s.Width - bar.Width) / 2, s.Y + (s.Height - bar.Height) / 2 + 60); Theme.Apply(bar); Theme.Paint(ok, true, Theme.Accent); hint.ForeColor = Theme.Dim; bar.Key = Press; bar.Shut = Done;
        }
        void BuildOne()
        {
            Action<string, TrackBar, Label, int> row = delegate(string t, TrackBar b, Label l, int y) { var n = new Label { Text = t }; n.SetBounds(12, y + 4, 56, 20); b.TickStyle = TickStyle.None; b.AutoSize = false; b.SmallChange = 5; b.LargeChange = 10; b.SetBounds(68, y, 146, 26); l.SetBounds(216, y + 4, 46, 20); one.Controls.AddRange(new Control[] { n, b, l }); };
            row("Velikost", tsize, lsize, 10); row("Šířka", twide, lwide, 40); row("Krytí", talpha, lalpha, 70); snap.SetBounds(12, 104, 250, 24); sEdge.SetBounds(30, 128, 230, 24); sItem.SetBounds(30, 152, 230, 24); sGrid.SetBounds(30, 176, 230, 24);
            var cx = new Button { Text = "Na střed ↔" }; cx.SetBounds(12, 210, 122, 28); var cy = new Button { Text = "Na střed ↕" }; cy.SetBounds(140, 210, 122, 28); var df = new Button { Text = "Výchozí" }; df.SetBounds(12, 244, 122, 28); var hi = new Button { Text = "Skrýt prvek" }; hi.SetBounds(140, 244, 122, 28);
            one.Controls.AddRange(new Control[] { snap, sEdge, sItem, sGrid, cx, cy, df, hi }); one.ClientSize = new Size(274, 284); Theme.Apply(one); one.Key = Press; one.Shut = delegate { Pick(null); };
            twide.ValueChanged += delegate { if (filling || sel == null) return; sel.Pos.Wide = twide.Value; sel.Put(); sel.Invalidate(); lwide.Text = twide.Value + " %"; };
            tsize.ValueChanged += delegate { if (!filling && sel != null) Size1(sel, tsize.Value); }; talpha.ValueChanged += delegate { if (filling || sel == null) return; sel.Pos.Alpha = talpha.Value; sel.Opacity = talpha.Value / 100.0; lalpha.Text = talpha.Value + " %"; };
            EventHandler sh = delegate { if (filling || sel == null) return; sel.Pos.Snap = (sEdge.Checked ? 1 : 0) | (sItem.Checked ? 2 : 0) | (sGrid.Checked ? 4 : 0) | (snap.Checked ? 0 : 8); sEdge.Enabled = sItem.Enabled = sGrid.Enabled = snap.Checked; }; foreach (var c in new[] { snap, sEdge, sItem, sGrid }) c.CheckedChanged += sh;
            cx.Click += delegate { if (sel != null) { sel.Pos.X = .5; sel.Put(); } }; cy.Click += delegate { if (sel != null) { sel.Pos.Y = .5; sel.Put(); } }; df.Click += delegate { if (sel != null) { Default(sel.Item); Refill(); } }; hi.Click += delegate { if (sel != null) boxes[sel.Item.Id].Checked = false; };
        }
        void Default(HudItem i) { var p = cfg.Hud[i.Id]; p.X = i.X; p.Y = i.Y; p.Size = p.Wide = 100; p.Alpha = 0; p.Snap = 7; HudWindow w; if (win.TryGetValue(i.Id, out w)) { w.Put(); w.Opacity = p.Cover(cfg); w.Invalidate(); } }
        void Refill()
        {
            if (sel == null) return; filling = true; var p = sel.Pos; one.Text = sel.Item.Name; tsize.Value = p.Size; lsize.Text = p.Size + " %"; twide.Value = p.Wide; lwide.Text = p.Wide + " %"; talpha.Value = (int)Math.Round(p.Cover(cfg) * 100); lalpha.Text = talpha.Value + " %"; snap.Checked = (p.Snap & 8) == 0; sEdge.Checked = (p.Snap & 1) != 0; sItem.Checked = (p.Snap & 2) != 0; sGrid.Checked = (p.Snap & 4) != 0; sEdge.Enabled = sItem.Enabled = sGrid.Enabled = snap.Checked; filling = false;
        }
        // nastaveni prvku stoji vedle nej, a kdyz to jde, tak mimo hlavni panel
        public static Point Beside(Rectangle w, Size s, Rectangle screen, Rectangle avoid)
        {
            int y = Math.Max(screen.Y + 8, Math.Min(screen.Bottom - s.Height - 8, w.Y)); var tries = new[] { new Point(w.Right + 12, y), new Point(w.Left - s.Width - 12, y), new Point(Math.Max(screen.X + 8, Math.Min(screen.Right - s.Width - 8, w.X)), w.Bottom + 12), new Point(Math.Max(screen.X + 8, Math.Min(screen.Right - s.Width - 8, w.X)), w.Top - s.Height - 12) };
            foreach (var strict in new[] { true, false }) foreach (var p in tries) { var r = new Rectangle(p, s); if (screen.Contains(r) && (!strict || !r.IntersectsWith(avoid))) return p; } return new Point(screen.X + 8, screen.Y + 8);
        }
        void Near() { if (sel != null) one.Location = Beside(sel.Bounds, one.Size, Screen.PrimaryScreen.Bounds, bar.Bounds); }
        void Pick(HudWindow w)
        {
            if (sel != null && sel != w && !sel.IsDisposed) { sel.Selected = false; sel.Invalidate(); } sel = w; if (w == null) { one.Hide(); return; }
            w.Selected = true; w.Invalidate(); Refill(); Near(); if (!one.Visible) one.Show(this); one.BringToFront();
        }
        void Size1(HudWindow w, int size) { w.Pos.Size = Math.Max(50, Math.Min(250, size)); w.Put(); w.Invalidate(); if (w == sel) Refill(); }
        protected override void OnFormClosing(FormClosingEventArgs e) { closing = true; foreach (var w in win.Values) w.Dispose(); win.Clear(); bar.End = one.End = true; one.Dispose(); bar.Dispose(); base.OnFormClosing(e); e.Cancel = false; }
        // nejdriv povolit zavreni pomocnym oknum, jinak by .NET zavreni celeho editoru zrusil
        void Done() { if (closing) return; bar.End = one.End = true; Close(); }
        protected override bool ProcessCmdKey(ref Message m, Keys k) { return Press(k) || base.ProcessCmdKey(ref m, k); }
        bool Press(Keys k)
        {
            if (k == Keys.Escape) { if (!closing) BeginInvoke(new MethodInvoker(Done)); return true; } if (sel == null) return false; int n = (k & Keys.Shift) != 0 ? 10 : 1; var c = k & Keys.KeyCode; int dx = c == Keys.Left ? -n : c == Keys.Right ? n : 0, dy = c == Keys.Up ? -n : c == Keys.Down ? n : 0; if (dx == 0 && dy == 0) return false;
            sel.Location = Inside(sel, new Point(sel.Left + dx, sel.Top + dy)); sel.Moved(); return true;
        }
        void Toggle(HudItem i, bool on)
        {
            HudWindow w; if (win.TryGetValue(i.Id, out w)) { if (on) return; win.Remove(i.Id); if (sel == w) Pick(null); w.Dispose(); return; } if (!on) return;
            w = new HudWindow(i, cfg.Hud[i.Id], true, cfg.Hud[i.Id].Cover(cfg)); win[i.Id] = w; w.TopMost = true; w.Set(sample); w.Picked += Pick; w.Resized += delegate(HudWindow x, int by) { Size1(x, x.Pos.Size + by); Pick(x); }; w.Stretched += delegate { Refill(); }; w.Snap = Snap; w.Dropped += delegate { Near(); if (gx >= 0 || gy >= 0) { gx = gy = -1; Invalidate(); } }; w.Show(this); w.Put(); if (bar.Visible) bar.BringToFront();
        }
        static Point Inside(Form w, Point p) { var s = Screen.PrimaryScreen.Bounds; return new Point(Math.Max(s.X, Math.Min(s.Right - w.Width, p.X)), Math.Max(s.Y, Math.Min(s.Bottom - w.Height, p.Y))); }
        // Prichytavani: nejdriv okraje a stred obrazovky a ostatnich prvku, pak mrizka. line = kudy vest pomocnou caru.
        public static int Stick(int at, int size, int[] marks, int grid, int near, out int line)
        {
            int best = near + 1, to = at; line = -1; foreach (int m in marks) foreach (int part in new[] { 0, size / 2, size }) { int d = Math.Abs(at + part - m); if (d < best) { best = d; to = m - part; line = m; } }
            if (line < 0 && grid > 0) to = (int)Math.Round(at / (double)grid) * grid; return to;
        }
        Point Snap(HudWindow w, Point p)
        {
            var s = Screen.PrimaryScreen.Bounds; int lx = -1, ly = -1, f = w.Pos.Snap;
            if (cfg.Opt["hudsnap"] && (f & 8) == 0)
            {
                var mx = new List<int>(); var my = new List<int>(); if ((f & 1) != 0) { mx.AddRange(new[] { 0, s.Width / 2, s.Width }); my.AddRange(new[] { 0, s.Height / 2, s.Height }); } if ((f & 2) != 0) foreach (var o in win.Values) if (o != w) { mx.AddRange(new[] { o.Left - s.X, o.Left - s.X + o.Width / 2, o.Right - s.X }); my.AddRange(new[] { o.Top - s.Y, o.Top - s.Y + o.Height / 2, o.Bottom - s.Y }); }
                int g = cfg.Opt["hudgrid"] && (f & 4) != 0 ? cfg.HudGrid : 0; p = new Point(s.X + Stick(p.X - s.X, w.Width, mx.ToArray(), g, 7, out lx), s.Y + Stick(p.Y - s.Y, w.Height, my.ToArray(), g, 7, out ly));
            }
            if (lx != gx || ly != gy) { gx = lx; gy = ly; Invalidate(); } return Inside(w, p);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); if (cfg.Opt["hudgrid"]) { int st = Math.Max(10, cfg.HudGrid); using (var a = new Pen(Color.FromArgb(34, 46, 66))) using (var b = new Pen(Color.FromArgb(62, 82, 112))) { for (int x = 0, n = 0; x < Width; x += st, n++) g.DrawLine(n % 5 == 0 ? b : a, x, 0, x, Height); for (int y = 0, n = 0; y < Height; y += st, n++) g.DrawLine(n % 5 == 0 ? b : a, 0, y, Width, y); } }
            using (var p = new Pen(Theme.Accent, 2)) { if (gx >= 0) g.DrawLine(p, gx, 0, gx, Height); if (gy >= 0) g.DrawLine(p, 0, gy, Width, gy); }
        }
    }
}
