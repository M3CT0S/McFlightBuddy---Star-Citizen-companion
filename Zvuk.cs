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
                foreach (var d in Dirs) try { if (Directory.Exists(d)) foreach (var f in Directory.GetFiles(d, "*.wav")) { string n = Path.GetFileNameWithoutExtension(f); if (!o.Contains(n) && !own.Contains(n)) own.Add(n); } } catch (IOException) { } catch (UnauthorizedAccessException) { }
                own.Sort(StringComparer.CurrentCultureIgnoreCase); o.AddRange(own); return o;
            }
        }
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
    class AlertSet { public bool Off, Mute; public string Led = "", Pace = "", Tone = ""; public bool Plain { get { return !Off && !Mute && Led == "" && Pace == "" && Tone == ""; } } }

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
        // sviti celou dobu, dokud potiz trva
        public static bool Lasting(string id) { return id == "missile" || id == "shields" || id == "hull50" || id == "hull25"; }
        public static string DefPace(string id) { return id == "lock" || id == "gear" ? "zvuk" : "norm"; }
        public static readonly string[] Leds = { "nic", "Žádné", "n-or", "N oranžově", "n-cr", "N červeně", "l-or", "L oranžově", "l-cr", "L červeně", "v-or", "Všechny oranžově", "v-cr", "Všechny červeně", "v-ze", "Všechny zeleně", "str", "Oranžová/červená", "beh", "Červená běží" };
        public static readonly string[] Paces = { "zvuk", "Podle zvuku", "pomalu", "Pomalu", "norm", "Normálně", "rychle", "Rychle", "stale", "Svítí stále" };
        public static string NameIn(string[] l, string p) { int i = Array.IndexOf(l, p); return i < 0 ? l[1] : l[i + 1]; }
        // N = 1, L = 2, R = 4 zelena; << 3 cervena; obe = oranzova. under = co by svitilo jinak, beat = rytmus zvuku
        public static byte Light(string p, byte under, double ms, string pace, bool? beat)
        {
            int half = pace == "pomalu" ? 500 : pace == "rychle" ? 100 : 200; bool on = beat ?? (pace == "stale" || (long)(ms / half) % 2 == 0);
            if (p == "n-or" || p == "n-cr") return (byte)(under & ~9 | (!on ? 0 : p == "n-or" ? 9 : 8)); if (p == "l-or" || p == "l-cr") return (byte)(under & ~18 | (!on ? 0 : p == "l-or" ? 18 : 16));
            if (p == "str") return (byte)(on ? 63 : 56); if (p == "beh") { if (beat == false) return 0; long k = (long)(ms / half) % 3; return (byte)(k == 0 ? 16 : k == 1 ? 8 : 32); }
            return p == "v-or" ? (byte)(on ? 63 : 0) : p == "v-cr" ? (byte)(on ? 56 : 0) : p == "v-ze" ? (byte)(on ? 7 : 0) : under;
        }
    }

    // ---------- Karta Zvuk ----------
    class SoundPage : System.Windows.Forms.Panel
    {
        const string Orig = "Původní", None = "Žádný"; readonly Settings cfg; readonly Action save; readonly Action<string> test; readonly DataGridView grid = new DataGridView(); bool filling; readonly Label note = new Label();
        readonly CheckBox cbVoice = new CheckBox();
        public SoundPage(Settings c, CheckBox master, Action saveCfg, Action voice, Action<string> tryIt, Action commands)
        {
            cfg = c; save = saveCfg; test = tryIt; int demo = 0;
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
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Hlásit", FillWeight = 42, FlatStyle = FlatStyle.Flat }); grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Upozornění", FillWeight = 165, ReadOnly = true }); grid.Columns.Add(Drop("Zvuk", 210)); grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Hlas", FillWeight = 38, FlatStyle = FlatStyle.Flat }); grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Co řekne", FillWeight = 115, ReadOnly = true }); grid.Columns.Add(Drop("Kontrolky", 116)); grid.Columns.Add(Drop("Blikání", 88)); grid.Columns.Add(new DataGridViewButtonColumn { HeaderText = "Zkouška", FillWeight = 56, FlatStyle = FlatStyle.Flat, DefaultCellStyle = new DataGridViewCellStyle { BackColor = Theme.Field, SelectionBackColor = Theme.Field, Alignment = DataGridViewContentAlignment.MiddleCenter } });
            foreach (DataGridViewColumn x in grid.Columns) x.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.DataError += delegate(object o, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
            grid.CurrentCellDirtyStateChanged += delegate { if (grid.IsCurrentCellDirty && !filling) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.CellValueChanged += delegate(object o, DataGridViewCellEventArgs e) { if (!filling && e.RowIndex >= 0) Changed(e.RowIndex, e.ColumnIndex); };
            grid.CellContentClick += delegate(object o, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0 && e.ColumnIndex == 7 && grid.Rows[e.RowIndex].Tag != null) test((string)grid.Rows[e.RowIndex].Tag); };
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
        public void Hint() { bool off = !cfg.Sound || cfg.Volume == 0; note.Text = !cfg.Sound ? "Zvuky jsou vypnuté. Zkoušku uslyšíš, ale při hře bude ticho." : cfg.Volume == 0 ? "Celková hlasitost je na nule." : !cfg.Voice ? "Hlas je vypnutý, uslyšíš jen zvuky." : "Klikni na zvuk, kontrolky nebo blikání a vyber jiné, hned se přehrají. Zkouška nic neposílá do hry."; note.ForeColor = off || !cfg.Voice ? Theme.Warn : Theme.Dim; }
        public void Fill()
        {
            filling = true; int keep = grid.FirstDisplayedScrollingRowIndex; if (grid.IsCurrentCellInEditMode) grid.EndEdit(); grid.Rows.Clear(); var tones = ToneBank.Names(); string group = "";
            foreach (var x in Alerts.All)
            {
                if (x.Group != group)
                {
                    group = x.Group; var h = new DataGridViewRow(); for (int i = 0; i < 8; i++) h.Cells.Add(new DataGridViewTextBoxCell { Value = i == 1 ? group : "" }); h.DefaultCellStyle.BackColor = h.DefaultCellStyle.SelectionBackColor = Theme.Card; h.DefaultCellStyle.ForeColor = h.DefaultCellStyle.SelectionForeColor = Theme.Accent; grid.Rows.Add(h); h.ReadOnly = true;
                }
                var a = cfg.Of(x.Id); string say; if (!cfg.Say.TryGetValue(x.Id, out say)) say = ""; int r = grid.Rows.Add(); var g = grid.Rows[r]; g.Tag = x.Id;
                var tc = (DataGridViewComboBoxCell)g.Cells[2]; if (Alerts.Toned(x.Id)) tc.Items.Add(Orig); tc.Items.Add(None); foreach (var n in tones) tc.Items.Add(n); string tv = a.Tone == "" ? Alerts.Toned(x.Id) ? Orig : None : a.Tone == "-" ? None : a.Tone; if (!tc.Items.Contains(tv)) tc.Items.Add(tv);
                var lc = (DataGridViewComboBoxCell)g.Cells[5]; for (int i = 1; i < Alerts.Leds.Length; i += 2) lc.Items.Add(Alerts.Leds[i]); var pc = (DataGridViewComboBoxCell)g.Cells[6]; for (int i = 1; i < Alerts.Paces.Length; i += 2) pc.Items.Add(Alerts.Paces[i]);
                g.Cells[0].Value = cfg.On(x.Id); g.Cells[1].Value = x.Name; tc.Value = tv; g.Cells[3].Value = say != "" && !a.Mute; if (say == "") g.Cells[3].ReadOnly = true; g.Cells[4].Value = say; lc.Value = Alerts.NameIn(Alerts.Leds, cfg.LedOf(x.Id)); pc.Value = Alerts.NameIn(Alerts.Paces, a.Pace == "" ? Alerts.DefPace(x.Id) : a.Pace); g.Cells[7].Value = "▶"; Paint1(g);
            }
            grid.CurrentCell = grid.Rows[1].Cells[1]; filling = false; if (keep > 0 && keep < grid.Rows.Count) try { grid.FirstDisplayedScrollingRowIndex = keep; } catch (InvalidOperationException) { } Hint();
        }
        void Paint1(DataGridViewRow g) { string id = (string)g.Tag; var a = cfg.Of(id); bool on = cfg.On(id); g.DefaultCellStyle.ForeColor = on ? Theme.Text : Theme.Dim; g.Cells[4].Style.ForeColor = Theme.Dim; g.Cells[2].Style.ForeColor = !on ? Theme.Dim : a.Tone != "" ? Theme.Accent : Theme.Text; g.Cells[5].Style.ForeColor = !on ? Theme.Dim : a.Led != "" ? Theme.Accent : Theme.Text; g.Cells[6].Style.ForeColor = !on || cfg.LedOf(id) == "nic" ? Theme.Dim : a.Pace != "" ? Theme.Accent : Theme.Text; }
        void Changed(int row, int col)
        {
            var g = grid.Rows[row]; string id = g.Tag as string; if (id == null) return; string v = Convert.ToString(g.Cells[col].Value);
            if (col == 0) cfg.Turn(id, (bool)g.Cells[0].Value);
            else if (col == 2) cfg.Edit(id).Tone = v == Orig ? "" : v != None ? v : Alerts.Toned(id) ? "-" : "";
            else if (col == 3) cfg.Edit(id).Mute = !(bool)g.Cells[3].Value;
            else if (col == 5) { int i = Array.IndexOf(Alerts.Leds, v); string p = i > 0 ? Alerts.Leds[i - 1] : "nic"; cfg.Edit(id).Led = p == Alerts.DefLed(id) ? "" : p; }
            else if (col == 6) { int i = Array.IndexOf(Alerts.Paces, v); string p = i > 0 ? Alerts.Paces[i - 1] : "norm"; cfg.Edit(id).Pace = p == Alerts.DefPace(id) ? "" : p; }
            else return;
            save(); Paint1(g); grid.InvalidateRow(row); if (col == 2 || col >= 5) test(id);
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
