using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Mektos
{
    class RadioSettings
    {
        public string Name = "Pilot", Mic = "", Out = "", Public = ""; public int Gain = 100, Clean = 2, Beep = 1, BeepVol = 40, Voice = 1; public int[] Own = VoiceFx.Values(1, null); public bool Fx = true, Echo; public byte[] Secret; public string Invite = "", Cert = ""; public readonly string[] F = new string[Radio.Freqs.Length];
        static string PathName { get { return Path.Combine(Program.DataDir, "radio.ini"); } }
        static string Hide(string s) { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser)); }
        static string Show(string s) { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser)); }
        public static RadioSettings Load()
        {
            var o = new RadioSettings();
            try
            {
                if (File.Exists(PathName)) foreach (var line in File.ReadAllLines(PathName))
                {
                    int e = line.IndexOf('='); if (e < 1) continue; string k = line.Substring(0, e), v = line.Substring(e + 1); int n;
                    try
                    {
                        if (k == "name") o.Name = v; else if (k == "mic") o.Mic = v; else if (k == "out") o.Out = v; else if (k == "public") o.Public = v; else if (k == "gain" && int.TryParse(v, out n)) o.Gain = Math.Max(0, Math.Min(200, n)); else if (k == "clean" && int.TryParse(v, out n)) o.Clean = Math.Max(0, Math.Min(2, n)); else if (k == "beep" && int.TryParse(v, out n)) o.Beep = Math.Max(0, Math.Min(3, n)); else if (k == "beepvol" && int.TryParse(v, out n)) o.BeepVol = Math.Max(0, Math.Min(100, n)); else if (k == "voice" && int.TryParse(v, out n)) o.Voice = Math.Max(0, Math.Min(VoiceFx.Presets.Length - 1, n)); else if (k == "own") { var a = v.Split(','); for (int i = 0; i < o.Own.Length && i < a.Length; i++) if (int.TryParse(a[i], out n)) o.Own[i] = VoiceFx.IsDb(i) ? Math.Max(-12, Math.Min(12, n)) : Math.Max(0, Math.Min(100, n)); } else if (k == "fx") o.Fx = v == "1"; else if (k == "echo") o.Echo = v == "1";
                        else if (k == "server") o.Secret = Radio.Decode(Show(v)); else if (k == "invite") o.Invite = Show(v); else if (k == "cert") o.Cert = Show(v); else if (k.Length == 2 && k[0] == 'f' && k[1] - '0' < o.F.Length && k[1] >= '0') o.F[k[1] - '0'] = v;
                    }
                    catch (CryptographicException) { } catch (FormatException) { }
                }
            }
            catch (IOException ex) { Program.Trace("radio nastaveni: " + ex.Message); }
            if (o.Secret == null) o.Secret = Radio.NewSecret(); return o;
        }
        public void Save()
        {
            try
            {
                var s = new StringBuilder(); s.AppendLine("name=" + Name).AppendLine("mic=" + Mic).AppendLine("out=" + Out).AppendLine("public=" + Public).AppendLine("gain=" + Gain).AppendLine("clean=" + Clean).AppendLine("beep=" + Beep).AppendLine("beepvol=" + BeepVol).AppendLine("voice=" + Voice).AppendLine("own=" + string.Join(",", Array.ConvertAll(Own, delegate(int q) { return q.ToString(); }))).AppendLine("fx=" + (Fx ? 1 : 0)).AppendLine("echo=" + (Echo ? 1 : 0)).AppendLine("server=" + Hide(Radio.Code(Secret))); if (Invite != "") s.AppendLine("invite=" + Hide(Invite)); if (Cert != "") s.AppendLine("cert=" + Hide(Cert));
                for (int i = 0; i < F.Length; i++) if (F[i] != null) s.AppendLine("f" + i + "=" + F[i]); Directory.CreateDirectory(Program.DataDir); File.WriteAllText(PathName, s.ToString());
            }
            catch (IOException ex) { Program.Trace("radio nastaveni: " + ex.Message); }
        }
    }

    // ---------- Knihovna opus.dll: neni v programu, stahne se az po kliknuti a nacte se jen s presnym otiskem ----------
    static class OpusLib
    {
        public const string Hash = "c84da836e8d92421ac305842cfe5a724898ed09d340d46b129e210bdc9448131"; public const string Name = "opus.dll"; // libopus 1.3.1 x64
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryW(string file);
        static bool loaded; public static string Error = "";
        public static string Home { get { return Path.Combine(Program.DataDir, Name); } }
        static string Print(Stream s) { using (var sha = new SHA256Managed()) return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").ToLowerInvariant(); }
        // soubor zustane pri kontrole i nacteni otevreny, aby ho mezitim nikdo nevymenil
        static bool Try(string file)
        {
            if (!File.Exists(file)) return false;
            try
            {
                using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (Print(f) != Hash) { Program.Trace("opus: soubor nesouhlasi s otiskem, nenacte se"); return false; }
                    if (LoadLibraryW(file) != IntPtr.Zero) return true; Program.Trace("opus: nejde nacist, chyba " + Marshal.GetLastWin32Error()); return false;
                }
            }
            catch (IOException ex) { Program.Trace("opus: " + ex.Message); } catch (UnauthorizedAccessException ex) { Program.Trace("opus: " + ex.Message); } return false;
        }
        public static bool Ready() { if (!loaded && Environment.Is64BitProcess) loaded = Try(Home) || Try(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Name)); return loaded; }
        public static void Download(string target)
        {
            var b = Updater.Get("main/" + Name); if (Print(new MemoryStream(b)) != Hash) throw new InvalidDataException("stažený soubor nesouhlasí s otiskem, zkus to později.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)); string part = target + ".part"; File.WriteAllBytes(part, b); if (File.Exists(target)) File.Delete(target); File.Move(part, target);
        }
    }

    // ---------- Karta Radio. Postavi se az pri prvnim otevreni, do te doby radio nic nedela ----------
    class RadioPage : System.Windows.Forms.Panel
    {
        class Lamp : Control { public Color C = Theme.Field; public Lamp() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); } protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Theme.Card); e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; using (var b = new SolidBrush(C)) e.Graphics.FillEllipse(b, 1, 1, Width - 3, Height - 3); } }
        class Meter : Control { public int V; public Meter() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); } protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Theme.Field); using (var b = new SolidBrush(V > 85 ? Theme.Bad : V > 60 ? Theme.Warn : Theme.Good)) e.Graphics.FillRectangle(b, 0, 0, Width * Math.Min(100, V) / 100, Height); } }
        class Row { public Lamp L; public Label Who; public Button Key; }
        RadioSettings cfg; RadioEngine eng; RadioServer server; WaveIo mic, spk; readonly Row[] rows = new Row[Radio.Freqs.Length]; readonly System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer { Interval = 60 };
        readonly TextBox tbInv = new TextBox(), tbName = new TextBox(), tbPub = new TextBox(); readonly Button btGo = new Button(), btSrv = new Button(), btMe = new Button(), btCopy = new Button(), btNew = new Button(), btMake = new Button(); readonly Label lbStat = new Label(), lbNet = new Label(), lbUsers = new Label(), lbSrv = new Label(), lbSnd = new Label(); readonly Meter meter = new Meter(); readonly CheckBox cbEcho = new CheckBox();
        const int W = 720; readonly System.Windows.Forms.Panel body = new System.Windows.Forms.Panel { Dock = DockStyle.Fill, AutoScroll = true, Visible = false }, need = new System.Windows.Forms.Panel { Dock = DockStyle.Fill, Visible = false }; readonly Label lbNeed = new Label(); readonly Button btNeed = new Button(); readonly Func<string> talkKey; bool mute, wasUp;
        // talkKey = tlacitko pro hlasove povely, na radiu by delalo dve veci najednou
        public RadioPage(Func<string> talk)
        {
            talkKey = talk; var p = new System.Windows.Forms.Panel { BackColor = Theme.Card }; p.SetBounds(10, 10, W - 20, 132); p.Paint += delegate(object o, PaintEventArgs e) { Theme.Corners(e.Graphics, p.ClientRectangle); };
            var h = new Label { Text = "Rádio potřebuje knihovnu pro hlas", ForeColor = Theme.Accent, Font = new Font("Segoe UI", 9f, FontStyle.Bold) }; h.SetBounds(12, 6, 400, 18); lbNeed.SetBounds(12, 32, W - 44, 52); btNeed.SetBounds(12, 92, 190, 28); btNeed.Click += delegate { Fetch(); };
            p.Controls.AddRange(new Control[] { h, lbNeed, btNeed }); need.Controls.Add(p); Controls.Add(body); Controls.Add(need);
        }
        public void Open()
        {
            if (eng != null) return; bool ok = OpusLib.Ready(); body.Visible = ok; need.Visible = !ok;
            if (ok) { Build(); return; }
            Theme.Paint(btNeed, true); btNeed.Text = "Stáhnout opus.dll (0,4 MB)"; btNeed.Visible = Environment.Is64BitProcess; lbNeed.Text = Environment.Is64BitProcess ? "Hlas zmenšuje pro přenos knihovna Opus. Není součástí programu, stáhne se jednou z GitHubu MEKTOSu a program ověří, že je to přesně ona. Bez kliknutí se nic nestáhne." : "Rádio funguje jen v 64bitových Windows.";
        }
        void Fetch()
        {
            btNeed.Enabled = false; btNeed.Text = "Stahuji…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = null; try { OpusLib.Download(OpusLib.Home); } catch (Exception ex) { err = ex.Message; Program.Trace("opus: " + ex.Message); }
                try { BeginInvoke((MethodInvoker)delegate { btNeed.Enabled = true; Open(); if (eng == null) lbNeed.Text = "Nepovedlo se to: " + (err ?? "knihovna nejde načíst, podrobnosti jsou v prubeh.txt."); }); } catch (InvalidOperationException) { } /* okno se mezitim zavrelo */
            });
        }
        // kdo mluvi, pro overlay a druhou obrazovku: frekvence, jmena, stav
        public List<string[]> Live()
        {
            var o = new List<string[]>(); if (eng == null) return o; if (wasUp && eng.Link.Running && !eng.Link.Up) o.Add(new[] { "Rádio", "spojení vypadlo", "bad" });
            for (int i = 0; i < rows.Length; i++) { bool tx = eng.Sending(i); string who = Who(i); if (tx || who != "") o.Add(new[] { Radio.Freqs[i], tx ? "vysíláš" + (who == "" ? "" : ", " + who) : who, tx ? "tx" : "rx" }); } return o;
        }
        string Who(int f) { string who = ""; foreach (byte id in eng.Mixer.Talking(f)) { string n = "?"; foreach (var u in eng.Link.Users) if (u.Id == id) n = u.Name; who += (who == "" ? "" : ", ") + n; } return who; }
        void Build()
        {
            cfg = RadioSettings.Load(); eng = new RadioEngine(); body.SuspendLayout();
            int y = 10; System.Windows.Forms.Panel p;
            // spojeni
            p = Box("1. Připojení", ref y, 100); Lab(p, "Pozvánka:", 12, 31, 64); tbInv.Text = cfg.Invite; tbInv.UseSystemPasswordChar = true; tbInv.SetBounds(78, 28, 330, 24); Lab(p, "Jméno:", 418, 31, 46); tbName.Text = cfg.Name; tbName.MaxLength = 24; tbName.SetBounds(466, 28, 110, 24); btGo.Text = "Připojit"; btGo.SetBounds(586, 26, 98, 28); lbStat.SetBounds(12, 62, 330, 34); lbUsers.SetBounds(348, 62, 232, 34); btMake.Text = "Založit kanály"; btMake.SetBounds(586, 62, 98, 28); btMake.Visible = false; btMake.Click += delegate { eng.Mum.Make(); }; p.Controls.AddRange(new Control[] { tbInv, tbName, btGo, lbStat, lbUsers, btMake });
            btGo.Click += delegate { if (eng.Link.Running) { HangUp(); return; } string h, pw, cert; int port; byte[] k; if (Mumble.Parse(tbInv.Text, out h, out port, out pw, out cert)) { ToMumble(h, port, pw, cert); return; } if (!Radio.Parse(tbInv.Text, out h, out port, out k)) { MessageBox.Show(this, "Tohle není celá pozvánka. Začíná mumble:// nebo mektos-radio://.", Program.Title); return; } cfg.Invite = tbInv.Text.Trim(); cbEcho.Checked = false; Connect(h, port, k); };
            // frekvence
            p = Box("2. Frekvence", ref y, 34 + rows.Length * 40); for (int i = 0; i < rows.Length; i++) Freq(p, i, 28 + i * 40);
            // zvuk
            p = Box("3. Zvuk", ref y, 176); Lab(p, "Mikrofon:", 12, 31, 64); Devices(p, 78, 28, true, cfg.Mic, delegate(string s) { cfg.Mic = s; if (mic != null) Audio(true, false); }); Lab(p, "Sluchátka:", 364, 31, 66); Devices(p, 432, 28, false, cfg.Out, delegate(string s) { cfg.Out = s; if (spk != null) Audio(false, true); });
            Lab(p, "Citlivost:", 12, 67, 64); var g = new TrackBar { Minimum = 0, Maximum = 200, TickStyle = TickStyle.None, AutoSize = false, Value = cfg.Gain }; g.SetBounds(74, 64, 190, 26); g.ValueChanged += delegate { cfg.Gain = eng.Gain = g.Value; }; eng.Gain = cfg.Gain; meter.SetBounds(270, 71, 82, 10); p.Controls.Add(g); p.Controls.Add(meter);
            var fx = new CheckBox { Text = "Zvuk rádia", Checked = cfg.Fx }; fx.SetBounds(368, 65, 100, 24); fx.CheckedChanged += delegate { cfg.Fx = eng.Mixer.Fx = fx.Checked; }; eng.Mixer.Fx = cfg.Fx; cbEcho.Text = "Zkouška: slyšet sám sebe"; cbEcho.Checked = eng.Echo = cfg.Echo; cbEcho.SetBounds(476, 65, 210, 24); cbEcho.CheckedChanged += delegate { cfg.Echo = eng.Echo = cbEcho.Checked; }; p.Controls.Add(fx); p.Controls.Add(cbEcho);
            Lab(p, "Ruchy:", 12, 103, 64); var cl = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; cl.SetBounds(78, 100, 252, 24); cl.Items.AddRange(new object[] { "Nepotlačovat", "Potlačit jemně", "Potlačit silně, v pauzách ticho" }); cl.SelectedIndex = eng.Clean = cfg.Clean; cl.SelectedIndexChanged += delegate { cfg.Clean = eng.Clean = cl.SelectedIndex; cfg.Save(); }; p.Controls.Add(cl);
            Lab(p, "Pípnutí:", 364, 103, 66); var bp = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; bp.SetBounds(432, 100, 120, 24); bp.Items.AddRange(new object[] { "Žádné", "Jemné", "Vysílačka", "NASA" }); bp.SelectedIndex = eng.Mixer.Beep = cfg.Beep; eng.Mixer.BeepVol = cfg.BeepVol; var bv = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, AutoSize = false, Value = cfg.BeepVol }; bv.SetBounds(558, 100, 128, 26);
            // ukazka: zacatek a konec relace; kdyz radio neni pripojene, sluchatka se potom zase zavrou
            var ht = new System.Windows.Forms.Timer { Interval = 500 }; int hs = 0; ht.Tick += delegate { if (++hs == 1) { eng.Mixer.LocalClick(false, 0); return; } ht.Stop(); if (!eng.Link.Running) Quiet(); };
            Action hear = delegate { if (spk == null) Audio(false, true); eng.Mixer.LocalClick(true, 0); hs = 0; ht.Stop(); ht.Start(); };
            bp.SelectedIndexChanged += delegate { cfg.Beep = eng.Mixer.Beep = bp.SelectedIndex; cfg.Save(); hear(); }; bv.ValueChanged += delegate { cfg.BeepVol = eng.Mixer.BeepVol = bv.Value; }; bv.MouseUp += delegate { cfg.Save(); hear(); }; p.Controls.Add(bp); p.Controls.Add(bv);
            lbNet.SetBounds(12, 132, 672, 20); lbSnd.SetBounds(12, 152, 672, 20); p.Controls.Add(lbNet); p.Controls.Add(lbSnd);
            // uprava hlasu; pohyb kterymkoliv posuvnikem prepne na Vlastni
            p = Box("4. Můj hlas", ref y, 156); Lab(p, "Předvolba:", 12, 31, 84); var vp = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; vp.SetBounds(100, 28, 230, 24); vp.Items.AddRange(VoiceFx.Presets); p.Controls.Add(vp); var bars = new TrackBar[VoiceFx.Names.Length]; var nums = new Label[bars.Length]; bool filling = false;
            Action voice = delegate
            {
                filling = true; var v = VoiceFx.Values(cfg.Voice, cfg.Own); for (int i = 0; i < bars.Length; i++) { bars[i].Value = v[i]; bars[i].Enabled = cfg.Voice != 0; nums[i].Text = cfg.Voice == 0 ? "" : VoiceFx.IsDb(i) ? v[i].ToString("+0;-0;0") + " dB" : v[i] + " %"; } vp.SelectedIndex = cfg.Voice; eng.Fx.Set(cfg.Voice == 0 ? null : v); filling = false;
            };
            for (int i = 0; i < bars.Length; i++)
            {
                int k = i, cell = i + 1, x = cell % 2 * 352, row = 28 + cell / 2 * 30; var t = new TrackBar { Minimum = VoiceFx.IsDb(i) ? -12 : 0, Maximum = VoiceFx.IsDb(i) ? 12 : 100, TickStyle = TickStyle.None, AutoSize = false }; Lab(p, VoiceFx.Names[i] + ":", x + 12, row + 3, 84); t.SetBounds(x + 96, row, 180, 26); nums[i] = new Label(); nums[i].SetBounds(x + 280, row + 3, 58, 20); bars[i] = t; p.Controls.Add(t); p.Controls.Add(nums[i]);
                t.ValueChanged += delegate { if (filling) return; if (cfg.Voice != VoiceFx.Presets.Length - 1) { cfg.Own = VoiceFx.Values(cfg.Voice, cfg.Own); cfg.Voice = VoiceFx.Presets.Length - 1; } cfg.Own[k] = t.Value; voice(); }; t.MouseUp += delegate { cfg.Save(); };
            }
            vp.SelectedIndexChanged += delegate { if (filling) return; cfg.Voice = vp.SelectedIndex; voice(); cfg.Save(); }; voice();
            // server je jen na zkousku, proto az dole
            p = Box("5. Server u tebe (jen pro zkoušku)", ref y, 104); btSrv.Text = "Zapnout server"; btSrv.SetBounds(12, 28, 130, 28); btMe.Text = "Připojit se k němu"; btMe.SetBounds(150, 28, 140, 28); btMe.Enabled = false; lbSrv.SetBounds(302, 33, 380, 20);
            Lab(p, "Adresa z playit.gg:", 12, 69, 116); tbPub.Text = cfg.Public; tbPub.SetBounds(130, 66, 220, 24); btCopy.Text = "Zkopírovat pozvánku"; btCopy.SetBounds(360, 64, 150, 28); btNew.Text = "Nový kód"; btNew.SetBounds(518, 64, 90, 28); p.Controls.AddRange(new Control[] { btSrv, btMe, lbSrv, tbPub, btCopy, btNew });
            btSrv.Click += delegate { Server(); }; btMe.Click += delegate { alone = true; cbEcho.Checked = true; Connect("127.0.0.1", Radio.Port, cfg.Secret); }; btCopy.Click += delegate { Copy(); };
            btNew.Click += delegate { if (MessageBox.Show(this, "Staré pozvánky přestanou platit. Vytvořit nový kód?", Program.Title, MessageBoxButtons.YesNo) != DialogResult.Yes) return; cfg.Secret = Radio.NewSecret(); cfg.Save(); if (server != null) { HangUp(); Server(); Server(); } };
            Theme.Walk(body); Theme.Bars(body, "DarkMode_Explorer"); Theme.Paint(btGo, true); foreach (var r in rows) r.Who.ForeColor = Theme.Dim; lbSrv.ForeColor = lbUsers.ForeColor = Theme.Dim; body.ResumeLayout(true); Look(); tm.Tick += delegate { Look(); }; tm.Start();
        }
        // jen pro zkousku pri sestaveni: skutecny server i spojeni, misto mikrofonu a sluchatek ton v pameti
        public void Probe(bool on)
        {
            mute = true; if (!on) { eng.Set[1].Hold = false; return; } Server(); btMe.PerformClick(); eng.Set[1].Hold = true;
            new Thread(delegate() { var m = new short[Radio.Frame]; var o = new short[Radio.Frame * 2]; int at = 0; while (eng.Link.Running) { for (int i = 0; i < m.Length; i++) m[i] = (short)(9000 * Math.Sin(at++ * 0.06)); eng.Mic(m); eng.Mixer.Pull(o); Thread.Sleep(19); } }) { IsBackground = true }.Start();
        }
        public string State { get { return eng == null ? "nepostavene" : eng.Link.Status + ", " + string.Join(" ", Live().ConvertAll(delegate(string[] x) { return string.Join("/", x); }).ToArray()); } }
        static List<string> Names(bool rec) { try { return rec ? Mic.Names() : WaveIo.Outputs(); } catch (DllNotFoundException) { return new List<string>(); } catch (EntryPointNotFoundException) { return new List<string>(); } }
        System.Windows.Forms.Panel Box(string t, ref int y, int h)
        {
            var p = new System.Windows.Forms.Panel { BackColor = Theme.Card }; p.SetBounds(10, y, W - 20, h); p.Paint += delegate(object o, PaintEventArgs e) { Theme.Corners(e.Graphics, p.ClientRectangle); }; var l = new Label { Text = t, ForeColor = Theme.Accent, Font = new Font("Segoe UI", 9f, FontStyle.Bold) }; l.SetBounds(12, 6, 400, 18); p.Controls.Add(l); body.Controls.Add(p); y += h + 10; return p;
        }
        static void Lab(Control p, string t, int x, int y, int w) { var l = new Label { Text = t }; l.SetBounds(x, y, w, 20); p.Controls.Add(l); }
        void Devices(Control p, int x, int y, bool rec, string now, Action<string> set)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = 320 }; c.SetBounds(x, y, 252, 24); bool fill = false;
            // vybrane, ale prave odpojene zarizeni v seznamu zustane
            Action load = delegate { fill = true; c.Items.Clear(); c.Items.Add("Výchozí ve Windows"); foreach (var n in Names(rec)) c.Items.Add(n); if (now != "" && c.Items.IndexOf(now) < 0) c.Items.Add(now); c.SelectedIndex = now == "" ? 0 : c.Items.IndexOf(now); fill = false; };
            load(); c.DropDown += delegate { load(); }; c.SelectedIndexChanged += delegate { if (fill) return; now = c.SelectedIndex == 0 ? "" : (string)c.SelectedItem; set(now); cfg.Save(); }; p.Controls.Add(c);
        }
        void Freq(Control p, int i, int y)
        {
            var s = eng.Set[i]; var q = (cfg.F[i] ?? "").Split(new[] { ';' }, 4); int n; if (q.Length == 4) { s.Listen = q[0] == "1"; if (int.TryParse(q[1], out n)) s.Volume = Math.Max(0, Math.Min(150, n)); if (int.TryParse(q[2], out n)) s.Ear = Math.Max(0, Math.Min(2, n)); s.Bind = q[3]; }
            Action keep = delegate { cfg.F[i] = (s.Listen ? 1 : 0) + ";" + s.Volume + ";" + s.Ear + ";" + s.Bind; };
            var r = rows[i] = new Row { L = new Lamp(), Who = new Label(), Key = new Button() }; r.L.SetBounds(12, y + 6, 16, 16); var on = new CheckBox { Text = Radio.Freqs[i], Checked = s.Listen }; on.SetBounds(36, y + 2, 74, 24); on.CheckedChanged += delegate { s.Listen = on.Checked; eng.Link.Listen(eng.Mask); keep(); };
            var v = new TrackBar { Minimum = 0, Maximum = 150, TickStyle = TickStyle.None, AutoSize = false, Value = s.Volume }; v.SetBounds(108, y + 2, 116, 26); v.ValueChanged += delegate { s.Volume = v.Value; keep(); }; var ear = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; ear.SetBounds(228, y + 2, 78, 24); ear.Items.AddRange(new object[] { "Obě uši", "Levé", "Pravé" }); ear.SelectedIndex = s.Ear; ear.SelectedIndexChanged += delegate { s.Ear = ear.SelectedIndex; keep(); };
            r.Key.Text = Bound(s.Bind); r.Key.SetBounds(314, y, 172, 28); r.Key.Click += delegate { using (var d = new TalkDialog()) { d.Text = "Tlačítko pro " + Radio.Freqs[i]; if (d.ShowDialog(this) != DialogResult.OK) return; if (d.Result == talkKey()) { MessageBox.Show(this, "Tohle tlačítko už máš na hlasové povely. Vyber jiné, ať nedělá dvě věci najednou.", Program.Title); return; } s.Bind = d.Result; r.Key.Text = Bound(s.Bind); keep(); cfg.Save(); } };
            var hold = new Button { Text = "Mluvit" }; hold.SetBounds(494, y, 66, 28); hold.MouseDown += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) s.Hold = true; }; hold.MouseUp += delegate { s.Hold = false; }; hold.MouseCaptureChanged += delegate { s.Hold = false; }; hold.LostFocus += delegate { s.Hold = false; };
            r.Who.AutoEllipsis = true; r.Who.SetBounds(568, y + 6, 118, 20); p.Controls.AddRange(new Control[] { r.L, on, v, ear, r.Key, hold, r.Who });
        }
        static string Bound(string b) { if (b == "") return "Vybrat tlačítko…"; try { return Talk.Show(b); } catch (DllNotFoundException) { return b; } }
        void Server()
        {
            if (server != null) { if (alone) HangUp(); server.Stop(); server = null; btSrv.Text = "Zapnout server"; btMe.Enabled = false; return; }
            var s = new RadioServer(); if (!s.Start(IPAddress.Loopback, Radio.Port, cfg.Secret)) { MessageBox.Show(this, s.Error, Program.Title); return; } server = s; cfg.Save(); btSrv.Text = "Vypnout server"; btMe.Enabled = true;
        }
        void Copy()
        {
            string a = tbPub.Text.Trim(); string h; int port; byte[] k; if (a.StartsWith("udp://")) a = a.Substring(6); if (!Radio.Parse(a + "/" + Radio.Code(cfg.Secret), out h, out port, out k)) { MessageBox.Show(this, "Nejdřív vlož adresu z playit.gg i s číslem za dvojtečkou, třeba neco.playit.gg:12345.", Program.Title); return; }
            cfg.Public = a; cfg.Save(); try { Clipboard.SetText(Radio.Invite(h, port, cfg.Secret)); lbSrv.Text = "Pozvánka je ve schránce. Pošli ji jen tomu, s kým mluvíš."; copied = DateTime.UtcNow; } catch (System.Runtime.InteropServices.ExternalException) { MessageBox.Show(this, "Schránku teď používá jiný program, zkus to znovu.", Program.Title); }
        }
        DateTime copied = DateTime.MinValue; bool alone; // zkouska sam se sebou skonci, jakmile se pripoji nekdo dalsi
        // mikrofon i sluchatka jsou otevrene jen po dobu spojeni
        void HangUp() { eng.Link.Stop(); eng.Link.Gave = false; alone = wasUp = false; Quiet(); }
        void Quiet() { if (mic != null) mic.Dispose(); if (spk != null) spk.Dispose(); mic = spk = null; }
        void Ready(RadioConn to) { if (eng.Link.Running) eng.Link.Stop(); eng.Link = to; wasUp = false; eng.Mixer.Clear(); cfg.Name = tbName.Text.Trim() == "" ? "Pilot" : tbName.Text.Trim(); cfg.Save(); if (mic == null || spk == null) Audio(mic == null, spk == null); }
        void Connect(string h, int port, byte[] k) { Ready(eng.Own); eng.Own.Start(h, port, k, cfg.Name, eng.Mask); }
        // certifikat serveru: bud ho rika pozvanka, nebo se zapamatuje pri prvnim pripojeni; kdyz se zmeni, rozhodne hrac
        string at = "";
        void ToMumble(string h, int port, string pw, string cert)
        {
            at = h + ":" + port + "|"; string pin = cert != "" ? cert : cfg.Cert.StartsWith(at) ? cfg.Cert.Substring(at.Length) : "";
            if (cert == "" && eng.Mum.NewCert && MessageBox.Show(this, "Server má jiný certifikát než minule. Může ho mít obnovený, nebo se za něj někdo vydává. Potvrď jen když ti správce řekl, že ho měnil.\n\nVěřit novému certifikátu?", Program.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes) pin = "";
            cfg.Invite = tbInv.Text.Trim(); cbEcho.Checked = false; Ready(eng.Mum); eng.Mum.Start(h, port, cfg.Name, pw, pin, eng.Mask);
        }
        void Audio(bool m, bool s)
        {
            if (mute) return; if (m) { if (mic != null) mic.Dispose(); mic = new WaveIo(true, cfg.Mic, eng.Mic); } if (s) { if (spk != null) spk.Dispose(); spk = new WaveIo(false, cfg.Out, eng.Mixer.Pull); }
        }
        void Look()
        {
            var l = eng.Link; if (l.Gave) { string why = l.Status; HangUp(); l.Status = why; } if (l.Up) wasUp = true; bool mk = l == eng.Mum && eng.Mum.CanMake; if (btMake.Visible != mk) btMake.Visible = mk;
            if (l == eng.Mum && l.Up && eng.Mum.Seen != "" && cfg.Cert != at + eng.Mum.Seen) { cfg.Cert = at + eng.Mum.Seen; cfg.Save(); } Set(btGo, l.Running ? "Odpojit" : "Připojit"); Set(lbStat, l.Status); lbStat.ForeColor = l.Up ? Theme.Good : l.Running ? Theme.Warn : Theme.Dim; var us = l.Users; if (alone && us.Count > 1) { alone = false; cbEcho.Checked = false; } string names = ""; foreach (var u in us) names += (names == "" ? "" : ", ") + u.Name; Set(lbUsers, names == "" ? "" : "Na rádiu: " + names);
            for (int i = 0; i < rows.Length; i++)
            {
                bool tx = eng.Sending(i); string who = Who(i);
                Set(rows[i].Who, tx ? who == "" ? "vysíláš" : "vysíláš · " + who : who); rows[i].Who.ForeColor = tx ? Theme.Warn : Theme.Good; var c = tx ? Theme.Warn : who != "" ? Theme.Good : Theme.Field; if (rows[i].L.C != c) { rows[i].L.C = c; rows[i].L.Invalidate(); }
            }
            int lv = mic == null ? 0 : eng.Level; if (meter.V != lv) { meter.V = lv; meter.Invalidate(); }
            int loss = eng.Mixer.LossPercent, buf = eng.Mixer.BufferMs; if (!l.Up || l.Rtt < 0) Set(lbNet, "Měření se ukáže po připojení."); else Set(lbNet, "Odezva serveru " + l.Rtt + " ms · rezerva " + buf + " ms · ztracené pakety " + (loss < 0 ? "zatím neznámé" : loss + " %") + (eng.Echo ? " · uslyšíš se asi za " + (l.Rtt + buf + 30 + WaveIo.OutBuffers * 20 + eng.Clean * 20 + (eng.Fx.On ? 5 : 0)) + " ms" : ""));
            string er = (mic == null ? "" : mic.Error) + (mic != null && mic.Error != "" && spk != null && spk.Error != "" ? " " : "") + (spk == null ? "" : spk.Error); Set(lbSnd, er != "" ? er : eng.Echo ? "Zkouška je zapnutá: tvůj hlas se vrací jen tobě, ostatní tě neslyší. Nasaď si sluchátka." : "Mikrofon odesílá zvuk jen při stisknutém tlačítku."); lbSnd.ForeColor = er != "" ? Theme.Bad : eng.Echo ? Theme.Warn : Theme.Dim;
            if ((DateTime.UtcNow - copied).TotalSeconds > 5) Set(lbSrv, server == null ? "Vypnutý. Zapni ho jen u toho, kdo test pořádá." : "Běží, připojení: " + server.Clients + ". Z internetu je dostupný jen přes playit.gg.");
        }
        static void Set(Control c, string t) { if (c.Text != t) c.Text = t; }
        public void Finish() { if (eng == null) return; tm.Stop(); cfg.Save(); eng.Dispose(); Quiet(); if (server != null) server.Stop(); server = null; }
    }

    // ---------- Vlastni kontrola: server a tri hraci v jednom procesu, misto mikrofonu tony ----------
    static partial class RadioTest
    {
        static int bad; static void Eq(string n, string a, string b) { bool ok = a == b; if (!ok) bad++; Console.WriteLine((ok ? "OK   " : "FAIL ") + "radio: " + n + (ok ? "" : ": cekano [" + a + "] dostal [" + b + "]")); }
        class Bot { public RadioEngine E = new RadioEngine(); public double Hz, Ph; public List<short> Heard = new List<short>(); short[] m = new short[Radio.Frame], s = new short[Radio.Frame * 2];
            public Bot(double hz) { Hz = hz; E.Mixer.Fx = false; E.Mixer.Beep = 0; E.Clean = 0; E.Pressed = delegate(string b) { return false; }; }
            public void Step() { for (int i = 0; i < m.Length; i++) { m[i] = (short)(9000 * Math.Sin(Ph)); Ph += 2 * Math.PI * Hz / Radio.Rate; } E.Mic(m); E.Mixer.Pull(s); Heard.AddRange(s); }
            // sila tonu v jednom uchu
            public int Tone(double hz, int ear) { double a = 0, b = 0; int n = Heard.Count / 2; if (n == 0) return 0; for (int i = 0; i < n; i++) { double v = Heard[2 * i + ear], w = 2 * Math.PI * hz * i / Radio.Rate; a += v * Math.Cos(w); b += v * Math.Sin(w); } return (int)(2 * Math.Sqrt(a * a + b * b) / n); } }
        static void Go(int frames, params Bot[] l) { var w = System.Diagnostics.Stopwatch.StartNew(); for (int k = 0; k < frames; k++) { foreach (var b in l) b.Step(); int wait = (int)((k + 1) * 20 - w.ElapsedMilliseconds); if (wait > 0) Thread.Sleep(wait); } }
        static void Wait(Func<bool> f, int ms) { for (int i = 0; i < ms / 20 && !f(); i++) Thread.Sleep(20); }
        static string Big(int v) { return v > 3000 ? "slysi" : v < 150 ? "ticho" : "neco " + v; }
        public static int Run()
        {
            if (!OpusLib.Ready()) { Console.WriteLine("PRESKOCENO radio: vedle programu ani v nastaveni neni opus.dll"); return 0; } Library(); MumbleUnits();
            var key = Radio.NewSecret(); string h; int port; byte[] k2; bool ok = Radio.Parse(" " + Radio.Invite("neco.playit.gg", 12345, key) + "\r\n", out h, out port, out k2); Eq("pozvanka", "True neco.playit.gg 12345 True", ok + " " + h + " " + port + " " + (Radio.Code(k2) == Radio.Code(key))); Eq("pozvanka neuplna", "False False False", Radio.Parse("mektos-radio://a:1/ABC", out h, out port, out k2) + " " + Radio.Parse("ahoj", out h, out port, out k2) + " " + Radio.Parse("a:99999/" + Radio.Code(key), out h, out port, out k2));
            var cn = Radio.NewSecret(); var sn = Radio.NewSecret(); var a1 = new Seal(key, "c2s", cn, sn); var a2 = new Seal(key, "c2s", cn, sn); var msg = Encoding.UTF8.GetBytes("zkouska radia, ktera je delsi nez jeden blok"); var p1 = a1.Pack(7, msg); var p2 = a1.Pack(7, msg); Eq("sifra: stejna zprava vypada pokazde jinak", "True", (Convert.ToBase64String(p1, 13, 16) != Convert.ToBase64String(p2, 13, 16) && Encoding.UTF8.GetString(p1).IndexOf("radia") < 0).ToString());
            var o2 = a2.Open(p2, p2.Length); var o1 = a2.Open(p1, p1.Length); Eq("sifra: prehozene poradi", "True True", (Encoding.UTF8.GetString(o2) == Encoding.UTF8.GetString(msg)) + " " + (o1 != null)); Eq("sifra: zopakovany paket", "True", (a2.Open(p1, p1.Length) == null).ToString()); var p3 = a1.Pack(7, msg); p3[20] ^= 1; Eq("sifra: zmeneny paket", "True", (a2.Open(p3, p3.Length) == null).ToString()); Eq("sifra: opacny smer", "True", (new Seal(key, "s2c", cn, sn).Open(p2, p2.Length) == null).ToString());
            var sv = new RadioServer(); Eq("server", "True", sv.Start(IPAddress.Loopback, 5099, key).ToString()); if (Environment.OSVersion.Platform == PlatformID.Win32NT) Eq("server: obsazeny port", "Port 5099 už používá jiný program.", Second(key));
            var A = new Bot(500); var B = new Bot(900); var C = new Bot(1300); var X = new Bot(700); C.E.Set[0].Listen = false; B.E.Set[0].Ear = 1; B.E.Set[1].Ear = 2; Bot[] abc = { A, B, C };
            A.E.Own.Start("127.0.0.1", 5099, key, "Alfa", A.E.Mask); B.E.Own.Start("127.0.0.1", 5099, key, "Bravo", B.E.Mask); C.E.Own.Start("127.0.0.1", 5099, key, "Žluťoučký\nkůň", C.E.Mask); X.E.Own.Start("127.0.0.1", 5099, Radio.NewSecret(), "Cizi", 3);
            Wait(delegate { return A.E.Link.Users.Count == 3 && A.E.Link.Rtt >= 0; }, 4000); var nl = new List<string>(); foreach (var u in A.E.Link.Users) nl.Add(u.Name); nl.Sort(StringComparer.Ordinal); Eq("seznam lidi", "Alfa, Bravo, Žluťoučkýkůň", string.Join(", ", nl.ToArray()));
            Go(20, abc); foreach (var b in abc) b.Heard.Clear(); Go(25, abc); Eq("nikdo nemluvi", "0 ticho", B.Tone(500, 0) + " " + Big(C.Tone(500, 0)));
            A.E.Set[0].Hold = true; Go(20, abc); foreach (var b in abc) b.Heard.Clear(); Go(50, abc); string who = B.E.Mixer.Talking(0).Count + "/" + B.E.Mixer.Talking(1).Count; Eq("velení: B vlevo, vpravo, C neposloucha, A sam sebe ne", "slysi ticho ticho ticho 1/0", Big(B.Tone(500, 0)) + " " + Big(B.Tone(500, 1)) + " " + Big(C.Tone(500, 0)) + " " + Big(A.Tone(500, 0)) + " " + who);
            C.E.Set[1].Hold = true; Go(20, abc); foreach (var b in abc) b.Heard.Clear(); Go(50, abc); Eq("dve frekvence naraz: B kazdou v jinem uchu", "slysi ticho ticho slysi", Big(B.Tone(500, 0)) + " " + Big(B.Tone(1300, 0)) + " " + Big(B.Tone(500, 1)) + " " + Big(B.Tone(1300, 1))); Eq("A slysi C na letce", "slysi", Big(A.Tone(1300, 0)));
            A.E.Set[0].Hold = C.E.Set[1].Hold = false; Go(30, abc); foreach (var b in abc) b.Heard.Clear(); Go(25, abc); Eq("po pusteni ticho", "ticho ticho 0", Big(B.Tone(500, 0)) + " " + Big(B.Tone(1300, 1)) + " " + B.E.Mixer.Talking(0).Count);
            A.E.Echo = true; A.E.Set[0].Hold = true; Go(20, abc); foreach (var b in abc) b.Heard.Clear(); Go(50, abc); Eq("zkouska: slysi jen sam sebe", "slysi ticho", Big(A.Tone(500, 0)) + " " + Big(B.Tone(500, 0))); A.E.Set[0].Hold = false; A.E.Echo = false; Go(20, abc);
            var rnd = new Random(5); foreach (var b in abc) b.E.Mixer.Clear(); sv.Drop = delegate { return rnd.Next(100) < 10; }; A.E.Set[0].Hold = true; Go(20, abc); foreach (var b in abc) b.Heard.Clear(); Go(200, abc); int ls = B.E.Mixer.LossPercent; int hole = 0, run = 0; for (int i = 0; i < B.Heard.Count; i += 2) { run = Math.Abs((int)B.Heard[i]) < 200 ? run + 1 : 0; hole = Math.Max(hole, run); } Eq("10 % paketu se ztrati: hlas drzi, bez der", "slysi True True", Big(B.Tone(500, 0)) + " " + (ls >= 4 && ls <= 18) + " " + (hole < 960)); Console.WriteLine("OK   zmerena ztrata " + ls + " %, nejdelsi ticho " + hole * 1000 / Radio.Rate + " ms, pamet " + B.E.Mixer.BufferMs + " ms, zpozdeni " + A.E.Link.Rtt + " ms"); sv.Drop = null; A.E.Set[0].Hold = false; Go(20, abc);
            // zpozdeni od mikrofonu po sluchatka
            A.E.Echo = true; A.Heard.Clear(); A.E.Set[0].Hold = true; Go(40, abc); int st = 0; while (st < A.Heard.Count && Math.Abs((int)A.Heard[st]) < 2500) st += 2; Console.WriteLine("OK   zpozdeni v programu bez zvukove karty " + st / 2 * 1000 / Radio.Rate + " ms"); Eq("zpozdeni v programu", "True", (st / 2 * 1000 / Radio.Rate < 160).ToString()); A.E.Set[0].Hold = false; A.E.Echo = false; Go(20, abc);
            Eq("cizi bez kodu", "False 3 True", X.E.Link.Up + " " + sv.Clients + " " + (X.E.Link.Status.StartsWith("Server neodpov") || X.E.Link.Status.StartsWith("Připoj")));
            sv.Stop(); sv = new RadioServer(); sv.Start(IPAddress.Loopback, 5099, key); Wait(delegate { return !A.E.Link.Up; }, 9000); Wait(delegate { return A.E.Link.Up && B.E.Link.Up && A.E.Link.Users.Count >= 2; }, 9000); A.E.Set[0].Hold = true; Go(20, abc); B.Heard.Clear(); Go(40, abc); Eq("restart serveru: samo se obnovi", "True slysi", A.E.Link.Up + " " + Big(B.Tone(500, 0))); A.E.Set[0].Hold = false; Go(15, abc);
            C.E.Link.Stop(); Wait(delegate { return sv.Clients == 2; }, 4000); Eq("odpojeni", "2 Nepřipojeno", sv.Clients + " " + C.E.Link.Status); A.E.Mixer.Fx = B.E.Mixer.Fx = true; A.E.Set[0].Hold = true; Go(20, A, B); B.Heard.Clear(); Go(40, A, B); int top = 0; foreach (short v in B.Heard) top = Math.Max(top, Math.Abs((int)v)); Eq("zvuk radia: neprebuzeny", "True", (top > 4000 && top < 31000).ToString()); Console.WriteLine("OK   spicka " + top);
            // pipnuti: tiche, bez skoku na krajich, a u posluchace zazni na zacatku i na konci
            A.E.Set[0].Hold = false; Go(25, A, B); A.E.Mixer.Fx = B.E.Mixer.Fx = false; A.Hz = 0; A.Ph = 0; for (int k = 1; k < 4; k++) { A.E.Mixer.Beep = B.E.Mixer.Beep = k; A.Heard.Clear(); B.Heard.Clear(); A.E.Set[0].Hold = true; Go(25, A, B); A.E.Set[0].Hold = false; Go(25, A, B); int pa = 0, pb = 0, jump = 0; for (int i = 2; i < B.Heard.Count; i++) { pa = Math.Max(pa, Math.Abs((int)A.Heard[i])); pb = Math.Max(pb, Math.Abs((int)B.Heard[i])); jump = Math.Max(jump, Math.Abs(B.Heard[i] - B.Heard[i - 2])); } int on = 0; bool was = false; int quiet = 9999; for (int i = 0; i < B.Heard.Count; i += 2) { if (Math.Abs((int)B.Heard[i]) > 150) { if (quiet > 9600) on++; quiet = 0; } else quiet++; } Eq("pipnuti " + k, "True True True 2", (pa > 600 && pa < 1700) + " " + (pb > 600 && pb < 1700) + " " + (jump < 600) + " " + on); if (was) return 1; }
            // potlaceni ruchu: sum pryc, ticho zustane tiche
            var cln = new MicClean(); var rn = new Random(9); double before = 0, after = 0; var nf = new short[Radio.Frame]; for (int k = 0; k < 150; k++) { for (int i = 0; i < nf.Length; i++) nf[i] = (short)(rn.NextDouble() * 2400 - 1200); if (k > 60) foreach (short v in nf) before += (double)v * v; cln.Process(nf, 2); if (k > 60) foreach (short v in nf) after += (double)v * v; } double db = 10 * Math.Log10(before / Math.Max(1, after)); Eq("ruchy: sum ztisen aspon o 25 dB", "True", (db > 25).ToString()); Console.WriteLine("OK   sum ztisen o " + db.ToString("0") + " dB"); var fast = System.Diagnostics.Stopwatch.StartNew(); for (int k = 0; k < 200; k++) cln.Process(nf, 2); Console.WriteLine("OK   ruchy zatizi jedno jadro na " + (fast.ElapsedMilliseconds / 40.0).ToString("0.0") + " %");
            // uprava hlasu: ticho zustane tichem, vyrovnani zmensi rozdil mezi septem a krikem, spicky se nikdy neprebudi
            Func<int[], double, double, double[]> tone = delegate(int[] v, double hz, double amp) { var fx = new VoiceFx(); fx.Set(v); double pw = 0, pk = 0; var d = new double[Radio.Frame]; int at = 0; for (int k = 0; k < 100; k++) { for (int i = 0; i < d.Length; i++) d[i] = amp * Math.Sin(2 * Math.PI * hz * at++ / Radio.Rate); fx.Process(d, 1); foreach (double q in d) { if (double.IsNaN(q)) return new[] { 1e9, 1e9 }; pk = Math.Max(pk, Math.Abs(q)); if (k > 60) pw += q * q; } } return new[] { 10 * Math.Log10(pw / 39 / Radio.Frame + 1e-9), pk }; };
            for (int k = 1; k < 4; k++) { var v = VoiceFx.Values(k, null); double quiet = tone(v, 500, 1000)[0], loud = tone(v, 500, 16000)[0]; Eq("hlas " + VoiceFx.Presets[k] + ": vyrovnani, spicky, ticho", "True True True", (loud - quiet > 0 && loud - quiet < 18) + " " + (tone(v, 500, 120000)[1] <= 27500) + " " + (tone(v, 500, 0)[1] < 1)); Console.WriteLine("OK   rozdil hlasitosti 24 dB -> " + (loud - quiet).ToString("0") + " dB"); }
            var flat = new int[VoiceFx.Names.Length]; double at5 = tone(flat, 500, 5000)[0]; Eq("hlas: vse na nule nic nemeni", "True", (Math.Abs(at5 - 10 * Math.Log10(12500000)) < 0.3).ToString()); int[] fr = { 0, 0, 60, 0, 1800, 0, 12000 }; foreach (int k in new[] { 2, 4, 6 }) { var e = (int[])flat.Clone(); e[k] = 6; double d = tone(e, fr[k], 3000)[0] - tone(flat, fr[k], 3000)[0]; Eq("hlas: " + VoiceFx.Names[k] + " +6 dB", "True", (Math.Abs(d - 6) < 0.7).ToString()); }
            { var fx = new VoiceFx(); fx.Set(VoiceFx.Values(3, null)); var d = new double[Radio.Frame]; var sw = System.Diagnostics.Stopwatch.StartNew(); for (int k = 0; k < 500; k++) { for (int i = 0; i < d.Length; i++) d[i] = 9000 * Math.Sin(i * 0.05); fx.Process(d, 1); } Console.WriteLine("OK   uprava hlasu zatizi jedno jadro na " + (sw.ElapsedMilliseconds / 100.0).ToString("0.0") + " %"); }
            foreach (var b in new[] { A, B, C, X }) b.E.Dispose(); sv.Stop(); return bad;
        }
        // spatny soubor se neulozi, spravny ano; misto GitHubu slozka na disku
        static void Library()
        {
            string dir = Path.Combine(Path.GetTempPath(), "mektos_" + Guid.NewGuid().ToString("N")), web = Path.Combine(dir, "main"), to = Path.Combine(Path.Combine(dir, "data"), OpusLib.Name), src = File.Exists(OpusLib.Home) ? OpusLib.Home : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, OpusLib.Name), was = Updater.Base; Directory.CreateDirectory(web);
            try
            {
                Updater.Base = new Uri(dir + Path.DirectorySeparatorChar).AbsoluteUri; File.WriteAllText(Path.Combine(web, OpusLib.Name), "neco jineho"); string err = ""; try { OpusLib.Download(to); } catch (InvalidDataException ex) { err = ex.Message; } Eq("knihovna: cizi soubor neprojde", "True False", err.Contains("otiskem") + " " + File.Exists(to));
                File.Copy(src, Path.Combine(web, OpusLib.Name), true); OpusLib.Download(to); Eq("knihovna: spravna se ulozi", "True False", File.Exists(to) + " " + File.Exists(to + ".part"));
            }
            finally { Updater.Base = was; Directory.Delete(dir, true); }
        }
        static string Second(byte[] key) { var s = new RadioServer(); s.Start(IPAddress.Loopback, 5099, key); s.Stop(); return s.Error; }
    }
}
