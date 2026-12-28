using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace Mektos
{
    // ---------- Zvuky k upozornenim: vestavene v programu a vlastni soubory WAV ----------
    static class ToneBank
    {
        const int Rate = 44100; static readonly Dictionary<string, short[]> cache = new Dictionary<string, short[]>(); static List<string> inside;
        public static string Mine { get { return Path.Combine(Program.DataDir, "alarmy"); } }
        static string[] Dirs { get { return new[] { Mine, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "alarmy") }; } }
        static void Open()
        {
            if (inside != null) return; var names = new List<string>();
            var src = typeof(Program).Assembly.GetManifestResourceStream("alarmy.pak");
            if (src != null) using (var r = new BinaryReader(src))
                if (Encoding.ASCII.GetString(r.ReadBytes(4)) == "PBA1" && r.ReadInt32() == Rate / 2)
                {
                    int n = r.ReadInt32();
                    for (int i = 0; i < n; i++) { string id = Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32())); var b = r.ReadBytes(r.ReadInt32()); var v = new double[b.Length / 2]; for (int k = 0; k < v.Length; k++) v[k] = BitConverter.ToInt16(b, k * 2); cache[id] = Fit(v, Rate / 2); names.Add(id); }
                }
            inside = names;
        }
        public static List<string> Names()
        {
            lock (cache)
            {
                Open(); var o = new List<string>(inside); var own = new List<string>();
                foreach (var d in Dirs) try { if (Directory.Exists(d)) foreach (var f in Directory.GetFiles(d, "*.wav")) { string n = Path.GetFileNameWithoutExtension(f); if (!o.Contains(n) && !own.Contains(n) && !Gone(n)) own.Add(n); } } catch (IOException) { } catch (UnauthorizedAccessException) { }
                own.Sort(StringComparer.CurrentCultureIgnoreCase); o.AddRange(own); return o;
            }
        }
        // vyrazene zvuky; v slozce alarmy u starsich verzi muzou jeste lezet
        public static bool Gone(string n) { return n.StartsWith("MiG-21 - "); }
        // "@id" = puvodni zvuk jineho upozorneni; dvojtecka v nazvu souboru byt nemuze, takze se nazvy nespletou
        public static string Label(string key) { if (!key.StartsWith("@")) return key; var x = Alerts.All.Find(a => "@" + a.Id == key); return x == null ? key : "Původní: " + Brief(x.Name); }
        static string Brief(string n) { int c = n.IndexOf(','); if (c < 0) c = n.IndexOf(" a další"); return c < 0 ? n : n.Substring(0, c); }
        public static string Key(string label) { if (!label.StartsWith("Původní: ")) return label; var x = Alerts.All.Find(a => Alerts.Toned(a.Id) && "Původní: " + Brief(a.Name) == label); return x == null ? label : "@" + x.Id; }
        // null = zvuk neexistuje nebo nejde precist
        public static short[] Get(string name)
        {
            lock (cache)
            {
                Open(); short[] v; if (cache.TryGetValue(name, out v)) return v; if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
                foreach (var d in Dirs) try { string f = Path.Combine(d, name + ".wav"); if (File.Exists(f)) return cache[name] = Read(f); } catch (Exception ex) { Program.Trace("zvuk " + name + ": " + ex.Message); }
                return null;
            }
        }
        // zkopiruje soubor k ostatnim a vrati jeho jmeno
        public static string Add(string path) { Read(path); Directory.CreateDirectory(Mine); string n = Path.GetFileNameWithoutExtension(path), to = Path.Combine(Mine, n + ".wav"); if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) File.Copy(path, to, true); lock (cache) { Open(); if (!inside.Contains(n)) cache.Remove(n); } return n; }
        public static short[] Read(string path)
        {
            if (new FileInfo(path).Length > 30000000) throw new InvalidDataException("soubor je moc velký, stačí pár vteřin"); return Parse(File.ReadAllBytes(path));
        }
        public static short[] Parse(byte[] b)
        {
            if (b.Length < 44 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE") throw new InvalidDataException("není to soubor WAV");
            int p = 12, fmt = 0, ch = 0, rate = 0, bits = 0;
            while (p + 8 <= b.Length)
            {
                string id = Encoding.ASCII.GetString(b, p, 4); int len = BitConverter.ToInt32(b, p + 4); p += 8; if (len < 0 || len > b.Length - p) len = b.Length - p;
                if (id == "fmt " && len >= 16) { fmt = BitConverter.ToUInt16(b, p); ch = BitConverter.ToUInt16(b, p + 2); rate = BitConverter.ToInt32(b, p + 4); bits = BitConverter.ToUInt16(b, p + 14); if (fmt == 0xFFFE && len >= 26) fmt = BitConverter.ToUInt16(b, p + 24); }
                else if (id == "data")
                {
                    bool real = fmt == 3 && bits == 32; if (!real && (fmt != 1 || bits != 8 && bits != 16 && bits != 24 && bits != 32) || ch < 1 || ch > 8 || rate < 4000 || rate > 200000) throw new InvalidDataException("tenhle druh WAV neumím, ulož ho jako PCM 16 bitů");
                    int by = bits / 8, n = Math.Min(len / (by * ch), rate * 10); if (n < rate / 50) throw new InvalidDataException("zvuk je prázdný"); var v = new double[n];
                    for (int i = 0; i < n; i++) { double s = 0; for (int c = 0; c < ch; c++) { int q = p + (i * ch + c) * by; s += real ? BitConverter.ToSingle(b, q) * 32767 : by == 1 ? (b[q] - 128) * 256 : by == 2 ? BitConverter.ToInt16(b, q) : by == 3 ? (b[q] << 8 | b[q + 1] << 16 | b[q + 2] << 24) / 65536.0 : BitConverter.ToInt32(b, q) / 65536.0; } v[i] = double.IsNaN(s) || double.IsInfinity(s) ? 0 : s / ch; }
                    return Fit(v, rate);
                }
                p += len + (len & 1);
            }
            throw new InvalidDataException("v souboru není žádný zvuk");
        }
        // prevede na 44,1 kHz, srovna hlasitost s tony programu a zahladi kraje
        static short[] Fit(double[] v, int rate)
        {
            double peak = 1; foreach (double a in v) peak = Math.Max(peak, Math.Abs(a)); int n = (int)((long)v.Length * Rate / rate); var o = new short[n];
            for (int i = 0; i < n; i++) { double x = (double)i * rate / Rate; int k = (int)x; double a = v[Math.Min(k, v.Length - 1)], c = v[Math.Min(k + 1, v.Length - 1)]; o[i] = (short)((a + (c - a) * (x - k)) * 20000 / peak * Math.Min(1, Math.Min(i, n - 1 - i) / 130.0)); }
            return o;
        }
    }

    // Jak se chova jedno upozorneni. Prazdne = puvodni chovani.
    class AlertSet { public bool Off, Mute; public string Led = "", Tone = ""; public int ToneVol = 100, VoiceVol = 100, At = -1; /* At = kdy zacne hlas, v ms od zacatku alarmu */ public bool Tuned { get { return ToneVol != 100 || VoiceVol != 100 || At >= 0; } } public bool Plain { get { return !Off && !Mute && Led == "" && Tone == "" && !Tuned; } } public AlertSet Copy() { return (AlertSet)MemberwiseClone(); } }

    static class Alerts
    {
        public class Item { public string Id, Group, Name; }
        public static readonly List<Item> All = Make();
        static List<Item> Make()
        {
            var o = new List<Item>(); string group = ""; var l = Features.List;
            for (int i = 0; i < l.Length; i += 2)
            {
                if (l[i] == "#") { group = l[i + 1]; continue; } string cz = l[i + 1]; int cut = cz.IndexOf(" ("); if (cut > 0) cz = cz.Substring(0, cut);
                if (l[i] == "lock" || l[i] == "missile" || l[i] == "radar" || l[i] == "gear") { o.Add(new Item { Id = l[i], Group = group, Name = cz }); continue; }
                for (int k = 0; k < Callouts.Phrases.Length; k += 2) { string id = Callouts.Phrases[k]; if (Features.Of(id) == l[i]) o.Add(new Item { Id = id, Group = group, Name = Special(id) ?? cz }); }
            }
            o.Add(new Item { Id = "refused", Group = "Povely a checklist", Name = "Hra povel odmítla" });
            for (int k = 0; k < Callouts.Phrases.Length; k += 2) if (Callouts.Phrases[k].StartsWith("ck.")) o.Add(new Item { Id = Callouts.Phrases[k], Group = "Povely a checklist", Name = "Checklist: " + CkName(Callouts.Phrases[k]) });
            return o;
        }
        static string Special(string id) { return id == "hull50" ? "Poškozený trup, pod 50 %" : id == "hull25" ? "Kritický trup, pod 25 %" : id == "liftoff" ? "Vzlet" : id == "touchdown" ? "Dosednutí" : id == "armin" ? "Vstup do zóny příměří" : id == "armout" ? "Opuštění zóny příměří" : id == "hot" ? "Je ti horko" : id == "cold" ? "Je ti zima" : null; }
        static string CkName(string id) { string[] n = { "ck.power", "napájení", "ck.engines", "motory", "ck.shields", "štíty", "ck.lights", "světla", "ck.gear", "podvozek", "ck.radar", "radar", "ck.fuel", "palivo", "ck.ok", "splněno", "ck.begin", "začátek", "ck.end", "konec" }; int i = Array.IndexOf(n, id); return i < 0 ? id : n[i + 1]; }
        public static bool Feature(string id) { return id == "cockpit" || All.Exists(x => Features.Of(x.Id) == id); }
        // ma program vlastni puvodni zvuk, nebo hlaseni jen mluvi
        public static bool Toned(string id) { return Array.IndexOf(new[] { "lock", "missile", "radar", "gear", "shields", "hull50", "hull25", "sinkrate", "suffocating", "pullup", "toolow", "refinery", "refused" }, id) >= 0; }
        public static string DefLed(string id) { return id == "lock" ? "n-cr" : id == "missile" ? "v-cr" : id == "gear" ? "v-or" : id == "shields" ? "str" : id == "hull50" ? "l-or" : id == "hull25" ? "l-cr" : id == "radar" || Callouts.IsWarning(id) ? "n-or" : "nic"; }
        public static LedPlan Default(string id) { string k = "/" + id; lock (defs) { LedPlan p; if (!defs.TryGetValue(k, out p)) defs[k] = p = LedPlan.Preset(DefLed(id), DefPace(id)); return p; } } static readonly Dictionary<string, LedPlan> defs = new Dictionary<string, LedPlan>();
        // sviti celou dobu, dokud potiz trva
        public static bool Lasting(string id) { return id == "missile" || id == "shields" || id == "hull50" || id == "hull25"; }
        public static string DefPace(string id) { return id == "lock" || id == "gear" ? "zvuk" : id == "hull50" ? "pomalu" : "norm"; }
        public static readonly string[] Leds = { "nic", "Žádné", "n-or", "N oranžově", "n-cr", "N červeně", "l-or", "L oranžově", "l-cr", "L červeně", "v-or", "Všechny oranžově", "v-cr", "Všechny červeně", "v-ze", "Všechny zeleně", "str", "Střídá oranžovou a červenou", "beh", "Červená běží" };
    }

    // Co dela kazda ze tri kontrolek pri upozorneni. Poradi L, N, R jako na panelu.
    class LedPlan
    {
        public static readonly string[] Names = { "L", "N", "R" }; public static readonly int[] Bit = { 2, 1, 4 };
        public static readonly string[] Colors = { "-", "Neměnit", "ze", "Zelená", "or", "Oranžová", "cr", "Červená", "0", "Zhasnout" }, Between = { "0", "Zhasnutá", "ze", "Zelená", "or", "Oranžová", "cr", "Červená" },
            Paces = { "zvuk", "Podle zvuku", "zvuk2", "Opačně než zvuk", "pomalu", "Pomalu", "norm", "Normálně", "opacne", "Normálně, na střídačku", "rychle", "Rychle", "postup", "Postupně L, N, R", "stale", "Svítí stále" }, Bright = { "0", "Jako celkový jas", "1", "Plný", "2", "Tlumený", "3", "Nejslabší" };
        // barva pri bliknuti, barva mezi bliknutimi, rytmus, jas
        public readonly string[] A = { "-", "-", "-" }, B = { "0", "0", "0" }, P = { "norm", "norm", "norm" }; public readonly int[] J = new int[3];
        static readonly Dictionary<string, LedPlan> known = new Dictionary<string, LedPlan>();
        public static LedPlan Preset(string p, string pace)
        {
            var o = new LedPlan(); string c = p.EndsWith("-or") || p == "str" ? "or" : p.EndsWith("-ze") ? "ze" : p == "nic" ? "-" : "cr";
            for (int i = 0; i < 3; i++) { if (p.StartsWith("n-") && i != 1 || p.StartsWith("l-") && i != 0) continue; o.A[i] = c; if (p == "str") o.B[i] = "cr"; o.P[i] = p == "beh" ? "postup" : pace; } return o;
        }
        static bool In(string[] l, string v) { return Array.IndexOf(l, v) >= 0 && Array.IndexOf(l, v) % 2 == 0; }
        // null = text neni plan
        public static LedPlan Read(string s)
        {
            var q = s.Split(new[] { ';' }); if (q.Length != 3) return null; var o = new LedPlan();
            for (int i = 0; i < 3; i++) { var w = q[i].Split(new[] { ',' }); if (w.Length != 4 || !In(Colors, w[0]) || !In(Between, w[1]) || !In(Paces, w[2]) || !In(Bright, w[3])) return null; o.A[i] = w[0]; o.B[i] = w[1]; o.P[i] = w[2]; o.J[i] = w[3][0] - '0'; } return o;
        }
        public static LedPlan Get(string s) { lock (known) { LedPlan o; if (!known.TryGetValue(s, out o)) known[s] = o = Read(s); return o; } }
        public override string ToString() { string o = ""; for (int i = 0; i < 3; i++) o += (i == 0 ? "" : ";") + A[i] + "," + B[i] + "," + P[i] + "," + J[i]; return o; }
        public bool Empty { get { return A[0] == "-" && A[1] == "-" && A[2] == "-"; } }
        public bool BySound { get { for (int i = 0; i < 3; i++) if (A[i] != "-" && P[i].StartsWith("zvuk")) return true; return false; } }
        public bool Slow { get { for (int i = 0; i < 3; i++) if (A[i] != "-" && (P[i] == "pomalu" || P[i] == "postup")) return true; return false; } }
        public string Short { get { string s = null; for (int i = 0; i < 3; i++) if (A[i] != "-") { string n = A[i] == "0" ? "zhasne" : NameIn(Paces, P[i]).ToLower(); if (s != null && s != n) return "každá jinak"; s = n; } return s ?? "žádné"; } }
        public static string NameIn(string[] l, string p) { int i = Array.IndexOf(l, p); return i < 0 ? l[1] : l[i + 1]; }
        static int Code(string c, int bit) { return c == "ze" ? bit : c == "cr" ? bit << 3 : c == "or" ? bit * 9 : 0; }
        bool Lit(int i, double ms, bool? beat)
        {
            string p = P[i]; if (p == "stale") return true; if (p == "postup") return (long)(ms / 200) % 3 == i; bool even = (long)(ms / (p == "pomalu" ? 500 : p == "rychle" ? 100 : 200)) % 2 == 0;
            return p == "zvuk" ? beat ?? even : p == "zvuk2" ? !(beat ?? even) : p == "opacne" ? !even : even;
        }
        // N = 1, L = 2, R = 4 zelena; << 3 cervena; obe = oranzova. under = co by svitilo jinak. jas: 2 bity na kontrolku ve stejnem poradi
        public byte Light(byte under, ref int jas, double ms, bool? beat)
        {
            int o = under; for (int i = 0; i < 3; i++) { if (A[i] == "-") continue; int k = i == 0 ? 2 : i == 1 ? 0 : 4; o = o & ~(Bit[i] * 9) | Code(Lit(i, ms, beat) ? A[i] : B[i], Bit[i]); jas = jas & ~(3 << k) | J[i] << k; } return (byte)o;
        }
        public static Color Paint(string c) { return c == "ze" ? Color.FromArgb(70, 220, 95) : c == "cr" ? Color.FromArgb(255, 60, 50) : c == "or" ? Color.FromArgb(255, 160, 30) : Color.FromArgb(48, 51, 56); }
        public static void Dot(Graphics g, Rectangle r, string c, string t, Font f)
        {
            var was = g.SmoothingMode; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; bool lit = c != "-" && c != "0";
            if (lit && r.Width > 30) using (var h = new SolidBrush(Color.FromArgb(55, Paint(c)))) g.FillEllipse(h, r.X - 7, r.Y - 7, r.Width + 14, r.Height + 14);
            if (c == "-") using (var p = new Pen(Theme.Border)) g.DrawEllipse(p, r); else using (var b = new SolidBrush(Paint(c))) g.FillEllipse(b, r); g.SmoothingMode = was;
            TextRenderer.DrawText(g, t, f, r, lit ? Color.Black : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // ---------- Okenko: co dela ktera kontrolka ----------
    class LedDialog : Form
    {
        class Lamps : Control { public int Bits; public LedPlan Plan; public Lamps() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
            protected override void OnPaint(PaintEventArgs e) { var g = e.Graphics; g.Clear(Theme.Card); using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1); for (int i = 0; i < 3; i++) { int b = Bits & LedPlan.Bit[i] * 9; string c = b == 0 ? Plan.A[i] == "-" ? "-" : "0" : b == LedPlan.Bit[i] ? "ze" : b == LedPlan.Bit[i] * 8 ? "cr" : "or"; LedPlan.Dot(g, new Rectangle(Width / 6 + i * Width / 3 - 20, i == 1 ? 14 : 44, 40, 40), c, LedPlan.Names[i], Font); } } }
        public LedPlan Plan; readonly Lamps view = new Lamps(); readonly ComboBox[,] cb = new ComboBox[3, 4]; bool filling; readonly System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer { Interval = 30 };
        // show = ukazat rovnou i na panelu, play = prehrat upozorneni
        public LedDialog(string id, string title, LedPlan now, LedPlan original, Action<LedPlan> show, Action play)
        {
            Plan = LedPlan.Read(now.ToString()); Text = "Kontrolky: " + title; Font = new Font("Segoe UI", 9f); ClientSize = new Size(664, 418); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            const int x0 = 128, cw = 174; view.SetBounds(x0, 12, 3 * cw, 98); view.Plan = Plan; view.Font = new Font("Segoe UI", 11f, FontStyle.Bold); Controls.Add(view);
            string[] rows = { "Barva", "Mezi bliknutími", "Blikání", "Jas" }; string[][] lists = { LedPlan.Colors, LedPlan.Between, LedPlan.Paces, LedPlan.Bright };
            for (int k = 0; k < 4; k++)
            {
                int y = 124 + k * 36; var l = new Label { Text = rows[k] }; l.SetBounds(14, y + 4, 110, 20); Controls.Add(l);
                for (int i = 0; i < 3; i++) { int a = i, q = k; var c = cb[i, k] = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = 180 }; c.SetBounds(x0 + i * cw + 4, y, cw - 8, 24); for (int n = 1; n < lists[k].Length; n += 2) c.Items.Add(lists[k][n]); c.SelectedIndexChanged += delegate { if (!filling) Pick(a, q, lists[q][c.SelectedIndex * 2], show, play); }; Controls.Add(c); }
            }
            var tip = new Label { Text = "Jas ovlivňuje pouze Flight Panel, kontrolky na obrazovce svítí vždy stejně.", Tag = 1 }; tip.SetBounds(x0 + 4, 268, 520, 20); Controls.Add(tip);
            var lp = new Label { Text = "Rychlá volba" }; lp.SetBounds(14, 304, 110, 20); var pre = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; pre.SetBounds(x0 + 4, 300, 220, 24); for (int n = 1; n < Alerts.Leds.Length; n += 2) pre.Items.Add(Alerts.Leds[n]);
            pre.SelectedIndexChanged += delegate { if (pre.SelectedIndex < 0) return; Load1(LedPlan.Preset(Alerts.Leds[pre.SelectedIndex * 2], "norm"), show); };
            var same = new Button { Text = "Všechny jako L" }; same.SetBounds(x0 + 234, 298, 130, 28); same.Click += delegate { for (int i = 1; i < 3; i++) { Plan.A[i] = Plan.A[0]; Plan.B[i] = Plan.B[0]; Plan.P[i] = Plan.P[0]; Plan.J[i] = Plan.J[0]; } Load1(Plan, show); };
            var orig = new Button { Text = "Původní" }; orig.SetBounds(x0 + 372, 298, 110, 28); orig.Click += delegate { Load1(original, show); };
            var info = new Label { Text = "Když máš panel připojený, vidíš výsledek rovnou na něm. „Neměnit“ nechá kontrolku ukazovat to, co ukazuje teď, třeba podvozek.", Tag = 1 }; info.SetBounds(14, 336, 636, 34);
            var pl = new Button { Text = "▶ Přehrát se zvukem" }; pl.SetBounds(14, 378, 160, 28); pl.Click += delegate { play(); }; var ok = new Button { Text = "Uložit", DialogResult = DialogResult.OK }; ok.SetBounds(434, 378, 104, 28); var no = new Button { Text = "Zrušit", DialogResult = DialogResult.Cancel }; no.SetBounds(546, 378, 104, 28); AcceptButton = ok; CancelButton = no;
            Controls.AddRange(new Control[] { lp, pre, same, orig, info, pl, ok, no }); Theme.Apply(this); Theme.Paint(ok, true); foreach (Control c in Controls) if (c.Tag != null) c.ForeColor = Theme.Dim; Load1(Plan, show);
            tm.Tick += delegate { int j = 0; int b = Plan.Light(0, ref j, DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerMillisecond, Sound.Beat(id)); if (b != view.Bits) { view.Bits = b; view.Invalidate(); } }; tm.Start(); FormClosed += delegate { tm.Dispose(); };
        }
        void Load1(LedPlan p, Action<LedPlan> show)
        {
            Plan = LedPlan.Read(p.ToString()); view.Plan = Plan; filling = true;
            for (int i = 0; i < 3; i++) { cb[i, 0].SelectedIndex = Array.IndexOf(LedPlan.Colors, Plan.A[i]) / 2; cb[i, 1].SelectedIndex = Array.IndexOf(LedPlan.Between, Plan.B[i]) / 2; cb[i, 2].SelectedIndex = Array.IndexOf(LedPlan.Paces, Plan.P[i]) / 2; cb[i, 3].SelectedIndex = Plan.J[i]; }
            filling = false; Gray(); view.Invalidate(); show(Plan);
        }
        void Gray() { for (int i = 0; i < 3; i++) { bool on = Plan.A[i] != "-"; cb[i, 1].Enabled = on && Plan.A[i] != "0" && Plan.P[i] != "stale"; cb[i, 2].Enabled = on && Plan.A[i] != "0"; cb[i, 3].Enabled = on && Plan.A[i] != "0"; } }
        void Pick(int i, int k, string v, Action<LedPlan> show, Action play)
        {
            if (k == 0) { Plan.A[i] = v; if (v == "0") { Plan.B[i] = "0"; filling = true; cb[i, 1].SelectedIndex = 0; filling = false; } } else if (k == 1) Plan.B[i] = v; else if (k == 2) Plan.P[i] = v; else Plan.J[i] = v[0] - '0';
            Gray(); view.Invalidate(); show(Plan); if (k == 2 && v.StartsWith("zvuk")) play();
        }
    }

    // Casova osa upozorneni: nahore alarm, dole hlas, ktery jde posouvat mysi nebo sipkami
    class WaveView : Control
    {
        const int Rate = 44100; Sound.Mixed m; int span = Rate * 3, grab = -1; public Func<int> Head = delegate { return -1; }; public string Empty = ""; int headWas = -1;
        public event Action<int> Moved; public event Action Dropped; // nove misto hlasu ve vzorcich od zacatku
        public WaveView() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true); TabStop = true; }
        public void Set(Sound.Mixed x, bool rescale) { m = x; if (rescale && m != null) { int say = m.Say == null ? 0 : m.Say.Length, tone = m.Loop ? Rate * 5 / 2 : m.Tone.Count; span = Math.Max(Rate * 5 / 2, Math.Max(tone, m.At + say) + Rate * 3 / 5 + (say > 0 ? say / 2 : 0)); } Invalidate(); }
        public void Tick() { int h = Head(); if (h != headWas) { headWas = h; Invalidate(); } }
        int X(long s) { return 10 + (int)(s * (Width - 20) / span); }
        Rectangle Box { get { return m == null || m.Say == null ? Rectangle.Empty : new Rectangle(X(m.At), Height / 2 + 3, Math.Max(8, X(m.At + m.Say.Length) - X(m.At)), Height / 2 - 26); } }
        void Curve(Graphics g, IList<short> v, int off, int mid, int half, Color c, int from, int to)
        {
            using (var p = new Pen(c)) for (int x = X(off); x <= X(off + v.Count) && x < Width - 10; x++)
            {
                int a = Math.Max(0, (int)((long)(x - 10) * span / (Width - 20)) - off), b = Math.Min(v.Count, (int)((long)(x - 9) * span / (Width - 20)) - off); int top = 0; for (int i = a; i < b; i += 3) top = Math.Max(top, Math.Abs((int)v[i])); double k = off == 0 && a + off >= from && a + off < to ? 0.35 : 1; int h = Math.Max(0, (int)(half * k * top / 32000)); g.DrawLine(p, x, mid - h, x, mid + h);
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Card); using (var p = new Pen(Focused ? Theme.Accent : Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1); int lane = Height / 2 - 26 / 2; var f = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            using (var p = new Pen(Color.FromArgb(30, 41, 59))) for (int t = 0; t * Rate / 2 <= span; t++) { int x = X((long)t * Rate / 2); g.DrawLine(p, x, 1, x, Height - 20); if (x < Width - 30) TextRenderer.DrawText(g, (t / 2.0).ToString("0.0") + " s", Font, new Point(x + 2, Height - 18), Theme.Dim, f); }
            if (m == null) { TextRenderer.DrawText(g, "Nic nezazní, zapni zvuk nebo hlas.", Font, ClientRectangle, Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
            int s0 = m.Say == null ? 0 : m.At, s1 = m.Say == null ? 0 : m.At + m.Say.Length; Curve(g, m.Tone, 0, Height / 4 + 4, Height / 4 - 10, Theme.Accent, s0, s1); TextRenderer.DrawText(g, "Alarm" + (m.Loop ? ", opakuje se dokola" : ""), Font, new Point(12, 4), Theme.Dim, f);
            var b = Box; if (m.Say == null) TextRenderer.DrawText(g, Empty, Font, new Point(12, Height / 2 + 14), Theme.Dim, f);
            else { using (var q = new SolidBrush(grab >= 0 ? Theme.Select : Theme.Field)) g.FillRectangle(q, b); using (var p = new Pen(Theme.Accent)) g.DrawRectangle(p, b); var clip = g.Clip; g.SetClip(b); Curve(g, m.Say, m.At, b.Y + b.Height / 2, b.Height / 2 - 3, Theme.Text, 0, 0); g.Clip = clip; using (var p = new Pen(Theme.Accent)) { p.DashStyle = System.Drawing.Drawing2D.DashStyle.Dot; g.DrawLine(p, b.X, 1, b.X, b.Y); } }
            if (headWas >= 0) using (var p = new Pen(Theme.Text)) { int x = X((long)headWas * Rate / 1000); if (x < Width - 10) g.DrawLine(p, x, 1, x, Height - 20); }
        }
        void Go(int at) { if (m == null || m.Say == null) return; int low = m.Loop ? 0 : Sound.Lead; at = Math.Max(low, Math.Min(Math.Max(low, Math.Min(span - m.Say.Length, Rate * 5)), at)); var h = Moved; if (h != null) h(at); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); if (e.Button != MouseButtons.Left || m == null || m.Say == null || e.Y < Height / 2) return; var b = Box; int s = (int)((long)(e.X - 10) * span / (Width - 20)); grab = b.Contains(e.Location) ? s - m.At : 0; Capture = true; if (grab == 0) Go(s); Invalidate(); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (grab >= 0) Go((int)((long)(e.X - 10) * span / (Width - 20)) - grab); else Cursor = Box.Contains(e.Location) ? Cursors.SizeWE : Cursors.Default; }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (grab < 0) return; grab = -1; Invalidate(); var h = Dropped; if (h != null) h(); }
        protected override bool IsInputKey(Keys k) { return (k & Keys.KeyCode) == Keys.Left || (k & Keys.KeyCode) == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (m == null) return; int d = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : 0; if (d != 0) { Go(m.At + d * Rate * (e.Shift ? 100 : 10) / 1000); e.Handled = true; } }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); } protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }

    // ---------- Cele nastaveni jednoho upozorneni ----------
    class AlertDialog : Form
    {
        class Dots : Control { public Func<LedPlan> Plan; public Dots() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); } protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Theme.Back); var p = Plan(); for (int i = 0; i < 3; i++) LedPlan.Dot(e.Graphics, new Rectangle(2 + i * 26, 3, 20, 20), p.A[i], LedPlan.Names[i], Font); TextRenderer.DrawText(e.Graphics, p.Short, Font, new Rectangle(86, 0, Width - 86, Height), p.Empty ? Theme.Dim : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding); } }
        readonly Settings cfg; readonly AlertSet set; readonly string id; readonly WaveView wave = new WaveView(); readonly Label place = new Label(); readonly CheckBox cbOn = new CheckBox(), cbSay = new CheckBox(); readonly ComboBox tone = new ComboBox(); readonly TrackBar tv = new TrackBar(), vv = new TrackBar(); readonly Label tl = new Label(), vl = new Label(); readonly Dots dots = new Dots(); bool filling; readonly System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer { Interval = 30 }; readonly bool talks;
        public bool Enabled1 { get { return cbOn.Checked; } }
        public AlertDialog(Settings c, Alerts.Item x, AlertSet draft, bool on, List<string> tones, Action play, Func<IWin32Window, string, string, string, string> leds)
        {
            cfg = c; set = draft; id = x.Id; string say; if (!cfg.Say.TryGetValue(id, out say)) say = ""; talks = say != "";
            Text = "Upozornění: " + x.Name; Font = new Font("Segoe UI", 9f); ClientSize = new Size(700, 452); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            cbOn.Text = "Hlásit"; cbOn.Checked = on; cbOn.SetBounds(16, 12, 120, 24); Put("Alarm", 16, 50, 60); tone.DropDownStyle = ComboBoxStyle.DropDownList; tone.DropDownWidth = 330; tone.MaxDropDownItems = 20; tone.SetBounds(80, 46, 276, 24); foreach (var q in SoundPage.Choices(id, tones)) tone.Items.Add(q); string now = SoundPage.Shown(id, set.Tone); if (!tone.Items.Contains(now)) tone.Items.Add(now);
            cbSay.Text = talks ? "Hlas řekne „" + say + "“" : "Bez hlasu"; cbSay.Enabled = talks; cbSay.SetBounds(16, 82, 340, 24); Put("Hlasitost", 372, 50, 62); Put("Hlasitost", 372, 86, 62); Slider(tv, tl, 46); Slider(vv, vl, 82);
            Put("Kdy zazní hlas", 16, 118, 200, 1); wave.SetBounds(16, 140, 668, 168); wave.Empty = talks ? cfg.Voice ? "Hlas je tady vypnutý" : "Hlas je vypnutý pro celý program" : "Tohle upozornění nemluví"; wave.Head = delegate { return Sound.Where(id); }; Controls.Add(wave);
            place.SetBounds(16, 316, 520, 20); var back = new Button { Text = "Výchozí místo" }; back.SetBounds(564, 312, 120, 28); back.Click += delegate { set.At = -1; Redraw(true); };
            Put("Kontrolky", 16, 358, 70); dots.Plan = delegate { return cfg.Lamps(id); }; dots.SetBounds(90, 353, 240, 26); var bl = new Button { Text = "Nastavit kontrolky…" }; bl.SetBounds(340, 352, 150, 28); bl.Click += delegate { string s = leds(this, id, x.Name, set.Led); if (s != null) { set.Led = s; dots.Invalidate(); } };
            var pl = new Button { Text = "▶ Přehrát" }; pl.SetBounds(16, 408, 110, 28); pl.Click += delegate { play(); }; var st = new Button { Text = "Zastavit" }; st.SetBounds(134, 408, 90, 28); st.Click += delegate { Sound.Stop(); }; var df = new Button { Text = "Vrátit původní" }; df.SetBounds(232, 408, 120, 28); df.Click += delegate { set.Led = set.Tone = ""; set.Mute = false; set.ToneVol = set.VoiceVol = 100; set.At = -1; Show1(); };
            var ok = new Button { Text = "Uložit", DialogResult = DialogResult.OK }; ok.SetBounds(468, 408, 104, 28); var no = new Button { Text = "Zrušit", DialogResult = DialogResult.Cancel }; no.SetBounds(580, 408, 104, 28); AcceptButton = ok; CancelButton = no; Controls.AddRange(new Control[] { cbOn, tone, cbSay, place, back, dots, bl, pl, st, df, ok, no });
            Theme.Apply(this); Theme.Paint(ok, true); foreach (Control q in Controls) if (q.Tag != null) q.ForeColor = Theme.Accent; place.ForeColor = Theme.Dim; Show1();
            tone.SelectedIndexChanged += delegate { if (filling) return; set.Tone = SoundPage.Stored(id, (string)tone.SelectedItem); Redraw(true); play(); }; cbSay.CheckedChanged += delegate { if (filling) return; set.Mute = !cbSay.Checked; Redraw(true); };
            tv.ValueChanged += delegate { tl.Text = tv.Value + " %"; if (!filling) { set.ToneVol = tv.Value; Redraw(false); } }; vv.ValueChanged += delegate { vl.Text = vv.Value + " %"; if (!filling) { set.VoiceVol = vv.Value; Redraw(false); } }; tv.MouseUp += delegate { play(); }; vv.MouseUp += delegate { play(); };
            wave.Moved += delegate(int at) { set.At = Math.Max(0, (int)Math.Round((at - (id == "missile" ? 0 : Sound.Lead)) / 44.1)); Redraw(false); }; wave.Dropped += delegate { play(); }; tm.Tick += delegate { wave.Tick(); }; tm.Start(); FormClosed += delegate { tm.Dispose(); };
        }
        void Put(string t, int x, int y, int w, object tag = null) { var l = new Label { Text = t, Tag = tag }; l.SetBounds(x, y, w, 20); Controls.Add(l); }
        void Slider(TrackBar b, Label l, int y) { b.Minimum = 0; b.Maximum = 150; b.TickStyle = TickStyle.None; b.AutoSize = false; b.SmallChange = 5; b.LargeChange = 10; b.SetBounds(434, y, 200, 24); l.SetBounds(638, y + 4, 48, 20); Controls.Add(b); Controls.Add(l); }
        void Show1() { filling = true; tone.SelectedItem = SoundPage.Shown(id, set.Tone); cbSay.Checked = talks && !set.Mute; tv.Value = set.ToneVol; vv.Value = set.VoiceVol; tl.Text = tv.Value + " %"; vl.Text = vv.Value + " %"; vv.Enabled = talks; filling = false; Redraw(true); dots.Invalidate(); }
        void Redraw(bool rescale)
        {
            var m = Sound.Compose(id, set); wave.Set(m, rescale); place.Text = m == null || m.Say == null ? "" : "Hlas začne " + (m.At / 44100.0).ToString("0.00") + " s od začátku" + (set.At < 0 ? " (výchozí)" : "") + ". Posuneš ho myší, přesně šipkami vlevo a vpravo.";
        }
    }

    // ---------- Karta Zvuk ----------
    class SoundPage : System.Windows.Forms.Panel
    {
        const string Orig = "Původní", None = "Žádný";
        // co je v seznamu zvuku a prevod na ulozenou hodnotu a zpatky
        public static List<string> Choices(string id, List<string> tones) { var o = new List<string>(); if (Alerts.Toned(id)) o.Add(Orig); o.Add(None); foreach (var q in Alerts.All) if (q.Id != id && Alerts.Toned(q.Id)) o.Add(ToneBank.Label("@" + q.Id)); o.AddRange(tones); return o; }
        public static string Shown(string id, string tone) { return tone == "" ? Alerts.Toned(id) ? Orig : None : tone == "-" ? None : ToneBank.Label(tone); }
        public static string Stored(string id, string v) { return v == Orig ? "" : v != None ? ToneBank.Key(v) : Alerts.Toned(id) ? "-" : ""; }
        readonly Settings cfg; readonly Action save; readonly Action<string> test; readonly DataGridView grid = new DataGridView(); bool filling; readonly Label note = new Label();
        readonly CheckBox cbVoice = new CheckBox();
        readonly Action<string, LedPlan> preview;
        public SoundPage(Settings c, CheckBox master, Action saveCfg, Action voice, Action<string> tryIt, Action<string, LedPlan> showLeds, Action commands)
        {
            cfg = c; save = saveCfg; test = tryIt; preview = showLeds; int demo = 0;
            var top = new System.Windows.Forms.Panel { Dock = DockStyle.Top, Height = 158 };
            master.Text = "Zvuky zapnuté"; master.SetBounds(12, 8, 130, 24); cbVoice.Text = "Hlas zapnutý"; cbVoice.Checked = cfg.Voice; cbVoice.SetBounds(12, 40, 130, 24); cbVoice.CheckedChanged += delegate { cfg.Voice = Voice.On = cbVoice.Checked; save(); Hint(); }; top.Controls.Add(master); top.Controls.Add(cbVoice);
            Sound.Volume = cfg.Volume; Sound.ToneGain = cfg.ToneVol / 100.0; Sound.VoiceGain = cfg.VoiceVol / 100.0;
            Slide(top, "Celková hlasitost", 150, cfg.Volume, delegate(int v) { cfg.Volume = Sound.Volume = v; Hint(); }, "refused"); Slide(top, "Zvuky", 384, cfg.ToneVol, delegate(int v) { cfg.ToneVol = v; Sound.ToneGain = v / 100.0; }, "lock"); Slide(top, "Hlas", 618, cfg.VoiceVol, delegate(int v) { cfg.VoiceVol = v; Sound.VoiceGain = v / 100.0; }, "qready");
            Lab(top, "Hlasatel:", 150, 43, 60); var cb = Combo(top, 212, 40, 140); var names = VoicePack.Names(); foreach (var n in names) cb.Items.Add(n); cb.Items.Add("Hlas z Windows"); cb.SelectedIndex = names.IndexOf(cfg.VoiceName) >= 0 ? names.IndexOf(cfg.VoiceName) : names.Count; cb.SelectedIndexChanged += delegate { cfg.VoiceName = cb.SelectedIndex < names.Count ? names[cb.SelectedIndex] : ""; save(); voice(); };
            Check(top, "Sluchátka pilota", 366, 40, 124, "headset", voice); Check(top, "Reproduktor lodi", 494, 40, 124, "shipfx", voice); Check(top, "Zvuky kokpitu", 622, 40, 112, "cockpit", null); Btn(top, "Ukázka", 744, 38, 90, delegate { test(new[] { "qready", "toolow", "shields" }[demo++ % 3]); });
            Lab(top, "S běžným hlášením počkat na počítač lodi:", 12, 77, 244); var wt = Combo(top, 258, 74, 84); for (int i = 0; i <= 5; i++) wt.Items.Add(i == 0 ? "nečekat" : i + " s"); wt.SelectedIndex = Math.Min(5, cfg.VoiceWait); wt.SelectedIndexChanged += delegate { cfg.VoiceWait = Sound.Wait = wt.SelectedIndex; save(); };
            Lab(top, "Hru při hlášení ztlumit na:", 366, 77, 156); var dk = Combo(top, 524, 74, 90); int[] dv = { 100, 80, 60, 45, 30, 15 }; foreach (int d in dv) dk.Items.Add(d == 100 ? "netlumit" : d + " %"); dk.SelectedIndex = Math.Max(0, Array.IndexOf(dv, cfg.Duck)); dk.SelectedIndexChanged += delegate { cfg.Duck = Ducker.Percent = dv[dk.SelectedIndex]; save(); };
            Btn(top, "Hlasové povely…", 704, 72, 130, delegate { commands(); });
            Btn(top, "Přidat vlastní zvuk…", 12, 106, 150, delegate { AddOwn(); }); Btn(top, "Zapnout vše", 170, 106, 96, delegate { All(true); }); Btn(top, "Vypnout vše", 274, 106, 96, delegate { All(false); }); Btn(top, "Vrátit původní", 378, 106, 110, delegate { if (MessageBox.Show(this, "Vrátit u všech upozornění původní zvuky, hlas a kontrolky?", Program.Title, MessageBoxButtons.YesNo) != DialogResult.Yes) return; cfg.Alert.Clear(); foreach (var x in Alerts.All) if (cfg.Opt.ContainsKey(Features.Of(x.Id))) cfg.Opt[Features.Of(x.Id)] = true; save(); Fill(); }); Btn(top, "Zastavit zvuk", 496, 106, 104, delegate { Sound.Stop(); });
            note.AutoEllipsis = true; note.SetBounds(12, 138, 820, 18); top.Controls.Add(note);
            grid.Dock = DockStyle.Fill; grid.ScrollBars = ScrollBars.Vertical; grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.AllowUserToResizeRows = false; grid.RowHeadersVisible = false; grid.MultiSelect = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill; grid.EditMode = DataGridViewEditMode.EditOnEnter;
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Hlásit", FillWeight = 42, FlatStyle = FlatStyle.Flat }); grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Upozornění", FillWeight = 205, ReadOnly = true }); grid.Columns.Add(Drop("Zvuk", 200)); grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Hlas", FillWeight = 38, FlatStyle = FlatStyle.Flat }); grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Co řekne", FillWeight = 115, ReadOnly = true }); grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Kontrolky (klikni)", FillWeight = 174, ReadOnly = true }); grid.Columns.Add(new DataGridViewButtonColumn { HeaderText = "Zkouška", FillWeight = 56, FlatStyle = FlatStyle.Flat, DefaultCellStyle = new DataGridViewCellStyle { BackColor = Theme.Field, SelectionBackColor = Theme.Field, Alignment = DataGridViewContentAlignment.MiddleCenter } });
            foreach (DataGridViewColumn x in grid.Columns) x.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.DataError += delegate(object o, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
            grid.CurrentCellDirtyStateChanged += delegate { if (grid.IsCurrentCellDirty && !filling) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.CellValueChanged += delegate(object o, DataGridViewCellEventArgs e) { if (!filling && e.RowIndex >= 0) Changed(e.RowIndex, e.ColumnIndex); };
            grid.CellContentClick += delegate(object o, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0 && e.ColumnIndex == 6 && grid.Rows[e.RowIndex].Tag != null) test((string)grid.Rows[e.RowIndex].Tag); };
            grid.CellClick += delegate(object o, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0 && e.ColumnIndex == 5 && grid.Rows[e.RowIndex].Tag != null) EditLeds(grid.Rows[e.RowIndex]); };
            grid.CellMouseMove += delegate(object o, DataGridViewCellMouseEventArgs e) { grid.Cursor = e.RowIndex >= 0 && (e.ColumnIndex == 5 && grid.Rows[e.RowIndex].Tag != null || OnGear(grid, e.RowIndex, e.ColumnIndex, e.X)) ? Cursors.Hand : Cursors.Default; }; grid.CellPainting += DrawLeds; grid.CellPainting += DrawName;
            grid.CellMouseClick += delegate(object o, DataGridViewCellMouseEventArgs e) { if (e.Button == MouseButtons.Left && OnGear(grid, e.RowIndex, e.ColumnIndex, e.X)) Tune(grid.Rows[e.RowIndex]); };
            grid.CellMouseDoubleClick += delegate(object o, DataGridViewCellMouseEventArgs e) { if (e.Button == MouseButtons.Left && e.RowIndex >= 0 && e.ColumnIndex == 1 && grid.Rows[e.RowIndex].Tag != null && !OnGear(grid, e.RowIndex, e.ColumnIndex, e.X)) Tune(grid.Rows[e.RowIndex]); };
            Controls.Add(grid); Controls.Add(top);
        }
        static DataGridViewComboBoxColumn Drop(string t, int w) { return new DataGridViewComboBoxColumn { HeaderText = t, FillWeight = w, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing, FlatStyle = FlatStyle.Flat, MaxDropDownItems = 20 }; }
        static void Lab(Control p, string t, int x, int y, int w) { var l = new Label { Text = t }; l.SetBounds(x, y, w, 20); p.Controls.Add(l); }
        static ComboBox Combo(Control p, int x, int y, int w) { var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; c.SetBounds(x, y, w, 24); p.Controls.Add(c); return c; }
        static void Btn(Control p, string t, int x, int y, int w, Action a) { var b = new Button { Text = t }; b.SetBounds(x, y, w, 28); b.Click += delegate { a(); }; p.Controls.Add(b); }
        void Check(Control p, string t, int x, int y, int w, string opt, Action then) { var b = new CheckBox { Text = t, Checked = cfg.Opt[opt] }; b.SetBounds(x, y, w, 24); b.CheckedChanged += delegate { cfg.Opt[opt] = b.Checked; save(); if (then != null) then(); }; p.Controls.Add(b); }
        void Slide(Control p, string t, int x, int v, Action<int> set, string sample)
        {
            int lw = t.Length > 10 ? 104 : 42; Lab(p, t, x, 11, lw); var n = new Label { Text = v + " %" }; n.SetBounds(x + 194, 11, 38, 20); var b = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, AutoSize = false, SmallChange = 5, LargeChange = 10, Value = v }; b.SetBounds(x + lw, 8, 192 - lw, 24);
            b.ValueChanged += delegate { n.Text = b.Value + " %"; set(b.Value); }; b.MouseUp += delegate { save(); test(sample); }; b.KeyUp += delegate { save(); }; p.Controls.Add(n); p.Controls.Add(b);
        }
        public void Hint() { bool off = !cfg.Sound || cfg.Volume == 0; note.Text = !cfg.Sound ? "Zvuky jsou vypnuté. Zkoušku uslyšíš, ale při hře bude ticho." : cfg.Volume == 0 ? "Celková hlasitost je na nule." : !cfg.Voice ? "Hlas je vypnutý, uslyšíš jen zvuky." : "Klikni na zvuk a vyber jiný, hned se přehraje. Ozubené kolečko nebo dvojklik na název otevře celé nastavení. Do hry se nic neposílá."; note.ForeColor = off || !cfg.Voice ? Theme.Warn : Theme.Dim; }
        public void Fill()
        {
            filling = true; int keep = grid.FirstDisplayedScrollingRowIndex; if (grid.IsCurrentCellInEditMode) grid.EndEdit(); grid.Rows.Clear(); var tones = ToneBank.Names(); string group = "";
            foreach (var x in Alerts.All)
            {
                if (x.Group != group)
                {
                    group = x.Group; var h = new DataGridViewRow(); for (int i = 0; i < 7; i++) h.Cells.Add(new DataGridViewTextBoxCell { Value = i == 1 ? group : "" }); h.DefaultCellStyle.BackColor = h.DefaultCellStyle.SelectionBackColor = Theme.Card; h.DefaultCellStyle.ForeColor = h.DefaultCellStyle.SelectionForeColor = Theme.Accent; grid.Rows.Add(h); h.ReadOnly = true;
                }
                var a = cfg.Of(x.Id); string say; if (!cfg.Say.TryGetValue(x.Id, out say)) say = ""; int r = grid.Rows.Add(); var g = grid.Rows[r]; g.Tag = x.Id;
                var tc = (DataGridViewComboBoxCell)g.Cells[2]; tc.DropDownWidth = 330; foreach (var q in Choices(x.Id, tones)) tc.Items.Add(q); string tv = Shown(x.Id, a.Tone); if (!tc.Items.Contains(tv)) tc.Items.Add(tv);
                g.Cells[0].Value = cfg.On(x.Id); g.Cells[1].Value = x.Name; tc.Value = tv; g.Cells[3].Value = say != "" && !a.Mute; if (say == "") g.Cells[3].ReadOnly = true; g.Cells[4].Value = say; g.Cells[5].Value = cfg.Lamps(x.Id).Short; g.Cells[6].Value = "▶"; Paint1(g);
            }
            grid.CurrentCell = grid.Rows[1].Cells[1]; filling = false; if (keep > 0 && keep < grid.Rows.Count) try { grid.FirstDisplayedScrollingRowIndex = keep; } catch (InvalidOperationException) { } Hint();
        }
        void Paint1(DataGridViewRow g) { string id = (string)g.Tag; var a = cfg.Of(id); bool on = cfg.On(id); g.DefaultCellStyle.ForeColor = on ? Theme.Text : Theme.Dim; g.Cells[4].Style.ForeColor = Theme.Dim; g.Cells[2].Style.ForeColor = !on ? Theme.Dim : a.Tone != "" ? Theme.Accent : Theme.Text; }
        void EditLeds(DataGridViewRow g)
        {
            string id = (string)g.Tag, led = AskLeds(this, id, (string)g.Cells[1].Value, cfg.Of(id).Led); if (led == null) return; cfg.Edit(id).Led = led; save(); g.Cells[5].Value = cfg.Lamps(id).Short; grid.InvalidateRow(g.Index);
        }
        // null = zruseno nebo beze zmeny
        string AskLeds(IWin32Window owner, string id, string title, string was)
        {
            var def = Alerts.Default(id); using (var d = new LedDialog(id, title, cfg.Lamps(id), def, delegate(LedPlan p) { preview(id, p); }, delegate { test(id); }))
            {
                bool ok = d.ShowDialog(owner) == DialogResult.OK; preview("", null); if (!ok) return null; string s = d.Plan.ToString(); if (s == def.ToString()) s = ""; return s == was ? null : s;
            }
        }
        // vsechno pro jedno upozorneni: ozubene kolecko nebo dvojklik na nazev
        void Tune(DataGridViewRow g)
        {
            string id = (string)g.Tag; var x = Alerts.All.Find(q => q.Id == id); bool was = cfg.On(id); var draft = cfg.Of(id).Copy(); cfg.DraftId = id; cfg.Draft = draft; bool ok, on;
            using (var d = new AlertDialog(cfg, x, draft, was, ToneBank.Names(), delegate { test(id); }, AskLeds)) { ok = d.ShowDialog(this) == DialogResult.OK; on = d.Enabled1; } cfg.Draft = null; cfg.DraftId = ""; Sound.Stop(); if (!ok) return;
            lock (cfg.Alert) cfg.Alert[id] = draft; if (on != was) cfg.Turn(id, on); save(); Fill();
        }
        static bool OnGear(DataGridView g, int row, int col, int x) { return row >= 0 && col == 1 && g.Rows[row].Tag != null && x > g.Columns[1].Width - 26; }
        void DrawName(object o, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 1 || grid.Rows[e.RowIndex].Tag == null) return; string id = (string)grid.Rows[e.RowIndex].Tag; bool sel = (e.State & DataGridViewElementStates.Selected) != 0; e.PaintBackground(e.CellBounds, sel); var c = e.CellBounds;
            TextRenderer.DrawText(e.Graphics, Convert.ToString(e.Value), grid.Font, new Rectangle(c.X + 3, c.Y, c.Width - 30, c.Height - 1), cfg.On(id) ? Theme.Text : Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            var g = e.Graphics; var was = g.SmoothingMode; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; float x = c.Right - 14, y = c.Y + c.Height / 2f - 1; Color k = cfg.Of(id).Tuned ? Theme.Accent : Theme.Dim;
            using (var p = new Pen(k, 2f)) { g.DrawEllipse(p, x - 3.7f, y - 3.7f, 7.4f, 7.4f); for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; g.DrawLine(p, x + (float)(4.2 * Math.Cos(a)), y + (float)(4.2 * Math.Sin(a)), x + (float)(6.6 * Math.Cos(a)), y + (float)(6.6 * Math.Sin(a))); } } g.SmoothingMode = was; e.Handled = true;
        }
        // tri kontrolky v barvach, ktere pri upozorneni ukazou, a jak blikaji
        void DrawLeds(object o, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 5 || grid.Rows[e.RowIndex].Tag == null) return; string id = (string)grid.Rows[e.RowIndex].Tag; var p = cfg.Lamps(id); bool on = cfg.On(id); e.PaintBackground(e.CellBounds, (e.State & DataGridViewElementStates.Selected) != 0);
            var r = new Rectangle(e.CellBounds.X + 3, e.CellBounds.Y + 2, e.CellBounds.Width - 8, e.CellBounds.Height - 6); using (var b = new SolidBrush(Theme.Field)) e.Graphics.FillRectangle(b, r); using (var n = new Pen(Theme.Border)) e.Graphics.DrawRectangle(n, r);
            int s = Math.Min(14, r.Height - 4); using (var f = new Font("Segoe UI", 6.5f, FontStyle.Bold)) for (int i = 0; i < 3; i++) LedPlan.Dot(e.Graphics, new Rectangle(r.X + 6 + i * (s + 5), r.Y + (r.Height - s) / 2, s, s), on ? p.A[i] : "-", LedPlan.Names[i], f);
            int x = r.X + 12 + 3 * (s + 5); TextRenderer.DrawText(e.Graphics, p.Short, grid.Font, new Rectangle(x, r.Y, r.Right - x - 2, r.Height), !on || p.Empty ? Theme.Dim : cfg.Of(id).Led != "" ? Theme.Accent : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding); e.Handled = true;
        }
        void Changed(int row, int col)
        {
            var g = grid.Rows[row]; string id = g.Tag as string; if (id == null) return; string v = Convert.ToString(g.Cells[col].Value);
            if (col == 0) cfg.Turn(id, (bool)g.Cells[0].Value);
            else if (col == 2) cfg.Edit(id).Tone = Stored(id, v);
            else if (col == 3) cfg.Edit(id).Mute = !(bool)g.Cells[3].Value;
            else return;
            save(); Paint1(g); grid.InvalidateRow(row); if (col == 2) test(id);
        }
        void All(bool on) { foreach (var x in Alerts.All) cfg.Turn(x.Id, on); save(); Fill(); }
        void AddOwn()
        {
            using (var d = new OpenFileDialog { Filter = "Zvuk WAV|*.wav", Title = "Vyber zvuk", Multiselect = true })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return; string bad = "", ok = "";
                foreach (var f in d.FileNames) try { ok += (ok == "" ? "" : ", ") + ToneBank.Add(f); } catch (Exception ex) { bad += "\n" + Path.GetFileName(f) + ": " + ex.Message; }
                Fill(); if (ok != "") { note.Text = "Přidáno: " + ok + ". Najdeš ho v seznamu Zvuk u každého upozornění."; note.ForeColor = Theme.Good; } if (bad != "") MessageBox.Show(this, "Tyhle soubory nejdou použít:" + bad, Program.Title);
            }
        }
    }
}
