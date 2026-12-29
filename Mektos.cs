// MEKTOS - Logitech/Saitek Pro Flight Switch Panel -> Star Citizen (oficialni telemetrie hry, nebo klavesnice)
// Kompiluje se i prekladacem, ktery je soucasti Windows (viz sestavit.bat), proto jen syntaxe C# 5.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("MEKTOS")]
[assembly: System.Reflection.AssemblyProduct("MEKTOS")]
[assembly: System.Reflection.AssemblyCompany("M3CT0S")]
[assembly: System.Reflection.AssemblyVersion("1.13.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.13.0.0")]

namespace Mektos
{
    // ---------- Mapovani ----------
    enum OutMode { Game, Keyboard }

    class Row
    {
        public string Id, Control, Position;
        public int Bit; public bool Inverted;
        public string Keys = "";
        public bool Hold;
        public bool IsActive(int state) { return (((state >> Bit) & 1) == 1) != Inverted; }
    }

    static class Map
    {
        public const int ValidStateMask = 0xFE000; // otocny prepinac + paka podvozku

        public static List<Row> Defaults()
        {
            var rows = new List<Row>();
            string[] sw = { "BAT", "ALT", "AVIONICS", "FUEL PUMP", "DE-ICE", "PITOT HEAT", "COWL", "PANEL", "BEACON", "NAV", "STROBE", "TAXI", "LANDING" };
            string[] key = { "U", "I", "O", "P", "", "", "K", "", "", "", "", "", "L" };
            for (int i = 0; i < sw.Length; i++)
            {
                bool cowl = sw[i] == "COWL";
                rows.Add(new Row { Id = sw[i] + "_ON", Control = sw[i], Position = cowl ? "nahoru (CLOSE)" : "zapnuto", Bit = i, Keys = key[i] });
                rows.Add(new Row { Id = sw[i] + "_OFF", Control = sw[i], Position = cowl ? "dolů" : "vypnuto", Bit = i, Inverted = true, Keys = key[i] });
            }
            string[] rot = { "OFF", "R", "L", "BOTH", "START" };
            for (int i = 0; i < 5; i++)
                rows.Add(new Row { Id = "ROT_" + rot[i], Control = "Otočný přepínač", Position = rot[i], Bit = 13 + i, Keys = rot[i] == "START" ? "RAlt+R" : "" });
            rows.Add(new Row { Id = "GEAR_UP", Control = "Páka podvozku", Position = "nahoru", Bit = 18, Keys = "N" });
            rows.Add(new Row { Id = "GEAR_DOWN", Control = "Páka podvozku", Position = "dolů", Bit = 19, Keys = "N" });
            return rows;
        }
    }

    // ---------- Rozlozeni: co ktera packa dela podle polohy otocneho knofliku ----------
    class Plan
    {
        public const string Common = "SPOLECNE";
        public static readonly string[] Layers = { Common, "OFF", "R", "L", "BOTH", "START" };
        public static readonly string[] LayerTitles = { "Společné pro všechny polohy", "OFF", "R", "L", "BOTH", "START" };
        readonly Dictionary<string, string> map = new Dictionary<string, string>(); // "vrstva|radek" -> akce, "-" = nic
        public List<string> Errors = new List<string>();

        public string Own(string layer, string row) { string a; lock (map) return map.TryGetValue(layer + "|" + row, out a) ? a : null; }
        public string Get(string layer, string row) { return Own(layer, row) ?? Own(Common, row) ?? "-"; }
        public void Set(string layer, string row, string action) { lock (map) { if (action == null) map.Remove(layer + "|" + row); else map[layer + "|" + row] = action; } }

        // Verze 1.3.1 omylem prohodila nazvy L a R a soubor si oznacila. Takovy soubor se vrati zpatky.
        const string Swapped = "; knoflik: OFF L R BOTH START";
        public static string Repair(string text)
        {
            if (!text.Contains(Swapped)) return text;
            return text.Replace(Swapped + "\r\n", "").Replace(Swapped, "").Replace("ROT_R", "ROT_#").Replace("ROT_L", "ROT_R").Replace("ROT_#", "ROT_L").Replace("[R]", "[#]").Replace("[L]", "[R]").Replace("[#]", "[L]");
        }
        public static Plan Parse(string text)
        {
            var l = new Plan(); string layer = Common; int no = 0; var rows = Map.Defaults();
            foreach (var raw in text.Split(new[] { '\n' }))
            {
                no++;
                string s = raw.Trim(); int c = s.IndexOf(';'); if (c >= 0) s = s.Substring(0, c).Trim();
                if (s == "") continue;
                if (s[0] == '[' && s[s.Length - 1] == ']')
                {
                    layer = s.Substring(1, s.Length - 2).Trim();
                    if (Array.IndexOf(Layers, layer) < 0) { l.Errors.Add("řádek " + no + ": neznámá část [" + layer + "]"); layer = null; }
                    continue;
                }
                if (layer == null) continue;
                int eq = s.IndexOf('='); string id = eq > 0 ? s.Substring(0, eq).Trim() : "", act = eq > 0 ? s.Substring(eq + 1).Trim() : "";
                if (rows.Find(r => r.Id == id) == null) { l.Errors.Add("řádek " + no + ": neznámá páčka " + s); continue; }
                if (act != "-" && GameAction.Find(act) == null) { l.Errors.Add("řádek " + no + ": neznámá funkce " + act); continue; }
                l.Set(layer, id, act);
            }
            return l;
        }
        public override string ToString()
        {
            var sb = new StringBuilder("; Rozložení MEKTOS. Po uložení souboru ho běžící program sám načte.\r\n; Část = poloha otočného knoflíku, SPOLECNE platí všude, kde není nic jiného. \"-\" = nic nedělá.\r\n");
            foreach (var layer in Layers)
            {
                sb.Append("\r\n[" + layer + "]\r\n");
                foreach (var r in Map.Defaults())
                {
                    string a = Own(layer, r.Id); if (a == null) continue;
                    var g = GameAction.Find(a);
                    sb.Append(r.Id + " = " + a + (g == null ? "" : " ; " + g.Title) + "\r\n");
                }
            }
            return sb.ToString();
        }
        public static string FilePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rozlozeni.ini"); } }

        public const string Default = @"
[SPOLECNE]
BAT_ON=v_power_set_on
BAT_OFF=v_power_set_off
ALT_ON=v_power_set_thrusters_on
ALT_OFF=v_power_set_thrusters_off
AVIONICS_ON=v_power_set_shields_on
AVIONICS_OFF=v_power_set_shields_off
FUEL PUMP_ON=v_power_set_weapons_on
FUEL PUMP_OFF=v_power_set_weapons_off
COWL_ON=v_vtol_off
COWL_OFF=v_vtol_on
PANEL_ON=v_light_amplification_on
PANEL_OFF=v_light_amplification_off
BEACON_ON=auto_decoupled
BEACON_OFF=auto_coupled
NAV_ON=v_master_mode_set_nav
NAV_OFF=v_master_mode_set_scm
LANDING_ON=v_lights_on
LANDING_OFF=v_lights_off
GEAR_UP=v_retract_landing_system
GEAR_DOWN=v_deploy_landing_system
ROT_OFF=auto_basic
ROT_R=v_set_scan_mode
ROT_L=auto_quantum
ROT_BOTH=v_set_mining_mode
ROT_START=v_set_salvage_mode
DE-ICE_ON=v_ifcs_gravity_compensation_on
DE-ICE_OFF=v_ifcs_gravity_compensation_off
PITOT HEAT_ON=v_transform_deploy
PITOT HEAT_OFF=v_transform_retract
STROBE_ON=v_ifcs_speed_limiter_on
STROBE_OFF=v_ifcs_speed_limiter_off
TAXI_ON=v_atc_request
[R]
DE-ICE_ON=v_inc_scan_focus_level
DE-ICE_OFF=v_dec_scan_focus_level
PITOT HEAT_ON=v_scanning_trigger_scan
PITOT HEAT_OFF=-
STROBE_ON=v_invoke_ping
STROBE_OFF=v_invoke_ping
[L]
DE-ICE_ON=v_toggle_qdrive_engagement
DE-ICE_OFF=-
[BOTH]
DE-ICE_ON=v_mining_use_consumable1
DE-ICE_OFF=-
PITOT HEAT_ON=v_mining_use_consumable2
PITOT HEAT_OFF=-
STROBE_ON=v_mining_use_consumable3
STROBE_OFF=-
TAXI_ON=v_toggle_mining_laser_type
TAXI_OFF=v_toggle_mining_laser_type
[START]
DE-ICE_ON=v_salvage_increase_beam_spacing
DE-ICE_OFF=v_salvage_decrease_beam_spacing
PITOT HEAT_ON=v_salvage_toggle_beam_spacing_axis
PITOT HEAT_OFF=v_salvage_toggle_beam_spacing_axis
STROBE_ON=v_salvage_cycle_modifiers_focused
STROBE_OFF=v_salvage_cycle_modifiers_focused
TAXI_ON=v_salvage_focus_disintegrate
TAXI_OFF=v_salvage_focus_fracture
";
    }

    class Settings
    {
        public OutMode Mode = OutMode.Game;
        public string Pass = ""; // na disku jen sifrovane pro tento ucet Windows
        public bool Sound = true; public int Volume = 25, ToneVol = 100, VoiceVol = 100; public readonly Dictionary<string, AlertSet> Alert = new Dictionary<string, AlertSet>(); public bool Voice = true;
        public readonly Dictionary<string, string> Say = new Dictionary<string, string> { { "lock", "Enemy lock" }, { "missile", "Missile" }, { "radar", "Radar offline" }, { "gear", "Check gear" } };
        public string WebKey = ""; public Point TimeAt = Point.Empty, BoardAt = Point.Empty; public readonly Dictionary<string, HudPos> Hud = new Dictionary<string, HudPos>(); public int HudAlpha = 86, HudGrid = 20; // misto okenka s casem do cile
        public readonly Dictionary<string, bool> Opt = new Dictionary<string, bool> { { "update", true }, { "web", false }, { "weblan", false }, { "panelui", false }, { "shipfx", false }, { "headset", true }, { "voicecmd", true }, { "ui.conn", true }, { "ui.sound", true }, { "ui.tools", true }, { "ui.pic", true }, { "ui.panel", true }, { "ui.log", true }, { "card.ship", true }, { "card.deals", true }, { "card.blue", true }, { "card.goods", true }, { "card.panel", true }, { "card.sound", true }, { "card.radio", true }, { "hudgrid", true }, { "hudsnap", true } };
        public string VoiceName = "Emma", TalkKey = "", MicName = ""; public int VoiceWait = 2, Duck = 45; // "" = hlas z Windows, zadne tlacitko, vychozi mikrofon
        public string GameDir = ""; // slozka user\client\0 ve hre
        public bool On(string id) { bool b; return (!Opt.TryGetValue(Features.Of(id), out b) || b) && !Of(id).Off; }
        static readonly AlertSet plain = new AlertSet();
        // rozdelane nastaveni z otevreneho okenka, aby zkouska hrala to, co je videt
        public volatile string DraftId = ""; public volatile AlertSet Draft;
        public AlertSet Of(string id) { var d = Draft; if (d != null && id == DraftId) return d; AlertSet a; lock (Alert) return Alert.TryGetValue(id, out a) ? a : plain; }
        public AlertSet Edit(string id) { AlertSet a; lock (Alert) if (!Alert.TryGetValue(id, out a)) Alert[id] = a = new AlertSet(); return a; }
        public LedPlan Lamps(string id) { var a = Of(id); return (a.Led == "" ? null : LedPlan.Get(a.Led)) ?? Alerts.Default(id); }
        // je co slyset? jinak kontrolky nemaji podle ceho blikat
        public bool Audible(string id) { var a = Of(id); string s; return Sound && Volume > 0 && ((a.Tone == "" ? Alerts.Toned(id) : a.Tone != "-") && a.ToneVol > 0 && ToneVol > 0 || Voice && !a.Mute && a.VoiceVol > 0 && VoiceVol > 0 && Say.TryGetValue(id, out s) && s != ""); }
        public bool BySound(string id) { return Audible(id) && Lamps(id).BySound; }
        // jedna funkce muze mit vic hlaseni (vzlet a dosednuti), vypnout jde kazde zvlast
        public void Turn(string id, bool on)
        {
            string f = Features.Of(id); if (on && Opt.ContainsKey(f) && !Opt[f]) { Opt[f] = true; foreach (var x in Alerts.All) if (x.Id != id && Features.Of(x.Id) == f) Edit(x.Id).Off = true; }
            Edit(id).Off = !on;
        }
        public Settings() { for (int i = 0; i < Features.List.Length; i += 2) if (Features.List[i] != "#") Opt[Features.List[i]] = true; Opt["hudled"] = Opt["hudcon"] = Opt["huddeals"] = Opt["hudhunt"] = false; for (int i = 0; i < Callouts.Phrases.Length; i += 2) Say[Callouts.Phrases[i]] = Callouts.Phrases[i + 1]; }
        public int Leds = 0; // 0 plny jas, 1 tlumeny, 2 nejslabsi, 3 vypnuto
        public bool OnlyInGame = true;
        public string Process = "StarCitizen";
        public int TapMs = 100;
        public List<Row> Rows = Map.Defaults();
        public volatile Plan Layout = Plan.Parse(Plan.Default);
        public int KnobMs = 450; // knoflik posle povel az po ustaleni, polohy cestou se preskoci

        public static string DefaultPath
        {
            get { return Path.Combine(Program.DataDir, "nastaveni.ini"); }
        }

        public void Save(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("output=" + Mode);
            sb.AppendLine("sound=" + Sound);
            sb.AppendLine("leds=" + Leds);
            sb.AppendLine("volume=" + Volume); sb.AppendLine("tonevol=" + ToneVol); sb.AppendLine("voicevol=" + VoiceVol); if (TimeAt != Point.Empty) sb.AppendLine("timeat=" + TimeAt.X + "," + TimeAt.Y); if (BoardAt != Point.Empty) sb.AppendLine("boardat=" + BoardAt.X + "," + BoardAt.Y);
            sb.AppendLine("hudalpha=" + HudAlpha); sb.AppendLine("hudgrid=" + HudGrid); var ic = System.Globalization.CultureInfo.InvariantCulture; foreach (var h in Hud) sb.AppendLine("hud." + h.Key + "=" + h.Value.X.ToString("0.00000", ic) + ";" + h.Value.Y.ToString("0.00000", ic) + ";" + h.Value.Size + ";" + h.Value.Alpha + ";" + h.Value.Snap + ";" + h.Value.Wide);
            sb.AppendLine("voice=" + Voice);
            sb.AppendLine("voicename=" + VoiceName); sb.AppendLine("voicewait=" + VoiceWait); sb.AppendLine("duck=" + Duck); sb.AppendLine("talkkey=" + TalkKey); sb.AppendLine("mic=" + MicName);
            if (GameDir != "") sb.AppendLine("gamedir=" + GameDir);
            if (WebKey != "") sb.AppendLine("webkey=" + WebKey);
            foreach (var kv in Opt) sb.AppendLine("opt." + kv.Key + "=" + kv.Value);
            lock (Alert) foreach (var kv in Alert) if (!kv.Value.Plain) sb.AppendLine("alert." + kv.Key + "=" + kv.Value.Off + "|" + kv.Value.Mute + "|" + kv.Value.Led + "|" + kv.Value.ToneVol + "," + kv.Value.VoiceVol + "," + kv.Value.At + "|" + kv.Value.Tone);
            foreach (var kv in Say) sb.AppendLine("say." + kv.Key + "=" + kv.Value);
            if (Pass != "") sb.AppendLine("pass=" + Convert.ToBase64String(ProtectedData.Protect(Encoding.ASCII.GetBytes(Pass), null, DataProtectionScope.CurrentUser)));
            sb.AppendLine("onlyInGame=" + OnlyInGame);
            sb.AppendLine("process=" + Process);
            sb.AppendLine("tapMs=" + TapMs);
            foreach (var r in Rows) sb.AppendLine("row2." + r.Id + "=" + r.Keys + "||" + (r.Hold ? "hold" : "tap"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }

        public static Settings Load(string path)
        {
            var s = new Settings();
            if (!File.Exists(path)) return s;
            foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
            {
                int eq = line.IndexOf('=');
                if (eq < 1) continue;
                string k = line.Substring(0, eq), v = line.Substring(eq + 1).Trim();
                int n; bool b;
                if (k == "output") s.Mode = v == "Keyboard" ? OutMode.Keyboard : OutMode.Game;
                else if (k == "sound" && bool.TryParse(v, out b)) s.Sound = b;
                else if (k == "timeat" || k == "boardat") { var xy = v.Split(new[] { ',' }); int tx, ty; if (xy.Length == 2 && int.TryParse(xy[0], out tx) && int.TryParse(xy[1], out ty)) { if (k == "timeat") s.TimeAt = new Point(tx, ty); else s.BoardAt = new Point(tx, ty); } }
                else if (k == "hudalpha" && int.TryParse(v, out n)) s.HudAlpha = Math.Max(30, Math.Min(100, n)); else if (k == "hudgrid" && int.TryParse(v, out n)) s.HudGrid = Math.Max(5, Math.Min(80, n));
                else if (k.StartsWith("hud."))
                {
                    var q = v.Split(new[] { ';' }); double hx, hy; int hs; var ic = System.Globalization.CultureInfo.InvariantCulture; var fl = System.Globalization.NumberStyles.Float;
                    if (q.Length >= 3 && double.TryParse(q[0], fl, ic, out hx) && double.TryParse(q[1], fl, ic, out hy) && int.TryParse(q[2], out hs) && hx >= 0 && hx <= 1 && hy >= 0 && hy <= 1) s.Hud[k.Substring(4)] = new HudPos { X = hx, Y = hy, Size = Math.Max(50, Math.Min(250, hs)) };
                    int ha, hn, hw; if (q.Length >= 5 && s.Hud.ContainsKey(k.Substring(4)) && int.TryParse(q[3], out ha) && int.TryParse(q[4], out hn)) { s.Hud[k.Substring(4)].Alpha = ha <= 0 ? 0 : Math.Max(30, Math.Min(100, ha)); s.Hud[k.Substring(4)].Snap = hn & 15; if (q.Length > 5 && int.TryParse(q[5], out hw)) s.Hud[k.Substring(4)].Wide = Math.Max(30, Math.Min(250, hw)); }
                }
                else if (k == "gamedir") s.GameDir = v;
                else if (k == "voicename") s.VoiceName = v; else if (k == "talkkey") s.TalkKey = v; else if (k == "mic") s.MicName = v;
                else if (k == "voicewait" && int.TryParse(v, out n)) s.VoiceWait = Math.Max(0, Math.Min(5, n));
                else if (k == "duck" && int.TryParse(v, out n)) s.Duck = Math.Max(10, Math.Min(100, n));
                else if (k == "webkey" && v.Length >= 10) s.WebKey = v;
                // starsi verze mela jen dva spolecne vypinace
                else if (k == "opt.callouts" && v == "False") foreach (var id in new[] { "shields", "hull", "toolow", "pullup", "gearup", "landing", "qready", "arrive", "qdone", "h2", "qfuel", "armin", "crime", "objective" }) s.Opt[id] = false;
                else if (k == "opt.crew" && v == "False") foreach (var id in new[] { "food", "water", "oxygen", "temp" }) s.Opt[id] = false;
                // do verze 1.9 mely kontrolky spolecne vypinace
                else if ((k == "opt.shieldled" || k == "opt.hullled" || k == "opt.lockled" || k == "opt.warnled") && v == "False") { foreach (var x in Alerts.All) if (k == "opt.shieldled" ? x.Id == "shields" : k == "opt.hullled" ? x.Id == "hull50" || x.Id == "hull25" : k == "opt.lockled" ? x.Id == "lock" : Alerts.DefLed(x.Id) == "n-or") s.Edit(x.Id).Led = LedPlan.Preset("nic", "norm").ToString(); }
                else if (k.StartsWith("alert.")) { var q = v.Split(new[] { '|' }, 5); if (q.Length == 5) { var a = s.Edit(k.Substring(6)); a.Off = q[0] == "True"; a.Mute = q[1] == "True"; var nums = q[3].Split(new[] { ',' }); int n1, n2, n3; if (nums.Length == 3) { q[3] = ""; if (int.TryParse(nums[0], out n1) && int.TryParse(nums[1], out n2) && int.TryParse(nums[2], out n3)) { a.ToneVol = Math.Max(0, Math.Min(150, n1)); a.VoiceVol = Math.Max(0, Math.Min(150, n2)); a.At = Math.Max(-1, Math.Min(6000, n3)); } } a.Led = LedPlan.Read(q[2]) != null ? q[2] : q[2] + q[3] == "" ? "" : LedPlan.Read(LedPlan.Preset(Array.IndexOf(Alerts.Leds, q[2]) % 2 == 0 ? q[2] : Alerts.DefLed(k.Substring(6)), Array.IndexOf(LedPlan.Paces, q[3]) % 2 == 0 ? q[3] : Alerts.DefPace(k.Substring(6))).ToString()).ToString(); /* 1.10 mela jednu predvolbu pro vsechny tri */ a.Tone = ToneBank.Gone(q[4]) ? "" : q[4]; } }
                else if (k == "tonevol" && int.TryParse(v, out n)) s.ToneVol = Math.Max(0, Math.Min(100, n)); else if (k == "voicevol" && int.TryParse(v, out n)) s.VoiceVol = Math.Max(0, Math.Min(100, n));
                else if (k.StartsWith("opt.") && s.Opt.ContainsKey(k.Substring(4)) && bool.TryParse(v, out b)) s.Opt[k.Substring(4)] = b;
                else if (k == "voice" && bool.TryParse(v, out b)) s.Voice = b;
                else if (k.StartsWith("say.") && s.Say.ContainsKey(k.Substring(4))) s.Say[k.Substring(4)] = v;
                else if (k == "volume" && int.TryParse(v, out n)) s.Volume = Math.Max(0, Math.Min(100, n));
                else if (k == "leds" && int.TryParse(v, out n)) s.Leds = Math.Max(0, Math.Min(3, n));
                else if (k == "pass") { try { s.Pass = Encoding.ASCII.GetString(ProtectedData.Unprotect(Convert.FromBase64String(v), null, DataProtectionScope.CurrentUser)); } catch { } }
                else if (k == "onlyInGame" && bool.TryParse(v, out b)) s.OnlyInGame = b;
                else if (k == "process" && v != "") s.Process = v;
                else if (k == "tapMs" && int.TryParse(v, out n)) s.TapMs = Math.Max(20, Math.Min(2000, n));
                else if (k.StartsWith("row2.") || k.StartsWith("row3."))
                {
                    string rid = k.Substring(5); if (k[3] == '3') rid = rid == "ROT_L" ? "ROT_R" : rid == "ROT_R" ? "ROT_L" : rid; // ulozila verze 1.3.1 s prohozenymi nazvy
                    var r = s.Rows.Find(x => x.Id == rid);
                    var p = v.Split(new[] { '|' });
                    if (r == null || p.Length != 3) continue;
                    KeyCombo c;
                    r.Keys = KeyCombo.TryParse(p[0], out c) ? p[0] : "";
                    r.Hold = p[2] == "hold";
                }
            }
            return s;
        }
    }

    // ---------- Klavesy (fyzicke pozice, nazvy podle US klavesnice) ----------
    class KeyCombo
    {
        public List<int> Codes = new List<int>(); // scan kod, 0x100 = rozsirena klavesa
        static readonly Dictionary<string, int> names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<int, string> codes = new Dictionary<int, string>();

        static void Seq(int first, params string[] list) { for (int i = 0; i < list.Length; i++) Add(list[i], first + i); }
        static void Add(string n, int c) { names[n] = c; codes[c] = n; }
        static KeyCombo()
        {
            Seq(0x01, "Esc", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "Equals", "Backspace", "Tab");
            Seq(0x10, "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]", "Enter", "LCtrl");
            Seq(0x1E, "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'", "`", "LShift", "\\");
            Seq(0x2C, "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "RShift", "NumMultiply", "LAlt", "Space", "CapsLock");
            Seq(0x3B, "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10");
            Seq(0x46, "ScrollLock", "Num7", "Num8", "Num9", "NumMinus", "Num4", "Num5", "Num6", "NumPlus", "Num1", "Num2", "Num3", "Num0", "NumDot");
            Add("F11", 0x57); Add("F12", 0x58); Add("IntlBackslash", 0x56);
            Add("NumEnter", 0x11C); Add("RCtrl", 0x11D); Add("NumDivide", 0x135); Add("RAlt", 0x138);
            Add("Home", 0x147); Add("Up", 0x148); Add("PageUp", 0x149); Add("Left", 0x14B); Add("Right", 0x14D);
            Add("End", 0x14F); Add("Down", 0x150); Add("PageDown", 0x151); Add("Insert", 0x152); Add("Delete", 0x153);
        }
        public static string Name(int code) { string n; return codes.TryGetValue(code, out n) ? n : null; }
        public static bool IsModifier(int c) { return c == 0x1D || c == 0x11D || c == 0x38 || c == 0x138 || c == 0x2A || c == 0x36; }

        public static bool TryParse(string text, out KeyCombo combo)
        {
            combo = new KeyCombo();
            if (string.IsNullOrEmpty(text)) return true;
            foreach (var part in text.Split(new[] { '+' }))
            {
                int c;
                if (!names.TryGetValue(part.Trim(), out c)) { combo = null; return false; }
                combo.Codes.Add(c);
            }
            return true;
        }
    }

    // ---------- Vystupy ----------
    interface IOutput
    {
        void Key(int code, bool down);
        string Action(GameAction a);   // null = hra prijala, jinak duvod
        string Raw();                   // stav letu v surove podobe, jen do protokolu
        bool? GameState(string id);     // null = neznamy stav
    }

    class WinOutput : IOutput
    {
        readonly Telemetry tele;
        public WinOutput(Telemetry t) { tele = t; }
        public void Key(int code, bool down)
        {
            var i = new Native.INPUT();
            i.type = 1;
            i.u.ki.wScan = (ushort)(code & 0xFF);
            i.u.ki.dwFlags = 0x0008u | ((code & 0x100) != 0 ? 0x0001u : 0u) | (down ? 0u : 0x0002u);
            Native.SendInput(1, new[] { i }, Marshal.SizeOf(typeof(Native.INPUT)));
        }
        public string Action(GameAction a) { return tele.Trigger(a.Name, a.HoldMs); }
        public bool? GameState(string id) { return tele.State(id); }
        public string Raw() { return tele.FlightRaw(); }
    }

    // ---------- Funkce hry ----------
    class GameAction
    {
        public string Name, Title, State; public bool Desired; public int HoldMs;
        public static readonly List<GameAction> All = new List<GameAction>();
        static void Pair(string title, string onWord, string offWord, string on, string off, string state)
        {
            All.Add(new GameAction { Name = on, Title = title + ": " + onWord, State = state, Desired = true });
            All.Add(new GameAction { Name = off, Title = title + ": " + offWord, State = state, Desired = false });
        }
        static void One(string title, string name) { One(title, name, "", 0); }
        static void One(string title, string name, string state, int hold) { All.Add(new GameAction { Name = name, Title = title, State = state, Desired = true, HoldMs = hold }); }
        static GameAction()
        {
            Pair("Podvozek", "vysunout", "zasunout", "v_deploy_landing_system", "v_retract_landing_system", "gear");
            Pair("Napájení lodi", "zapnout", "vypnout", "v_power_set_on", "v_power_set_off", "power");
            Pair("Motory", "zapnout", "vypnout", "v_power_set_thrusters_on", "v_power_set_thrusters_off", "engines");
            Pair("Štíty", "zapnout", "vypnout", "v_power_set_shields_on", "v_power_set_shields_off", "shields");
            Pair("Zbraně", "zapnout", "vypnout", "v_power_set_weapons_on", "v_power_set_weapons_off", "weapons");
            Pair("Světla", "zapnout", "vypnout", "v_lights_on", "v_lights_off", "lights");
            Pair("VTOL", "zapnout", "vypnout", "v_vtol_on", "v_vtol_off", "vtol");
            Pair("Noční vidění", "zapnout", "vypnout", "v_light_amplification_on", "v_light_amplification_off", "night");
            Pair("Omezovač rychlosti", "zapnout", "vypnout", "v_ifcs_speed_limiter_on", "v_ifcs_speed_limiter_off", "limiter");
            Pair("Ochrana proti přetížení", "zapnout", "vypnout", "v_ifcs_gsafe_on", "v_ifcs_gsafe_off", "gsafe");
            Pair("Vyrovnání gravitace", "zapnout", "vypnout", "v_ifcs_gravity_compensation_on", "v_ifcs_gravity_compensation_off", "gravity");
            Pair("Křídla / transformace", "roztáhnout", "složit", "v_transform_deploy", "v_transform_retract", "transform");
            Pair("Hlavní režim", "NAV", "SCM", "v_master_mode_set_nav", "v_master_mode_set_scm", "nav");
            Pair("Zaměřování zbraní", "zamknout", "uvolnit", "v_weapon_gimbals_state_set_locked", "v_weapon_gimbals_state_set_unlocked", "");
            Pair("Let", "decoupled", "coupled", "auto_decoupled", "auto_coupled", "decoupled");
            One("Křídla / transformace: přepnout", "v_transform_cycle");
            One("Let: přepnout coupled / decoupled", "v_ifcs_vector_decoupling_toggle");
            One("Základní režim (řídí se páčkou NAV)", "auto_basic"); One("Kvantový režim (v SCM zapne NAV)", "auto_quantum");
            One("Obrazovka: let", "v_set_flight_mode", "op2", 0); One("Obrazovka: zbraně", "v_set_guns_mode", "op3", 0);
            One("Obrazovka: skenování", "v_set_scan_mode", "op6", 0); One("Obrazovka: kvantový skok", "v_set_quantum_mode", "op8", 0);
            One("Obrazovka: těžba", "v_set_mining_mode", "op7", 0); One("Obrazovka: salvage", "v_set_salvage_mode", "op11", 0);
            One("Obrazovka: tankování", "v_set_refuel_mode", "op9", 0);
            One("Připravit k letu", "v_flightready"); One("Požádat o přistání / odlet", "v_atc_request"); One("Požádat o nákladovou plochu", "v_atc_loading_area_request");
            One("Dokování: požádat", "v_toggle_docking_request"); One("Kvantový skok: spustit / zrušit", "v_toggle_qdrive_engagement");
            One("Radar: ping", "v_invoke_ping", "", 800); One("Sken: skenovat cíl", "v_scanning_trigger_scan", "", 3000);
            One("Sken: zúžit", "v_inc_scan_focus_level"); One("Sken: rozšířit", "v_dec_scan_focus_level");
            One("Těžba: modul 1", "v_mining_use_consumable1"); One("Těžba: modul 2", "v_mining_use_consumable2"); One("Těžba: modul 3", "v_mining_use_consumable3");
            One("Těžba: trvalý modul", "v_mining_use_permanent_modifier"); One("Těžba: laser lámání / sběr", "v_toggle_mining_laser_type"); One("Těžba: ODHODIT nestabilní náklad", "v_jettison_volatile_cargo");
            One("Salvage: paprsky dál od sebe", "v_salvage_increase_beam_spacing"); One("Salvage: paprsky blíž k sobě", "v_salvage_decrease_beam_spacing");
            One("Salvage: otočit osu paprsků", "v_salvage_toggle_beam_spacing_axis"); One("Salvage: další nástavec", "v_salvage_cycle_modifiers_focused");
            One("Salvage: rozpad (disintegrate)", "v_salvage_focus_disintegrate"); One("Salvage: lámání (fracture)", "v_salvage_focus_fracture");
            One("Salvage: všechny hlavy", "v_salvage_focus_all_heads"); One("Salvage: levá hlava", "v_salvage_focus_left"); One("Salvage: pravá hlava", "v_salvage_focus_right");
            One("Salvage: volné míření", "v_salvage_toggle_gimbal_mode"); One("Salvage: vycentrovat míření", "v_salvage_reset_gimbal");
            One("mobiGlas", "mobiglas"); One("Hvězdná mapa", "v_starmap"); One("Otřít hledí", "visor_wipe"); One("Zavolat cíl", "v_target_hail");
            One("Sledování hlavy: vycentrovat", "headtrack_recenter_device"); One("Zamávat", "emote_wave");
        }
        public static GameAction Find(string name) { return string.IsNullOrEmpty(name) ? null : All.Find(a => a.Name == name); }
    }

    enum GearState { Unknown = 0, Retracted = 1, Deploying = 2, Deployed = 3, Retracting = 4 }

    // Hlida shodu paky s podvozkem. Sam nikdy nic neposila, jen svetla a varovani.
    class GearGuard
    {
        public bool? Lever; // true = dole
        public bool Off; // uzivatel vypnul hlidani: kontrolky ukazuji jen skutecny podvozek
        public event Action Warn;
        DateTime grace, warnAt; bool known, warned; public bool Warned { get { return warned; } }
        readonly object gate = new object();

        public void LeverMoved(bool? down, DateTime now)
        {
            lock (gate) { if (down == Lever) return; Lever = down; warned = false; grace = now.AddSeconds(2.5); }
        }
        public void Commanded(bool ok, DateTime now) { lock (gate) grace = ok ? now.AddSeconds(2.5) : now; }

        // vraci LED: 7 zelena, 63 oranzova (zelena + cervena), 0 zhasnuto; cervena je vyhrazena pro raketu
        public byte Tick(GearState g, DateTime now)
        {
            bool fire = false; byte led;
            lock (gate)
            {
                if (g == GearState.Unknown || Lever == null) { known = false; warned = false; return 0; }
                if (!known) { known = true; if (grace < now.AddSeconds(1.5)) grace = now.AddSeconds(1.5); }
                if (g == GearState.Deploying || g == GearState.Retracting) { led = 63; grace = now.AddSeconds(0.5); }
                else if (Off || (g == GearState.Deployed) == Lever.Value) { led = (byte)(g == GearState.Deployed ? 7 : 0); warned = false; }
                else if (now < grace) led = 63;
                else
                {
                    if (!warned) { warned = true; fire = true; warnAt = now; }
                    led = (byte)(Sound.GearLight((now - warnAt).TotalMilliseconds) ? 63 : 0);
                }
            }
            if (fire) { var h = Warn; if (h != null) h(); }
            return led;
        }
    }

    // ---------- Oficialni telemetrie hry (gRPC na 127.0.0.1:2942, od Alpha 5.0) ----------
    class Telemetry
    {
        public int Port = 2942;
        public event Action<string, bool> Status;
        volatile string pass; // null = vypnuto
        volatile Grpc live;
        readonly object gate = new object();
        byte[] vehicle; DateTime vehicleAt, actorAt; bool seated = true; long opMode;
        int version;
        byte[] actorRaw, contractRaw, weaponsRaw, gameRaw; public readonly ConcurrentQueue<int> Events = new ConcurrentQueue<int>();
        public Snap Read()
        {
            Pb ship = Vehicle(); byte[] a, w, g, k;
            lock (gate) { bool fresh = (DateTime.UtcNow - actorAt).TotalSeconds < 10; a = fresh ? actorRaw : null; w = fresh ? weaponsRaw : null; g = fresh ? gameRaw : null; k = contractRaw; }
            return Snap.Read(ship, a == null ? null : new Pb(a), ship == null || w == null ? null : new Pb(w), g == null ? null : new Pb(g), k == null ? null : new Pb(k));
        }

        public void Start() { new Thread(Loop) { IsBackground = true }.Start(); }
        public void Configure(string p) { pass = p; Interlocked.Increment(ref version); lock (gate) { vehicle = null; actorRaw = null; } var g = live; if (g != null) g.Close(); }
        string lastText; int lastVersion = -1;
        void Say(string s, bool ok) { if (s == lastText && lastVersion == version) return; lastText = s; lastVersion = version; var h = Status; if (h != null) h(s, ok); }

        void Loop()
        {
            while (true)
            {
                int v = version; string p = pass;
                if (p == null) { Thread.Sleep(200); continue; }
                if (p == "") { Say("Chybí heslo ze hry", false); Thread.Sleep(200); continue; }
                int status = -1; bool any = false;
                try
                {
                    using (var g = new Grpc(Port, 0))
                    {
                        live = g;
                        if (v != version) continue;
                        Say("Připojuji se ke hře…", false);
                        g.Connected += delegate { Say("Hra připojena, čekám na loď", true); };
                        status = g.Call("TelemetryStream", new byte[0], p, delegate(byte[] m) { any = true; Frame(m); });
                    }
                }
                catch (Exception) { }
                finally { live = null; }
                lock (gate) { vehicle = null; actorRaw = null; }
                if (v != version) continue;
                if (status == 16) { Say("Hra odmítla heslo, vlož ho znovu", false); while (v == version) Thread.Sleep(200); continue; }
                Say(any ? "Spojení se hrou se přerušilo, zkouším znovu" : "Hra neběží nebo v ní není zapnutá telemetrie", false);
                for (int i = 0; i < 15 && v == version; i++) Thread.Sleep(200);
            }
        }

        public void Frame(byte[] m)
        {
            var root = new Pb(m);
            Pb actor = root.Sub(6);
            lock (gate)
            {
                if (actor != null) actorRaw = actor.ToArray();
                Pb we = root.Sub(4), ga = root.Sub(9), evs = root.Sub(5); if (we != null) weaponsRaw = we.ToArray(); if (ga != null) gameRaw = ga.ToArray();
                if (evs != null && Events.Count < 100) foreach (var e in evs.All(1)) Events.Enqueue((int)e.Int(1));
                if (actor != null) { Pb st = actor.Sub(2); if (st != null) { Pb tc = st.Sub(7), td = tc == null ? null : tc.Sub(2); if (tc == null) contractRaw = null; else if (td != null) contractRaw = td.ToArray(); seated = st.Int(LocomotionField) == LocomotionSeated; opMode = st.Int(5); actorAt = DateTime.UtcNow; } }
                Pb ve = root.Sub(3);
                if (ve != null) { Pb st = ve.Sub(2); vehicle = st == null ? null : st.ToArray(); vehicleAt = DateTime.UtcNow; }
            }
            Say(Vehicle() != null ? "Hra připojena, čtu stav lodi" : "Hra připojena, čekám na loď", true);
        }
        public const int LocomotionField = 1, LocomotionSeated = 3;

        Pb Vehicle()
        {
            lock (gate) return vehicle == null || !seated || (DateTime.UtcNow - vehicleAt).TotalSeconds > 3 ? null : new Pb(vehicle);
        }
        GearState Deploy(int field)
        {
            Pb v = Vehicle(); if (v == null) return GearState.Unknown;
            Pb f = v.Sub(8); if (f == null) return GearState.Unknown;
            f = f.Sub(1); if (f == null) return GearState.Unknown;
            long x = f.Int(field);
            return x >= 1 && x <= 4 ? (GearState)x : GearState.Unknown;
        }
        // Kontrolka lodi: 7 = radar, 9 = zasah, 10 = raketa; 0 = neznamo
        public int Lamp(int field) { Pb v = Vehicle(), a = v == null ? null : v.Sub(7); return a == null ? 0 : (int)a.Int(field); }
        static readonly string[] settingNames = { "", "ifcs_coupled", "ifcs_esp", "ifcs_gravity_compensation", "ifcs_g_safe", "ifcs_cruise_mode", "ifcs_spacebreak_enables_boost", "ifcs_speed_limiter", "ifcs_proximity_assist", "ifcs_proximity_assist_landing", "ifcs_stability", "ifcs_core", "advanced_hud_enabled_scm", "advanced_hud_enabled_nav", "advanced_hud_labels", "course_prediction", "ifcs_wind_compensation", "ifcs_g_safe_disabled_by_boost", "ifcs_command_behaviour", "flight_light_amplification" };
        // Vsechna nastaveni a stavy letu, ktere nejsou plynule cislo. null = nejsi v lodi.
        public Dictionary<string, long> FlightFlags()
        {
            Pb v = Vehicle(), f = v == null ? null : v.Sub(8); if (f == null) return null;
            var raw = new Dictionary<string, long>(); Pb st = f.Sub(1), se = f.Sub(2), ins = f.Sub(3), pw = v.Sub(9);
            if (se != null) se.Flags("nastaveni", 1, raw); if (st != null) st.Flags("stav", 0, raw); if (ins != null) ins.Flags("pristroje", 1, raw); if (pw != null) pw.Flags("proud", 0, raw);
            var named = new Dictionary<string, long>();
            foreach (var kv in raw)
            {
                var p = kv.Key.Split(new[] { '.' }); int n;
                if (p[0] == "nastaveni" && int.TryParse(p[1], out n) && n < settingNames.Length && settingNames[n] != "") named[settingNames[n] + (p.Length < 3 ? "" : p[2] == "1" ? ".enabled" : p[2] == "2" ? ".active" : "." + p[2])] = kv.Value;
                else named[kv.Key] = kv.Value;
            }
            return named;
        }
        public string FlightRaw() { Pb v = Vehicle(), f = v == null ? null : v.Sub(8); f = f == null ? null : f.Sub(1); return f == null ? "" : BitConverter.ToString(f.ToArray()); }
        public GearState Gear { get { return Deploy(2); } }

        public bool? State(string id)
        {
            if (id.StartsWith("op"))
                lock (gate) return opMode == 0 || !seated || (DateTime.UtcNow - actorAt).TotalSeconds > 3 ? (bool?)null : opMode == int.Parse(id.Substring(2));
            if (id == "gear" || id == "vtol" || id == "transform")
            {
                GearState d = Deploy(id == "gear" ? 2 : id == "vtol" ? 3 : 4);
                if (d == GearState.Unknown) return null;
                return d == GearState.Deployed || d == GearState.Deploying;
            }
            Pb v = Vehicle(); if (v == null || id == "") return null;
            if (id == "lights") return v.Int(5) != 0;
            if (id == "jump") { Pb q = v.Sub(13); return q != null && q.Int(1) == 4; }
            if (id == "nav") { Pb mm = v.Sub(12); long k = mm == null ? 0 : mm.Int(1); return k == 1 ? true : k == 2 ? (bool?)false : null; }
            if (id == "decoupled")
            {
                Pb fl = v.Sub(8), se = fl == null ? null : fl.Sub(2); if (se == null) return null;
                Pb co = se.Sub(1); return co == null || co.Int(2) == 0;
            }
            if (id == "night" || id == "limiter" || id == "gsafe" || id == "gravity")
            {
                Pb f = v.Sub(8), set = f == null ? null : f.Sub(2); if (set == null) return null;
                if (id == "night") return set.Int(19) != 0;
                Pb av = set.Sub(id == "limiter" ? 7 : id == "gsafe" ? 4 : 3);
                return av == null ? (bool?)null : av.Int(1) != 0 || av.Int(2) != 0;
            }
            Pb p = v.Sub(9); if (p == null) return null;
            int field = id == "power" ? 1 : id == "engines" ? 2 : id == "weapons" ? 3 : id == "shields" ? 8 : id == "sensors" ? 7 : id == "coolers" ? 4 : id == "life" ? 5 : id == "gravity" ? 0 : id == "gravgen" ? 6 : 0;
            return field == 0 ? (bool?)null : p.Int(field) != 0;
        }

        public string Trigger(string action) { return Trigger(action, 0); }
        public string Trigger(string action, int holdMs)
        {
            string p = pass;
            if (string.IsNullOrEmpty(p)) return "chybí heslo ze hry";
            byte[] name = Encoding.ASCII.GetBytes(action);
            var rq = new List<byte> { 0x0A, (byte)name.Length }; rq.AddRange(name);
            if (holdMs > 0) { rq.Add(0x10); int hv = holdMs; while (hv >= 128) { rq.Add((byte)(hv % 128 + 128)); hv /= 128; } rq.Add((byte)hv); }
            byte[] req = rq.ToArray();
            long result = -1; int st;
            try
            {
                using (var g = new Grpc(Port, 3000 + holdMs)) st = g.Call("TriggerGameAction", req, p, delegate(byte[] m) { result = new Pb(m).Int(1); });
            }
            catch (SocketException) { return "hra není připojená"; }
            catch (IOException) { return "hra neodpověděla"; }
            if (st == 16) return "hra odmítla heslo";
            switch (result)
            {
                case 1: return null;
                case 2: return "tuhle funkci hra nezná";
                case 3: return "teď není k dispozici (nesedíš v lodi?)";
                case 4: return "moc rychle po sobě, vrať páčku a zkus to za chvíli";
                case 5: return "hra akci odmítla";
                case 7: return "v téhle situaci to hra nedovolí";
            }
            return "zkontroluj, že je ve hře zapnuté Game Telemetry Actions (kód " + st + ")";
        }
    }

    // Cteni protobuf zprav: jen to, co potrebujeme
    class Pb
    {
        readonly byte[] b; readonly int start, end;
        public Pb(byte[] data) : this(data, 0, data.Length) { }
        Pb(byte[] data, int s, int e) { b = data; start = s; end = e; }
        public byte[] ToArray() { var r = new byte[end - start]; Array.Copy(b, start, r, 0, r.Length); return r; }
        ulong Varint(ref int i)
        {
            ulong v = 0; int sh = 0;
            while (i < end && sh < 64) { byte x = b[i++]; v |= (ulong)(x & 0x7F) << sh; if (x < 128) return v; sh += 7; }
            throw new InvalidDataException();
        }
        bool Find(int field, int wire, out int s, out int e, out ulong val)
        {
            bool ok = false; s = e = 0; val = 0; int i = start;
            while (i < end)
            {
                ulong tag = Varint(ref i); int f = (int)(tag >> 3), w = (int)(tag & 7), s0 = i; ulong v = 0;
                if (w == 0) v = Varint(ref i);
                else if (w == 1) i += 8;
                else if (w == 5) i += 4;
                else if (w == 2) { ulong len = Varint(ref i); if (len > (ulong)(end - i)) throw new InvalidDataException(); s0 = i; i += (int)len; }
                else throw new InvalidDataException();
                if (f == field && w == wire) { ok = true; s = s0; e = i; val = v; }
            }
            return ok;
        }
        // cislo float (4 bajty) nebo double (8 bajtu); kdyz chybi, vrati nahradu
        public double Num(int field, double missing)
        {
            int s, e; ulong v;
            if (Find(field, 5, out s, out e, out v) && s + 4 <= end) return BitConverter.ToSingle(b, s);
            if (Find(field, 1, out s, out e, out v) && s + 8 <= end) return BitConverter.ToDouble(b, s);
            return missing;
        }
        public string Str(int field) { int s, e; ulong v; return Find(field, 2, out s, out e, out v) ? Encoding.UTF8.GetString(b, s, e - s) : ""; }
        public List<Pb> All(int field)
        {
            var l = new List<Pb>(); int i = start;
            while (i < end)
            {
                ulong tag = Varint(ref i); int w = (int)(tag & 7);
                if (w == 0) Varint(ref i); else if (w == 1) i += 8; else if (w == 5) i += 4;
                else if (w == 2) { ulong len = Varint(ref i); if (len > (ulong)(end - i)) throw new InvalidDataException(); if ((int)(tag >> 3) == field) l.Add(new Pb(b, i, i + (int)len)); i += (int)len; }
                else throw new InvalidDataException();
            }
            return l;
        }
        // Rozbali celociselna pole (zapnuto/vypnuto, stavy) i z vnorenych zprav; desetinna cisla a texty vynecha
        public void Flags(string path, int depth, Dictionary<string, long> to)
        {
            int i = start;
            while (i < end)
            {
                ulong tag = Varint(ref i); int w = (int)(tag & 7); string key = path + "." + (tag >> 3);
                if (w == 0) to[key] = (long)Varint(ref i); else if (w == 1) i += 8; else if (w == 5) i += 4;
                else if (w == 2) { ulong len = Varint(ref i); if (len > (ulong)(end - i)) return; var sub = new Pb(b, i, i + (int)len); i += (int)len; if (depth > 0) sub.Flags(key, depth - 1, to); }
                else return;
            }
        }
        public Pb Sub(int field) { int s, e; ulong v; return Find(field, 2, out s, out e, out v) ? new Pb(b, s, e) : null; }
        public long Int(int field) { int s, e; ulong v; return Find(field, 0, out s, out e, out v) ? (long)v : 0; }
    }

    // Minimalni gRPC klient pres nesifrovane HTTP/2 (.NET ve Windows ho sam neumi). Jedno volani = jedno spojeni.
    class Grpc : IDisposable
    {
        readonly TcpClient tcp = new TcpClient(); readonly NetworkStream net; readonly int port;
        public event Action Connected;
        public Grpc(int p, int timeoutMs)
        {
            port = p; tcp.NoDelay = true; tcp.Connect("127.0.0.1", p);
            if (timeoutMs > 0) { tcp.ReceiveTimeout = timeoutMs; tcp.SendTimeout = timeoutMs; }
            net = tcp.GetStream();
        }
        public void Close() { try { tcp.Close(); } catch { } }
        public void Dispose() { Close(); }

        void Send(int type, int flags, int stream, byte[] p)
        {
            var f = new byte[9 + p.Length];
            f[0] = (byte)(p.Length >> 16); f[1] = (byte)(p.Length >> 8); f[2] = (byte)p.Length;
            f[3] = (byte)type; f[4] = (byte)flags; f[8] = (byte)stream;
            p.CopyTo(f, 9); net.Write(f, 0, f.Length);
        }
        byte[] Read(int n)
        {
            var r = new byte[n]; int at = 0;
            while (at < n) { int k = net.Read(r, at, n - at); if (k <= 0) throw new IOException("konec spojeni"); at += k; }
            return r;
        }
        static void Str(List<byte> o, string s)
        {
            if (s.Length < 127) o.Add((byte)s.Length);
            else { o.Add(127); int r = s.Length - 127; while (r >= 128) { o.Add((byte)(r % 128 + 128)); r /= 128; } o.Add((byte)r); }
            o.AddRange(Encoding.ASCII.GetBytes(s));
        }
        static byte[] U32(int v) { return new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v }; }

        // Vraci gRPC status (0 = OK, 16 = spatne heslo, -1 = neznamy)
        public int Call(string method, byte[] request, string pass, Action<byte[]> onMessage)
        {
            byte[] pre = Encoding.ASCII.GetBytes("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n");
            net.Write(pre, 0, pre.Length);
            Send(4, 0, 0, new byte[] { 0, 1, 0, 0, 0, 0, 0, 2, 0, 0, 0, 0 }); // bez tabulky hlavicek, bez push
            var h = new List<byte>();
            string[] hd = { ":method", "POST", ":scheme", "http", ":path", "/sc.game.telemetry.v1.GameTelemetryService/" + method, ":authority", "127.0.0.1:" + port,
                            "content-type", "application/grpc", "te", "trailers", "user-agent", "MEKTOS/1", "authorization", "Bearer " + pass };
            for (int i = 0; i < hd.Length; i += 2) { h.Add(0x10); Str(h, hd[i]); Str(h, hd[i + 1]); }
            Send(1, 4, 1, h.ToArray());
            var body = new byte[request.Length + 5];
            U32(request.Length).CopyTo(body, 1); request.CopyTo(body, 5);
            Send(0, 1, 1, body);

            var data = new List<byte>(); bool told = false; int status = -1;
            while (true)
            {
                byte[] f = Read(9);
                int len = f[0] << 16 | f[1] << 8 | f[2], type = f[3], flags = f[4], stream = (f[5] & 0x7F) << 24 | f[6] << 16 | f[7] << 8 | f[8];
                if (len > 1 << 20) throw new IOException("prilis velky ramec");
                byte[] p = Read(len);
                if (type == 4 && (flags & 1) == 0) Send(4, 1, 0, new byte[0]);
                else if (type == 6 && (flags & 1) == 0) Send(6, 1, 0, p);
                else if (type == 7) { if (stream == 0) throw new IOException("GOAWAY"); }
                else if (type == 3 && stream == 1) return status;
                else if ((type == 1 || type == 9) && stream == 1)
                {
                    int s = FindStatus(p); if (s >= 0) status = s;
                    if (type == 1 && (flags & 1) == 0 && !told) { told = true; var c = Connected; if (c != null) c(); }
                    if (type == 1 && (flags & 1) != 0) return status;
                }
                else if (type == 0 && stream == 1)
                {
                    int off = 0, end = len;
                    if ((flags & 8) != 0) { off = 1; end -= p[0]; }
                    for (int i = off; i < end; i++) data.Add(p[i]);
                    while (data.Count >= 5)
                    {
                        int ml = data[1] << 24 | data[2] << 16 | data[3] << 8 | data[4];
                        if (ml < 0 || ml > 1 << 24) throw new IOException("vadna zprava");
                        if (data.Count < 5 + ml) break;
                        var m = data.GetRange(5, ml).ToArray(); data.RemoveRange(0, 5 + ml);
                        onMessage(m);
                    }
                    if ((flags & 1) != 0) return status;
                    if (len > 0) { Send(8, 0, 0, U32(len)); Send(8, 0, 1, U32(len)); }
                }
            }
        }
        // Hleda "grpc-status" v hlavickach (prosty text, nebo Huffman podle RFC 7541)
        static readonly byte[] plain = Encoding.ASCII.GetBytes("grpc-status"), huff = { 0x9A, 0xCA, 0xC8, 0xB2, 0x12, 0x34, 0xDA, 0x8F };
        static int FindStatus(byte[] p)
        {
            foreach (var key in new[] { plain, huff })
                for (int i = 0; i + key.Length + 1 < p.Length; i++)
                {
                    int k = 0; while (k < key.Length && p[i + k] == key[k]) k++;
                    if (k < key.Length) continue;
                    int at = i + key.Length, n = p[at] & 0x7F; bool hf = (p[at] & 0x80) != 0;
                    if (n < 1 || n > 2 || at + n >= p.Length) continue;
                    if (!hf) { int v; if (int.TryParse(Encoding.ASCII.GetString(p, at + 1, n), out v)) return v; continue; }
                    int bits = p[at + 1] << 8 | (n > 1 ? p[at + 2] : 0xFF), have = n * 8, res = 0; // cislice: 0-2 = 5 bitu, 3-9 = 6 bitu
                    while (have >= 5)
                    {
                        int a = (bits >> 11) & 31, b6 = (bits >> 10) & 63;
                        if (a <= 2) { res = res * 10 + a; bits = (bits << 5 | 31) & 0xFFFF; have -= 5; }
                        else if (have >= 6 && b6 >= 0x19 && b6 <= 0x1F) { res = res * 10 + b6 - 0x16; bits = (bits << 6 | 63) & 0xFFFF; have -= 6; }
                        else break;
                    }
                    return res;
                }
            return -1;
        }
    }

    // ---------- Jadro: zmena stavu panelu -> stisky ----------
    class Engine
    {
        readonly IOutput output; readonly GearGuard guard;
        readonly Func<bool> gameFocused;
        readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
        readonly Dictionary<string, Action> held = new Dictionary<string, Action>();
        int? last; int knob, knobTurn; string layer = "OFF";
        public int CheckMs = 2000, WingMs = 4000; int wingTurn; bool? wingsSeen; // co si pamatujeme u lodi, ktera polohu kridel nehlasi
        public event Action<string> LayerChanged; public event Action Failed;
        const int KnobMask = 0x3E000;
        public volatile Settings Cfg;
        public volatile bool Paused;
        public event Action<string> Log;

        public Engine(IOutput o, Settings s, Func<bool> focused, GearGuard g)
        {
            output = o; guard = g; Cfg = s; gameFocused = focused;
            new Thread(delegate()
            {
                foreach (var a in queue.GetConsumingEnumerable())
                    try { a(); } catch (Exception ex) { Say("Chyba: " + ex.Message); }
            }) { IsBackground = true }.Start();
        }
        void Say(string s) { var h = Log; if (h != null) h(s); }

        // Odlozena akce bez blokovani vlaken
        static readonly HashSet<System.Threading.Timer> timers = new HashSet<System.Threading.Timer>();
        static void After(int ms, Action a)
        {
            System.Threading.Timer t = null;
            lock (timers)
            {
                t = new System.Threading.Timer(delegate { lock (timers) { timers.Remove(t); t.Dispose(); } a(); }, null, ms, Timeout.Infinite);
                timers.Add(t);
            }
        }

        public void Reset() { queue.Add(delegate { last = null; ReleaseAll(); }); }
        public void ReleaseHeld() { queue.Add(ReleaseAll); }
        void ReleaseAll() { foreach (var r in new List<Action>(held.Values)) r(); held.Clear(); }
        public void Flush() { using (var e = new ManualResetEvent(false)) { queue.Add(delegate { e.Set(); }); e.WaitOne(3000); } }
        public void State(int state) { queue.Add(delegate { Process(state); }); }
        public void Test(Row r) { queue.Add(delegate { Fire(r, true); }); }

        // jeden stisk klavesy z druhe obrazovky; "" = odeslano, jinak duvod
        public string Tap(KeyCombo c, int ms)
        {
            if (Paused) return "Program je pozastavený.";
            if (!gameFocused()) return "Hra není na PC v popředí, klikni do ní.";
            queue.Add(delegate
            {
                foreach (int k in c.Codes) { output.Key(k, true); if (c.Codes.Count > 1) Thread.Sleep(15); }
                Thread.Sleep(ms); for (int i = c.Codes.Count - 1; i >= 0; i--) output.Key(c.Codes[i], false); Thread.Sleep(30);
            });
            return "";
        }

        void Process(int state)
        {
            int turned = state & KnobMask;
            if (last == null) { if (turned != 0) { knob = turned; SetLayer(); } }
            else if (turned != 0 && turned != knob)
            {
                int my = ++knobTurn;
                if (Cfg.KnobMs <= 0) { knob = turned; SetLayer(); }
                else
                {
                    After(Cfg.KnobMs, delegate
                    {
                        queue.Add(delegate { if (my != knobTurn || last == null) return; knob = turned; SetLayer(); Apply((last.Value & ~KnobMask) | knob); });
                    });
                }
            }
            else if (turned == knob) knobTurn++; // vratil se drive, nez se poloha ustalila
            Apply((state & ~KnobMask) | knob);
        }

        void SetLayer()
        {
            string[] n = { "OFF", "R", "L", "BOTH", "START" };
            for (int i = 0; i < 5; i++) if ((knob >> (13 + i) & 1) == 1) layer = n[i];
            var h = LayerChanged; if (h != null) h(layer);
        }

        void Apply(int state)
        {
            int? prev = last;
            last = state;
            if (prev == null) return; // prvni stav je vychozi poloha, nic se neposila
            foreach (var r in Cfg.Rows)
            {
                bool was = r.IsActive(prev.Value), now = r.IsActive(state);
                if (was && !now)
                {
                    Action release;
                    if (held.TryGetValue(r.Id, out release)) { release(); held.Remove(r.Id); }
                }
            }
            foreach (var r in Cfg.Rows)
                if (!r.IsActive(prev.Value) && r.IsActive(state)) Fire(r, false);
        }

        // Poloha packy, ktera ma v tehle vrstve na starosti NAV/SCM (null = zadna ji nema)
        bool? NavSwitch() { return SwitchOn("nav"); }
        public bool? SwitchOn(string state)
        {
            int? last = this.last;
            if (last == null) return null;
            foreach (var r in Cfg.Rows)
            {
                if (r.Bit > 12 || !r.IsActive(last.Value)) continue;
                var a = GameAction.Find(Cfg.Layout.Get(layer, r.Id));
                if (a != null && a.State == state) return a.Desired;
            }
            return null;
        }

        void FireGame(Row r, string label)
        {
            var a = GameAction.Find(Cfg.Layout.Get(layer, r.Id));
            if (a == null) { Say(label + ": bez funkce"); return; }
            Run(a, label);
        }
        // povel hlasem, stejna cesta jako paka na panelu
        public void Do(GameAction a, string label)
        {
            queue.Add(delegate
            {
                if (Paused) { Say(label + " (pozastaveno)"); return; }
                if (Cfg.Mode != OutMode.Game) { Say(label + ": jde jen při přímém spojení se hrou"); return; }
                if (a.State == "gear" && guard.Lever != null) { Say(label + ": podvozek ovládá páka na panelu"); return; }
                Run(a, label);
            });
        }
        void Run(GameAction a, string label)
        {
            // hra ma v NAV a SCM jine obrazovky, vybere se ta, ktera existuje; porad jeden povel na jeden pohyb
            if (a.Name == "auto_basic")
            {
                string pick = "v_set_guns_mode";
                if (output.GameState("nav") == true)
                {
                    pick = "v_set_flight_mode";
                    if (NavSwitch() == false) // NAV zapnul knoflik v poloze L, packa je dole: navrat na OFF ho zase vypne
                    {
                        if (output.GameState("jump") == true) Say("Probíhá kvantový skok, NAV nechávám zapnutý. Po skoku otoč knoflíkem na OFF znovu.");
                        else pick = "v_master_mode_set_scm";
                    }
                }
                a = GameAction.Find(pick);
            }
            else if (a.Name == "auto_quantum") a = GameAction.Find(output.GameState("nav") == false ? "v_master_mode_set_nav" : "v_set_quantum_mode");
            bool gear = a.State == "gear";
            bool wings = a.State == "transform";
            bool? now = output.GameState(a.State); bool blind = wings && now == null;
            if (blind) now = wingsSeen;
            // Preskocit povel smi jen podvozek (dohoda s pakou), decoupled a kridla (funguje u nich jen prepinac).
            // Ostatni povely jsou prime zapnout/vypnout a poslou se vzdy: napr. napajeni hra hlasi jako zapnute, i kdyz je vypnute.
            if (now == a.Desired && (gear || a.State == "decoupled" || wings)) { Say(label + ": " + a.Title + (blind ? " – podle paměti už tak jsou, nic neposláno" : " – loď už v tomhle stavu je, srovnáno")); return; }
            // hra ma pro tohle funkcni jen prepinaci povel, spravny smer hlida precteny stav vyse
            string err = output.Action(a.State == "decoupled" ? GameAction.Find("v_ifcs_vector_decoupling_toggle") : wings ? GameAction.Find("v_transform_cycle") : a);
            if (gear) guard.Commanded(err == null, DateTime.UtcNow);
            else if (err != null) { var h = Failed; if (h != null) h(); }
            Say(label + " → " + a.Title + (err == null ? "" : " – NEPROVEDENO: " + err));
            if (err == null && wings)
            {
                if (blind)
                {
                    wingsSeen = a.Desired;
                    string before = output.Raw(); if (before != "") After(8000, delegate { Program.Trace("kridla, stav letu pred/po: " + before + " / " + output.Raw()); });
                }
                else
                {
                    int turn = ++wingTurn;
                    After(WingMs, delegate
                    {
                        if (turn != wingTurn || output.GameState("transform") != !a.Desired) return;
                        Say("Křídla se nepohnula: " + a.Title + ". Vrať páčku a zkus to znovu.");
                        var h = Failed; if (h != null) h();
                    });
                }
            }
            if (err == null && a.State.StartsWith("op"))
            {
                int my = knobTurn;
                After(CheckMs, delegate
                {
                    if (my != knobTurn || output.GameState(a.State) != false) return;
                    bool? nav = output.GameState("nav"); string cur = "";
                    foreach (var x in GameAction.All) if (x.State.StartsWith("op") && output.GameState(x.State) == true) cur = x.Title;
                    Say("Hra na „" + a.Title + "“ nepřepnula. Teď: " + (cur == "" ? "jiný režim" : cur) + ", " + (nav == null ? "NAV/SCM neznámé" : nav.Value ? "NAV" : "SCM") + ". Loď to neumí, nebo přepni páčku NAV a cvakni knoflíkem znovu.");
                    var h = Failed; if (h != null) h();
                });
            }
        }

        void Fire(Row r, bool test)
        {
            string label = r.Control + " " + r.Position;
            if (Paused && !test)
            {
                var pa = GameAction.Find(Cfg.Layout.Get(layer, r.Id));
                if (Cfg.Mode == OutMode.Game && pa != null && pa.State == "transform") { wingsSeen = pa.Desired; Say(label + " (pozastaveno): zapamatováno, že křídla jsou " + (pa.Desired ? "roztažená" : "složená")); }
                else Say(label + " (pozastaveno)");
                return;
            }
            var cfg = Cfg;
            Action down, up; string what;
            if (cfg.Mode == OutMode.Game) { FireGame(r, label); return; }
            {
                KeyCombo c;
                if (r.Keys == "" || !KeyCombo.TryParse(r.Keys, out c)) { Say(label + ": bez klávesy"); return; }
                if (cfg.OnlyInGame && !gameFocused()) { Say(label + ": hra není v popředí, neposláno"); return; }
                down = delegate { foreach (int k in c.Codes) { output.Key(k, true); if (c.Codes.Count > 1) Thread.Sleep(15); } };
                up = delegate { for (int i = c.Codes.Count - 1; i >= 0; i--) output.Key(c.Codes[i], false); };
                what = "klávesa " + r.Keys;
            }
            down();
            if (r.Hold && !test) { held[r.Id] = up; what += " (drženo)"; }
            else { Thread.Sleep(cfg.TapMs); up(); Thread.Sleep(30); }
            Say(label + " → " + what);
        }
    }

    // ---------- USB panel ----------
    class Panel
    {
        public event Action<int> StateChanged;
        public event Action<bool> Connected;
        IntPtr ctl = Native.INVALID; int featureLen = 2;
        readonly object gate = new object();

        bool traced, failed;
        public void Start() { new Thread(Loop) { IsBackground = true }.Start(); new Thread(Dim) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start(); }

        void Loop()
        {
            while (true)
            {
                try { RunOnce(); } catch (Exception ex) { if (!failed) Program.Trace("panel: " + ex); failed = true; }
                Thread.Sleep(1500);
            }
        }

        void RunOnce()
        {
            if (!traced && !failed) Program.Trace("hledam panel");
            string path = Native.FindHid("vid_06a3&pid_0d67");
            if (!traced) Program.Trace(path == null ? "panel nenalezen" : "panel nalezen");
            traced = true;
            if (path == null) return;
            IntPtr rd = Native.Open(path);
            if (rd == Native.INVALID) return;
            IntPtr c = Native.Open(path);
            try
            {
                int inLen = 4, fLen = 2;
                Program.Trace("panel otevren"); Native.Caps(rd, ref inLen, ref fLen);
                Program.Trace("delky zprav " + inLen + "/" + fLen);
                lock (gate) { ctl = c; featureLen = fLen; }
                var h = Connected; if (h != null) h(true);
                var buf = new byte[inLen];
                if (c != Native.INVALID && Native.HidD_GetInputReport(c, buf, inLen)) Report(buf);
                int n;
                while (Native.ReadFile(rd, buf, inLen, out n, IntPtr.Zero)) if (n >= 4) Report(buf);
            }
            finally
            {
                lock (gate) ctl = Native.INVALID;
                Native.CloseHandle(rd);
                if (c != Native.INVALID) Native.CloseHandle(c);
                var h = Connected; if (h != null) h(false);
            }
        }
        void Report(byte[] b)
        {
            int s = Decode(b);
            if ((s & Map.ValidStateMask) == 0 && s == 0) return; // prazdna odpoved
            var h = StateChanged; if (h != null) h(s);
        }
        public static int Decode(byte[] b) { return b[1] | (b[2] << 8) | ((b[3] & 0x0F) << 16); }

        // bity: 1,2,4 = zelena N,L,R; 8,16,32 = cervena N,L,R
        public void Leds(byte bits, int jas = 0)
        {
            wanted = bits | jas << 8; int a, b, c; Split(wanted, Level, out a, out b, out c); if (b == 0 && c == 0) Send((byte)a);
            wake.Set();
        }
        // rozdeli kontrolky na plne, tlumene a nejslabsi; jas 0 = podle spolecneho nastaveni
        public static void Split(int w, int level, out int full, out int dim, out int weak)
        {
            full = dim = weak = 0; if (level == 3) return;
            for (int i = 0; i < 3; i++) { int m = w & 9 << i, j = w >> 8 + i * 2 & 3, lv = j == 0 ? level : j - 1; if (lv == 0) full |= m; else if (lv == 1) dim |= m; else weak |= m; }
        }
        bool Send(byte bits)
        {
            lock (gate)
            {
                if (ctl == Native.INVALID) return false;
                var b = new byte[Math.Max(2, featureLen)];
                b[1] = bits;
                return Native.HidD_SetFeature(ctl, b, b.Length);
            }
        }

        // Panel umi kontrolky jen zapnout a vypnout. Nizsi jas = velmi rychle blikani.
        public volatile int Level; volatile int wanted; public event Action<string> Note;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        void Dim()
        {
            while (true)
            {
                wake.WaitOne();
                int full, dim, weak; Split(wanted, Level, out full, out dim, out weak); if (dim == 0 && weak == 0) continue;
                Native.timeBeginPeriod(1);
                try
                {
                    var sw = Stopwatch.StartNew(); int n = 0;
                    while (true)
                    {
                        Split(wanted, Level, out full, out dim, out weak); if (dim == 0 && weak == 0) break;
                        bool ok = Send((byte)(full | dim | weak)); if (dim != 0) { if (weak != 0) ok &= Send((byte)(full | dim)); Thread.Sleep(1); }
                        ok &= Send((byte)full);
                        if (!ok) { Thread.Sleep(300); sw.Restart(); n = 0; continue; }
                        Thread.Sleep(dim != 0 ? 2 : 4);
                        if (++n == 400)
                        {
                            double ms = sw.Elapsed.TotalMilliseconds / n; sw.Restart(); n = 0;
                            if (!noted) { noted = true; var h = Note; if (h != null) h("Tlumení kontrolek: jeden cyklus " + ms.ToString("0.0") + " ms" + (ms > 16 ? ", může být vidět blikání" : "")); }
                        }
                    }
                }
                finally { Native.timeEndPeriod(1); }
                int last; do { last = wanted; Split(last, Level, out full, out dim, out weak); Send((byte)full); } while (last != wanted);
            }
        }
        bool noted;
    }

    static class Native
    {
        public static readonly IntPtr INVALID = new IntPtr(-1);
        [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] public struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public UNION u; }
        [StructLayout(LayoutKind.Sequential)] struct IfData { public int cbSize; public Guid g; public int flags; public IntPtr res; }

        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] i, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int MessageBoxW(IntPtr w, string text, string title, uint type);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr w, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr w, string app, string ids);
        [DllImport("winmm.dll", EntryPoint = "PlaySoundW")] public static extern bool PlaySound(IntPtr data, IntPtr module, uint flags);
        [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint ms);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
        [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadLibrary(string p);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] public static extern IntPtr GetProcAddress(IntPtr h, string n);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFile(string p, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool ReadFile(IntPtr h, byte[] b, int n, out int read, IntPtr ov);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")][return: MarshalAs(UnmanagedType.U1)] public static extern bool HidD_SetFeature(IntPtr h, byte[] b, int n);
        [DllImport("hid.dll")][return: MarshalAs(UnmanagedType.U1)] public static extern bool HidD_GetInputReport(IntPtr h, [In, Out] byte[] b, int n);
        [DllImport("hid.dll")][return: MarshalAs(UnmanagedType.U1)] static extern bool HidD_GetPreparsedData(IntPtr h, out IntPtr d);
        [DllImport("hid.dll")][return: MarshalAs(UnmanagedType.U1)] static extern bool HidD_FreePreparsedData(IntPtr d);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr d, [Out] ushort[] caps);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref IfData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref IfData d, IntPtr det, int size, out int need, IntPtr info);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);

        public static string ForegroundProcess()
        {
            uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            if (pid == 0) return "";
            try { using (var p = Process.GetProcessById((int)pid)) return p.ProcessName; } catch { return ""; }
        }
        public static IntPtr Open(string path)
        {
            IntPtr h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            return h != INVALID ? h : CreateFile(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        }
        public static void Caps(IntPtr h, ref int inLen, ref int featLen)
        {
            IntPtr d;
            if (!HidD_GetPreparsedData(h, out d)) return;
            var c = new ushort[32];
            HidP_GetCaps(d, c);
            HidD_FreePreparsedData(d);
            if (c[2] >= 4) inLen = c[2];
            if (c[4] >= 2) featLen = c[4];
        }
        public static List<string> HidPaths()
        {
            var list = new List<string>();
            Guid g; HidD_GetHidGuid(out g);
            IntPtr s = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (s == INVALID) return list;
            try
            {
                for (int i = 0; ; i++)
                {
                    var d = new IfData(); d.cbSize = Marshal.SizeOf(typeof(IfData));
                    if (!SetupDiEnumDeviceInterfaces(s, IntPtr.Zero, ref g, i, ref d)) break;
                    int need; SetupDiGetDeviceInterfaceDetail(s, ref d, IntPtr.Zero, 0, out need, IntPtr.Zero);
                    if (need <= 0) continue;
                    IntPtr m = Marshal.AllocHGlobal(need);
                    try
                    {
                        Marshal.WriteInt32(m, IntPtr.Size == 8 ? 8 : 6);
                        int x;
                        if (SetupDiGetDeviceInterfaceDetail(s, ref d, m, need, out x, IntPtr.Zero))
                            list.Add(Marshal.PtrToStringUni(new IntPtr(m.ToInt64() + 4)));
                    }
                    finally { Marshal.FreeHGlobal(m); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(s); }
            return list;
        }
        public static string FindHid(string idPart)
        {
            return HidPaths().Find(p => p.ToLowerInvariant().Contains(idPart));
        }
    }

    // ---------- Okno ----------
    // ---------- Zvuk: vlastni tony pres bezny zvukovy vystup (Console.Beep casto neni slyset) ----------
    static class Sound
    {
        static readonly object gate = new object();
        const int Rate = 44100;
        public static volatile int Volume = 25; // 0-100
        // pomer zvuku a hlasu, volba zvuku a hlasu pro jednotliva upozorneni
        public static double ToneGain = 1, VoiceGain = 1; public static Func<string, AlertSet> Rule = delegate { return new AlertSet(); };
        static short[] Spoken(string id) { var v = Voice.Get(id); if (v == null || VoiceGain >= 1) return v; if (VoiceGain <= 0) return null; var o = new short[v.Length]; for (int i = 0; i < o.Length; i++) o[i] = (short)(v[i] * VoiceGain * VoiceGain); return o; }
        static readonly int[] SinkTones = { 0, 40, 950, 90, 0, 40, 760, 130, 0, 60 }, AirTones = { 1500, 70, 0, 50, 1500, 70, 0, 50, 1500, 70, 0, 60 }, GearTones = { 0, 60, 1000, 170, 0, 80, 1000, 170, 0, 80, 1000, 170, 0, 120 }, RadarTones = { 0, 60, 900, 160, 0, 40, 600, 260, 0, 120 }, DingTones = { 0, 60, 880, 140, 1175, 260, 0, 100 }, NoTones = { 0, 60, 420, 280, 0, 60 };
        // puvodni zvuk upozorneni bez hlasu, aby sel pouzit i u jineho; null = zadny nema
        public static short[] Original(string id)
        {
            if (id == "shields" || id == "hull50" || id == "hull25") return HitSound(id, null).ToArray(); if (id == "pullup" || id == "toolow") return GroundSound(id == "pullup", null).ToArray();
            int[] t = id == "lock" ? LockTones : id == "missile" ? new[] { 680, 190, 0, 130, 680, 190, 0, 130, 680, 190, 0, 130, 680, 190, 0, 130 } : id == "sinkrate" ? SinkTones : id == "suffocating" ? AirTones : id == "gear" ? GearTones : id == "radar" ? RadarTones : id == "refinery" ? DingTones : id == "refused" ? NoTones : null;
            return t == null ? null : Tones(t).ToArray();
        }
        // Hotove upozorneni: alarm, hlas, od ktereho vzorku hlas zni, a oboji dohromady
        public class Mixed { public List<short> All, Tone; public short[] Say; public int At; public bool Loop; }
        // zesileni; nad 100 % se spicky zakulati, aby zvuk nechrcel
        static short[] Loud(short[] v, double g) { if (v == null || g == 1) return v; var o = new short[v.Length]; for (int i = 0; i < o.Length; i++) { double x = v[i] * g, a = Math.Abs(x); if (g > 1 && a > 20000) x = Math.Sign(x) * (20000 + 12000 * Math.Tanh((a - 20000) / 12000)); o[i] = (short)x; } return o; }
        public const int Lead = Rate * 40 / 1000;
        public static Mixed Compose(string id, AlertSet a) { return Compose(id, a, Spoken(id)); }
        public static Mixed Compose(string id, AlertSet a, short[] voice)
        {
            var m = new Mixed { Loop = id == "missile", Say = a.Mute || a.VoiceVol == 0 ? null : Loud(voice, a.VoiceVol * a.VoiceVol / 10000.0) }; string t = a.Tone; int say = m.Say == null ? 0 : m.Say.Length, ms = a.At < 0 ? -1 : (int)((long)a.At * Rate / 1000);
            var src = t == "" || t == "-" ? null : t.StartsWith("@") ? Original(t.Substring(1)) : Loud(ToneBank.Get(t), ToneGain * ToneGain); bool own = t == "" || t != "-" && src == null; if (own) src = Original(id); // kdyz soubor zmizel, hraje puvodni
            src = a.ToneVol == 0 ? null : Loud(src, a.ToneVol * a.ToneVol / 10000.0); if (src == null && m.Say == null) return null; var o = new List<short>();
            if (m.Loop) // raketa: cele kusy dokola, aby smycka nelupla
            {
                m.At = ms < 0 ? Rate / 4 : ms; int need = Math.Max(Rate * 5 / 2, say == 0 ? 0 : m.At + say + Rate / 4); if (src == null) o.AddRange(new short[need]); else do Put(o, src, src.Length); while (o.Count < need);
            }
            else if (own && src != null && ms < 0) // puvodni zvuky maji hlas za tonem, varovani pred zemi uprostred
            {
                m.At = id == "pullup" ? 3 * (Rate * 75 / 1000 + Rate * 20 / 1000) + Lead : id == "toolow" ? 3 * (Rate * 45 / 1000 + Rate * 30 / 1000) + Lead : src.Length; o.AddRange(src); if (m.At < src.Length) o.InsertRange(m.At, new short[say]);
            }
            else { o.AddRange(new short[Lead]); if (src != null) Put(o, src, Math.Min(src.Length, Rate * 5 / 2)); m.At = ms >= 0 ? Lead + ms : src == null ? Lead : Math.Min(o.Count, Rate / 2); }
            m.All = new List<short>(o); Mix(m.All, m.Say, m.At); if (o.Count < m.All.Count) o.AddRange(new short[m.All.Count - o.Count]); m.Tone = o; return m;
        }
        static void Put(List<short> o, short[] v, int n) { for (int i = 0; i < n; i++) o.Add((short)(v[i] * Math.Min(1, (n - 1 - i) / 130.0))); }
        // prehraje upozorneni tak, jak je nastavene
        static void Fire(string id)
        {
            var m = Compose(id, Rule(id)); if (m == null) return; Mark(id, m.Tone, m.All); LastMs = m.All.Count / (Rate / 1000);
            if (!m.Loop) { if ((m.Say != null || id == "pullup" || id == "toolow" || id == "shields" || id.StartsWith("hull")) && Volume > 0) Ducker.During((m.All.Count + 3000.0) / Rate); m.All.AddRange(new short[Rate * 3 / 10]); } Play(Wrap(m.All), m.Loop);
        }
        public static int LastMs;
        // Rytmus zvuku po 10 ms: sviti, kdyz je ton slyset; u dvou tonu bez mezery sviti s vyssim; souvisly ton sviti porad
        public static bool[] Rhythm(IList<short> x)
        {
            int hop = Rate / 100, n = x.Count / hop; var o = new bool[n]; if (n == 0) return o; var amp = new double[n]; var hz = new double[n]; double top = 0;
            for (int i = 0; i < n; i++) { int a = Math.Max(0, i * hop - hop / 2), b = Math.Min(x.Count, i * hop + hop * 3 / 2); double s = 0; for (int k = a; k < b; k++) s += (double)x[k] * x[k]; amp[i] = Math.Sqrt(s / (b - a)); top = Math.Max(top, amp[i]); }
            if (top < 30) return o; var f = new List<double>(); for (int i = 0; i < n; i++) if (amp[i] > top * 0.3) f.Add(hz[i] = Pitch(x, i * hop - 44));
            f.Sort(); double lo = f[f.Count * 15 / 100], hi = f[f.Count * 85 / 100]; double tol = Math.Min(0.14, (hi / Math.Max(1, lo) - 1) / 3); int nl = f.FindAll(q => Math.Abs(q - lo) < lo * tol).Count, nh = f.FindAll(q => Math.Abs(q - hi) < hi * tol).Count; bool two = hi > lo * 1.2 && nl > f.Count / 5 && nh > f.Count / 5 && nl + nh > f.Count * 0.6;
            int since = 99; bool on = false; for (int i = 0; i < n; i++) { bool w = amp[i] > top * 0.3 && (!two || hz[i] > Math.Sqrt(lo * hi)); if (w != on && since >= 4) { on = w; since = 0; } since++; o[i] = on; } return o; // kontrolka prepina nejrychleji po 40 ms
        }
        // vyska tonu v useku 12 ms (autokorelace), 0 = neni slyset
        static double Pitch(IList<short> x, int at)
        {
            at = Math.Max(0, at); const int d = 4; int n = Math.Min(530, x.Count - at) / d, max = Math.Min(72, n / 2); if (max < 4) return 0; var v = new double[n]; for (int i = 0; i < n; i++) v[i] = (x[at + i * d] + x[at + i * d + 1] + x[at + i * d + 2] + x[at + i * d + 3]) / 4.0;
            var r = new double[max + 1]; double best = 0; for (int l = 3; l <= max; l++) { double s = 0, p = 1; for (int i = 0; i + l < n; i++) { s += v[i] * v[i + l]; p += v[i] * v[i] + v[i + l] * v[i + l]; } r[l] = 2 * s / p; best = Math.Max(best, r[l]); }
            for (int l = 4; l < max; l++) if (r[l] >= best * 0.88 && r[l] >= r[l - 1] && r[l] >= r[l + 1]) return Rate / (double)d / l; return 0;
        }
        static readonly Dictionary<string, bool[]> beats = new Dictionary<string, bool[]>(); static readonly Dictionary<string, DateTime> began = new Dictionary<string, DateTime>(); static string beatId = ""; public static event Action Began;
        static void Mark(string id, IList<short> tone, IList<short> all) { var b = Rhythm(tone); if (Array.IndexOf(b, true) < 0) b = Rhythm(all); if (Volume <= 0 || b.Length == 0) return; lock (beats) { beats[id] = b; began[id] = DateTime.UtcNow; beatId = id; } var h = Began; if (h != null) h(); }
        // ktere upozorneni prave zni
        public static string Sounding { get { lock (beats) { if (beatId == "") return ""; double ms = (DateTime.UtcNow - began[beatId]).TotalMilliseconds; if (!looping && ms >= beats[beatId].Length * 10) beatId = ""; return beatId; } } }
        // kde v zaznamu se prave hraje, v ms; -1 = nehraje
        public static int Where(string id) { if (Sounding != id) return -1; lock (beats) return (int)((long)(DateTime.UtcNow - began[id]).TotalMilliseconds % (beats[id].Length * 10)); }
        // sviti ted v rytmu? null = zvuk jeste nehral; po dohrani rytmus pokracuje dokola
        public static bool? Beat(string id) { lock (beats) { bool[] b; if (!beats.TryGetValue(id, out b)) return null; return b[(int)((long)((DateTime.UtcNow - began[id]).TotalMilliseconds / 10) % b.Length)]; } }
        // tony: kmitocet, delka v ms, ... (0 Hz = ticho), plna hlasitost
        public static List<short> Tones(params int[] tones)
        {
            var o = new List<short>();
            for (int i = 0; i < tones.Length; i += 2)
            {
                int n = Rate * tones[i + 1] / 1000;
                for (int k = 0; k < n; k++)
                {
                    double edge = Math.Min(1.0, Math.Min(k, n - k) / 220.0); // bez lupnuti
                    double x = 2 * Math.PI * tones[i] * k / Rate;
                    o.Add((short)(tones[i] == 0 ? 0 : 20000 * ToneGain * ToneGain * edge * (0.8 * Math.Sin(x) + 0.2 * Math.Sin(3 * x))));
                }
            }
            return o;
        }
        // smicha hlas do zvuku od daneho mista, tony pod nim ztisi
        public static void Mix(List<short> o, short[] voice, int from)
        {
            if (voice == null) return;
            while (o.Count < from + voice.Length) o.Add(0);
            for (int i = 0; i < voice.Length; i++) o[from + i] = (short)Math.Max(-32000, Math.Min(32000, o[from + i] * 0.35 + voice[i]));
        }
        public static byte[] Wrap(List<short> data)
        {
            double amp = Volume * Volume / 10000.0; // kvadraticky, aby posuvnik odpovidal sluchu
            int total = data.Count;
            var ms = new MemoryStream(); var w = new BinaryWriter(ms);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + total * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(total * 2);
            foreach (short v in data) w.Write((short)(v * amp));
            w.Flush(); return ms.ToArray();
        }
        public static byte[] Wav(params int[] tones) { return Wrap(Tones(tones)); }
        static IntPtr playing; static bool looping; static DateTime busyUntil;
        // Hlaseni cekaji ve fronte, az dohraje predchozi zvuk. Naléhavé zvuky (raketa, zaměření) frontu predbehnou.
        static readonly List<KeyValuePair<string, DateTime>> later = new List<KeyValuePair<string, DateTime>>(); static Thread pump;
        public static void Later(string phrase)
        {
            lock (later)
            {
                if (later.Count < 8) if (Urgent(phrase)) later.Insert(0, new KeyValuePair<string, DateTime>(phrase, DateTime.UtcNow)); else later.Add(new KeyValuePair<string, DateTime>(phrase, DateTime.UtcNow.AddSeconds(phrase.StartsWith("ck.") ? 0 : Wait)));
                if (pump == null) { pump = new Thread(Pump) { IsBackground = true }; pump.Start(); }
            }
        }
        // bezne hlaseni pocka, az domluvi pocitac lodi; nalehave jde hned a predbehne ostatni
        public static volatile int Wait = 2;
        public static bool Urgent(string id) { return id == "pullup" || id == "toolow" || id == "sinkrate" || id == "gearup" || id == "shields" || id == "hull50" || id == "hull25" || id == "oxygen" || id == "arrive"; }
        public static Func<bool> Quiet = delegate { return false; }; // behem mluveni do mikrofonu program mlci
        static bool Idle { get { lock (gate) return !looping && DateTime.UtcNow >= busyUntil; } }
        static void Pump()
        {
            while (true)
            {
                Thread.Sleep(40);
                // "pull up" na nic neceka a prerusi i jine hlaseni (krome rakety)
                bool pull = false; lock (later) { int p = later.FindIndex(x => x.Key == "pullup"); if (p >= 0) { pull = (DateTime.UtcNow - later[p].Value).TotalSeconds < 3; later.RemoveAt(p); if (pull) later.RemoveAll(x => x.Key == "toolow"); } }
                if (pull) { Say("pullup"); continue; }
                if (!Idle || Quiet()) continue;
                string id = null; lock (later) for (int i = 0; i < later.Count; i++) if (DateTime.UtcNow >= later[i].Value) { var x = later[i]; later.RemoveAt(i); if ((DateTime.UtcNow - x.Value).TotalSeconds < 8) id = x.Key; break; }
                if (id != null) Say(id);
            }
        }
        // zkouska z nabidky: hned, bez cekani ve fronte
        public static void Test(string id) { lock (later) later.Clear(); Say(id); }
        static void Say(string id) { Fire(id); }
        // zvuk s klouzavym tonem; ostry = tvrdsi barva
        static void Chirp(List<short> o, double from, double to, int ms, int gap, double amp, bool sharp)
        {
            int n = Rate * ms / 1000; double ph = 0;
            for (int k = 0; k < n; k++) { double u = k / (double)n; ph += 2 * Math.PI * (from + (to - from) * u) / Rate; double x = Math.Sin(ph); if (sharp) x = Math.Tanh(1.5 * x); o.Add((short)(amp * ToneGain * ToneGain * x * Math.Min(1, Math.Min(k, n - k) / 130.0))); }
            o.AddRange(new short[Rate * gap / 1000]);
        }
        // duseni: tri rychla pipnuti a hlas, opakuje se, dokud hrozba trva; raketu neprerusi
        static DateTime airAt = DateTime.MinValue;
        public static void Suffocating() { Fire("suffocating"); }
        public static void AirAlarm(DateTime now) { if (!Idle || Quiet() || (now - airAt).TotalSeconds < 2) return; airAt = now; Suffocating(); }
        // Zeme: "too low" jen zacvrlika kolem hlasu, "pull up" ostreji; hlas sam zni vzdy cisty
        public static List<short> GroundSound(bool pull, short[] say)
        {
            var o = new List<short>();
            if (pull)
            {
                for (int i = 0; i < 3; i++) Chirp(o, 650, 1700, 75, 20, 13000, true); o.AddRange(new short[Rate * 40 / 1000]); int at = o.Count; if (say != null) o.AddRange(new short[say.Length]); Mix(o, say, at); // pod hlasem ticho
                o.AddRange(new short[Rate * 40 / 1000]); for (int i = 0; i < 3; i++) Chirp(o, 650, 1700, 75, 20, 13000, true);
            }
            else
            {
                for (int i = 0; i < 3; i++) Chirp(o, 1300, 2300, 45, 30, 12000, false); o.AddRange(new short[Rate * 40 / 1000]); int at = o.Count; if (say != null) o.AddRange(new short[say.Length]); Mix(o, say, at);
                o.AddRange(new short[Rate * 50 / 1000]); for (int i = 0; i < 3; i++) Chirp(o, 1300, 2300, 45, 30, 12000, false);
            }
            return o;
        }
        // Zasah: stity = dvakrat stoupajici houkacka, trup = hluboky dvojity uder (kriticky trikrat), pak hlas
        public static List<short> HitSound(string id, short[] say)
        {
            var o = new List<short>(new short[Rate * 40 / 1000]);
            if (id == "shields") for (int i = 0; i < 2; i++) { Chirp(o, 420, 980, 330, 0, 14000, true); Chirp(o, 980, 420, 130, 40, 14000, true); }
            else for (int i = 0; i < (id == "hull25" ? 3 : 2); i++) { Chirp(o, 520, 500, 110, 25, 14000, true); Chirp(o, 330, 300, 170, 90, 14000, true); }
            o.AddRange(new short[Rate * 40 / 1000]); int at = o.Count; if (say != null) o.AddRange(new short[say.Length]); Mix(o, say, at); return o;
        }
        public static void Ding() { Fire("refinery"); }
        static readonly Random rnd = new Random();
        // cvaknuti prepinace: dva kratke sumove impulzy
        public static void Click()
        {
            if (!Idle) return;
            var o = new List<short>(); lock (rnd) for (int k = 0; k < Rate * 60 / 1000; k++) { double t = k / (double)Rate, a = Math.Exp(-t * 420) + (t > 0.022 ? 0.6 * Math.Exp(-(t - 0.022) * 500) : 0); o.Add((short)(26000 * a * (rnd.NextDouble() * 1.2 - 0.6))); }
            Play(Wrap(o), false);
        }
        // nabeh a dobeh systemu
        public static void Power(bool on)
        {
            if (!Idle) return;
            var o = new List<short>(); double ph = 0; int n = Rate * 12 / 10;
            for (int k = 0; k < n; k++)
            {
                double t = k / (double)n, u = on ? 1 - Math.Pow(1 - t, 2) : Math.Pow(1 - t, 2), env = Math.Min(1, Math.Min(t, 1 - t) * 8);
                ph += 2 * Math.PI * (70 + 330 * u) / Rate; o.Add((short)(9000 * env * (Math.Sin(ph) + 0.4 * Math.Sin(2 * ph) + 0.25 * Math.Sin(3 * ph))));
            }
            Play(Wrap(o), false);
        }
        // Hraje na pozadi a novy zvuk nahradi predchozi. Smycku (raketu) jine zvuky neprerusi.
        static void Play(byte[] wav, bool loop)
        {
            if (Volume <= 0) return;
            lock (gate)
                try
                {
                    if (looping && !loop) return;
                    IntPtr m = Marshal.AllocHGlobal(wav.Length); Marshal.Copy(wav, 0, m, wav.Length);
                    bool ok = Native.PlaySound(m, IntPtr.Zero, 0x7u | (loop ? 0x8u : 0u)); // ASYNC | NODEFAULT | MEMORY | LOOP
                    if (playing != IntPtr.Zero) Marshal.FreeHGlobal(playing);
                    playing = m; looping = loop; busyUntil = DateTime.UtcNow.AddSeconds((wav.Length - 44) / 2.0 / Rate - (loop ? 0 : 0.2)); // na konci je 0,3 s ticha, at zvukovka nelupne
                    if (!ok) Program.Trace("zvuk se nepodarilo prehrat");
                }
                catch (Exception ex) { Program.Trace("zvuk: " + ex.Message); }
        }
        public static void Stop()
        {
            lock (gate)
                try
                {
                    Native.PlaySound(IntPtr.Zero, IntPtr.Zero, 0); looping = false; lock (beats) beatId = ""; busyUntil = DateTime.MinValue;
                    if (playing != IntPtr.Zero) { Marshal.FreeHGlobal(playing); playing = IntPtr.Zero; }
                }
                catch { looping = false; }
        }
        // vsechny tri kontrolky ve stejnem rytmu jako Alarm (170 ms ton, 80 ms ticho), po zvuku pokracuji dal
        public static bool GearLight(double ms) { return ms >= 60 && (ms - 60) % 250 < 170; }
        public static void Alarm() { Fire("gear"); }
        public static void Refused() { Fire("refused"); }
        public static void Radar() { Fire("radar"); }
        // Zamereni: dvakrat rychle zacvrlika, pak hlas, neopakuje se
        public static void Locked() { Fire("lock"); }
        public static readonly int[] LockTones = { 0, 60, 1850, 45, 1300, 45, 1850, 45, 1300, 45, 1850, 45, 1300, 45, 0, 180,
                                            1850, 45, 1300, 45, 1850, 45, 1300, 45, 1850, 45, 1300, 45, 0, 120 };
        // Raketa: houkani dokola po celou dobu letu, hlas zazni pres nej kazdych 2,5 s
        public static void Missile() { Fire("missile"); }
    }

    // Hlas z Windows (SAPI). Vety se pripravi jednou po spusteni a prehravaji se jako soucast zvuku.
    static class Voice
    {
        static readonly Dictionary<string, short[]> ready = new Dictionary<string, short[]>();
        public static volatile bool On = true; static int turn;
        public static short[] Get(string id) { short[] v; lock (ready) return On && ready.TryGetValue(id, out v) ? v : null; }

        static object Do(object o, string name, System.Reflection.BindingFlags f, params object[] a) { return o.GetType().InvokeMember(name, f, null, o, a); }
        const System.Reflection.BindingFlags GetP = System.Reflection.BindingFlags.GetProperty, SetP = System.Reflection.BindingFlags.SetProperty, Call = System.Reflection.BindingFlags.InvokeMethod;
        static object New(string id)
        {
            Type t = Type.GetTypeFromProgID(id); if (t == null) throw new Exception("ve Windows chybi " + id);
            return Activator.CreateInstance(t);
        }

        public static void Prepare(Dictionary<string, string> all, string pack, bool fx, bool head)
        {
            int my = Interlocked.Increment(ref turn);
            var th = new Thread(delegate()
            {
                var phrases = new Dictionary<string, string>(all); var fresh = new Dictionary<string, short[]>();
                try { fresh = VoicePack.Load(pack, phrases, fx, head); foreach (var id in fresh.Keys) phrases.Remove(id); } catch (Exception ex) { Program.Trace("balicek hlasu: " + ex.Message); }
                lock (ready) { if (my != turn) return; ready.Clear(); foreach (var kv in fresh) ready[kv.Key] = Soft(kv.Value); }
                bool rest = false; foreach (var kv in phrases) if (kv.Value != "") rest = true; if (!rest) { Program.Trace("hlas " + pack + ": pripraveno vet " + ready.Count); return; }
                try
                {
                    object voice = New("SAPI.SpVoice"), token = null;
                    foreach (var q in new[] { "Language=409;Gender=Female", "Language=409", "Language=809" })
                    {
                        object list = Do(voice, "GetVoices", Call, q, "");
                        if (Convert.ToInt32(Do(list, "Count", GetP)) > 0) { token = Do(list, "Item", Call, 0); break; }
                    }
                    if (token != null) Do(voice, "Voice", SetP, token);
                    Program.Trace("hlas: " + (token == null ? "anglicky neni, pouzivam vychozi" : Convert.ToString(Do(token, "GetDescription", Call, 0))));
                    Do(voice, "Rate", SetP, 1);
                    foreach (var kv in phrases)
                    {
                        if (kv.Value == "") continue;
                        object fmt = New("SAPI.SpAudioFormat"), st = New("SAPI.SpMemoryStream");
                        Do(fmt, "Type", SetP, 34); // 44,1 kHz, 16 bitu, mono
                        Do(st, "Format", SetP, fmt); Do(voice, "AudioOutputStream", SetP, st);
                        if (kv.Key == "pullup" && kv.Value == "Pull up. Pull up") Do(voice, "Speak", Call, "<volume level='60'>Pull up!</volume><volume level='100'><pitch middle='2'>Pull up!</pitch></volume>", 8); // 8 = XML, podruhe duraznejsi
                        else Do(voice, "Speak", Call, kv.Value, 16); // 16 = cisty text
                        var v = Clean((byte[])Do(st, "GetData", Call));
                        if (head && v.Length > 0) v = VoicePack.Headset(v); if (fx && v.Length > 0) v = VoicePack.Ship(v); if (v.Length > 0) lock (ready) { if (my != turn) return; ready[kv.Key] = Soft(v); }
                    }
                    Program.Trace("hlas: pripraveno vet " + ready.Count);
                }
                catch (Exception ex) { Program.Trace("hlas nejde pouzit: " + (ex.InnerException ?? ex).Message); }
            });
            th.SetApartmentState(ApartmentState.STA); th.IsBackground = true; th.Start();
        }

        // plynuly zacatek a konec, at na kraji vety nic nelupne
        public static short[] Soft(short[] v)
        {
            int a = Math.Min(130, v.Length / 4), b = Math.Min(1300, v.Length / 4); for (int i = 0; i < a; i++) v[i] = (short)(v[i] * i / a);
            for (int i = 0; i < b; i++) { double u = i / (double)b; v[v.Length - 1 - i] = (short)(v[v.Length - 1 - i] * u * u * (3 - 2 * u)); } return v;
        }
        // orizne ticho na krajich a srovna hlasitost s tony
        public static short[] Clean(byte[] pcm)
        {
            int n = pcm.Length / 2, a = 0, b = n - 1, peak = 1; var v = new int[n];
            for (int i = 0; i < n; i++) { v[i] = BitConverter.ToInt16(pcm, i * 2); peak = Math.Max(peak, Math.Abs(v[i])); }
            int cut = Math.Max(200, peak / 60);
            while (a < n && Math.Abs(v[a]) < cut) a++;
            while (b > a && Math.Abs(v[b]) < cut) b--;
            if (a >= n) return new short[0];
            var o = new short[b - a + 1]; for (int i = 0; i < o.Length; i++) o[i] = (short)(v[a + i] * 28000.0 / peak);
            return o;
        }
    }

    // Radar bez proudu, zatimco lod bezi. Pri skoku se nehlasi, az po nem.
    class RadarGuard
    {
        public event Action Lost; DateTime? since; bool told;
        public void Tick(bool? radar, bool? engines, bool jump, DateTime now)
        {
            if (radar == true || radar == null) { since = null; told = false; return; }
            if (engines != true || jump) { since = null; return; }
            if (since == null) since = now;
            if (!told && (now - since.Value).TotalSeconds >= 2) { told = true; var h = Lost; if (h != null) h(); }
        }
    }

    // Raketove varovani podle kontrolky MISL. Vyklad stavu (svitici = zamereni, blikajici cervena = raketa) hra oficialne nepopisuje.
    class MissileGuard
    {
        public event Action Locked, Launched, Cleared; public const int GapMs = 1500;
        bool inbound, armed = true; public bool Inbound { get { return inbound; } } DateTime lastInbound, lastAny;
        public static int Level(int misl) { return misl == 5 ? 2 : misl == 3 || misl == 4 || misl == 6 ? 1 : 0; }
        public void Tick(int misl, DateTime now)
        {
            int lv = Level(misl);
            // Po odpaleni kontrolka blika (5) jen necele 2 s a potom trvale sviti (6), dokud hrozba trva.
            // Raketa proto konci, az kontrolka uplne zhasne; kratky vypadek se preklene.
            if (lv == 2 || inbound && lv == 1)
            {
                lastInbound = now;
                if (!inbound) { inbound = true; Fire(Launched); }
            }
            else if (inbound && (now - lastInbound).TotalMilliseconds >= (misl == 1 ? GapMs : 400)) { inbound = false; Fire(Cleared); }
            if (lv > 0)
            {
                lastAny = now;
                if (armed) { armed = false; if (lv == 1) Fire(Locked); }
            }
            else if (!armed && (now - lastAny).TotalSeconds >= 2) armed = true; // kratke vypadky zamereni nehlasi znovu
        }
        static void Fire(Action a) { if (a != null) a(); }
    }

    // ---------- Tmavy vzhled ----------
    static class Theme
    {
        // Stejne barvy jako druha obrazovka: modra = ovladani a nadpisy, zelena/oranzova/cervena jen pro stav
        public static readonly Color Back = Color.FromArgb(11, 11, 16), Card = Color.FromArgb(19, 20, 27), Field = Color.FromArgb(26, 33, 48), Border = Color.FromArgb(71, 85, 105), Text = Color.FromArgb(248, 250, 252),
            Dim = Color.FromArgb(148, 163, 184), Good = Color.FromArgb(74, 222, 128), Bad = Color.FromArgb(248, 113, 113), Warn = Color.FromArgb(251, 191, 36), Active = Color.FromArgb(20, 60, 42), Select = Color.FromArgb(30, 64, 120), Accent = Color.FromArgb(96, 165, 250);
        // modry roh vlevo nahore, u nenuloveho obdelniku i vpravo dole
        public static void Corners(Graphics g, Rectangle r)
        {
            using (var b = new SolidBrush(Accent))
            {
                g.FillRectangle(b, r.X, r.Y, 14, 2); g.FillRectangle(b, r.X, r.Y, 2, 14);
                if (r.Width > 0) { g.FillRectangle(b, r.Right - 14, r.Bottom - 2, 14, 2); g.FillRectangle(b, r.Right - 2, r.Bottom - 14, 2, 14); }
            }
        }

        public static void Apply(Form f)
        {
            f.BackColor = Back; f.ForeColor = Text; if (Program.Ico != null) f.Icon = Program.Ico;
            f.HandleCreated += delegate { Title(f); };
            Walk(f);
        }
        static void Title(Form f) { try { int on = 1; Native.DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch { } }
        public static void Bars(Control c, string theme)
        {
            EventHandler h = delegate { try { Native.SetWindowTheme(c.Handle, theme, null); } catch { } };
            if (c.IsHandleCreated) h(c, EventArgs.Empty);
            c.HandleCreated += h;
        }
        public static void Walk(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                var b = c as Button; var cb = c as ComboBox; var g = c as DataGridView;
                if (b != null) Paint(b, false);
                else if (cb != null) { cb.FlatStyle = FlatStyle.Flat; cb.BackColor = Field; cb.ForeColor = Text; Bars(cb, "DarkMode_CFD"); }
                else if (c is TextBox) { c.BackColor = Field; c.ForeColor = Text; ((TextBox)c).BorderStyle = BorderStyle.FixedSingle; }
                else if (c is ListBox) { c.BackColor = Card; c.ForeColor = Text; ((ListBox)c).BorderStyle = BorderStyle.None; Bars(c, "DarkMode_Explorer"); }
                else if (g != null) Grid(g);
                else Walk(c);
            }
        }
        public static void Paint(Button b, bool accent) { Paint(b, accent, Accent); }
        public static void Paint(Button b, bool accent, Color Accent)
        {
            b.FlatAppearance.MouseOverBackColor = accent ? ControlPaint.Light(Accent) : Color.FromArgb(38, 50, 74); b.FlatAppearance.MouseDownBackColor = Theme.Accent;
            b.UseVisualStyleBackColor = false; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = accent ? Accent : Border;
            b.BackColor = accent ? Accent : Field; b.ForeColor = accent ? Color.Black : Text;
        }
        static void Grid(DataGridView g)
        {
            g.EnableHeadersVisualStyles = false; g.BackgroundColor = Back; g.GridColor = Color.FromArgb(30, 41, 59); g.BorderStyle = BorderStyle.None;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            var h = g.ColumnHeadersDefaultCellStyle; h.BackColor = h.SelectionBackColor = Field; h.ForeColor = h.SelectionForeColor = Text;
            var d = g.DefaultCellStyle; d.BackColor = Back; d.ForeColor = Text; d.SelectionBackColor = Select; d.SelectionForeColor = Color.White;
            foreach (Control c in g.Controls) if (c is ScrollBar) Bars(c, "DarkMode_Explorer");
            g.EditingControlShowing += delegate(object o, DataGridViewEditingControlShowingEventArgs e)
            {
                e.CellStyle.BackColor = Field; e.CellStyle.ForeColor = Text;
                var cb = e.Control as ComboBox; if (cb != null) { cb.FlatStyle = FlatStyle.Flat; cb.BackColor = Field; cb.ForeColor = Text; }
            };
        }
    }

    class KeyDialog : Form
    {
        public string Result = "";
        public KeyDialog(string what)
        {
            Text = "Přiřadit klávesu"; ClientSize = new Size(400, 130);
            FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = false;
            Controls.Add(new Label { Text = what + "\n\nStiskni klávesu nebo zkratku (třeba pravý Alt + R).\nOkno pak zmizí samo, křížkem ho zavřeš beze změny.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter });
            Theme.Apply(this);
        }
        static bool Down(int vk) { return (Native.GetKeyState(vk) & 0x8000) != 0; }
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            long l = m.LParam.ToInt64();
            int code = (int)((l >> 16) & 0xFF) | (((l >> 24) & 1) != 0 ? 0x100 : 0);
            if (code == 0x136) code = 0x36;
            string name = KeyCombo.Name(code);
            if (KeyCombo.IsModifier(code) || name == null) return true;
            var parts = new List<string>();
            bool ralt = Down(0xA5);
            if (Down(0xA2) && !ralt) parts.Add("LCtrl"); // AltGr na ceske klavesnici pridava falesny levy Ctrl
            if (Down(0xA3)) parts.Add("RCtrl");
            if (Down(0xA4)) parts.Add("LAlt");
            if (ralt) parts.Add("RAlt");
            if (Down(0xA0)) parts.Add("LShift");
            if (Down(0xA1)) parts.Add("RShift");
            parts.Add(name);
            Result = string.Join("+", parts.ToArray());
            DialogResult = DialogResult.OK;
            return true;
        }
    }

    class PassDialog : Form
    {
        public string Result = "";
        public PassDialog()
        {
            Text = "Heslo telemetrie ze hry"; ClientSize = new Size(440, 190);
            FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MaximizeBox = MinimizeBox = false;
            var lb = new Label { Text = "Ve hře: Options → Comms, FOIP, VR & Head Tracking\n1.  Game Telemetry = Yes\n2.  Game Telemetry Actions = Yes\n3.  klikni na Game Telemetry Passphrase (zkopíruje se)\n\nPak ho sem vlož (Ctrl+V):" };
            lb.SetBounds(14, 10, 410, 108);
            var tb = new TextBox { UseSystemPasswordChar = true }; tb.SetBounds(14, 120, 410, 24);
            var ok = new Button { Text = "Uložit" }; ok.SetBounds(324, 152, 100, 28);
            ok.Click += delegate
            {
                string t = tb.Text.Trim(); bool good = t.Length > 0 && t.Length <= 128;
                foreach (char c in t) if (c < 33 || c > 126) good = false;
                if (!good) { MessageBox.Show(this, "Tohle nevypadá jako heslo ze hry (nesmí obsahovat mezery ani diakritiku)."); return; }
                Result = t; DialogResult = DialogResult.OK;
            };
            Controls.AddRange(new Control[] { lb, tb, ok }); AcceptButton = ok;
            Theme.Apply(this);
        }
    }

    class MainForm : Form
    {
        readonly Settings cfg; readonly Engine engine; readonly Panel panel = new Panel(); readonly WinOutput win;
        readonly Telemetry tele = new Telemetry(); readonly GearGuard guard = new GearGuard();
        readonly Label lbPanel = new Label(), lbOut = new Label();
        readonly RadioButton rbKey = new RadioButton(), rbJoy = new RadioButton();
        readonly Button btPass = new Button(), btUpdate = new Button();
        readonly CheckBox cbGame = new CheckBox(), cbSound = new CheckBox();
        readonly Button btPause = new Button(); readonly LedView leds = new LedView();
        readonly DataGridView grid = new DataGridView();
        readonly ListBox log = new ListBox();
        readonly System.Windows.Forms.Timer gearTimer = new System.Windows.Forms.Timer();
        int ledNow = -1, tick; bool ready, filling; string view = Plan.Common; DateTime layoutTime; readonly ComboBox cbLayer = new ComboBox();

        public MainForm()
        {
            cfg = Settings.Load(Settings.DefaultPath);
            win = new WinOutput(tele);
            engine = new Engine(win, cfg, delegate { return string.Equals(Native.ForegroundProcess(), cfg.Process, StringComparison.OrdinalIgnoreCase); }, guard);
            av = new Avionics(cfg, tele, engine, guard, delegate { return missile.Inbound; }, Note);
            av.Web.Command = delegate(string c, Dictionary<string, string> a) { Ui(delegate { WebCommand(c, a); }); };
            av.Web.Act = WebAct;
            LoadLayout();
            BuildUi();
            engine.LayerChanged += delegate(string l) { Ui(delegate { layerNow = l; cbLayer.SelectedIndex = Array.IndexOf(Plan.Layers, l); pic.Invalidate(); }); };
            engine.Failed += delegate { if (cfg.Sound && cfg.On("refused")) Sound.Refused(); if (cfg.On("refused")) Ui(delegate { Flash("refused"); }); };
            tele.Status += delegate(string s, bool ok) { Ui(delegate { if (cfg.Mode == OutMode.Game) { lbOut.Text = s; lbOut.ForeColor = ok ? Theme.Good : Theme.Bad; } }); };
            guard.Warn += delegate { Ui(delegate { AddLog("VAROVÁNÍ: podvozek neodpovídá poloze páky. Vrať páku zpátky a zkus to znovu."); }); Program.Trace("VAROVÁNÍ podvozek: páka " + (guard.Lever == true ? "dolů" : "nahoru") + ", hra hlásí " + tele.Gear + (cfg.Sound ? "" : " (zvuk vypnutý)")); if (cfg.Sound) Sound.Alarm(); fast.Start(); }; Sound.Rule = cfg.Of; Sound.Began += delegate { Ui(delegate { fast.Start(); }); };
            missile.Locked += delegate { if (!cfg.On("lock")) return; Note("ZAMĚŘENÍ: někdo tě zaměřuje raketou."); if (cfg.Sound) Sound.Locked(); Flash("lock"); };
            radar.Lost += delegate { if (!cfg.On("radar")) return; Note("RADAR nemá proud. Přidej mu dílky v rozdělení energie."); if (cfg.Sound) Sound.Radar(); Flash("radar"); }; av.Caution += delegate(string id) { Flash(id); };
            Voice.On = cfg.Voice; Voice.Prepare(cfg.Say, cfg.VoiceName, cfg.Opt["shipfx"], cfg.Opt["headset"]); Sound.Wait = cfg.VoiceWait; Ducker.Percent = cfg.Duck; Ducker.Process = cfg.Process; Ducker.Recover(); SetUpTalk();
            missile.Launched += delegate { if (!cfg.On("missile")) return; Note("RAKETA: letí na tebe raketa!"); if (cfg.Sound) Sound.Missile(); };
            missile.Cleared += delegate { if (cfg.On("missile")) Note("Raketa už tě nesleduje."); Sound.Stop(); };
            guard.Off = !cfg.On("gear");
            engine.Log += delegate(string s) { Program.Trace(s); Ui(delegate { AddLog(s); }); };
            panel.Connected += delegate(bool on)
            {
                engine.Reset();
                Ui(delegate
                {
                    panelOn = on; Arrange();
                    guard.Lever = null; ledNow = -1; if (!on) pic.State = -1;
                    AddLog(on ? "Panel připojen." : "Panel odpojen.");
                });
            };
            panel.StateChanged += delegate(int s) { if (swWas >= 0 && s != swWas && cfg.Sound && cfg.Opt["cockpit"]) Sound.Click(); swWas = s; engine.State(s); Ui(delegate { ShowState(s); }); };
            gearTimer.Interval = 100; fast.Interval = 15; fast.Tick += delegate { UpdateGear(); if (see == null && Sound.Sounding == "" && (DateTime.UtcNow - fxAt).TotalMilliseconds >= fxMs && !guard.Warned) fast.Stop(); };
            gearTimer.Tick += delegate { UpdateMissile(); UpdateGear(); if (++tick % 10 == 0) { CheckLayout(); ShowBoard(); } };
            Load += delegate { ready = true; ApplyMode(); tele.Start(); panel.Start(); Joys.Watch(); if (Path.DirectorySeparatorChar == '\\') talk.Start(); gearTimer.Start(); if (cfg.Opt["web"]) SetWeb(true); if (cfg.Opt["update"]) LookForUpdate(); };
            FormClosing += delegate { SaveCfg(); engine.ReleaseHeld(); engine.Flush(); gearTimer.Stop(); fast.Stop(); av.Web.Stop(); talk.On = false; radioPage.Finish(); Ducker.Finish(); Sound.Stop(); tele.Configure(null); panel.Leds(0); };
        }

        void Ui(MethodInvoker a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }
        void AddLog(string s)
        {
            log.Items.Insert(0, DateTime.Now.ToString("HH:mm:ss") + "  " + s);
            while (log.Items.Count > 200) log.Items.RemoveAt(200); ShowLast();
        }
        // posledni tri radky vypisu primo pod obrazkem panelu, nejnovejsi nahore
        readonly Label[] last = { new Label(), new Label(), new Label() }; readonly System.Windows.Forms.Panel lastBox = new System.Windows.Forms.Panel { Dock = DockStyle.Top, Height = 72 };
        void ShowLast() { for (int i = 0; i < 3; i++) last[i].Text = i < log.Items.Count ? (string)log.Items[i] : i == 0 ? "Přepni něco na panelu a tady uvidíš, co to udělalo." : ""; }
        Section secPanel, secLog, secPic; readonly PanelView pic = new PanelView(); string layerNow = "OFF"; bool panelOn; readonly Label lbJoy = new Label();
        // cast okna pro panel se ukaze, jen kdyz je panel pripojeny nebo si ji nekdo vyzada
        bool PanelUi { get { return panelOn || cfg.Opt["panelui"]; } }
        // Obrazek a tabulka se do mensiho okna nevejdou spolu, otevreni jednoho pak sbali druhe
        Control[] fixedBars;
        void OnlyOne(Section keep)
        {
            if (!secPic.Open || !secPanel.Open || keep != secPic && keep != secPanel) return;
            int need = Section.Head + 74 + 120; foreach (var c in fixedBars) need += c.Height; if (ClientSize.Height >= need) return;
            var o = keep == secPic ? secPanel : secPic; o.Open = false; cfg.Opt[o == secPic ? "ui.pic" : "ui.panel"] = false;
        }
        // co dela radek ted: v primem spojeni funkce podle polohy knofliku, jinak klavesa
        string RowText(string id)
        {
            if (cfg.Mode == OutMode.Keyboard) { var r = cfg.Rows.Find(x => x.Id == id); return r == null ? "" : r.Keys; }
            var a = GameAction.Find(cfg.Layout.Get(panelOn ? layerNow : view, id)); return a == null ? "" : a.Title;
        }
        void PickRow(string id)
        {
            if (!secPanel.Open) { secPanel.Open = true; cfg.Opt["ui.panel"] = true; OnlyOne(secPanel); SaveCfg(); Arrange(); }
            ShowPage(5); if (panelOn) cbLayer.SelectedIndex = Array.IndexOf(Plan.Layers, layerNow);
            foreach (DataGridViewRow gr in grid.Rows) if (((Row)gr.Tag).Id == id) { grid.CurrentCell = gr.Cells[2]; try { grid.FirstDisplayedScrollingRowIndex = Math.Max(0, gr.Index - 2); } catch (InvalidOperationException) { } break; }
        }
        void Arrange()
        {
            SuspendLayout(); bool p = PanelUi;
            lbPanel.Text = panelOn ? "● Switch Panel připojen" : "○ Bez Switch Panelu"; lbPanel.ForeColor = panelOn ? Theme.Good : Theme.Dim;
            leds.Visible = p;
            foreach (var x in new[] { secPanel, secLog }) { x.Dock = x.Open ? DockStyle.Fill : DockStyle.Top; if (!x.Open) x.Height = Section.Head; } ResumeLayout(true); LayoutTabs();
        }
        // ---- karty: ktere jsou nahore videt, si hrac vybere tlacitkem s teckami ----
        System.Windows.Forms.Panel tabBar; readonly Button btCards = new Button { Text = "⋯" }; int pageNow; static readonly string[] cards = { "", "card.ship", "card.deals", "card.blue", "card.goods", "card.panel", "card.sound", "card.radio", "" };
        bool Card(int i) { return cards[i] == "" || cfg.Opt[cards[i]] && (i != 5 || PanelUi); }
        void LayoutTabs()
        {
            if (tabBar == null || pageButtons[0] == null) return; int n = 0; int need = 0, x = 12; var tw = new int[cards.Length]; for (int i = 0; i < cards.Length; i++) if (Card(i)) { n++; need += tw[i] = TextRenderer.MeasureText(pageNames[i], Font).Width + 8; } int spare = (tabBar.Width - 24 - 40 - need) / n - 6; // delsi nazvy dostanou sirsi tlacitko
            for (int i = 0; i < cards.Length; i++) { pageButtons[i].Visible = Card(i); if (!Card(i)) continue; int w = Math.Max(40, Math.Min(132, tw[i] + spare)); pageButtons[i].SetBounds(x, 2, w, 28); x += w + 6; } btCards.SetBounds(tabBar.Width - 46, 2, 34, 28); if (!Card(pageNow)) ShowPage(0);
        }
        void CardMenu()
        {
            var m = new ContextMenuStrip(); m.Items.Add(new ToolStripMenuItem("Zobrazené karty") { Enabled = false });
            for (int i = 0; i < cards.Length; i++) { if (cards[i] == "") continue; int k = i; var it = new ToolStripMenuItem(pageNames[i]) { Checked = Card(i) }; it.Click += delegate { bool on = !Card(k); cfg.Opt[cards[k]] = on; if (k == 5) cfg.Opt["panelui"] = on; SaveCfg(); Arrange(); if (on) ShowPage(k); }; m.Items.Add(it); }
            m.Show(btCards, new Point(0, btCards.Height));
        }
        readonly System.Windows.Forms.Panel work = new System.Windows.Forms.Panel(); Control[] pages; HomeView home; static readonly string[] pageNames = { "Domov", "Loď", "Kontrakty", "Blueprinty", "Komodity", "Switch Panel", "Zvuk", "Rádio", "Nastavení" }; readonly Button[] pageButtons = new Button[9]; SoundPage soundPage; RadioPage radioPage; readonly System.Windows.Forms.Panel panelPage = new System.Windows.Forms.Panel(); readonly Hunt hunt = new Hunt(Path.Combine(Program.DataDir, "lov.txt")); readonly Deaths deaths = new Deaths(Path.Combine(Program.DataDir, "smrti.txt"));
        readonly GameLog glog = new GameLog(Path.Combine(Program.DataDir, "hra.txt"));
        void ShowPage(int n)
        {
            pageNow = n;
            for (int i = 0; i < pages.Length; i++) { pages[i].Visible = i == n; Theme.Paint(pageButtons[i], i == n, Theme.Accent); }
            pages[n].BringToFront(); var t = pages[n] as TablePage; if (t != null) t.Enter1(); if (n == 6) { ToneBank.Names(); soundPage.Fill(); } if (n == 7) radioPage.Open();
        }
        void PrintCard() { av.Refinery.Add("Tisk karty", 30, DateTime.UtcNow); Note("Časovač tisku karty běží, 30 minut."); if (home != null) home.Invalidate(); }
        void WireHome()
        {
            foreach (var t in av.Refinery.CatchUp(DateTime.UtcNow)) home.Away.Add("Doběhlo " + When.Day(t.End, DateTime.UtcNow) + ": " + t.Name);
            home.Card.Click += delegate { PrintCard(); };
            home.Ref.Click += delegate { int m = Timers.Minutes(home.Time1.Text); if (m == 0) { MessageBox.Show(this, "Dobu napiš jako hodiny:minuty, třeba 1:30, nebo jen minuty.", Program.Title); return; } av.Refinery.Add(home.Name1.Text, m, DateTime.UtcNow); home.Invalidate(); };
            home.Sync.Click += delegate { if (av.Hangar.Mine) av.Hangar.Reset(); else if (MessageBox.Show(this, "Zezelenalo právě teď poslední světlo a hangár se otevřel? Odpočet se srovná podle tohoto okamžiku.", Program.Title, MessageBoxButtons.YesNo) == DialogResult.Yes) av.Hangar.Sync(DateTime.UtcNow); home.Invalidate(); };
            home.Place.Click += delegate { EditOverlay(); }; overlay = new Overlay(cfg); av.Died += delegate { lock (glog) glog.Hurt.Clear(); var dd = deaths.Add(av.Now, DateTime.UtcNow); if (dd != null) Note("Smrt: " + (dd.Place == "" ? "místo neznámé" : Loc.From(dd.Place)) + ", " + dd.What); };
            av.Hangar.Load(); var since = glog.Closed;
            glog.News += delegate(string k, GameLog.Item x) { Ui(delegate { if (k == "bp") Note((hunt.Done(x.Name) ? "ULOVENO, nový blueprint: " : "Nový blueprint: ") + x.Name); else if (cfg.On("refinery")) { Note("Hra hlásí hotovou rafinerii: " + Loc.Full(x.Name)); if (cfg.Sound) Sound.Ding(); } }); };
            // seznam se sklada az po precteni logu; pri uplne prvnim spusteni neni s cim porovnavat
            glog.Ready = delegate { Ui(delegate { if (since == DateTime.MinValue) return; lock (glog) { foreach (var x in glog.Refined) if (x.At > since) home.Away.Add("Hotová rafinerie: " + Loc.Full(x.Name) + ", " + When.Day(x.At, DateTime.UtcNow)); foreach (var x in glog.Prints) if (x.At > since) home.Away.Add("Nový blueprint: " + x.Name); } home.Invalidate(); }); };
            Load += delegate
            {
                if (Path.DirectorySeparatorChar == '\\') glog.Start(GameClient, delegate { return cfg.On("gamelog"); }, cfg.Process);
                ThreadPool.QueueUserWorkItem(delegate { try { string t = Encoding.UTF8.GetString(Updater.Get("main/hangar.txt")); Ui(delegate { if (av.Hangar.Read(t)) av.Hangar.Save(); }); } catch (Exception ex) { Program.Trace("hangar.txt: " + ex.Message); } });
            };
            FormClosing += delegate { glog.Save(DateTime.UtcNow); worlds.Save(); overlay.Close(); };
        }
        // jednou za vterinu: domovska obrazovka a okenko pres hru
        void ShowBoard() { var now = DateTime.UtcNow; glog.See(av.Now, now); glog.Match(av.Now.Contract, av.Now.ContractId); deaths.See(av.Now, now); worlds.See(av.Now, now); if ((cfg.On("huddest") || av.Web.Listening > 0) && av.Now.InGame) places.Load(now); if (home.Visible) home.Invalidate(); }
        Overlay overlay; OverlayEditor editor; readonly Air air = new Air(); readonly Worlds worlds = new Worlds(Path.Combine(Program.DataDir, "svety.txt")); readonly Places places = new Places(); readonly Missions missions = new Missions(); double healthTop; readonly Ships ships = new Ships(); ShipPage shipPage; string sat = ""; DateTime satAt = DateTime.MinValue, offAt = DateTime.MinValue; int ledHud; double altWas = double.NaN, climb; DateTime altAt; string destWas = ""; List<string[]> destLines = new List<string[]>(); DateTime destAt;
        void EditOverlay()
        {
            if (editor != null) { editor.Activate(); return; } overlay.Close(); overlay.Editing = true; editor = new OverlayEditor(cfg, SaveCfg); if (features != null && !features.IsDisposed) features.Close();
            editor.FormClosed += delegate { editor = null; overlay.Editing = false; if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); }; editor.Show();
        }
        // petkrat za vterinu: slozi, co ma overlay ukazat
        void ShowOverlay()
        {
            var now = DateTime.UtcNow; var s = av.Now; jump.Tick(s, now); air.Tick(s, glog.HelmetOff && cfg.On("gamelog"), now); if (air.Alarm && cfg.On("suffocating") && cfg.Sound && !missile.Inbound) Sound.AirAlarm(now);
            if (overlay == null) return; bool web = av.Web.Listening > 0; av.Choking = air.Alarm; var d = new HudData { Leds = ledHud, Air = air.Alarm, Blink = now.Millisecond / 400 % 2 == 0 };
            if (jump.Active) { d.Jump = true; d.JDest = jump.Dest; d.JTime = jump.Text(now); d.JDist = JumpTime.Far(jump.Dist); d.JSpeed = JumpTime.Fast(jump.Speed); d.JDone = jump.Done; }
            d.Timers = TimeBoard.Pick(av.Refinery, av.Hangar, cfg.On("boardex") && s.Place.StartsWith("Pyro"), now);
            // znamenko stoupani se bere z vysky, velikost z pristroje
            double dt = (now - altAt).TotalSeconds, high = double.IsNaN(s.Alt) ? s.Radar : s.Alt; if (dt >= 0.2) { climb = double.IsNaN(high) || double.IsNaN(altWas) || dt > 2 ? 0 : climb * 0.5 + (high - altWas) / dt * 0.5; altWas = high; altAt = now; }
            if (s.Ship && !s.Landed && s.Q != 4 && s.Radar > 0 && s.Radar < 100000 && !(s.Radar > 30000 && double.IsNaN(s.Alt))) { d.Alt = true; d.Height = s.Radar; d.Climb = double.IsNaN(s.Vsi) || s.Vsi == 0 ? climb : Math.Abs(climb) > 1 ? Math.Abs(s.Vsi) * Math.Sign(climb) : s.Vsi; d.Sea = double.IsNaN(s.Alt) ? "" : "od moře " + (s.Alt >= 10000 ? (s.Alt / 1000).ToString("0.0") + " km" : s.Alt.ToString("N0") + " m"); d.Danger = av.Voice.Falling; }
            if (s.HealthMax > healthTop) healthTop = s.HealthMax; double cut = healthTop > 0 && s.HealthMax > 0 ? 1 - s.HealthMax / healthTop : 0;
            lock (glog) foreach (var x in glog.Hurt) d.Hurt.Add(new[] { x.Key, "T" + x.Value, Injury.Effect(x.Key, x.Value) + " · " + Injury.Bed(x.Value) });
            if (d.Hurt.Count > 0 && cut > 0.005) d.Hurt.Add(new[] { "Strop zdraví", "−" + (cut * 100).ToString("0") + " %", "nejvýš " + s.HealthMax.ToString("0") + " z " + healthTop.ToString("0") });
            if (cfg.On("huddeals") || web) { var dl = new List<GameLog.Deal>(); lock (glog) foreach (var x in glog.Deals) if (x.State == "") dl.Add(x.Copy()); foreach (var x in dl) { var mi = missions.Get(x.Def, now); var hot = mi == null ? new List<string>() : hunt.Among(mi.Prints); d.Deals.Add(new[] { x.Title, x.Goal, hot.Count > 0 ? "★ " + string.Join(", ", hot.ToArray()) : mi == null ? "" : mi.Money + (mi.Money != "" && mi.Rep != "" ? ", " : "") + mi.Rep }); } }
            if (cfg.On("hudhunt") || web) lock (hunt.All) foreach (var x in hunt.All) { var ml = new List<string>(); foreach (var m in x.Mats) if (!m.Got) ml.Add(m.Text); d.HuntL.Add(new[] { x.Name, ml.Count == 0 ? "materiál máš" : string.Join(", ", ml.ToArray()) }); }
            if (s.Ship && s.Class != "") { if (s.Class != sat) { sat = s.Class; satAt = now; shipPage.Set(s.Class, s.Name); } } else { if (sat != "" && satAt != DateTime.MinValue && offAt < satAt) offAt = now; if (sat != "" && offAt > satAt && (now - offAt).TotalSeconds > 60) sat = ""; }
            Ship sh = s.Ship && (web || cfg.On("hudship")) ? ships.Get(s.Class, now) : null; if (sh != null && !sh.Known) sh = null; var tl = sh == null ? new List<string>() : sh.Tips(); if (sh != null && (now - satAt).TotalSeconds < 60) { d.Ride = sh.Name; d.Style = sh.Style(); d.Tips = tl.GetRange(0, Math.Min(4, tl.Count)); }
            var ld = deaths.Last; if (ld != null && s.InGame && (now - ld.At).TotalMinutes < 20) { string pl = Loc.From(ld.Place); d.Death = new[] { pl == "" ? "místo neznámé" : pl, Deaths.Ago((now - ld.At).TotalSeconds) + ", " + ld.What }; }
            if (s.Contract != "") { if (cfg.On("hudcon") || web) { var mi = missions.Get(s.ContractId, now); if (mi != null) { var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase); lock (glog) foreach (var x in glog.Prints) own.Add(x.Name); d.CLines = Missions.Lines(mi, own, hunt); } } d.Contract = s.Contract; d.Giver = s.Giver; d.Goal = s.Objective; d.Count = s.ObjTotal > 0 ? s.ObjDone + " / " + s.ObjTotal : ""; if (s.EndsAt > 0) { double left = s.EndsAt / 1000.0 - (now - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds; if (left > 0 && left < 864000) d.Ends = "zbývá " + JumpTime.Clock(left); } }
            if (s.Ship && s.Dest != "" && (s.Q == 3 || s.Q == 4)) { d.DName = s.Dest; if (s.Dest != destWas || (now - destAt).TotalSeconds > 20) { destWas = s.Dest; destAt = now; destLines = About(s.Dest); } d.DLines = destLines; }
            d.Radio = radioPage.Live(); if (web) av.Extra = WebHud(d, sh, tl);
            bool win = Path.DirectorySeparatorChar == '\\', front = win && string.Equals(Native.ForegroundProcess(), cfg.Process, StringComparison.OrdinalIgnoreCase); overlay.Show(d, win && (front || glog.Running && HudWindow.OtherMonitor()));
        }
        // totez, co ma overlay, pro druhou obrazovku
        public static string WebHud(HudData d, Ship sh, List<string> tips)
        {
            Func<string, string> t = WebScreen.J; Func<double, string> n = WebScreen.J; Func<IEnumerable<string>, string> row = delegate(IEnumerable<string> x) { var o = new List<string>(); foreach (var y in x) o.Add(t(y)); return "[" + string.Join(",", o.ToArray()) + "]"; }; Func<List<string[]>, string> tab = delegate(List<string[]> l) { var o = new List<string>(); foreach (var x in l) o.Add(row(x)); return "[" + string.Join(",", o.ToArray()) + "]"; };
            return "{\"air\":" + (d.Air ? "true" : "false") + ",\"leds\":" + d.Leds + ",\"hurt\":" + tab(d.Hurt) + ",\"radio\":" + tab(d.Radio) + ",\"death\":" + (d.Death == null ? "[]" : row(d.Death)) + ",\"deals\":" + tab(d.Deals) + ",\"hunt\":" + tab(d.HuntL) + ",\"giver\":" + t(d.Giver) + ",\"ends\":" + t(d.Ends) + ",\"clines\":" + tab(d.CLines) + ",\"dname\":" + t(d.DName) + ",\"dlines\":" + tab(d.DLines)
                + ",\"jspeed\":" + t(d.JSpeed) + ",\"climb\":" + (d.Alt ? n(d.Climb) : "null") + ",\"sea\":" + t(d.Sea) + ",\"danger\":" + (d.Danger ? "true" : "false") + ",\"ride\":" + t(sh == null ? "" : sh.Name) + ",\"style\":" + t(sh == null ? "" : sh.Style()) + ",\"tips\":" + row(tips) + ",\"hcap\":" + n(sh == null ? 0 : sh.Hydro) + ",\"qcap\":" + n(sh == null ? 0 : sh.Quant) + ",\"range\":" + n(sh == null ? 0 : sh.Range) + "}";
        }
        List<string[]> About(string dest)
        {
            var o = new List<string[]>(); Action<string, string> add = delegate(string a, string b) { if (b != "") o.Add(new[] { a, b }); }; string w = worlds.Text(dest); add("Prostředí", w);
            var i = places.Find(dest); if (i != null) { add("Kde", i.Where); add("Služby", i.Services); add("Součástky", i.Parts); add("Koupíš", i.Buy); add("Vykupují", i.Sell); } return o;
        }
        void ShowJoys()
        {
            var n = new List<string>(); foreach (var j in Joys.Now) n.Add(j.Name); lbJoy.Text = n.Count == 0 ? "" : (n.Count == 1 ? "Joystick: " : "Joysticky: ") + string.Join(", ", n.ToArray());
        }
        // povely z druhe obrazovky, vzdy jen jako odpoved na klepnuti
        string WebAct(string path, Dictionary<string, string> a)
        {
            if (!cfg.On("webpips")) return "Ovládání z druhé obrazovky je vypnuté (Nastavení, Funkce a overlay).";
            string t, d; a.TryGetValue("t", out t); a.TryGetValue("d", out d);
            if (cfg.Mode == OutMode.Game && !av.Now.Ship) return "Nejsi v lodi.";
            if (path == "/power")
            {
                if (t == "all") { if (cfg.Mode != OutMode.Game) return "Zapínání jde jen při přímém spojení se hrou."; if (engine.Paused) return "Program je pozastavený."; string ea = tele.Trigger("v_power_toggle", 0); Program.Trace("tablet: napajeni lodi" + (ea == null ? "" : " – " + ea)); return ea ?? ""; }
                string st = t == "engine" ? "engines" : t; if (st != "weapons" && st != "engines" && st != "shields") return "Neznámý povel.";
                if (cfg.Mode != OutMode.Game) return "Zapínání jde jen při přímém spojení se hrou.";
                if (engine.Paused) return "Program je pozastavený.";
                bool? on = tele.State(st); string g = st == "engines" ? "thrusters" : st; string e = tele.Trigger(on == null ? "v_power_toggle_" + g : "v_power_set_" + g + (on.Value ? "_off" : "_on"), 0);
                Program.Trace("tablet: " + g + (on == null ? " prepnout" : on.Value ? " vypnout" : " zapnout") + (e == null ? "" : " – " + e)); return e ?? "";
            }
            if (path == "/sw")
            {
                if (Array.IndexOf(Avionics.Switches, t) < 0) return "Neznámý povel."; if (cfg.Mode != OutMode.Game) return "Jde jen při přímém spojení se hrou."; if (engine.Paused) return "Program je pozastavený.";
                bool? sn = tele.State(t); if (sn == null) return "Hra stav téhle funkce neposílá."; engine.Do(GameAction.All.Find(x => x.State == t && x.Desired == !sn.Value), "Tablet"); return "";
            }
            string act = path == "/mfd" ? Pips.MfdAction(t) : Pips.Action(t, d); if (act == null) return "Neznámý povel.";
            string key = Pips.Key(act, GameClient()); var c = GameKeys.ToCombo(key); if (c == null) return path == "/mfd" ? "Ve hře na to není klávesa. Na PC: Palubní systémy → Klávesy pro MFD." : "Tahle funkce nemá ve hře klávesu. Nastav ji v Klávesy ve hře.";
            string err = engine.Tap(c, d == "max" || d == "min" ? 450 : 90); Program.Trace("tablet: " + act + " = " + key + (err == "" ? "" : " – " + err)); return err;
        }
        // hlasove povely: posloucha se jen pri drzenem tlacitku, jedna veta = jedna akce
        readonly Commands cmds = new Commands(Path.Combine(Path.GetDirectoryName(Settings.DefaultPath), "povely.txt")); readonly Talk talk = new Talk(); VoiceForm voiceForm; int sample;
        void SetUpTalk()
        {
            talk.Bind = cfg.TalkKey; talk.Device = cfg.MicName; talk.On = cfg.Opt["voicecmd"]; Sound.Quiet = delegate { return talk.Listening; };
            talk.State += delegate(bool on) { Ui(delegate { if (on) { lbJoy.Text = "● Poslouchám…"; lbJoy.ForeColor = Theme.Accent; } else { lbJoy.ForeColor = Theme.Dim; ShowJoys(); } }); };
            talk.Trouble += delegate(string t) { Ui(delegate { if (voiceForm != null) voiceForm.Trouble(t); else { AddLog("Hlas: " + t); if (cfg.Sound) Sound.Refused(); } }); };
            talk.Heard += delegate(float[][] p) { Ui(delegate { if (voiceForm != null) voiceForm.Hear(p); else Obey(p); }); };
        }
        void Obey(float[][] p)
        {
            string why; var c = cmds.Match(p, out why); if (c == null) { Note("Hlas: " + why); if (cfg.Sound) Sound.Refused(); return; }
            string label = "Hlas „" + c.Name + "“"; Program.Trace(label + " " + why);
            if (c.Action == "app:card") { PrintCard(); return; } if (c.Action.StartsWith("api:")) { var a = GameAction.Find(c.Action.Substring(4)); if (a != null) engine.Do(a, label); return; }
            var k = Commands.Key(c.Action); if (k == null) return; string key = Pips.Key(k, GameClient()); var co = GameKeys.ToCombo(key);
            string err = co == null ? "ve hře na to není klávesa, doplň ji v Zvuk, Hlasové povely" : engine.Tap(co, k.Label.Contains("(Hold)") ? 600 : 90); if (err != "" && cfg.Sound) Sound.Refused();
            Note(label + " → " + k.Label + (err == "" ? "" : " – NEPROVEDENO: " + err));
        }
        string client; bool clientDone; string GameClient() { if (!clientDone || client == null && cfg.GameDir != "") { client = GameKeys.Find(cfg.GameDir); clientDone = true; } return client; }
        void SaveCfg() { try { cfg.Save(Settings.DefaultPath); } catch (Exception ex) { AddLog("Nastavení se neuložilo: " + ex.Message); } }

        void BuildUi()
        {
            Text = Program.Title;
            Font = new Font("Segoe UI", 9f); ClientSize = new Size(860, 790); MinimumSize = new Size(720, 420);
            StartPosition = FormStartPosition.CenterScreen;
            var bar = new System.Windows.Forms.Panel { Dock = DockStyle.Top, Height = 62 };
            Section conn = new Section("Spojení se hrou", 72), tools = new Section("Nástroje", 76);
            secPic = new Section("Obrázek panelu", 292); secPic.Body.Controls.Add(pic); pic.Dock = DockStyle.Fill; pic.Text2 = RowText; pic.Picked += PickRow; secPanel = new Section("Switch Panel", 400); secLog = new Section("Výpis", 130);
            var top = new System.Windows.Forms.Panel { Dock = DockStyle.Top, Height = 74 };
            var btAv = new Button { Text = "Palubní systémy…" }; btAv.SetBounds(290, 6, 130, 28); btAv.Click += delegate { using (var f = new AvionicsForm(av, cfg, SaveCfg, SetWeb, GameClient)) f.ShowDialog(this); };
            var btKeys = new Button { Text = "Klávesy ve hře…" }; btKeys.SetBounds(12, 6, 130, 28); btKeys.Click += delegate { using (var f = new KeysForm(cfg, SaveCfg)) f.ShowDialog(this); };
            var btWeb = new Button { Text = "Druhá obrazovka" }; btWeb.SetBounds(150, 6, 132, 28); btWeb.Click += delegate { SetWeb(true); if (av.Web.Listening > 0) try { Process.Start(new ProcessStartInfo(av.Web.Url(false)) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { } };
            new ToolTip().SetToolTip(btWeb, "Otevře stránku v prohlížeči. Adresu pro tablet najdeš v Palubních systémech.");
            var btOv = new Button { Text = "Upravit overlay…" }; btOv.SetBounds(290, 6, 130, 28); btOv.Click += delegate { EditOverlay(); }; btAv.Left = 428;
            var btCk = new Button { Text = "Checklist ▶" }; btCk.SetBounds(566, 6, 104, 28); btCk.Click += delegate { if (av.Check.Active) av.Check.Stop(); else av.Check.Start(DateTime.UtcNow); };
            var lbCk = new Label { ForeColor = Theme.Dim, AutoEllipsis = true }; lbCk.SetBounds(680, 12, 168, 20); av.Check.Changed += delegate { btCk.Text = av.Check.Active ? "Checklist ■" : "Checklist ▶"; lbCk.Text = av.Check.Text; };
            var btFn = new Button { Text = "Funkce a overlay…" }; btFn.SetBounds(12, 40, 130, 28); btFn.Click += delegate { ShowFeatures(); };
            cbDemo.DropDownStyle = ComboBoxStyle.DropDownList; cbDemo.SetBounds(250, 6, 180, 24); for (int i = 1; i < LedDemo.Items.Length; i += 2) cbDemo.Items.Add(LedDemo.Items[i]); cbDemo.SelectedIndex = 0; cbDemo.SelectedIndexChanged += delegate { StartDemo(); };
            var lbLayer = new Label { Text = "Funkce pro polohu knoflíku:" }; lbLayer.SetBounds(12, 44, 170, 20);
            cbLayer.DropDownStyle = ComboBoxStyle.DropDownList; cbLayer.SetBounds(190, 40, 240, 24); cbLayer.Items.AddRange(Plan.LayerTitles); cbLayer.SelectedIndex = 0;
            var lbHint = new Label { Text = "Šedé = ze společného", ForeColor = Theme.Dim }; lbHint.SetBounds(440, 44, 168, 20);
            cbLayer.SelectedIndexChanged += delegate { view = Plan.Layers[cbLayer.SelectedIndex]; ShowActions(); };
            lbPanel.SetBounds(216, 34, 170, 20); lbPanel.Text = "○ Bez Switch Panelu"; lbPanel.ForeColor = Theme.Dim; lbJoy.SetBounds(392, 34, 336, 20); lbJoy.ForeColor = Theme.Dim; lbJoy.AutoEllipsis = true;
            
            lbOut.SetBounds(216, 10, 510, 20); lbOut.AutoEllipsis = true;
            leds.SetBounds(736, 8, 112, 36); new ToolTip().SetToolTip(leds, "Kontrolky na panelu: levá, příďová, pravá");
            rbKey.Text = "Klávesnice (záloha)"; rbKey.SetBounds(400, 8, 150, 24); rbKey.Checked = cfg.Mode == OutMode.Keyboard;
            rbJoy.Text = "Přímé spojení se hrou"; rbJoy.SetBounds(12, 8, 170, 24); rbJoy.Checked = cfg.Mode == OutMode.Game;
            btPass.Text = "Vložit heslo ze hry"; btPass.SetBounds(190, 6, 160, 28);
            cbSound.Checked = cfg.Sound; soundPage = new SoundPage(cfg, cbSound, SaveCfg, delegate { Voice.Prepare(cfg.Say, cfg.VoiceName, cfg.Opt["shipfx"], cfg.Opt["headset"]); }, TestAlert, SeeLeds, delegate { using (voiceForm = new VoiceForm(cfg, cmds, talk, SaveCfg, GameClient)) voiceForm.ShowDialog(this); voiceForm = null; });
            cbGame.Text = "Klávesy posílat jen do Star Citizenu"; cbGame.SetBounds(560, 8, 280, 24); cbGame.Checked = cfg.OnlyInGame;
            btPause.Text = "Pozastavit"; btPause.SetBounds(12, 40, 110, 28);
            var btTest = new Button { Text = "Vyzkoušet řádek za 3 s" }; btTest.SetBounds(446, 5, 160, 28);
            var btClear = new Button { Text = "Smazat klávesu" }; btClear.SetBounds(614, 5, 120, 28);
            var btDef = new Button { Text = "Výchozí" }; btDef.SetBounds(742, 5, 90, 28);
            var btAdmin = new Button { Text = "Spustit jako správce" }; btAdmin.SetBounds(130, 40, 160, 28);
            btAdmin.Visible = !IsAdmin();
            var brand = new Brand(); brand.SetBounds(12, 12, 188, 36); bar.Controls.AddRange(new Control[] { btUpdate, brand, lbOut, lbPanel, lbJoy, leds });
            conn.Body.Controls.AddRange(new Control[] { rbJoy, btPass, rbKey, cbGame, btPause, btAdmin });
            tools.Body.Controls.AddRange(new Control[] { btKeys, btWeb, btOv, btAv, btCk, lbCk, btFn });
            top.Controls.AddRange(new Control[] { cbDemo, btTest, btClear, btDef, lbLayer, cbLayer, lbHint });

            var lbLed = new Label { Text = "Jas kontrolek:" }; lbLed.SetBounds(12, 10, 88, 20);
            var cbLed = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; cbLed.SetBounds(102, 6, 130, 24);
            cbLed.Items.AddRange(new object[] { "Plný", "Tlumený", "Nejslabší", "Vypnuto" }); cbLed.SelectedIndex = cfg.Leds; panel.Level = cfg.Leds;
            cbLed.SelectedIndexChanged += delegate { cfg.Leds = panel.Level = cbLed.SelectedIndex; ledNow = -1; SaveCfg(); };
            panel.Note += delegate(string t) { Program.Trace(t); Ui(delegate { AddLog(t); }); };
            btUpdate.Text = "Nová verze – restartovat program"; btUpdate.SetBounds(520, 32, 210, 28); btUpdate.Visible = false;
            btUpdate.Click += delegate { if (File.Exists(NewExe) || fresh == null) Update2(); else Fetch(); };
            top.Controls.AddRange(new Control[] { lbLed, cbLed });

            grid.Dock = DockStyle.Fill; grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false; grid.AllowUserToResizeRows = false;
            grid.RowHeadersVisible = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.MultiSelect = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill; grid.EditMode = DataGridViewEditMode.EditOnEnter;
            string[] heads = { "Prvek", "Poloha", "Klávesa (dvojklik = změnit)" };
            foreach (var t in heads) grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = t, ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable });
            var combo = new DataGridViewComboBoxColumn { HeaderText = "Funkce ve hře (klikni = změnit)", FillWeight = 170, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing, FlatStyle = FlatStyle.Flat };
            combo.Items.Add("–"); combo.Items.Add("(jako společné)");
            foreach (var a in GameAction.All) combo.Items.Add(a.Title);
            grid.Columns.Add(combo);
            grid.DataError += delegate(object o, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Držet", FillWeight = 40, FlatStyle = FlatStyle.Flat });
            FillGrid();

            log.Dock = DockStyle.Fill; log.IntegralHeight = false; secLog.Body.Controls.Add(log); secPanel.Body.Controls.Add(grid); secPanel.Body.Controls.Add(top);
            foreach (var c in new Control[] { secLog, tools, conn }) work.Controls.Add(c); for (int i = 0; i < 3; i++) { last[i].AutoEllipsis = true; last[i].SetBounds(12, 6 + i * 21, lastBox.Width - 24, 20); last[i].Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; if (i == 0) last[i].Font = new Font("Segoe UI", 10f, FontStyle.Bold); lastBox.Controls.Add(last[i]); } ShowLast();
            panelPage.Controls.Add(secPanel); panelPage.Controls.Add(lastBox); panelPage.Controls.Add(secPic); shipPage = new ShipPage(ships, Path.Combine(Program.DataDir, "lod.txt")); ships.Loaded += delegate { Ui(delegate { shipPage.Invalidate(); }); };
            pages = new Control[] { home = new HomeView(av, glog, av.Hangar), shipPage, new DealsPage(glog, missions, hunt), new BluePage(glog, hunt, missions), new GoodsPage(), panelPage, soundPage, radioPage = new RadioPage(delegate { return cfg.TalkKey; }), work }; home.Deaths = deaths; var tabs = new System.Windows.Forms.Panel { Dock = DockStyle.Top, Height = 36 };
            for (int i = 0; i < pages.Length; i++) { int k = i; pages[i].Dock = DockStyle.Fill; pages[i].Visible = i == 0; Controls.Add(pages[i]); var b = new Button { Text = pageNames[i] };  b.Click += delegate { ShowPage(k); }; tabs.Controls.Add(b); pageButtons[i] = b; }
            tabBar = tabs; tabs.Controls.Add(btCards); btCards.Click += delegate { CardMenu(); }; new ToolTip().SetToolTip(btCards, "Vybrat, které karty jsou vidět"); tabs.Resize += delegate { LayoutTabs(); };
            Controls.Add(tabs); Controls.Add(bar); WireHome();
            var foot = new Label { Dock = DockStyle.Bottom, Height = 22, Text = "verze " + Updater.Mine.ToString(3) + "   ·   vytvořil M3CT0S", TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0, 0, 10, 0) }; Controls.Add(foot);
            Theme.Apply(this); Theme.Paint(btUpdate, true, Theme.Warn); ShowPage(0); lbJoy.ForeColor = foot.ForeColor = Theme.Dim;
            string[] ids = { "ui.conn", "ui.tools", "ui.pic", "ui.panel", "ui.log" }; var secs = new[] { conn, tools, secPic, secPanel, secLog }; fixedBars = new Control[] { bar, tabs, foot, secPic, lastBox }; last[0].ForeColor = Theme.Text; last[1].ForeColor = last[2].ForeColor = Theme.Dim;
            for (int i = 0; i < ids.Length; i++) { string id = ids[i]; var se = secs[i]; se.Open = cfg.Opt[id]; se.Style(); se.Toggled += delegate { cfg.Opt[id] = se.Open; if (se.Open) OnlyOne(se); SaveCfg(); Arrange(); }; }
            OnlyOne(secPic);
            Joys.Changed += delegate { Ui(ShowJoys); }; Arrange(); ShowJoys();

            rbKey.CheckedChanged += delegate { ApplyMode(); };
            cbSound.CheckedChanged += delegate { cfg.Sound = cbSound.Checked; if (!cfg.Sound) Sound.Stop(); SaveCfg(); soundPage.Hint(); };
            btPass.Click += delegate
            {
                using (var d = new PassDialog())
                    if (d.ShowDialog(this) == DialogResult.OK) { cfg.Pass = d.Result; ApplyMode(); }
            };
            cbGame.CheckedChanged += delegate { cfg.OnlyInGame = cbGame.Checked; SaveCfg(); };
            btPause.Click += delegate
            {
                engine.Paused = !engine.Paused; engine.ReleaseHeld();
                btPause.Text = engine.Paused ? "Pokračovat" : "Pozastavit";
                Theme.Paint(btPause, engine.Paused, Theme.Warn);
            };
            btTest.Click += delegate
            {
                var r = Current(); if (r == null) return;
                AddLog("Za 3 s pošlu: " + r.Control + " " + r.Position + ". Přepni se do hry.");
                var t = new System.Windows.Forms.Timer { Interval = 3000 };
                t.Tick += delegate { t.Dispose(); engine.Test(r); };
                t.Start();
            };
            btClear.Click += delegate { var r = Current(); if (r != null) { r.Keys = ""; grid.CurrentRow.Cells[2].Value = ""; SaveCfg(); } };
            btDef.Click += delegate
            {
                if (MessageBox.Show(this, "Vrátit všechna přiřazení na výchozí?", Program.Title, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                engine.ReleaseHeld(); engine.Flush();
                cfg.Rows = Map.Defaults(); cfg.Layout = Plan.Parse(Plan.Default); FillGrid(); SaveCfg(); SaveLayout();
            };
            btAdmin.Click += delegate
            {
                try { Program.ReleaseSingle(); Process.Start(new ProcessStartInfo(Application.ExecutablePath) { Verb = "runas", UseShellExecute = true }); Close(); }
                catch { Program.TakeSingle(); } // uzivatel zrusil dotaz Windows
            };
            grid.CellDoubleClick += delegate(object o, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex > 2) return;
                var r = (Row)grid.Rows[e.RowIndex].Tag;
                using (var d = new KeyDialog(r.Control + " – " + r.Position))
                    if (d.ShowDialog(this) == DialogResult.OK) { r.Keys = d.Result; grid.Rows[e.RowIndex].Cells[2].Value = d.Result; SaveCfg(); }
            };
            grid.CurrentCellDirtyStateChanged += delegate { if (!(grid.CurrentCell is DataGridViewTextBoxCell) && grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.CellValueChanged += delegate(object o, DataGridViewCellEventArgs e)
            {
                if (!ready || filling || e.RowIndex < 0) return;
                var gr = grid.Rows[e.RowIndex]; var r = (Row)gr.Tag;
                if (r == null) return;
                if (e.ColumnIndex == 3)
                {
                    string t = Convert.ToString(gr.Cells[3].Value);
                    var a = GameAction.All.Find(x => x.Title == t);
                    cfg.Layout.Set(view, r.Id, t == "(jako společné)" ? null : a == null ? "-" : a.Name);
                    SaveLayout(); Ui(ShowActions); return;
                }
                else if (e.ColumnIndex == 4) { r.Hold = (bool)gr.Cells[4].Value; engine.ReleaseHeld(); }
                else return;
                SaveCfg();
            };
        }

        Row Current() { return grid.CurrentRow == null ? null : (Row)grid.CurrentRow.Tag; }
        void FillGrid()
        {
            grid.Rows.Clear();
            foreach (var r in cfg.Rows) { int i = grid.Rows.Add(r.Control, r.Position, r.Keys, "–", r.Hold); grid.Rows[i].Tag = r; }
            ShowActions();
        }

        void ShowActions()
        {
            filling = true;
            foreach (DataGridViewRow gr in grid.Rows)
            {
                var r = (Row)gr.Tag; if (r == null) continue;
                var a = GameAction.Find(cfg.Layout.Get(view, r.Id));
                gr.Cells[3].Value = a == null ? "–" : a.Title;
                gr.Cells[3].Style.ForeColor = view != Plan.Common && cfg.Layout.Own(view, r.Id) == null ? Theme.Dim : Theme.Text;
            }
            filling = false; pic.Invalidate();
        }
        void SaveLayout()
        {
            pic.Invalidate();
            try { File.WriteAllText(Plan.FilePath, cfg.Layout.ToString(), Encoding.UTF8); layoutTime = File.GetLastWriteTimeUtc(Plan.FilePath); }
            catch (Exception ex) { AddLog("Rozložení se neuložilo: " + ex.Message); }
        }
        void LoadLayout()
        {
            try
            {
                if (!File.Exists(Plan.FilePath)) { SaveLayout(); return; }
                var t = File.GetLastWriteTimeUtc(Plan.FilePath);
                string was = File.ReadAllText(Plan.FilePath, Encoding.UTF8), now = Plan.Repair(was); var l = Plan.Parse(now);
                cfg.Layout = l; layoutTime = t; if (now != was) { SaveLayout(); AddLog("Knoflík: názvy poloh L a R vrácené zpátky. Funkce zůstaly na svých místech."); }
                foreach (var e in l.Errors) AddLog("rozlozeni.ini, " + e);
            }
            catch (IOException) { } // soubor se prave zapisuje, zkusi se za sekundu znovu
        }
        // Novy program lze polozit vedle jako MEKTOS.new.exe, vymeni se az po kliknuti
        static string NewExe { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MEKTOS.new.exe"); } }
        void Update2()
        {
            string me = Application.ExecutablePath, old = me + ".old";
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(me, old);
                try { File.Move(NewExe, me); } catch { File.Move(old, me); throw; }
                Program.ReleaseSingle();
                Process.Start(new ProcessStartInfo(me) { UseShellExecute = true });
                Close();
            }
            catch (Exception ex) { AddLog("Aktualizace se nepovedla: " + ex.Message); }
        }
        // Jednou za spusteni a pak po 6 hodinach se zepta na GitHubu, jestli neni novejsi verze. Stahuje se az po kliknuti.
        volatile Release fresh;
        void LookForUpdate()
        {
            new Thread(delegate()
            {
                while (!IsDisposed)
                {
                    try
                    {
                        var r = Updater.Check();
                        if (r != null && (fresh == null || fresh.Version != r.Version)) { fresh = r; Ui(delegate { AddLog("Je nová verze " + r.Version + (r.News == "" ? "." : ": " + r.News)); }); }
                    }
                    catch (Exception ex) { Program.Trace("aktualizace: " + ex.Message); } // bez internetu se nic nedeje
                    Thread.Sleep(6 * 3600 * 1000);
                }
            }) { IsBackground = true }.Start();
        }
        void Fetch()
        {
            var r = fresh; btUpdate.Enabled = false; btUpdate.Text = "Stahuji verzi " + r.Version + "…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = null;
                try { Updater.Download(r, NewExe); } catch (Exception ex) { err = ex.Message; }
                Ui(delegate { btUpdate.Enabled = true; if (err == null) Update2(); else AddLog("Aktualizace se nepovedla: " + err); });
            });
        }
        void CheckLayout()
        {
            bool local = File.Exists(NewExe) && !string.Equals(Path.GetFullPath(NewExe), Path.GetFullPath(Application.ExecutablePath), StringComparison.OrdinalIgnoreCase), show = local || fresh != null; btUpdate.Visible = show; lbJoy.Width = show ? 120 : 336;
            if (btUpdate.Enabled) btUpdate.Text = local || fresh == null ? "Nová verze – restartovat program" : "Stáhnout verzi " + fresh.Version;
            if (grid.IsCurrentCellInEditMode && grid.CurrentCell is DataGridViewComboBoxCell && grid.IsCurrentCellDirty) return;
            if (!File.Exists(Plan.FilePath) || File.GetLastWriteTimeUtc(Plan.FilePath) == layoutTime) return;
            var before = layoutTime; LoadLayout();
            if (layoutTime != before) { ShowActions(); AddLog("Načteno nové rozložení ze souboru."); }
        }

        void ApplyMode()
        {
            if (!ready) return;
            engine.ReleaseHeld(); engine.Flush();
            cfg.Mode = rbJoy.Checked ? OutMode.Game : OutMode.Keyboard;
            pic.Invalidate(); cbGame.Enabled = rbKey.Checked; btPass.Enabled = cbSound.Enabled = rbJoy.Checked;
            btPass.Text = cfg.Pass == "" ? "Vložit heslo ze hry" : "Změnit heslo ze hry";
            if (cfg.Mode == OutMode.Game) tele.Configure(cfg.Pass);
            else { tele.Configure(null); lbOut.Text = "Výstup: klávesnice"; lbOut.ForeColor = Theme.Good; }
            SaveCfg();
        }

        void ShowState(int s)
        {
            pic.State = s;
            foreach (DataGridViewRow gr in grid.Rows)
                gr.DefaultCellStyle.BackColor = ((Row)gr.Tag).IsActive(s) ? Theme.Active : Theme.Back;
            guard.LeverMoved(((s >> 19) & 1) == 1 ? true : ((s >> 18) & 1) == 1 ? (bool?)false : guard.Lever, DateTime.UtcNow);
        }

        readonly MissileGuard missile = new MissileGuard(); int mislNow = -1, radrNow = -1; bool? sensNow; readonly RadarGuard radar = new RadarGuard();
        readonly Avionics av; int swWas = -1;
        // jen pro zkousku pri sestaveni, viz Program.Probe
        public void Probe(StreamWriter w, string pics)
        {
            int step = 0; var t = new System.Windows.Forms.Timer { Interval = 700 };
            Action<string> shot = delegate(string n) { using (var b = new Bitmap(Width, Height)) { DrawToBitmap(b, new Rectangle(0, 0, Width, Height)); b.Save(Path.Combine(pics, n + ".png")); } };
            t.Tick += delegate
            {
                step++; if (step <= pages.Length) { ShowPage(step - 1); return; } int k = step - pages.Length;
                if (k == 1) { w.WriteLine("karty: " + pages.Length + ", radio: " + radioPage.State); ShowPage(7); }
                else if (k == 2) { shot("okno-radio"); if (OpusLib.Ready()) radioPage.Probe(true); }
                else if (k == 5) { w.WriteLine("radio pri vysilani: " + radioPage.State); shot("okno-vysila"); if (OpusLib.Ready()) radioPage.Probe(false); }
                else if (k == 7) { w.WriteLine("radio po pusteni: " + radioPage.State); Size = MinimumSize; }
                else if (k == 8)
                {
                    shot("okno-male"); var it = Array.Find(HudItem.All, x => x.Id == "radio"); var d = HudData.Sample();
                    using (var b = new Bitmap(it.W + 128, 140)) using (var g = Graphics.FromImage(b)) { g.Clear(Theme.Back); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; it.Paint(g, d, it.W, it.H(d, it.W)); g.TranslateTransform(it.W + 10, 0); it.Paint(g, d, 108, it.H(d, 108)); b.Save(Path.Combine(pics, "overlay-radio.png")); }
                    t.Dispose(); Close();
                }
            }; Shown += delegate { t.Start(); };
        }
        // z druhe obrazovky lze ovladat jen checklist a casovace, nikdy hru
        void WebCommand(string c, Dictionary<string, string> a)
        {
            string x, m; int id;
            if (c == "/checklist") { if (a.TryGetValue("on", out x) && x == "1") av.Check.Start(DateTime.UtcNow); else av.Check.Stop(); }
            else if (c == "/timer") { a.TryGetValue("n", out x); a.TryGetValue("m", out m); int min = Timers.Minutes(m); if (min > 0) av.Refinery.Add(x, min, DateTime.UtcNow); }
            else if (c == "/timerdel" && a.TryGetValue("id", out x) && int.TryParse(x, out id)) av.Refinery.Remove(id);
        }
        void SetWeb(bool on)
        {
            cfg.Opt["web"] = on; SaveCfg();
            if (!on) { av.Web.Stop(); av.Web.Listening = 0; return; }
            ThreadPool.QueueUserWorkItem(delegate { try { Pips.Key("v_engineering_assignment_reset", GameClient()); } catch (Exception ex) { Program.Trace("klavesy hry: " + ex.Message); } }); // at prvni klepnuti neceka
            try { av.Web.Start(cfg.Opt["weblan"], WebScreen.Port); }
            catch (SocketException) { try { av.Web.Start(cfg.Opt["weblan"], 0); } catch (SocketException ex) { av.Web.Listening = 0; Note("Druhá obrazovka nejde spustit: " + ex.Message); } }
        }
        void Note(string t) { Program.Trace(t); AddLog(t); }
        readonly JumpTime jump = new JumpTime();
        void UpdateMissile()
        {
            int m = cfg.Mode == OutMode.Game ? tele.Lamp(10) : 0;
            if (m != mislNow) { Program.Trace("kontrolka MISL: " + mislNow + " -> " + m); mislNow = m; }
            missile.Tick(m, DateTime.UtcNow);
            if (tick % 2 == 0) { av.Tick(DateTime.UtcNow); ShowOverlay(); }
            bool on = cfg.Mode == OutMode.Game; bool? se = on ? tele.State("sensors") : null; int rl = on ? tele.Lamp(7) : 0;
            if (se != sensNow || rl != radrNow) { Program.Trace("radar: proud " + (se == null ? "?" : se.Value ? "ano" : "ne") + ", kontrolka RADR " + rl); sensNow = se; radrNow = rl; }
            radar.Tick(se, on ? tele.State("engines") : null, on && tele.State("jump") == true, DateTime.UtcNow);
        }

        readonly System.Windows.Forms.Timer fast = new System.Windows.Forms.Timer(); DateTime fxAt = DateTime.MinValue, demoAt; string fx = ""; int fxMs, jas; string seeId = ""; LedPlan see; /* okenko s nastavenim kontrolek je otevrene */ string demo = ""; readonly ComboBox cbDemo = new ComboBox();
        FeaturesForm features; // zustava otevrene vedle hlavniho okna
        void ShowFeatures()
        {
            if (features != null && !features.IsDisposed) { features.Activate(); return; }
            features = new FeaturesForm(cfg, PanelUi, delegate { guard.Off = !cfg.On("gear"); if (missile.Inbound && !cfg.On("missile")) Sound.Stop(); SaveCfg(); }, EditOverlay); features.Show(this);
        }
        // kontrolky k upozorneni podle toho, co je vybrane v karte Zvuk
        void Flash(string id, bool demo = false)
        {
            if (cfg.Lamps(id).Empty || cfg.BySound(id)) return; // rozsviti se samo, az zvuk zazni
            fx = id; fxAt = DateTime.UtcNow; fxMs = demo && Alerts.Lasting(id) ? 3000 : cfg.Lamps(id).Slow ? 2000 : 1200; fast.Start();
        }
        System.Windows.Forms.Timer testEnd;
        void TestAlert(string id)
        {
            if (!missile.Inbound) Sound.Stop(); if (testEnd != null) { testEnd.Dispose(); testEnd = null; } Flash(id, true);
            if (id == "lock") Sound.Locked(); else if (id == "gear") Sound.Alarm(); else if (id == "radar") Sound.Radar(); else if (id == "refused") Sound.Refused();
            else if (id == "missile") { Sound.Missile(); var t = testEnd = new System.Windows.Forms.Timer { Interval = Math.Max(3000, Math.Min(7000, Sound.LastMs)) }; t.Tick += delegate { t.Dispose(); if (testEnd == t) testEnd = null; if (!missile.Inbound) Sound.Stop(); }; t.Start(); }
            else Sound.Test(id);
        }
        // plan z karty Zvuk; bez zvuku se misto jeho rytmu blika normalne
        byte Glow(string id, byte under, double ms) { return cfg.Lamps(id).Light(under, ref jas, ms, cfg.Audible(id) ? Sound.Beat(id) : null); }
        void SeeLeds(string id, LedPlan p) { seeId = id; see = p; fast.Start(); }
        static double Ms { get { return DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerMillisecond; } }
        void StartDemo()
        {
            demo = LedDemo.Items[cbDemo.SelectedIndex * 2]; demoAt = DateTime.UtcNow;
            if (demo != "" && cfg.Leds == 3) AddLog("Kontrolky máš vypnuté, zkoušku neuvidíš. Změň Jas kontrolek.");
        }
        void UpdateGear()
        {
            byte led;
            if (cfg.Mode == OutMode.Game && !engine.Paused) led = guard.Tick(tele.Gear, DateTime.UtcNow);
            else led = (byte)(guard.Lever == true ? 7 : 0); // bez spojeni se hrou kontrolky ukazuji jen polohu paky
            jas = 0; if (guard.Warned) led = Glow("gear", (byte)(tele.Gear == GearState.Deployed ? 7 : 0), Ms);
            byte? jump = led == 0 && !guard.Warned && !engine.Paused ? av.Leds(DateTime.UtcNow) : null; if (jump != null) led = jump.Value;
            // v boji prednost pred skokem; s vysunutym podvozkem ukazuji kontrolky dal podvozek
            bool up = cfg.Mode == OutMode.Game && !engine.Paused && !guard.Warned && tele.Gear != GearState.Deployed && tele.Gear != GearState.Deploying && tele.Gear != GearState.Retracting;
            string hid = av.Voice.HullLevel == 2 ? "hull25" : "hull50"; if (up && av.Voice.HullLevel > 0 && jump == null && cfg.On(hid)) led = Glow(hid, led, Ms);
            bool bare = up && av.Voice.ShieldsDown && cfg.On("shields") && !cfg.Lamps("shields").Empty; if (bare) led = Glow("shields", led, Ms);
            if (demo != "")
            {
                byte? d = LedDemo.Get(demo, (DateTime.UtcNow - demoAt).TotalSeconds, DateTime.UtcNow);
                if (d == null || guard.Warned) cbDemo.SelectedIndex = 0; else led = d.Value; // skutecne varovani ma prednost
            }
            double fm = (DateTime.UtcNow - fxAt).TotalMilliseconds; if (fm >= 0 && fm < fxMs && !guard.Warned && !bare) led = Glow(fx, led, fm);
            string snd = Sound.Sounding; if (snd != "" && snd != "missile" && !guard.Warned && !bare && cfg.BySound(snd)) led = Glow(snd, led, Ms);
            if (missile.Inbound && cfg.On("missile")) led = Glow("missile", led, Ms); else if (see != null && !guard.Warned && !bare) { led = see.Light(tele.Gear == GearState.Deployed ? (byte)7 : (byte)0, ref jas, Ms, Sound.Beat(seeId)); }
            else if (snd == "missile" && cfg.BySound(snd)) led = Glow(snd, led, Ms);
            leds.Bits = pic.Bits = cfg.Leds == 3 ? 0 : led;
            ledHud = led; if ((led | jas << 8) == ledNow) return;
            ledNow = led | jas << 8; panel.Leds(led, jas);
        }

        static bool IsAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; }
        }
    }

    // ---------- Aktualizace z GitHubu ----------
    class Release { public string Version, Hash, News; }

    static class Updater
    {
        public static string Base = "https://raw.githubusercontent.com/M3CT0S/McFlightBuddy---Star-Citizen-companion/";
        const string Next = "https://raw.githubusercontent.com/M3CT0S/MEKTOS/"; // kdyby se repozitar prejmenoval
        public static Version Mine { get { return typeof(Updater).Assembly.GetName().Version; } }

        // verze.txt: 1. radek verze, 2. SHA-256 programu, 3. co je noveho
        public static Release Parse(string text, Version mine)
        {
            var l = text.Replace("\r", "").Split(new[] { '\n' }); Version v;
            if (l.Length < 2 || !Version.TryParse(l[0].Trim(), out v)) return null;
            string h = l[1].Trim().ToLowerInvariant(); if (h.Length != 64) return null;
            foreach (char c in h) if ("0123456789abcdef".IndexOf(c) < 0) return null;
            v = new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
            if (v <= mine) return null;
            return new Release { Version = v.Build == 0 ? v.Major + "." + v.Minor : v.Major + "." + v.Minor + "." + v.Build, Hash = h, News = l.Length > 2 ? l[2].Trim() : "" };
        }
        public static byte[] Get(string path)
        {
            // stary .NET sam od sebe TLS 1.2 nepouzije
            System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;
            using (var w = new System.Net.WebClient()) return w.DownloadData(Base + path);
        }
        public static Release Check()
        {
            byte[] b;
            try { b = Get("main/verze.txt"); }
            catch (System.Net.WebException ex) { var w = ex.Response as System.Net.HttpWebResponse; if (w == null || (int)w.StatusCode != 404 || Base == Next) throw; string was = Base; Base = Next; try { b = Get("main/verze.txt"); } catch { Base = was; throw; } }
            return Parse(Encoding.UTF8.GetString(b), Mine);
        }
        // Ulozi se jen soubor, ktery presne odpovida otisku z verze.txt
        public static void Download(Release r, string target)
        {
            var b = Get("main/MEKTOS.exe"); string h;
            using (var sha = new SHA256Managed()) h = BitConverter.ToString(sha.ComputeHash(b)).Replace("-", "").ToLowerInvariant();
            if (h != r.Hash) throw new InvalidDataException("stažený soubor nesouhlasí s otiskem, zkus to později.");
            string part = target + ".part"; File.WriteAllBytes(part, b);
            if (File.Exists(target)) File.Delete(target); File.Move(part, target);
        }
    }

    static class Program
    {
        public const string Title = "MEKTOS";
        // ikona je primo v programu; kdyz ji nekdo sestavi bez ni, zustane bezna
        public static byte[] Data(string name)
        {
            using (var s = typeof(Program).Assembly.GetManifestResourceStream(name)) { if (s == null) return null; var b = new byte[s.Length]; int n = 0, k; while (n < b.Length && (k = s.Read(b, n, b.Length - n)) > 0) n += k; return b; }
        }
        static Icon ico; static bool icoDone;
        public static Icon Ico { get { if (!icoDone) { icoDone = true; try { var b = Data("ikona.ico"); if (b != null) ico = new Icon(new MemoryStream(b)); } catch (Exception ex) { Trace("ikona: " + ex.Message); } } return ico; } }
        // Nastaveni, heslo a povely. Driv slozka PanelBridge, jednou se prejmenuje; kdyz to nejde, pouziva se dal ta stara.
        static string dataDir;
        public static string DataDir { get { if (dataDir == null) dataDir = Pick(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)); return dataDir; } }
        public static string Pick(string root)
        {
            string now = Path.Combine(root, "MEKTOS"), was = Path.Combine(root, "PanelBridge");
            if (Directory.Exists(now) || !Directory.Exists(was)) return now;
            try { Directory.Move(was, now); return now; } catch (IOException) { return was; } catch (UnauthorizedAccessException) { return was; }
        }
        // Program se driv jmenoval PanelBridge a McFlightBuddy: jednou prejmenuje sam sebe a spusti se pod novym jmenem.
        // Kdyz nekdo spusti rovnou stazenou MEKTOS.new.exe, dokonci se aktualizace sama: stara verze se odlozi a nova dostane jeji jmeno.
        public static bool Install(string me, string name)
        {
            string old = name + ".old";
            try
            {
                bool had = File.Exists(name); if (had) { if (File.Exists(old)) File.Delete(old); File.Move(name, old); }
                try { File.Move(me, name); } catch { if (had) File.Move(old, name); throw; }
                return true;
            }
            catch (Exception ex) { Trace("aktualizace: " + ex.Message); return false; }
        }
        static bool Renamed()
        {
            string me = Application.ExecutablePath, name = Path.Combine(Path.GetDirectoryName(me), "MEKTOS.exe"), file = Path.GetFileName(me).ToLowerInvariant();
            if (file == "mektos.new.exe")
            {
                if (!Install(me, name)) return false;
                try { Process.Start(new ProcessStartInfo(name) { UseShellExecute = true }); return true; } catch (Exception ex) { Trace("aktualizace: " + ex.Message); return false; }
            }
            if (file != "panelbridge.exe" && file != "mcflightbuddy.exe") return false;
            try { if (File.Exists(name)) File.Delete(name); File.Move(me, name); } catch (Exception ex) { Trace("prejmenovani: " + ex.Message); return false; }
            try { File.Delete(me + ".old"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            try { Process.Start(new ProcessStartInfo(name) { UseShellExecute = true }); return true; } catch (Exception ex) { Trace("prejmenovani: " + ex.Message); try { File.Move(name, me); } catch (IOException) { } return false; }
        }
        static Mutex single;
        public static bool TakeSingle() { bool created; single = new Mutex(true, "PanelBridge_SwitchPanel", out created); return created; }
        public static void ReleaseSingle() { if (single != null) { single.Dispose(); single = null; } }

        // Zapis prubehu startu vedle programu, kdyz to nejde, tak do %APPDATA%\MEKTOS
        static string logPath;
        public static void Trace(string text)
        {
            try
            {
                if (logPath == null)
                {
                    logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "prubeh.txt");
                    try { File.WriteAllText(logPath, "", Encoding.UTF8); }
                    catch
                    {
                        string d = DataDir;
                        Directory.CreateDirectory(d); logPath = Path.Combine(d, "prubeh.txt"); File.WriteAllText(logPath, "", Encoding.UTF8);
                    }
                }
                lock (typeof(Program)) File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + text + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
        static void Fatal(object ex)
        {
            Trace("CHYBA: " + ex);
            Native.MessageBoxW(IntPtr.Zero, "MEKTOS narazil na chybu. Podrobnosti jsou v souboru:\n" + logPath + "\n\n" + ex, Title, 0x10);
        }

        // zkouska pri sestaveni: otevre skutecne okno s prazdnym nastavenim v docasne slozce, projde karty, vyfoti je a zapise, jak to dopadlo
        static int Probe(string file)
        {
            string home = Path.Combine(Path.GetTempPath(), "mektos_" + Guid.NewGuid().ToString("N")), pics = Path.GetDirectoryName(Path.GetFullPath(file)); Directory.CreateDirectory(home); dataDir = home;
            using (var w = new StreamWriter(file, true, new UTF8Encoding(false)) { AutoFlush = true })
                try { Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); var f = new MainForm(); f.Probe(w, pics); Application.Run(f); w.WriteLine("OKNO: hotovo"); return 0; }
                catch (Exception ex) { w.WriteLine("OKNO PAD: " + ex); return 9; }
                finally { try { Directory.Delete(home, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }

        [STAThread]
        static int Main(string[] args)
        {
            // --test vsechno, --test radio jen radio, --test zaklad vsechno krome nej (jdou pustit naraz), --test 2942 i s telemetrii
            if (args.Length > 0 && args[0] == "--test") { Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true }); return SelfTest.Run(args); }
            if (args.Length > 1 && args[0] == "--okno") return Probe(args[1]);
            Trace("start, Windows " + Environment.OSVersion.Version + ", .NET " + Environment.Version + ", 64bit " + Environment.Is64BitProcess);
            AppDomain.CurrentDomain.UnhandledException += delegate(object o, UnhandledExceptionEventArgs e) { Fatal(e.ExceptionObject); };
            try { return RunWindow(); }
            catch (Exception ex) { Fatal(ex); return 2; }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int RunWindow()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object o, ThreadExceptionEventArgs e) { Fatal(e.Exception); };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (Path.DirectorySeparatorChar == '\\' && Renamed()) return 0;
            if (!TakeSingle()) { Trace("uz bezi"); MessageBox.Show("MEKTOS už běží. Najdeš ho na hlavním panelu, nebo ho ukonči ve Správci úloh."); return 1; }
            Trace("vytvarim okno");
            Thread intro = null; try { if (Settings.Load(Settings.DefaultPath).On("splash")) intro = Splash.Run(); } catch (Exception ex) { Trace("animace: " + ex.Message); }
            var f = new MainForm(); if (intro != null) intro.Join(2500);
            f.Shown += delegate { Trace("okno zobrazeno"); f.Activate(); };
            Application.Run(f);
            Trace("konec");
            return 0;
        }
    }

    static class SelfTest
    {
        class Fake : IOutput
        {
            public List<string> E = new List<string>(); public bool? St; public bool Jump; public string Err;
            public void Key(int c, bool d) { E.Add((d ? "+" : "-") + KeyCombo.Name(c)); }
            public string Action(GameAction a) { E.Add(a.Name); return Err; }
            public bool? GameState(string id) { return id == "jump" ? Jump : St; }
            public string Raw() { return ""; }
            public string Take() { string s = string.Join(" ", E.ToArray()); E.Clear(); return s; }
        }
        static int fails;
        static void Eq(string name, string want, string got)
        {
            bool ok = want == got; if (!ok) fails++;
            Console.WriteLine((ok ? "OK   " : "FAIL ") + name + (ok ? "" : ": cekano [" + want + "] dostal [" + got + "]"));
        }
        static void SelfShip()
        {
            var wx = Json.Parse(MainForm.WebHud(HudData.Sample(), Ship.Others[0], new List<string> { "a \"b\"" })); Eq("druha obrazovka: radio", "Letka/Bravo, Žluťoučký/rx", string.Join("/", ((List<object>)Json.List(wx, "radio")[1]).ConvertAll(delegate(object x) { return "" + x; }).ToArray())); Eq("druha obrazovka: data", "Pravá ruka|a \"b\"|2|Dogfight zblízka", ((List<object>)Json.List(wx, "hurt")[0])[0] + "|" + Json.List(wx, "tips")[0] + "|" + Json.List(wx, "deals").Count + "|" + Json.Str(wx, "style"));
            string js = "{\"data\":{\"class_name\":\"ORIG_m80\",\"game_name\":\"Origin M80\",\"role\":\"Heavy Fighter\",\"size_class\":2,\"shield_hp\":20000,\"health\":17000,\"speed\":{\"scm\":225,\"max\":1400,\"boost_forward\":560,\"zero_to_scm\":1.46,\"scm_to_zero\":5.91},\"agility\":{\"pitch\":38,\"yaw\":30,\"roll\":150},\"afterburner\":{\"pitch_boost_multiplier\":1.2,\"regen_time\":27.3},\"propulsion\":{\"thrusters\":[{\"type\":\"Main\",\"g\":15.76},{\"type\":\"Retro\",\"g\":3.88}]}}}";
            var s = Ship.Read(js); Eq("lod: m80", "Přepad a odlet (run and gun) 15.76 7", s.Style() + " " + s.Main.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + s.Tips().Count); string st = ""; foreach (var o in Ship.Others) st += o.Style() + "|"; Eq("lod: ostatni", "Dogfight zblízka|Dogfight i přepad|Univerzální bojovník|Nehoň se s menšími|", st); Eq("lod: jiny tvar dat", "15.8", Ship.Read(js.Replace("[{\"type\":\"Main\",\"g\":15.76},{\"type\":\"Retro\",\"g\":3.88}]", "{\"Main\":{\"g\":15.8}}")).Main.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Eq("mista", "Checkmate > Pyro|Jackson's Swap > Bloom > Pyro|Security Post Kareah > Cellin > Stanton|Monox > Pyro|Pyro|Levski > Delamar > Nyx|HUR-L1 > Hurston > Stanton|X", Loc.From("Pyro System › Pyro › Checkmate") + "|" + Loc.From("Pyro System › Pyro › Bloom › Jackson's Swap") + "|" + Loc.From("Stanton › Crusader › Cellin › Security Post Kareah") + "|" + Loc.From("Pyro System › Pyro › Monox") + "|" + Loc.From("Pyro System › Pyro") + "|" + Loc.Full("Levski") + "|" + Loc.Full("HUR-L1").Replace("L1 > ", "L1 > Hurston > ") + "|" + Loc.Full("X"));
            var l = new Loc { Name = "Shubin Mining SAL-2", Body = "Lyria", Sys = "Stanton" }; Func<string, int> w = t => t.Length; Eq("mista: malo mista", "Shubin Mining SAL-2 > Lyria > Stanton|Shubin Mining SAL-2 > Stanton|Shubin Mi… > Stanton|Stanton", l.Fit(w, 60) + "|" + l.Fit(w, 30) + "|" + l.Fit(w, 20) + "|" + l.Fit(w, 9));
        }
        static void SelfHunt(Func<double, DateTime> at)
        {
            var g = new GameLog(null); int sec = 10; Func<string, string> ts = delegate(string x) { return "<2026-12-27T09:22:" + (sec++).ToString("00") + ".000Z> [Notice] " + x; }; Func<string, string, string> nt = delegate(string t, string id) { return ts("<SHUDEvent_OnNotification> Added notification \"" + t + ": \" [1] to queue. New queue size: 1, MissionId: [" + id + "], ObjectiveId: []"); };
            Func<string> st = delegate { string o = ""; foreach (var x in g.Deals) o += x.Title + "/" + x.Goal + "/" + x.Def + "/" + x.State + " "; return o.Trim(); };
            g.Line(ts("<Join PU> x")); g.Line(nt("Contract Accepted:  Repair Location", "a1")); g.Line(nt("Contract Accepted:  Danger: Weapons", "b2")); g.Line(nt("New Objective: Go to ~mission(Location|Name) now", "a1")); g.Line(ts("<CLocalMissionPhaseMarker::CreateMarker> Creating objective marker: missionId [b2], generator name [X], contract [Y], contractDefinitionId[d-9], objectiveId [q]")); Eq("kontrakty: prijate", "Repair Location/Go to … now// Danger: Weapons//d-9/", st());
            g.Line(ts("<MissionEnded> Received MissionEnded push message for: mission_id a1 - mission_state MISSION_STATE_COMPLETED [Team]")); g.Line(ts("<Join PU> x")); Eq("kontrakty: po pripojeni", "COMPLETED LOST", g.Deals[0].State + " " + g.Deals[1].State); g.Line(nt("Contract Accepted:  Danger: Weapons", "b2")); Eq("kontrakty: znovu ohlaseny", "2 []", g.Deals.Count + " [" + g.Deals[1].State + "]");
            string f = Path.GetTempFileName(); File.WriteAllText(f, "soubor\tstary.log\n"); var g2 = new GameLog(f); g2.Line(ts("<Join PU> x")); g2.Line(nt("Contract Accepted:  A", "z")); g2.Save(at(0)); g2 = new GameLog(f); Eq("kontrakty: ulozeni", "A True", g2.Deals[0].Title + " " + (g2.Deals[0].State == "")); File.Delete(f);
            f = Path.GetTempFileName(); File.Delete(f); var h = new Hunt(f); var b = new Blue.B { Name = "Fridan", Uuid = "u" }; b.Mats.Add(new Hunt.Mat { Name = "Agricium", Scu = 0.5 }); b.Mats.Add(new Hunt.Mat { Name = "Hadanite", Count = 7 }); var b2 = new Blue.B { Name = "Tepilo" }; b2.Mats.Add(new Hunt.Mat { Name = "Agricium", Scu = 1 }); h.Toggle(b); h.Toggle(b2); h.All[0].Mats[1].Got = true; h.Save(); h = new Hunt(f); Eq("lov", "2|Agricium 1.5 SCU|Fridan|True 1", h.All.Count + "|" + h.Left().Replace(',', '.') + "|" + string.Join(",", h.Among(new[] { "X", "fridan", "Y" }).ToArray()).Replace("fridan", "Fridan") + "|" + h.Done("FRIDAN") + " " + h.All.Count); File.Delete(f);
            var sr = Sources.Read("{\"data\":{\"unlocking_missions\":[{\"title\":\"Protect ~mission(Objects)\",\"chance\":0.5,\"web_url\":\"https://x/missions/6c4b94f2-3b43-4e0a-9be5-93186e0a957e\"},{\"title\":\"Protect ~mission(Other)\",\"chance\":1,\"web_url\":\"\"}]}}"); Eq("lov: mise", "1 Protect … 2 1 6c4b94f2", sr.Count + " " + sr[0].Title + " " + sr[0].Count + " " + sr[0].Chance + " " + sr[0].Id.Substring(0, 8));
            var dt = new Deaths(null); for (int i = 0; i < 5; i++) dt.See(new Snap { InGame = true, Health = 1, Place = i < 4 ? "Pyro › Bloom" : "Klinika" }, at(i * 3)); dt.Add(new Snap { Contract = "K" }, at(12.5)); dt.Add(new Snap(), at(13)); Eq("smrt", "1 Pyro › Bloom pěšky K", dt.All.Count + " " + dt.Last.Place + " " + dt.Last.What + " " + dt.Last.Contract);
            Eq("overlay: tazeni za okraj", "150 125 50 250 120", HudWindow.Stretch(100, new Size(200, 80), 2, 100, 0) + " " + HudWindow.Stretch(100, new Size(200, 80), 8, 0, 20) + " " + HudWindow.Stretch(100, new Size(200, 80), 1, 190, 0) + " " + HudWindow.Stretch(100, new Size(200, 80), 2, 900, 0) + " " + HudWindow.Stretch(100, new Size(200, 80), 5, -40, 0));
            var bs = OverlayEditor.Beside(new Rectangle(1700, 900, 200, 80), new Size(280, 280), new Rectangle(0, 0, 1920, 1080), new Rectangle(800, 300, 280, 400)); Eq("overlay: nastaveni vedle prvku", "1408 792", bs.X + " " + bs.Y);
            var c = new Settings(); c.Hud["q"] = new HudPos { X = .1, Y = .2, Size = 90, Alpha = 55, Snap = 13, Wide = 45 }; f = Path.GetTempFileName(); c.Save(f); c = Settings.Load(f); File.Delete(f); Eq("overlay: nastaveni prvku", "55 13 45", c.Hud["q"].Alpha + " " + c.Hud["q"].Snap + " " + c.Hud["q"].Wide);
            var sd = HudData.Sample(); bool higher = true; foreach (var it in HudItem.All) if (it.H(sd, Math.Max(80, it.W * 45 / 100)) <= it.H(sd, it.W)) { higher = false; Console.WriteLine("nizky " + it.Id); } Eq("overlay: na vysku", "True", higher.ToString());
        }
        static void SelfOverlay(Func<double, DateTime> at)
        {
            SelfHunt(at); SelfShip();
            var a = new Air(); string o = ""; Action<double, double, bool?, double, bool, bool> go = delegate(double from, double to, bool? br, double ox, bool off, bool seat) { for (double t = from; t < to; t += 0.2) a.Tick(new Snap { Actor = true, InGame = true, Health = 1, Breath = br, Seated = seat, Oxygen = ox < 0 ? 1 + ox * (t - from) : ox }, off, at(t)); o += a.Alarm ? "A" : "-"; };
            go(0, 5, true, 1, true, false); go(5, 5.5, false, 1, true, false); go(5.5, 7, false, 1, true, false); go(7, 11, false, 1, false, false); go(11, 15, false, 1, true, true); go(15, 20, false, -0.03, false, false); go(20, 21, true, 0.8, false, false); go(21, 22, null, 0.5, true, false); Eq("vzduch", "--A--A--", o);
            var g = new GameLog(null); string n = "<2026-12-27T10:01:43.539Z> [Notice] <SHUDEvent_OnNotification> Added notification \"", at1 = "<2026-12-27T10:13:33.788Z> [Notice] <AttachmentReceived> Player[X] Attachment[kap_combat_light_helmet_01_01_15_1, kap, 1] Status[persistent] Port[";
            g.Line(n + "Minor Injury Detected - Left arm - Tier 3 Treatment Required : \" [41] to queue."); g.Line(n + "Severe Injury Detected - Head - Tier 1 Treatment Required : \" [42] to queue."); o = g.Hurt.Count + " " + g.Hurt["Levá ruka"] + g.Hurt["Hlava"]; g.Line(at1 + "weapon_attach_hand_left] Elapsed[1]"); o += " " + g.HelmetOff; g.Line(at1 + "helmethook_attach] Elapsed[1]"); o += " " + g.HelmetOff; g.Line(at1 + "Armor_Helmet] Elapsed[1]"); o += " " + g.HelmetOff; g.Line(n + "Medical Bed: The bed has restored your health and reset your BDL. Use the Treatment tab\" [5] to queue."); Eq("log: zraneni a helma", "2 31 True True False 0", o + " " + g.Hurt.Count);
            int ln; Eq("overlay: prichytavani", "0 900 460 437", OverlayEditor.Stick(5, 100, new[] { 0, 500, 1000 }, 20, 7, out ln) + " " + OverlayEditor.Stick(895, 100, new[] { 0, 500, 1000 }, 20, 7, out ln) + " " + OverlayEditor.Stick(463, 60, new[] { 0, 1000 }, 20, 7, out ln) + " " + OverlayEditor.Stick(437, 60, new[] { 0, 1000 }, 0, 7, out ln));
            var c = new Settings(); c.Hud["q"] = new HudPos { X = 0.25, Y = 1, Size = 130 }; c.HudAlpha = 70; string f = Path.GetTempFileName(); c.Save(f); var c2 = Settings.Load(f); File.Delete(f); Eq("overlay: ulozeni", "0.25 1 130 70 False True", (c2.Hud["q"].X + " " + c2.Hud["q"].Y + " " + c2.Hud["q"].Size + " " + c2.HudAlpha + " " + c2.On("hudled") + " " + c2.On("hudalt")).Replace(',', '.'));
            Eq("overlay: poloha", "860,1040 200x40", HudWindow.Area(HudItem.All[3], new HudPos { X = .5, Y = 1 }, new HudData(), new Rectangle(0, 0, 1920, 1080)).Location.ToString().Replace("{X=", "").Replace("Y=", "").Replace("}", "") + " " + HudItem.All[3].W + "x" + HudItem.All[3].H(null, 200));
            var j = new JumpTime(); for (int i = 0; i <= 20; i++) j.Tick(new Snap { Ship = true, Q = 4, Dest = "X", Dist = 1e10 - i * 5e7, Eta = 40 - i * 0.2 }, at(i * 0.2)); Eq("skok: rychlost", "250 Mm/s", JumpTime.Fast(j.Speed));
            var m = Places.Build("{\"data\":[{\"id\":7,\"space_station_name\":\"Checkmate Station\",\"star_system_name\":\"Pyro\",\"is_refinery\":1},{\"id\":8,\"city_name\":\"Area 18\",\"star_system_name\":\"Stanton\",\"planet_name\":\"ArcCorp\"}]}", "{\"data\":[{\"name\":\"Checkmate Station\",\"star_system_name\":\"Pyro\",\"orbit_name\":\"Monox L4\",\"has_clinic\":1}]}", "{\"data\":[{\"id_terminal\":7,\"commodity_name\":\"Gold\",\"terminal_name\":\"a\",\"price_buy\":10},{\"id_terminal\":8,\"commodity_name\":\"Gold\",\"terminal_name\":\"b\",\"price_sell\":25}]}", "{\"data\":[{\"id_terminal\":7,\"id_category\":23,\"price_buy\":5},{\"id_terminal\":7,\"id_category\":3,\"price_buy\":5}]}"); var k = m[Places.Key("Checkmate")]; Eq("cil skoku", "Pyro, Monox L4|klinika, rafinerie|štíty|Gold 10||Gold 25", k.Where + "|" + k.Services + "|" + k.Parts + "|" + k.Buy + "|" + k.Sell + "|" + m[Places.Key("Area 18")].Sell);
            var mi = Missions.Read("{\"data\":{\"uuid\":\"x\",\"reward_min\":20000,\"reward_max\":0,\"reputation_gained\":[{\"scope\":\"A\",\"amount\":200,\"faction\":\"Foxwell\"}],\"reward_items\":[{\"item\":{\"name\":\"MG Scrip\"},\"amount\":4}],\"enemy_count_min\":15,\"enemy_count_max\":21,\"blueprints\":[{\"name\":\"BP_POOL\",\"items\":[{\"item\":{\"name\":\"Fridan\"}},{\"name\":\"Tepilo\"}]}]}}"); o = ""; foreach (var x in Missions.Lines(mi, new[] { "Fridan" })) o += x[1] + "|"; Eq("kontrakt: odmeny", "20000 aUEC|4× MG Scrip|+200 Foxwell|15 až 21|možných 2, chybí ti 1: Tepilo|", o.Replace(",000", "000").Replace("\u00a0", "").Replace("20 000", "20000")); o = ""; foreach (var x in Missions.Lines(Missions.Read("{\"data\":{\"reward_min\":null,\"blueprints\":null,\"reputation_gained\":null}}"), new string[0])) o += x[1]; Eq("kontrakt: bez castky", "částku ukáže mobiGlas", o);
            var w = new Worlds(null); Func<double, double, bool, Snap> foot = delegate(double p, double t, bool br) { return new Snap { InGame = true, Actor = true, OnFoot = true, Breath = br, Gravity = 0.16, Pressure = p, Outside = t, Place = "Stanton System › Crusader › Yela" }; }; w.See(foot(1, 20, true), at(0)); w.See(foot(0, -120, false), at(1)); w.See(foot(0, -90, false), at(2)); w.See(foot(1, 21, true), at(3)); Eq("svety", "nedýchatelné; naměřeno 0.16 G, 0.00 atm, -120 až -90 °C", w.Text("Yela").Replace(',', '.').Replace("é. ", "é, ").Replace("G. ", "G, ").Replace("atm. ", "atm, "));
            var cl = new Callouts(); string sk = ""; cl.Say += delegate(string id, string x) { if (id == "sinkrate" || id == "pullup") sk += id + " "; }; for (int i = 0; i < 100; i++) cl.Tick(new Snap { Ship = true, Class = "A", Nav = 1, Gear = GearState.Retracted, Speed = 90, Radar = i < 20 ? 1500 : Math.Max(200, 1500 - (i - 20) * 16) }, at(i * 0.2)); Eq("hlas: sink rate", "sinkrate", sk.Trim());
        }
        static void SelfHome(Func<double, DateTime> at)
        {
            SelfOverlay(at);
            string id = Path.Combine(Path.GetTempPath(), "mektos-inst"); Directory.CreateDirectory(id); string ne = Path.Combine(id, "MEKTOS.new.exe"), na = Path.Combine(id, "MEKTOS.exe"); File.WriteAllText(ne, "nova"); File.WriteAllText(na, "stara"); File.WriteAllText(na + ".old", "x");
            Eq("aktualizace: spustena new.exe", "True nova stara False", Program.Install(ne, na) + " " + File.ReadAllText(na) + " " + File.ReadAllText(na + ".old") + " " + File.Exists(ne)); Directory.Delete(id, true);
            var h = new Hangar(); TimeSpan l; int n; Func<double, string> hs = delegate(double min) { bool o = h.Open(h.Anchor.AddMinutes(min), out l, out n); return (o ? "O" : "Z") + n + "/" + Math.Round(l.TotalMinutes); };
            Eq("hangar", "O5/65 O4/52 O0/3 Z0/119 Z1/90 Z4/5 O5/64 Z4/1", hs(0) + " " + hs(13) + " " + hs(62) + " " + hs(66) + " " + hs(95) + " " + hs(180) + " " + hs(186) + " " + hs(-1));
            Eq("hangar: soubor", "True False False 2026", h.Read("2026-12-30T10:00:00Z\n3900000\n7200000") + " " + h.Read("x\n1\n2") + " " + h.Read("2026-12-30T10:00:00Z\n5\n5") + " " + h.Anchor.Year); h.Mine = true; Eq("hangar: vlastni ma prednost", "False True", h.Read("2026-12-29T10:00:00Z\n3900000\n7200000") + " " + h.Read("2026-12-31T10:00:00Z\n3900000\n7200000"));
            var g = new GameLog(null); string pu = "<2026-12-27T20:37:00.000Z> [Notice] <Join PU> address[x] shard[y]", tail = " gamerules=\"SC_Default\" remoteAddr=1 view=\"eCVS_InGame\"";
            Func<string, string> run = delegate(string x) { g.ExitAt = DateTime.MinValue; g.Begin(); foreach (var q in x.Split(new[] { '\n' })) g.Line(q); g.Finish(); return g.ExitKind; };
            Eq("log: konce", "afk sam zavreno pad spojeni", run(pu + "\n<2026-12-27T21:18:03.958Z> [Notice] <Channel Disconnected> cause=30028 reason=\"Remote Disconnect - player inactive\"" + tail) + " " + run(pu + "\n<2026-12-27T21:19:03.958Z> [Notice] <Channel Disconnected> cause=30016 reason=\"Remote Disconnect - Player requested disconnect\"" + tail) + " " + run(pu + "\n<2026-12-27T21:20:03.958Z> [Notice] <SystemQuit> CSystem::Quit invoked with - cause=30016, reason=User closed the application, x") + " " + run(pu + "\n<2026-12-27T21:21:03.958Z> neco") + " " + run(pu + "\n<2026-12-27T21:22:03.958Z> [Notice] <Channel Disconnected> cause=30009 reason=\"timeout\"" + tail));
            string bpl = "<2026-11-22T19:40:07.606Z> [Notice] <SHUDEvent_OnNotification> Added notification \"Received Blueprint: Pulse \"Blacklist\" Pistol: \" [183] to queue."; g.Line(bpl); g.Line(bpl); g.Line("<2026-12-26T20:27:55.606Z> [Notice] <SHUDEvent_OnNotification> Added notification \"A Refinery Work Order has been Completed at Checkmate: \" [119] to queue.");
            Eq("log: blueprint a rafinerie", "1 Pulse \"Blacklist\" Pistol / Checkmate", g.Prints.Count + " " + g.Prints[0].Name + " / " + g.Refined[0].Name);
            Eq("log: stanice", "Checkmate|HUR-L1|Levski|Pyro Gateway > Nyx|", GameLog.Nice("RR_P2_L4") + "|" + GameLog.Nice("RR_HUR_L1") + "|" + GameLog.Nice("Nyx_Levski") + "|" + GameLog.Nice("RR_JP_NyxPyro") + "|" + GameLog.Nice("INVALID_LOCATION_ID"));
            g.See(new Snap { InGame = true, Armistice = true, Place = "Pyro System › Pyro › Monox" }, at(0)); string st = g.Station; g.See(new Snap { InGame = true, Armistice = true, Place = "Pyro System › Pyro › Orbituary" }, at(1)); Eq("log: stanice z telemetrie", " Orbituary > Pyro", st + " " + g.Station);
            var u = Uex.Best(Uex.Read("{\"status\":\"ok\",\"data\":[{\"commodity_name\":\"Gold\",\"terminal_name\":\"A\",\"price_buy\":10,\"scu_buy\":0,\"price_sell\":0,\"date_modified\":1798377640},{\"commodity_name\":\"Gold\",\"terminal_name\":\"B\",\"price_buy\":12.5,\"scu_buy\":7,\"price_sell\":0,\"date_modified\":1},{\"commodity_name\":\"Gold\",\"terminal_name\":\"\\u010c\",\"price_buy\":0,\"price_sell\":20,\"date_modified\":null}]}")); Eq("uex", "B Č 7.5", u[0].Buy.Where + " " + u[0].Sell.Where + " " + u[0].Gain.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var bl = new List<Blue.B>(); Blue.Read("{\"data\":[{\"output_name\":\"Omnisky III\",\"craft_time_seconds\":540,\"is_available_by_default\":false,\"ingredients\":[{\"name\":\"Agricium\",\"quantity_scu\":0.5,\"quantity\":null},{\"name\":\"Hadanite\",\"quantity\":7}],\"output\":{\"type_label\":\"Weapon Gun\"}}]}", bl); Eq("blueprint", "Omnisky III|Weapon Gun|9:00|Hadanite 7×", bl[0].Name + "|" + bl[0].Kind + "|" + bl[0].Time + "|" + bl[0].Needs.Substring(bl[0].Needs.IndexOf("Had")));
            string f = Path.GetTempFileName(); File.Delete(f); var t = new Timers(f); t.Add("Stileron", 90, at(0)); t.Add("Tisk karty", 30, at(0)); t = new Timers(f); var c = t.CatchUp(at(3600)); Eq("casovace: mezitim", "1 Tisk karty 0 90", c.Count + " " + c[0].Name + " " + t.CatchUp(at(3601)).Count + " " + t.All[1].Total);
            var pk = TimeBoard.Pick(t, h, false, at(1800 + 60)); Eq("casovace: okenko", "Tisk karty=hotovo Stileron=59:00", pk[0].Name + "=" + pk[0].Time + " " + pk[1].Name + "=" + pk[1].Time); t = new Timers(f); t.CatchUp(at(200000)); Eq("casovace: uklid", "1", t.All.Count.ToString()); File.Delete(f);
        }
        static void Avi(Func<double, DateTime> at)
        {
            string hg = ""; var hc = new Callouts(); double ht = 0; hc.Say += delegate(string id, string x) { hg += id + "@" + ht.ToString("0") + " "; };
            for (int i = 0; i < 400; i++) { ht = i * 0.2; hc.Tick(new Snap { Ship = true, Class = "A", Nav = 1, Gear = GearState.Retracted, Hull = i < 50 ? 1 : i < 200 ? 0.45 : i < 220 ? 0.2 : i < 350 ? 0.2 : 1 }, at(ht)); }
            Eq("trup: dvakrat a dost", "hull50@10 hull50@20 hull25@40 hull25@50 / 0", hg + "/ " + hc.HullLevel);
            
            var hw = new short[44100]; for (int i = 0; i < 44100; i++) hw[i] = (short)(9000 * Math.Sin(i * 0.02) + 9000 * Math.Sin(i * 0.25)); var hh = VoicePack.Headset(hw); double lo = 0, hi = 0; for (int i = 20000; i < 40000; i++) { lo += hh[i] * Math.Sin(i * 0.02); hi += hh[i] * Math.Sin(i * 0.25); } int hp = 0; foreach (short q in hh) hp = Math.Max(hp, Math.Abs((int)q)); Eq("sluchatka: basy pryc", "True True", (hp > 20000 && hp < 28000) + " " + (Math.Abs(lo) * 5 < Math.Abs(hi) || Math.Abs(lo) < 2e7));
            string got = ""; var c = new Callouts(); c.Say += delegate(string id, string x) { got += id + " "; }; Func<string> take = delegate { string r = got.Trim(); got = ""; return r; };
            Func<Snap> ship = delegate { return new Snap { Ship = true, Actor = true, Class = "A", Place = "Bloom", Nav = 2, ShieldGen = true, Shield = 1, Hull = 1, QFuel = 1, H2 = 1, Radar = 500, Gear = GearState.Retracted, Hunger = 1, Thirst = 1 }; };
            Snap s = ship(); for (int i = 0; i < 100; i++) c.Tick(ship(), at(i * 0.2)); Eq("hlas: v klidu ticho", "", take());
            s = ship(); s.Shield = 0; for (int i = 0; i < 20; i++) c.Tick(s, at(20 + i * 0.2)); Eq("hlas: stity jednou", "shields", take());
            Eq("stity: blikaji", "True", c.ShieldsDown.ToString()); s = ship(); s.Shield = 0.05; c.Tick(s, at(24.2)); Eq("stity: nabijeni", "False", c.ShieldsDown.ToString()); s.Shield = 0; c.Tick(s, at(24.4)); Eq("stity: zase dole", "True ", c.ShieldsDown + " " + take()); c.Tick(ship(), at(24.6)); Eq("stity: plne", "False", c.ShieldsDown.ToString());
            s = ship(); s.Nav = 1; s.Shield = 0; for (int i = 0; i < 60; i++) c.Tick(s, at(30 + i * 0.2)); Eq("hlas: stity v NAV ticho", "", take());
            s = ship(); s.Nav = 1; s.Q = 3; s.Spool = 1; c.Tick(s, at(45)); s = ship(); s.Nav = 1; s.Q = 4; s.Eta = 40; c.Tick(s, at(46));
            for (int e = 39; e > 0; e--) { s = ship(); s.Nav = 1; s.Q = 4; s.Eta = e; c.Tick(s, at(86 - e)); } s = ship(); s.Nav = 1; s.Q = 5; c.Tick(s, at(87)); Eq("hlas: skok", "qready arrive qdone", take());
            for (int i = 0; i < 3; i++) { s = ship(); s.Nav = 1; s.QFuel = 0.2; s.Armistice = true; c.Tick(s, at(88 + i)); } Eq("hlas: palivo a zona", "qfuel armin", take());
            Action<double, double, double, double, int, GearState> fly = delegate(double t0, double from, double step, double speed, int n, GearState g) { for (int i = 0; i < n; i++) { s = ship(); s.Radar = from + i * step; s.Speed = speed; s.Gear = g; c.Tick(s, at(t0 + i * 0.2)); } };
            const GearState In = GearState.Retracted;
            fly(100, 500, -12, 60, 33, In); Eq("hlas: rychle klesani nad 100 m jen sink rate", "armout sinkrate", take()); fly(107, 104, -0.4, 60, 40, In); Eq("hlas: vodorovne nizko jednou", "toolow", take());
            fly(115, 88, 0, 60, 60, In); Eq("hlas: porad nizko ticho", "", take()); fly(127, 88, 0, 60, 75, In); Eq("hlas: po 30 s znovu", "toolow", take());
            fly(142, 150, 0, 60, 10, In); take(); fly(144, 98, -2, 60, 34, In); Eq("hlas: klesani pod 40 m", "pullup", take()); fly(151, 30, 0, 60, 60, GearState.Deployed); Eq("hlas: s venku podvozkem ticho", "", take());
            fly(171, 300, 0, 60, 10, In); take(); fly(173, 60, -0.4, 5, 125, In); Eq("hlas: pomale priblizeni bez podvozku", "gearup", take());
            fly(198, 300, 0, 0, 8, In); for (int i = 0; i < 8; i++) { s = ship(); s.Radar = 12.6; s.Landed = true; c.Tick(s, at(199.6 + i * 0.2)); } Eq("hlas: dosednuti velke lodi", "touchdown", take());
            fly(201.2, 13, 0.3, 40, 60, In); Eq("hlas: po vzletu ticho", "liftoff", take()); fly(213.2, 125, 0, 60, 5, In); fly(214.2, 115, -0.3, 60, 20, In); Eq("hlas: vyska se pocita od bricha", "toolow", take());
            c.On = delegate(string id) { return id != "toolow"; }; fly(220, 150, 0, 60, 60, In); fly(232, 90, 0, 60, 20, In); Eq("funkce: vypnuta mlci", "", take()); c.On = delegate { return true; }; c.Tick(ship(), at(236.1));
            var fs = new Settings(); fs.Opt["hull"] = false; string fp = Path.GetTempFileName(); fs.Save(fp); var fl = Settings.Load(fp); File.AppendAllText(fp, "opt.crew=False\r\n"); var fo = Settings.Load(fp); File.Delete(fp);
            Eq("funkce: ulozeni", "False True False True", fl.On("hull25") + " " + fl.On("shields") + " " + fo.On("cold") + " " + fo.On("lock"));
            string mis = ""; for (int i = 0; i < Callouts.Phrases.Length; i += 2) if (!Callouts.Phrases[i].StartsWith("ck.") && Array.IndexOf(Features.List, Features.Of(Callouts.Phrases[i])) < 0) mis += Callouts.Phrases[i] + " "; Eq("funkce: kazde hlaseni ma vypinac", "", mis);
            var gk = GameKeys.FromText("<ActionMaps><ActionProfiles version='1' optionsVersion='2' rebindVersion='2' profileName='default'><options type='joystick' instance='2'/><modifiers /><actionmap name='spaceship_power'><action name='v_engineering_assignment_reset'><rebind input='js2_ '/></action><action name='v_power_toggle'><rebind input='js2_button5' multiTap='2'/></action></actionmap></ActionProfiles></ActionMaps>");
            Func<string, GameKeys.Act> ac = delegate(string id) { return GameKeys.All.Find(x => x.Name == id); }; var rs = ac("v_engineering_assignment_reset"); var wi = ac("v_engineering_assignment_weapons_increase");
            Eq("klavesy: cteni", "f8|–|J2: tlačítko 5", gk.Current(rs, false) + "|" + GameKeys.Show(gk.Current(rs, true), true) + "|" + GameKeys.Show(gk.Current(ac("v_power_toggle"), true), true));
            gk.Set(rs, false, GameKeys.ToGame("LAlt+Num5")); gk.Set(rs, true, "js1_hat1_up"); gk.Set(wi, false, ""); string lay = gk.Layout(); var g2 = GameKeys.FromText(lay);
            Eq("klavesy: zmena a profil", "lalt+np_5|js1_hat1_up||True|True|True", g2.Current(rs, false) + "|" + g2.Current(rs, true) + "|" + g2.Current(wi, false) + "|" + lay.Contains("profileName=\"MEKTOS\"") + "|" + lay.Contains("input=\"js2_button5\" multiTap=\"2\"") + "|" + lay.Contains("input=\"kb1_ \""));
            Eq("klavesy: stejna", "v_engineering_assignment_shields_max", GameKeys.FromText("<ActionMaps/>").Same(ac("v_engineering_assignment_shields_increase"), false)[0].Name);
            string gd = Path.Combine(Path.GetTempPath(), "pbkeys" + Guid.NewGuid().ToString("N")), pd = Path.Combine(gd, "Profiles", "default"); Directory.CreateDirectory(pd); File.WriteAllText(Path.Combine(pd, "actionmaps.xml"), "<ActionMaps><ActionProfiles version=\"1\" profileName=\"default\"><actionmap name=\"spaceship_power\"/></ActionProfiles></ActionMaps>"); File.SetLastWriteTimeUtc(Path.Combine(pd, "actionmaps.xml"), DateTime.UtcNow.AddHours(-1));
            string orig = File.ReadAllText(Path.Combine(pd, "actionmaps.xml")); var g3 = GameKeys.Open(GameKeys.Find(gd)); g3.Set(rs, false, "f9"); g3.Save(); var g4 = GameKeys.Open(gd); Eq("klavesy: ulozeni", "f9 True f8 True", g4.Current(rs, false) + " " + g4.Pending + " " + GameKeys.OpenLive(gd).Current(rs, false) + " " + (orig == File.ReadAllText(Path.Combine(pd, "actionmaps.xml")) && File.Exists(Path.Combine(gd, "Controls", "Mappings", GameKeys.BackupFile)))); Directory.Delete(gd, true);
            int bad = 0; foreach (var x in GameKeys.All) if (x.DefKb != "" && !x.DefKb.Contains("m") && GameKeys.ToCombo(x.DefKb) == null) { bad++; Console.WriteLine("  neznama klavesa " + x.DefKb); } Eq("klavesy: vychozi umim prevest", "0", bad.ToString());
            Eq("pipy: klavesy", "LAlt + F5|F6|F8|", GameKeys.Show(Pips.Key(Pips.Action("weapons", "decrease"), null), false) + "|" + GameKeys.Show(Pips.Key(Pips.Action("engine", "max"), null), false) + "|" + GameKeys.Show(Pips.Key(Pips.Action("", "reset"), null), false) + "|" + Pips.Action("raketa", "max"));
            // tri ruzne "vety" z posuvnych tonu, pokazde v jinem tempu; ticho a sum nesmi projit
            Func<int, double, int, short[]> say3 = delegate(int kind, double tempo, int seed)
            {
                var rn = new Random(seed); int len = (int)(11000 * tempo), pad = 3000; var o3 = new short[len + pad * 2]; double ph = 0;
                for (int i = 0; i < o3.Length; i++) { double v3 = (rn.NextDouble() - 0.5) * 120; int q3 = i - pad; if (q3 >= 0 && q3 < len && kind > 0) { double u3 = q3 / (double)len, f3 = kind == 1 ? 300 + 1500 * u3 : kind == 2 ? 2600 - 1900 * u3 : 700 + 500 * Math.Sin(u3 * 12); ph += 2 * Math.PI * f3 / 16000; v3 += 6000 * (Math.Sin(ph) + 0.5 * Math.Sin(2 * ph)); } o3[i] = (short)v3; }
                return o3;
            };
            var ja = new Joys.J { Id = 0, Name = "T" }; var jb = new Joys.J { Id = 1, Name = "T" }; var jl = new List<Joys.J> { ja, jb }; bool k0 = Joys.Known(jl); Joys.Learn(jl, ja, 2); Eq("joysticky: rozpoznani", "False True 2 1", k0 + " " + Joys.Known(jl) + " " + Joys.Slots["T#0"] + " " + Joys.Slots["T#1"]); Joys.Slots.Clear();
            string jw; int jn; bool jo = JoyLearn.Way(GameKeys.FromText("<ActionMaps><actionmap name='spaceship_movement'><action name='v_pitch'><rebind input='js2_y'/></action></actionmap></ActionMaps>"), out jw, out jn); Eq("joysticky: osa ze hry", "True nos lodi nahoru a dolů 2", jo + " " + jw + " " + jn);
            var jt = new JumpTime(); Func<double, double, Snap> qs = delegate(double eta, double dist) { return new Snap { Ship = true, Q = 4, Eta = eta, Dist = dist, Dest = "Pyro" }; };
            jt.Tick(new Snap { Ship = true, Q = 3 }, at(0)); string js = jt.Active + " "; jt.Tick(qs(164, 5e9), at(1)); js += jt.Text(at(1)) + " "; for (int i = 1; i <= 82; i++) jt.Tick(qs(164 - i, 5e9), at(1 + i)); js += jt.Text(at(83)) + " " + jt.Done.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " "; jt.Tick(new Snap { Ship = true, Q = 5 }, at(90)); Eq("skok: cas ze hry", "False 2:44 1:22 0.5 False", js + jt.Active);
            jt.Tick(qs(double.NaN, double.NaN), at(100)); js = jt.Text(at(105)); jt.Tick(new Snap(), at(106)); for (int i = 0; i <= 10; i++) jt.Tick(qs(double.NaN, 1e10 - i * 1e8), at(110 + i)); Eq("skok: vypocet ze vzdalenosti", "ve skoku 0:05|asi 1:30|1:01:05", js + "|" + jt.Text(at(120)) + "|" + JumpTime.Clock(3665));
            Eq("obrazek: popisky", "Štíty|zapnout|vypnout Let|decoupled|– A|povel|povel |A|B nic||", string.Join("|", PanelView.Split("Štíty: zapnout", "Štíty: vypnout")) + " " + string.Join("|", PanelView.Split("Let: decoupled", "")) + " " + string.Join("|", PanelView.Split("A", "A")) + " " + string.Join("|", PanelView.Split("A", "B")) + " " + string.Join("|", PanelView.Split("", "")));
            string sw = "; knoflik: OFF L R BOTH START\r\n[SPOLECNE]\r\nROT_L=v_set_scan_mode\r\nROT_R=auto_quantum\r\n[L]\r\nSTROBE_ON=v_invoke_ping\r\n[R]\r\nSTROBE_ON=-\r\n"; var up = Plan.Parse(Plan.Repair(sw)); string good = up.ToString();
            Eq("knoflik: navrat L a R", "v_set_scan_mode auto_quantum v_invoke_ping - True", up.Get("R", "ROT_R") + " " + up.Get("L", "ROT_L") + " " + up.Get("R", "STROBE_ON") + " " + up.Get("L", "STROBE_ON") + " " + (Plan.Repair(good) == good));
            Eq("obrazek: knoflik", "OFF L START ", PanelView.KnobAt(1 << 13) + " " + PanelView.KnobAt(1 << 15 | 3) + " " + PanelView.KnobAt(1 << 17) + " " + PanelView.KnobAt(-1));
            string ar = Path.Combine(Path.GetTempPath(), "mektos_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path.Combine(ar, "PanelBridge")); File.WriteAllText(Path.Combine(ar, "PanelBridge", "nastaveni.ini"), "a");
            string an = Program.Pick(ar); Eq("prejmenovani: nastaveni", "MEKTOS True False MEKTOS", Path.GetFileName(an) + " " + File.Exists(Path.Combine(an, "nastaveni.ini")) + " " + Directory.Exists(Path.Combine(ar, "PanelBridge")) + " " + Path.GetFileName(Program.Pick(ar))); Directory.Delete(ar, true);
            SelfHome(at);
            string cf = Path.GetTempFileName(); File.Delete(cf); var cs = new Commands(cf); for (int i = 0; i < 3; i++) for (int t3 = 0; t3 < 3; t3++) cs.All[i].Prints.Add(Speech.Print(say3(i + 1, 1 + t3 * 0.08, i * 10 + t3))); cs.Save(); cs = new Commands(cf); File.Delete(cf);
            string res = "", wy; for (int i = 0; i < 3; i++) { var m3 = cs.Match(Speech.Print(say3(i + 1, 1.12, 77 + i)), out wy); res += (m3 == null ? "?" : m3.Name) + " "; } Eq("povely: poznani po ulozeni", "Zbraně Rakety Skenování", res.Trim()); Eq("povely: ticho", "True", (Speech.Print(say3(0, 1, 5)) == null).ToString());
            int na = 0; foreach (var x in new Commands(null).All) if (Commands.Title(x.Action) == x.Action) na++; Eq("povely: vychozi akce existuji", "0 True", na + " " + Commands.Banned("key:spaceship_general|v_self_destruct"));
            var kf = GameKeys.FromText("<ActionMaps/>"); string f1 = kf.Free(); kf.Set(rs, false, f1); Eq("klavesy: volna", "True", (f1 != null && kf.Free() != f1).ToString());
            foreach (var n3 in VoicePack.Names()) Eq("hlas " + n3, new Settings().Say.Count.ToString(), VoicePack.Load(n3, new Settings().Say, n3 == "Emma").Count.ToString());
            var gs = new short[44100]; for (int i = 0; i < gs.Length; i++) gs[i] = 20000; var gp = Sound.GroundSound(true, gs); var gl = Sound.GroundSound(false, gs); int cl = 0; foreach (var v5 in gp) if (Math.Abs((int)v5) > 32000) cl++;
            Eq("zeme: delka a bez hlasu", "True True True 0", (gp.Count > 44100 * 1.4 && gp.Count < 44100 * 1.8) + " " + (gl.Count > 44100 * 1.3 && gl.Count < 44100 * 1.8) + " " + (Sound.GroundSound(true, null).Count > 20000) + " " + cl);
            var sf = new short[8000]; for (int i = 0; i < 8000; i++) sf[i] = 20000; sf = Voice.Soft(sf); Eq("hlas: bez lupnuti", "0 True 20000", sf[0] + " " + (Math.Abs((int)sf[7999]) < 5) + " " + sf[4000]);
            Eq("hlas: poradi", "True False", Sound.Urgent("pullup") + " " + Sound.Urgent("qdone"));
            var mk = Pips.MfdKeys(); var mg3 = GameKeys.FromText("<ActionMaps/>"); int mn3 = 0; foreach (var w in mk) if (GameKeys.ToCombo(mg3.Current(w.Value, false)) == null) { string fr = mg3.Free(); if (fr != null && GameKeys.ToCombo(fr) != null) { mg3.Set(w.Value, false, fr); mn3++; } } Eq("mfd: akce a volne klavesy", "17 15 True", mk.Count + " " + mn3 + " " + (mg3.Free() != null));
            Eq("karta zvuk: vsechny vety", (Callouts.Phrases.Length / 2 + 5).ToString(), Alerts.All.Count.ToString());
            var go = new GearGuard { Off = true }; bool gw = false; go.Warn += delegate { gw = true; }; go.LeverMoved(true, at(0)); go.Tick(GearState.Retracted, at(1)); Eq("funkce: vypnute hlidani podvozku", "0 False", go.Tick(GearState.Retracted, at(20)) + " " + gw);
            string rh = ""; foreach (bool q in Sound.Rhythm(Sound.Tones(Sound.LockTones))) rh += q ? "#" : ".";
            Eq("lock: rytmus N", "6", System.Text.RegularExpressions.Regex.Matches(rh, "#+").Count.ToString());
            string gr = ""; for (int m = 0; m < 1100; m += 50) gr += Sound.GearLight(m) ? "#" : "."; Eq("podvozek: rytmus kontrolek", "..###..###..###..###..", gr);
            string wr = ""; for (int m = 0; m < 1400; m += 100) { var w = Callouts.WarnLight(m); wr += w == null ? "-" : w.Value ? "#" : "."; } Eq("varovani: probliknuti N", "##..##..##..--", wr);
            Eq("varovani: ktera", "True True False False", Callouts.IsWarning("shields") + " " + Callouts.IsWarning("toolow") + " " + Callouts.IsWarning("liftoff") + " " + Callouts.IsWarning("qdone"));
            string dm = ""; for (int i = 2; i < LedDemo.Items.Length; i += 2) { if (LedDemo.Get(LedDemo.Items[i], 0.1, at(0)) == null) dm += LedDemo.Items[i] + " chybi "; if (LedDemo.Get(LedDemo.Items[i], 60, at(0)) != null) dm += LedDemo.Items[i] + " nekonci "; } Eq("zkouska kontrolek", "", dm);
            // upozorneni: vlastni zvuk, kontrolky, ukladani
            var tn1 = ToneBank.Names(); Eq("zvuky: vestavene", "16 True", tn1.Count + " " + tn1.TrueForAll(x => ToneBank.Get(x) != null && ToneBank.Get(x).Length > 9000)); Eq("zvuky: neznamy", "True", (ToneBank.Get("neni") == null).ToString());
            var tw = ToneBank.Parse(Sound.Wav(1000, 200)); int tp = 0; foreach (var q in tw) tp = Math.Max(tp, Math.Abs((int)q)); Eq("zvuky: cteni WAV", "8820 True", tw.Length + " " + (tp > 19800 && tp <= 20000)); string te = ""; try { ToneBank.Parse(new byte[60]); } catch (InvalidDataException ex) { te = ex.Message; } Eq("zvuky: spatny soubor", "není to soubor WAV", te);
            Func<string, AlertSet, int, Sound.Mixed> mix = delegate(string m1, AlertSet m2, int m3) { return Sound.Compose(m1, m2, m3 == 0 ? null : new short[m3]); }; int unit = ToneBank.Get("F-16 Viper - 2 odpálená raketa").Length;
            var lp = mix("missile", new AlertSet { Tone = "F-16 Viper - 2 odpálená raketa" }, 30000); Eq("zvuky: smycka v celych kusech", "0 True 11025", lp.All.Count % unit + " " + (lp.All.Count >= 44100 * 2.5) + " " + lp.At); lp = mix("missile", new AlertSet { At = 2500 }, 30000); Eq("zvuky: smycka se prodlouzi podle hlasu", "True 110250", (lp.All.Count >= 110250 + 30000 + 11025) + " " + lp.At);
            var lq = mix("water", new AlertSet { Tone = "Su-27 Flanker - 1 radar tě zaměřil" }, 0); Eq("zvuky: jednou nejvys 2,5 s", "True", (lq.All.Count == Sound.Lead + 44100 * 5 / 2).ToString()); lq = mix("lock", new AlertSet(), 20000); Eq("zvuky: puvodni zamereni ma hlas za tonem", Sound.Original("lock").Length + " " + (Sound.Original("lock").Length + 20000), lq.At + " " + lq.All.Count);
            foreach (var gnd in new[] { "pullup", "toolow" }) { lq = mix(gnd, new AlertSet(), 20000); Eq("zvuky: hlas uprostred " + gnd, "True", (lq.Tone.Count == Sound.Original(gnd).Length + 20000 && lq.Tone[lq.At - 1] == 0 && lq.Tone.GetRange(lq.At, 20000).TrueForAll(q => q == 0) && lq.Tone.GetRange(lq.At + 20000, 6000).Exists(q => q != 0)).ToString()); lq = mix(gnd, new AlertSet { At = 100 }, 20000); Eq("zvuky: posunuty hlas " + gnd, (Sound.Lead + 4410).ToString(), lq.At.ToString()); }
            Func<List<short>, int> pk = delegate(List<short> q) { int o = 0; foreach (var y in q) o = Math.Max(o, Math.Abs((int)y)); return o; }; int p1 = pk(mix("lock", new AlertSet(), 0).All), p5 = pk(mix("lock", new AlertSet { ToneVol = 50 }, 0).All), p15 = pk(mix("lock", new AlertSet { ToneVol = 150 }, 0).All); Eq("zvuky: hlasitost jednoho upozorneni", "True True True", (Math.Abs(p5 * 4 - p1) < 8) + " " + (p15 > p1 && p15 <= 32000) + " " + (mix("lock", new AlertSet { ToneVol = 0 }, 0) == null));
            Eq("zvuky: hlas jednoho upozorneni", "True 2500", (mix("water", new AlertSet { Mute = true }, 9000) == null) + " " + Sound.Compose("water", new AlertSet { VoiceVol = 50 }, new short[] { 10000, 10000 }).All[Sound.Lead]);
            var ca = new Settings(); ca.Edit("missile").Tone = "F-16 Viper - 2 odpálená raketa"; ca.Edit("lock").Led = "cr,0,postup,0;or,ze,zvuk2,3;-,0,norm,0"; ca.Edit("radar").Mute = true; ca.Turn("liftoff", false); ca.ToneVol = 70; ca.Edit("qready").At = 640; ca.Edit("qready").VoiceVol = 120; ca.Edit("qready").ToneVol = 30; string cfa = Path.Combine(Path.GetTempPath(), "mektos-alert.ini"); ca.Save(cfa); File.AppendAllText(cfa, "opt.warnled=False\n"); var cc = Settings.Load(cfa); File.Delete(cfa);
            Eq("upozorneni: ulozeni", "F-16 Viper - 2 odpálená raketa|cr,0,postup,0;or,ze,zvuk2,3;-,0,norm,0|True False True 70 True|or,cr,norm,0;or,cr,norm,0;or,cr,norm,0", cc.Of("missile").Tone + "|" + cc.Lamps("lock") + "|" + cc.Of("radar").Mute + " " + cc.On("liftoff") + " " + cc.On("touchdown") + " " + cc.ToneVol + " " + cc.Lamps("water").Empty + "|" + cc.Lamps("shields"));
            Eq("upozorneni: hlasitost a misto hlasu", "30 120 640 True", cc.Of("qready").ToneVol + " " + cc.Of("qready").VoiceVol + " " + cc.Of("qready").At + " " + (cc.Of("qready").Led == "")); cc.DraftId = "qready"; cc.Draft = new AlertSet { At = 5 }; Eq("upozorneni: rozdelane", "5", cc.Of("qready").At.ToString()); cc.Draft = null;
            File.WriteAllText(cfa, "alert.lock=False|False|v-ze|rychle|\nalert.gear=False|False||pomalu|\nalert.radar=False|True|||\nalert.food=False|False|x;y;z||\nalert.crime=False|False|||MiG-21 - 2 radar tě zaměřil\n"); var co1 = Settings.Load(cfa); File.Delete(cfa); Eq("upozorneni: nastaveni z 1.10", "ze,0,rychle,0;ze,0,rychle,0;ze,0,rychle,0 or,0,pomalu,0;or,0,pomalu,0;or,0,pomalu,0 -,0,norm,0;or,0,norm,0;-,0,norm,0 True", co1.Lamps("lock") + " " + co1.Lamps("gear") + " " + co1.Lamps("radar") + " " + (co1.Lamps("food").ToString() == Alerts.Default("food").ToString() && co1.Of("crime").Tone == ""));
            cc.Opt["landing"] = false; cc.Turn("liftoff", true); Eq("upozorneni: zapnout jen jedno", "True False", cc.On("liftoff") + " " + cc.On("touchdown")); foreach (var x in Alerts.All) cc.Turn(x.Id, false); Eq("upozorneni: vypnout vse", "False False", cc.On("missile") + " " + cc.On("ck.ok"));
            // puvodni zvuky jdou pouzit i u jinych upozorneni
            string or1 = ""; foreach (var x in Alerts.All) { var q = Sound.Original(x.Id); if ((q != null) != Alerts.Toned(x.Id) || q != null && (q.Length < 8000 || Array.IndexOf(Sound.Rhythm(q), true) < 0)) or1 += x.Id + " "; } Eq("zvuky: puvodni", "", or1);
            string or2 = ""; foreach (var x in Alerts.All) if (Alerts.Toned(x.Id) && ToneBank.Key(ToneBank.Label("@" + x.Id)) != "@" + x.Id) or2 += x.Id + " "; Eq("zvuky: nazvy puvodnich", " Původní: Letící raketa", or2 + " " + ToneBank.Label("@missile"));
            Sound.ToneGain = 0.5; int o50 = pk(mix("sinkrate", new AlertSet { Tone = "@missile" }, 0).All), o51 = pk(mix("sinkrate", new AlertSet { Tone = "F-14 Tomcat - 1 radar tě zaměřil" }, 0).All); Sound.ToneGain = 1; Eq("zvuky: spolecna hlasitost jen jednou", "True True", (o50 > 3500 && o50 <= 5000) + " " + (o51 > 4500 && o51 <= 5000));
            Func<string, byte, double, bool?, string> li = delegate(string l1, byte l2, double l3, bool? l4) { int l5 = 0; return LedPlan.Read(l1).Light(l2, ref l5, l3, l4) + "/" + l5 + " "; };
            string l6 = "cr,0,norm,0;or,cr,stale,0;ze,0,opacne,0", l7 = "-,0,norm,0;or,cr,zvuk,3;-,0,norm,0", l8 = l7.Replace("zvuk", "zvuk2"), l9 = "cr,0,postup,1;cr,0,postup,1;cr,0,postup,1";
            Eq("kontrolky: kazda jinak", "25/0 13/0 ", li(l6, 0, 0, null) + li(l6, 0, 200, null)); Eq("kontrolky: podle zvuku a opacne", "15/3 14/3 14/3 15/3 ", li(l7, 6, 0, true) + li(l7, 6, 0, false) + li(l8, 6, 0, true) + li(l8, 6, 0, false));
            Eq("kontrolky: postupne, zhasnout", "16/21 8/21 32/21 5/0 ", li(l9, 0, 0, null) + li(l9, 0, 200, null) + li(l9, 0, 400, null) + li("0,0,norm,0;-,0,norm,0;-,0,norm,0", 7, 0, null));
            Func<int, int, string> sj = delegate(int m1, int m2) { int a1, a2, a3; Panel.Split(m1, m2, out a1, out a2, out a3); return a1 + "/" + a2 + "/" + a3 + " "; }; Eq("kontrolky: jas kazde zvlast", "45/0/18 0/45/18 0/0/0 63/0/0 ", sj(63 | 12 << 8, 0) + sj(63 | 12 << 8, 1) + sj(63 | 12 << 8, 3) + sj(63 | 21 << 8, 2));
            Func<string, string> bt = delegate(string nm) { var q = Sound.Rhythm(ToneBank.Get(nm)); int ch = 0, lit = 0; for (int i = 0; i < q.Length; i++) { if (q[i]) lit++; if (i > 0 && q[i] && !q[i - 1]) ch++; } return ch + "/" + lit * 100 / q.Length; };
            foreach (var nm in tn1) Console.WriteLine("OK rytmus " + nm + ": " + bt(nm));
            var gt = Sound.Rhythm(Sound.Tones(0, 60, 1000, 170, 0, 80, 1000, 170, 0, 80, 1000, 170, 0, 120)); int gu = 0; for (int i = 1; i < gt.Length; i++) if (gt[i] && !gt[i - 1]) gu++; Eq("rytmus: tri pipnuti", "3", gu.ToString()); Eq("rytmus: souvisly ton sviti porad", "True", Array.TrueForAll(Sound.Rhythm(Sound.Tones(800, 1000)), x => x).ToString());
            Eq("zkouska nabijeni", "0 18 27 63", LedDemo.Get("charge", 0, at(0)) + " " + LedDemo.Get("charge", 1, at(0)) + " " + LedDemo.Get("charge", 2.5, at(0)) + " " + LedDemo.Get("charge", 3.9, at(0)));
            Eq("obrazek kontrolek", "oranzova cervena zelena zhasnuta", LedView.Name(63, 1) + " " + LedView.Name(56, 2) + " " + LedView.Name(7, 4) + " " + LedView.Name(3, 4));
            for (int i = 0; i < 8; i++) { s = ship(); s.Radar = 3; s.Landed = true; c.Tick(s, at(236.4 + i * 0.2)); } Eq("hlas: dosednuti", "touchdown", take());
            for (int i = 0; i < 9; i++) { s = ship(); s.Radar = 3; s.Landed = true; s.Thirst = 0.1; c.Tick(s, at(240 + i)); } Eq("hlas: posadka", "water", take());
            s = new Snap { Ship = true, OpMode = 8, Spool = 0.5 }; Eq("ledky: nabijeni", "27", JumpLeds.Get(s, at(0)).ToString()); s.Spool = 1; Eq("ledky: nabito", "63", JumpLeds.Get(s, at(0)).ToString()); s.Calib = 1; Eq("ledky: zamereno", "7", JumpLeds.Get(s, at(0)).ToString());
            s.Gear = GearState.Deployed; Eq("ledky: podvozek ma prednost", "", JumpLeds.Get(s, at(0)).ToString());
            bool pw = false; var ck = new Checklist(); ck.Say += delegate(string x) { got += x + " "; }; ck.Items.Add(new Checklist.Item { Id = "ck.power", Text = "a", Done = () => pw }); ck.Items.Add(new Checklist.Item { Id = "ck.radar", Text = "b", Done = () => null }); ck.Items.Add(new Checklist.Item { Id = "ck.gear", Text = "c", Done = () => true });
            ck.Start(at(0)); for (int i = 0; i < 100; i++) { if (i == 80) pw = true; ck.Tick(at(i * 0.2)); } for (int i = 0; i < 40; i++) ck.Tick(at(20 + i * 0.2)); Eq("checklist", "ck.begin ck.power ck.power ck.ok ck.gear ck.ok ck.end", take()); Eq("checklist hotov", "True False", ck.Finished + " " + ck.Active);
            Eq("signatura 3185", "Stileron, 1 kámen", Signatures.Find(3185)); Eq("signatura 6370", "Stileron, 2 kameny", Signatures.Find(6370)); Eq("signatura 6771", "Přesně nic. Nejblíž: Riccite, 2 kameny (6770)", Signatures.Find(6771));
            Eq("cas", "90 45 0 0", Timers.Minutes("1:30") + " " + Timers.Minutes("45") + " " + Timers.Minutes("x") + " " + Timers.Minutes("1:75"));
            string tf = Path.Combine(Path.GetTempPath(), "pbtest", "c.txt"); File.Delete(tf); var tm = new Timers(tf); tm.Add("Rud|a", 1, at(0)); int due = 0; tm = new Timers(tf); tm.Due += delegate { due++; }; tm.Tick(at(30)); tm.Tick(at(61)); tm.Tick(at(70)); Eq("casovac po restartu jednou", "1 Rud|a", due + " " + tm.All[0].Name);
            string df = Path.Combine(Path.GetTempPath(), "pbtest", "d.csv"); File.Delete(df); var d = new Diary { Target = df }; s = ship(); s.Uec = 1000; d.Tick(s, at(0)); s = ship(); s.Uec = 1500; for (int i = 1; i < 6; i++) d.Tick(s, at(i)); s = ship(); s.Uec = 1400; s.Landed = true; for (int i = 6; i < 12; i++) d.Tick(s, at(i));
            Eq("denik", "500 100 1 5", d.Earned + " " + d.Spent + " " + d.Landings + " " + File.ReadAllLines(df).Length);
            var web = new WebScreen { Key = "tajnyklic1", Data = () => "{}", Command = delegate { got += "cmd "; } }; web.Start(false, 0);
            Func<string, string, string> req = delegate(string m, string u) { using (var t = new TcpClient("127.0.0.1", web.Listening)) { var b = Encoding.ASCII.GetBytes(m + " " + u + " HTTP/1.1\r\nHost: x\r\n\r\n"); t.GetStream().Write(b, 0, b.Length); return new StreamReader(t.GetStream()).ReadToEnd().Split(new[] { '\r' })[0]; } };
            Eq("web: bez klice nic", "HTTP/1.1 403 Error", req("GET", "/data")); Eq("web: s klicem", "HTTP/1.1 200 OK", req("GET", "/data?k=tajnyklic1")); req("GET", "/checklist?on=1&k=tajnyklic1"); Eq("web: GET nic nespusti", "", take()); req("POST", "/checklist?on=1&k=tajnyklic1"); Eq("web: POST ano", "cmd", take()); web.Stop();
        }
        static void Wait(Func<bool> f) { for (int i = 0; i < 60 && !f(); i++) Thread.Sleep(100); }

        public static int Run(string[] args)
        {
            if (args.Length > 1 && args[1] == "radio") { fails = RadioTest.Run(); Console.WriteLine(fails == 0 ? "VSE OK" : "CHYB: " + fails); return fails; }
            const int Off = 1 << 13, Start = 1 << 17, Up = 1 << 18, Dn = 1 << 19;
            var f = new Fake(); var s = new Settings { TapMs = 20, Mode = OutMode.Keyboard, KnobMs = 0 }; bool focus = true;
            var e = new Engine(f, s, delegate { return focus; }, new GearGuard());
            Func<int, string> step = delegate(int st) { e.State(st); e.Flush(); return f.Take(); };
            Eq("dekodovani", (1 | Off | Dn).ToString(), Panel.Decode(new byte[] { 0, 1, 0x20, 0x08 }).ToString());
            Eq("vychozi poloha nic neposle", "", step(Off | Dn));
            Eq("klavesnice podvozek", "+N -N", step(Off | Up));
            Eq("klavesnice START", "+RAlt +R -R -RAlt", step(Start | Up));
            focus = false; Eq("mimo hru nic", "", step(Off | Up | 1)); focus = true;
            s.Rows[0].Hold = true; step(Off | Up); Eq("drzet", "+U", step(Off | Up | 1));
            e.Reset(); e.Flush(); Eq("odpojeni pusti drzene", "-U", f.Take());

            s.Mode = OutMode.Game; step(Off | Up);
            f.St = false; Eq("hra: paka dolu vysune", "v_deploy_landing_system", step(Off | Dn));
            f.St = false; Eq("hra: uz zasunuto, nic neposila", "", step(Off | Up));
            f.St = true; Eq("napajeni se posle, i kdyz hra tvrdi ze bezi", "v_power_set_on", step(Off | Up | 1)); step(Off | Up); f.Take();
            const int Pit = 1 << 5; string said = ""; Action<string> hear = delegate(string x) { said += x; }; e.Log += hear; e.WingMs = 50;
            f.St = false; Eq("kridla: roztahnout", "v_transform_cycle", step(Off | Up | Pit)); Thread.Sleep(300); Eq("kridla: nepohnula se, ohlasi", "True", said.Contains("nepohnula").ToString());
            f.St = false; Eq("kridla: uz slozena, nic", "", step(Off | Up));
            f.St = true; Eq("kridla: uz roztazena, nic", "", step(Off | Up | Pit)); Eq("kridla: slozit", "v_transform_cycle", step(Off | Up)); e.Log -= hear;
            f.St = null; Eq("aurora: prvni pohyb prepne", "v_transform_cycle", step(Off | Up | Pit)); Eq("aurora: slozit", "v_transform_cycle", step(Off | Up));
            s.Layout.Set("R", "PITOT HEAT_ON", "-"); step(1 << 14 | Up); step(1 << 14 | Up | Pit); step(Off | Up | Pit); f.Take();
            Eq("aurora: po zmene jinde uz slozena, nic", "", step(Off | Up)); Eq("aurora: pak zase sedi", "v_transform_cycle", step(Off | Up | Pit));
            e.Paused = true; step(Off | Up); e.Paused = false; Eq("aurora: srovnani pri pozastaveni", "v_transform_cycle", step(Off | Up | Pit)); step(Off | Up); f.Take();
            s.Layout = Plan.Parse(Plan.Default);
            f.St = null; Eq("hra: neznamy stav posle primy prikaz", "v_deploy_landing_system", step(Off | Dn));
            e.Paused = true; Eq("pozastaveno nic", "", step(Off | Up)); e.Paused = false;

            var g = new GearGuard(); int warns = 0; g.Warn += delegate { warns++; };
            var t = new DateTime(2026, 1, 1); Func<double, DateTime> at = delegate(double x) { return t.AddSeconds(x); };
            g.LeverMoved(false, at(0));
            Eq("straz: mimo lod zhasnuto", "0", g.Tick(GearState.Unknown, at(1)).ToString());
            g.Tick(GearState.Deployed, at(10)); Eq("straz: po nasednuti chvili ceka", "0", warns.ToString());
            g.Tick(GearState.Deployed, at(12)); g.Tick(GearState.Deployed, at(13)); Eq("straz: nesoulad varuje jednou", "1", warns.ToString());
            g.LeverMoved(true, at(14)); Eq("straz: srovnani paky = zelena", "7", g.Tick(GearState.Deployed, at(14.1)).ToString());
            g.LeverMoved(false, at(20)); g.Commanded(true, at(20));
            Eq("straz: pohyb = oranzova", "63", g.Tick(GearState.Retracting, at(21)).ToString());
            Eq("straz: zasunuto = zhasnuto", "0", g.Tick(GearState.Retracted, at(26)).ToString()); Eq("straz: bez varovani", "1", warns.ToString());
            g.LeverMoved(true, at(30)); g.Commanded(false, at(30)); g.Tick(GearState.Retracted, at(30.1)); Eq("straz: odmitnuty prikaz varuje hned", "2", warns.ToString());
            g.LeverMoved(false, at(31)); g.Tick(GearState.Retracted, at(31.1)); g.LeverMoved(true, at(32)); g.Commanded(true, at(32));
            g.Tick(GearState.Retracted, at(35)); Eq("straz: hra neudelala nic, varuje", "3", warns.ToString());

            string p = Path.Combine(Path.GetTempPath(), "pbtest", "n.ini");
            s.Pass = "tajne-Heslo123"; s.Rows[4].Keys = "LCtrl+F5"; s.Save(p); var l = Settings.Load(p);
            Eq("ulozeni", "Game LCtrl+F5 tajne-Heslo123", l.Mode + " " + l.Rows[4].Keys + " " + l.Pass);
            Eq("heslo neni v souboru citelne", "False", File.ReadAllText(p).Contains("tajne").ToString());
            var lay = Plan.Parse(Plan.Default); Eq("vychozi rozlozeni bez chyb", "", string.Join(", ", lay.Errors.ToArray()));
            Eq("rozlozeni tam a zpet", lay.ToString(), Plan.Parse(lay.ToString()).ToString());
            const int Ice = 1 << 4, Both = 1 << 16, R = 1 << 14, L = 1 << 15;
            e.Reset(); step(Off | Up); f.St = null;
            Eq("knoflik: let", "v_ifcs_gravity_compensation_on", step(Off | Up | Ice));
            Eq("knoflik: tezba", "v_set_mining_mode", step(Both | Up | Ice));
            Eq("tezba: vraceni packy nic", "", step(Both | Up)); Eq("tezba: modul 1", "v_mining_use_consumable1", step(Both | Up | Ice));
            const int Bea = 1 << 8; f.St = false; Eq("decoupled prepne", "v_ifcs_vector_decoupling_toggle", step(Both | Up | Bea)); f.St = false; Eq("uz coupled, nic", "", step(Both | Up));
            f.St = false; Eq("SCM: OFF = zbrane", "v_set_guns_mode", step(Off | Up)); Eq("SCM: L = zapne NAV", "v_master_mode_set_nav", step(L | Up));
            const int Nav = 1 << 9; f.St = true;
            step(L | Up); f.Take(); Eq("OFF v NAV, packa dole = SCM", "v_master_mode_set_scm", step(Off | Up));
            step(L | Up); f.Jump = true; Eq("OFF pri skoku NAV nevypne", "v_set_flight_mode", step(Off | Up)); f.Jump = false;
            step(L | Up | Nav); Eq("OFF v NAV, packa nahore = let", "v_set_flight_mode", step(Off | Up | Nav)); step(Off | Up); f.Take();
            f.St = null; step(Both | Up); s.KnobMs = 150; step(Start | Up | Ice); step(R | Up | Ice); step(0 | Up | Ice); step(L | Up | Ice);
            Eq("knoflik: prujezd nic neposila", "", f.Take()); Thread.Sleep(400); e.Flush(); Eq("knoflik: az cilova poloha", "v_set_quantum_mode", f.Take());
            var mg = new MissileGuard(); string ev = ""; mg.Locked += delegate { ev += "L"; }; mg.Launched += delegate { ev += "R"; }; mg.Cleared += delegate { ev += "C"; };
            mg.Tick(1, at(0)); mg.Tick(6, at(1)); mg.Tick(6, at(5)); Eq("raketa: zamereni jen jednou", "L", ev);
            mg.Tick(5, at(6)); mg.Tick(5, at(9)); mg.Tick(6, at(9.1)); mg.Tick(5, at(9.2)); Eq("raketa: start, kratky vypadek nevadi", "LR", ev); Eq("raketa: kontrolky blikaji", "True", mg.Inbound.ToString());
            mg.Tick(6, at(9.7)); mg.Tick(6, at(12)); Eq("raketa: trvale svitici kontrolka = porad leti", "LR", ev);
            mg.Tick(1, at(12.1)); mg.Tick(1, at(13)); Eq("raketa: vypadek pod 1,5 s", "LR", ev); mg.Tick(1, at(13.6)); Eq("raketa: konec", "LRC", ev);
            mg.Tick(1, at(15.8)); mg.Tick(4, at(16)); Eq("raketa: nove zamereni", "LRCL", ev);
            mg.Tick(5, at(17)); mg.Tick(0, at(18)); Eq("raketa: vystoupeni z lodi alarm ukonci", "LRCLRC", ev);
            // skutecny utok ze zaznamu: 6 v 31,608, 5 v 32,160, 6 v 34,008, 1 v 35,540
            var mr = new MissileGuard(); double mt = 0, ms0 = 0, ms1 = 0; mr.Launched += delegate { ms0 = mt; }; mr.Cleared += delegate { ms1 = mt; };
            for (mt = 30; mt < 40; mt += 0.1) mr.Tick(mt < 31.608 ? 1 : mt < 32.16 ? 6 : mt < 34.008 ? 5 : mt < 35.54 ? 6 : 1, at(100 + mt)); Eq("raketa: utok ze zaznamu", "32.2 az 37.0", ms0.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " az " + ms1.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            var rg = new RadarGuard(); int lost = 0; rg.Lost += delegate { lost++; };
            rg.Tick(true, true, false, at(0)); rg.Tick(false, true, true, at(1)); rg.Tick(false, true, true, at(9)); Eq("radar: pri skoku ticho", "0", lost.ToString());
            rg.Tick(false, true, false, at(10)); rg.Tick(false, true, false, at(12.1)); rg.Tick(false, true, false, at(20)); Eq("radar: po skoku jednou", "1", lost.ToString());
            rg.Tick(true, true, false, at(21)); rg.Tick(false, false, false, at(22)); rg.Tick(false, false, false, at(30)); Eq("radar: vypnuta lod ticho", "1", lost.ToString());
            var pc = new byte[4000]; for (int q = 1000; q < 2000; q += 2) BitConverter.GetBytes((short)5000).CopyTo(pc, q); var cl = Voice.Clean(pc); Eq("hlas: orez a hlasitost", "500 28000", cl.Length + " " + cl[0]);
            var mx = Sound.Tones(1000, 10); int mc = mx.Count; Sound.Mix(mx, cl, mc); Eq("hlas: az za pipnutim", (mc + 500) + " 28000", mx.Count + " " + mx[mc]);
            var fd = new Dictionary<string, long>(); new Pb(new byte[] { 0x08, 1, 0x12, 4, 0x08, 1, 0x10, 1, 0x1D, 0, 0, 0, 0 }).Flags("x", 1, fd); Eq("priznaky letu", "x.1 x.2.1 x.2.2", string.Join(" ", new List<string>(fd.Keys).ToArray()));
            Eq("priznaky: rozdil", "a 0->1, b 1->0", Avionics.Diff(new Dictionary<string, long> { { "b", 1 }, { "c", 2 } }, new Dictionary<string, long> { { "a", 1 }, { "c", 2 } }));
            Avi(at); 
            byte[] wv = Sound.Wav(1000, 100); int peak = 0; for (int q = 44; q < wv.Length; q += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(wv, q))); Eq("zvuk: 25 % je tise", "True", (peak > 500 && peak < 1500).ToString()); Eq("zvuk: delka a hlavicka", "8864 RIFF 8820", wv.Length + " " + Encoding.ASCII.GetString(wv, 0, 4) + " " + BitConverter.ToInt32(wv, 40));
            Eq("INPUT ma spravnou velikost", IntPtr.Size == 8 ? "40" : "28", Marshal.SizeOf(typeof(Native.INPUT)).ToString());

            if (args.Length > 1 && args[1] != "zaklad")
            {
                var tl = new Telemetry { Port = int.Parse(args[1]) }; string text = "";
                tl.Status += delegate(string x, bool ok) { text = x; };
                tl.Configure("spatne"); tl.Start();
                Wait(delegate { return text.Contains("odmítla"); }); Eq("server: spatne heslo", "Hra odmítla heslo, vlož ho znovu", text);
                string pw = new string('x', 128);
                Eq("server: akce bez hesla", "hra odmítla heslo", tl.Trigger("v_lights_on"));
                tl.Configure(pw);
                Wait(delegate { return tl.Gear == GearState.Retracted; }); Eq("server: stav podvozku", "Retracted", tl.Gear.ToString());
                Eq("server: svetla/stity/zbrane", "True True False", tl.State("lights") + " " + tl.State("shields") + " " + tl.State("weapons"));
                Eq("server: vysunout", "", tl.Trigger("v_deploy_landing_system") ?? "");
                Wait(delegate { return tl.Gear == GearState.Deploying; }); Eq("server: vysouva se", "Deploying", tl.Gear.ToString());
                Wait(delegate { return tl.Gear == GearState.Deployed; }); Eq("server: vysunuto", "Deployed", tl.Gear.ToString());
                Eq("server: nedostupna akce", "teď není k dispozici (nesedíš v lodi?)", tl.Trigger("v_vtol_on"));
                Eq("server: akce vypnute", "True", tl.Trigger("v_lights_off").Contains("Game Telemetry Actions").ToString());
                Eq("server: coupled", "False", tl.State("decoupled").ToString()); tl.Trigger("v_ifcs_vector_decoupling_toggle"); Wait(delegate { return tl.State("decoupled") == true; }); Eq("server: decoupled", "True", tl.State("decoupled").ToString());
                tl.Trigger("misl"); Wait(delegate { return tl.Lamp(10) == 5; }); Eq("server: kontrolka rakety", "5", tl.Lamp(10).ToString());
                Eq("server: radar ma proud", "True", tl.State("sensors").ToString()); tl.Trigger("radar"); Wait(delegate { return tl.State("sensors") == false; }); Eq("server: radar bez proudu", "False", tl.State("sensors").ToString());
                Wait(delegate { return tl.Read().Uec > 0 && tl.Read().Ship; }); var sn = tl.Read(); Eq("server: cely snimek", "MISC_Prospector|Pyro › Bloom|True|12345|0.5|0.73|Tezba|1/3|6|Stanton|12", sn.Class + "|" + sn.Place + "|" + sn.Armistice + "|" + sn.Uec + "|" + sn.QFuel.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + Math.Round(sn.Hunger, 2).ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + sn.Contract + "|" + sn.ObjDone + "/" + sn.ObjTotal + "|" + sn.Decoy + "|" + sn.Dest + "|" + sn.Eta); Eq("server: vyska FLT_MAX = nic", "NaN", sn.Alt.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Eq("server: kridla slozena", "False", tl.State("transform").ToString()); tl.Trigger("v_transform_cycle"); Wait(delegate { return tl.State("transform") == true; }); Eq("server: kridla roztazena", "True", tl.State("transform").ToString());
                Thread.Sleep(6000); Eq("server: dlouhy proud drzi", "Deployed", tl.Gear.ToString());
                tl.Trigger("leave"); Wait(delegate { return tl.Gear == GearState.Unknown; }); Eq("server: vystoupeni z lodi", "Unknown", tl.Gear.ToString());
            }
            if (args.Length < 2 || args[1] != "zaklad") fails += RadioTest.Run();
            Console.WriteLine(fails == 0 ? "VSE OK" : "CHYB: " + fails);
            return fails;
        }
    }
}
