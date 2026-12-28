// MEKTOS – lov blueprintu, prijate kontrakty a posledni smrt.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace Mektos
{
    // ---------- Lov blueprintu: co hrac chce a co uz k tomu ma ----------
    class Hunt
    {
        public class Mat { public string Name; public double Scu, Count; public bool Got; public string Text { get { return Name + (Scu > 0 ? " " + Scu.ToString("0.##") + " SCU" : Count > 0 ? " " + Count.ToString("0") + "×" : ""); } } }
        public class Item { public string Name, Uuid; public List<Mat> Mats = new List<Mat>(); }
        public readonly List<Item> All = new List<Item>(); readonly string path; public event Action Changed;
        public Hunt(string p)
        {
            path = p; if (p == null || !File.Exists(p)) return; Item i = null; var ci = CultureInfo.InvariantCulture;
            foreach (var l in File.ReadAllLines(p, Encoding.UTF8)) { var f = l.Split(new[] { '\t' }); double a, b; if (f[0] == "bp" && f.Length == 3) All.Add(i = new Item { Name = f[1], Uuid = f[2] }); else if (f[0] == "mat" && f.Length == 5 && i != null && double.TryParse(f[2], NumberStyles.Float, ci, out a) && double.TryParse(f[3], NumberStyles.Float, ci, out b)) i.Mats.Add(new Mat { Name = f[1], Scu = a, Count = b, Got = f[4] == "1" }); }
        }
        public void Save()
        {
            var h = Changed; if (h != null) h(); if (path == null) return; var o = new List<string>(); var ci = CultureInfo.InvariantCulture;
            lock (All) foreach (var i in All) { o.Add("bp\t" + i.Name.Replace('\t', ' ') + "\t" + i.Uuid); foreach (var m in i.Mats) o.Add("mat\t" + m.Name.Replace('\t', ' ') + "\t" + m.Scu.ToString(ci) + "\t" + m.Count.ToString(ci) + "\t" + (m.Got ? "1" : "0")); }
            try { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllLines(path, o.ToArray(), Encoding.UTF8); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        public Item Find(string name) { lock (All) return All.Find(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)); }
        public void Toggle(Blue.B b) { var i = Find(b.Name); lock (All) { if (i != null) All.Remove(i); else { i = new Item { Name = b.Name, Uuid = b.Uuid ?? "" }; foreach (var m in b.Mats) i.Mats.Add(new Mat { Name = m.Name, Scu = m.Scu, Count = m.Count }); All.Add(i); } } Save(); }
        // blueprint uz hrac ma
        public bool Done(string name) { var i = Find(name); if (i == null) return false; lock (All) All.Remove(i); Save(); return true; }
        public string Left()
        {
            var d = new SortedDictionary<string, Mat>(); lock (All) foreach (var i in All) foreach (var m in i.Mats) { if (m.Got) continue; Mat s; if (!d.TryGetValue(m.Name, out s)) d[m.Name] = s = new Mat { Name = m.Name }; s.Scu += m.Scu; s.Count += m.Count; }
            var o = new List<string>(); foreach (var m in d.Values) o.Add(m.Text); return string.Join(", ", o.ToArray());
        }
        public List<string> Among(IEnumerable<string> names) { var o = new List<string>(); foreach (var n in names) if (Find(n) != null) o.Add(n); return o; }
    }

    // ---------- Ktere mise davaji blueprint ----------
    class Sources
    {
        public class M { public string Title, Id; public double Chance; public int Count = 1; }
        readonly Dictionary<string, List<M>> done = new Dictionary<string, List<M>>(); readonly HashSet<string> busy = new HashSet<string>();
        static readonly Regex mark = new Regex(@"~\w+\([^)]*\)|\[[^\]]*\]"), id = new Regex("[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}", RegexOptions.IgnoreCase);
        public static string Clean(string t) { return Regex.Replace(mark.Replace(t, "…"), @"\s+", " ").Trim(); }
        public static List<M> Read(string json)
        {
            var o = new List<M>(); foreach (var x in Json.List(Json.At(Json.Parse(json), "data"), "unlocking_missions")) { string t = Clean(Json.Str(x, "title")); if (t == "") t = Json.Str(x, "debug_name").Replace('_', ' '); var same = o.Find(y => y.Title == t); if (same != null) { same.Count++; same.Chance = Math.Max(same.Chance, Json.Num(x, "chance")); continue; } o.Add(new M { Title = t, Chance = Json.Num(x, "chance"), Id = id.Match(Json.Str(x, "web_url")).Value }); }
            o.Sort((a, b) => b.Chance.CompareTo(a.Chance)); return o;
        }
        // null = jeste se stahuje
        public List<M> Get(string uuid, Action ready)
        {
            if (!id.IsMatch(uuid ?? "")) return new List<M>(); lock (done) { List<M> l; if (done.TryGetValue(uuid, out l)) return l; if (!busy.Add(uuid)) return null; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<M> l = null; try { string f = "bp-" + uuid + ".json", p = Net.Cache(f), t; if (File.Exists(p) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(p)).TotalDays < 14) t = File.ReadAllText(p, Encoding.UTF8); else { t = Net.Get("https://api.star-citizen.wiki/api/blueprints/" + uuid); Read(t); Net.Keep(f, t); } l = Read(t); }
                catch (Exception ex) { Program.Trace("mise k blueprintu: " + ex.Message); } lock (done) { busy.Remove(uuid); if (l != null) done[uuid] = l; } if (l != null) ready();
            }); return null;
        }
    }

    // ---------- Posledni smrt ----------
    class Deaths
    {
        public class D { public DateTime At; public string Place = "", What = "", Contract = ""; } public readonly List<D> All = new List<D>(); readonly string path; string now1 = "", before = ""; DateTime at;
        public Deaths(string p) { path = p; if (p == null || !File.Exists(p)) return; foreach (var l in File.ReadAllLines(p, Encoding.UTF8)) { var f = l.Split(new[] { '\t' }); long t; if (f.Length == 4 && long.TryParse(f[0], out t) && t > 0 && t < DateTime.MaxValue.Ticks) All.Add(new D { At = new DateTime(t, DateTimeKind.Utc), Place = f[1], What = f[2], Contract = f[3] }); } }
        // misto se drzi par vterin zpatky: po smrti hra hlasi uz nemocnici
        public void See(Snap s, DateTime now) { if (!s.InGame || s.Place == "" || s.Health <= 0) return; if ((now - at).TotalSeconds >= 3) { before = now1 == "" ? s.Place : now1; now1 = s.Place; at = now; } }
        public D Add(Snap s, DateTime now)
        {
            if (All.Count > 0 && (now - All[All.Count - 1].At).TotalSeconds < 5) return null; Func<string, string> c = delegate(string x) { return x.Replace('\t', ' '); };
            var d = new D { At = now, Place = c(before != "" ? before : s.Place), What = s.Ship ? c("v lodi " + s.Name) : "pěšky", Contract = c(s.Contract) }; All.Add(d); if (All.Count > 20) All.RemoveAt(0); if (path == null) return d; var o = new List<string>(); foreach (var x in All) o.Add(x.At.Ticks + "\t" + x.Place + "\t" + x.What + "\t" + x.Contract);
            try { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllLines(path, o.ToArray(), Encoding.UTF8); } catch (IOException) { } catch (UnauthorizedAccessException) { } return d;
        }
        public D Last { get { return All.Count == 0 ? null : All[All.Count - 1]; } }
        public static string Ago(double s) { return s < 60 ? "právě teď" : s < 3600 ? "před " + (int)(s / 60) + " min" : "před " + (int)(s / 3600) + " h " + (int)(s / 60 % 60) + " min"; }
    }

    // ---------- Zalozka Kontrakty ----------
    class DealsPage : TablePage
    {
        readonly GameLog log; readonly Missions missions; readonly Hunt hunt; readonly System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer { Interval = 3000 }; string was = "";
        public DealsPage(GameLog l, Missions m, Hunt h) : base("Hledat:", new[] { "Stav", "Kontrakt", "Poslední úkol", "Odměna", "Reputace", "Blueprinty", "Přijato" }, new[] { 55f, 140f, 130f, 80f, 95f, 110f, 65f })
        {
            log = l; missions = m; hunt = h; again.Text = "Odebrat vybraný"; tm.Tick += delegate { if (Visible) Fill(); }; tm.Start(); Disposed += delegate { tm.Dispose(); };
        }
        protected override void Again() { if (grid.CurrentRow == null) return; string id = grid.CurrentRow.Tag as string; if (id != null) log.Forget(id); was = ""; Fill(); }
        protected override string Fetch(bool fresh) { return ""; }
        protected override string About() { int n; lock (log) n = log.Deals.FindAll(x => x.State == "").Count; return "Aktivních: " + n + ". Čte se z logu hry, odměny ze Star Citizen Wiki (částku zná jen u některých). ★ = blueprint, který lovíš."; }
        public static string State(string s) { return s == "" ? "aktivní" : s == "COMPLETED" ? "splněný" : s == "FAILED" ? "nesplněný" : s == "WITHDRAWN" || s == "ABANDONED" ? "zrušený" : s == "EXPIRED" ? "vypršel" : "ukončený"; }
        protected override void Fill()
        {
            var l = new List<GameLog.Deal>(); lock (log) foreach (var x in log.Deals) l.Add(x.Copy()); l.Sort((a, b) => a.State == "" != (b.State == "") ? (a.State == "" ? -1 : 1) : b.At.CompareTo(a.At)); var rows = new List<DataGridViewRow>(); string key = find.Text; int act = 0;
            foreach (var x in l)
            {
                if (!Has(x.Title + " " + x.Goal)) continue; bool on = x.State == ""; if (on) act++; else if (rows.Count > act + 40) break; var i = on || rows.Count < act + 10 ? missions.Get(x.Def, DateTime.UtcNow) : missions.Known(x.Def); var hot = i == null ? new List<string>() : hunt.Among(i.Prints);
                string bp = i == null || i.Prints.Count == 0 ? "" : hot.Count > 0 ? "★ " + string.Join(", ", hot.ToArray()) : "možných " + i.Prints.Count, rw = i == null ? "" : i.Money + (i.Money != "" && i.Items != "" ? ", " : "") + i.Items;
                var r = new DataGridViewRow { Tag = x.Id }; r.CreateCells(grid, State(x.State), x.Title, x.Goal, rw, i == null ? "" : i.Rep, bp, When.Day(x.At, DateTime.UtcNow)); if (!on) r.DefaultCellStyle.ForeColor = Theme.Dim; else if (hot.Count > 0) r.DefaultCellStyle.ForeColor = Theme.Warn; rows.Add(r); key += "|" + x.Id + x.State + x.Goal + rw + bp + r.Cells[6].Value;
            }
            if (!loading) info.Text = About(); if (key == was) return; was = key; string keep = grid.CurrentRow == null ? null : grid.CurrentRow.Tag as string; grid.Rows.Clear(); grid.Rows.AddRange(rows.ToArray()); foreach (DataGridViewRow r in grid.Rows) if ((string)r.Tag == keep) { grid.CurrentCell = r.Cells[0]; break; }
        }
    }
}
