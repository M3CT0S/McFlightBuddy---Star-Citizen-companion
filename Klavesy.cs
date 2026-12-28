// MEKTOS – klavesy a joysticky ve hre, seznam joysticku, ovladani pipu.
// Hra si svoje prirazeni (actionmaps.xml) za behu prepisuje, proto do nej program nikdy nezapisuje.
// Zmeny ulozi jako ovladaci profil do Controls\Mappings a nacte si ho hrac sam v nabidce hry.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml;

namespace Mektos
{
    // ---------- Joysticky pripojene k pocitaci ----------
    static class Joys
    {
        public class J { public int Id; public string Name; public override string ToString() { return Name; } }
        [StructLayout(LayoutKind.Sequential)] struct INFO { public int size, flags; public uint x, y, z, r, u, v, buttons, number, pov, r1, r2; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct CAPS
        {
            public ushort mid, pid; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 19)] public uint[] n;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string key; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string vxd;
        }
        [DllImport("winmm.dll")] static extern int joyGetPosEx(int id, ref INFO i);
        [DllImport("winmm.dll", EntryPoint = "joyGetDevCapsW", CharSet = CharSet.Unicode)] static extern int joyGetDevCaps(IntPtr id, ref CAPS c, int size);

        public static bool Read(int id, out uint buttons, out int hat)
        {
            var i = new INFO { flags = 0x80 | 0x40 }; i.size = Marshal.SizeOf(typeof(INFO)); buttons = 0; hat = -1;
            if (joyGetPosEx(id, ref i) != 0) return false;
            buttons = i.buttons; hat = i.pov > 35999 ? -1 : (int)((i.pov + 4500) % 36000 / 9000); return true; // 0 nahoru, 1 vpravo, 2 dolu, 3 vlevo
        }
        // osy x, y, z, r, u, v v rozsahu 0-65535
        public static int[] Axes(int id)
        {
            var i = new INFO { flags = 0xFF }; i.size = Marshal.SizeOf(typeof(INFO)); if (joyGetPosEx(id, ref i) != 0) return null;
            return new[] { (int)i.x, (int)i.y, (int)i.z, (int)i.r, (int)i.u, (int)i.v };
        }
        // Cislo joysticku ve hre (js1, js2...) z Windows zjistit nejde a dva stejne joysticky maji i stejne jmeno.
        // Proto si je program pozna podle pohybu: hrac vychyli ten, kterym ve hre ridi nos lodi.
        public static readonly Dictionary<string, int> Slots = new Dictionary<string, int>();
        public static string Key(J j) { return j.Name + "#" + j.Id; }
        public static bool Known(List<J> l) { foreach (var j in l) if (!Slots.ContainsKey(Key(j))) return false; return true; }
        // moved = joystick, ktery hrac vychylil, js = jeho cislo ve hre; zbyle dostanou volna cisla po rade
        public static void Learn(List<J> l, J moved, int js)
        {
            Slots.Clear(); Slots[Key(moved)] = js; int next = 1;
            foreach (var j in l) if (j != moved) { while (next == js) next++; Slots[Key(j)] = next++; }
        }
        static string Name(CAPS c)
        {
            foreach (var root in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
                try
                {
                    using (var k = root.OpenSubKey(@"System\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM\VID_" + c.mid.ToString("X4") + "&PID_" + c.pid.ToString("X4")))
                    { string s = k == null ? null : k.GetValue("OEMName") as string; if (!string.IsNullOrEmpty(s)) return s.Trim(); }
                }
                catch (System.Security.SecurityException) { }
            return string.IsNullOrEmpty(c.name) ? "Joystick" : c.name;
        }
        public static List<J> Scan()
        {
            var o = new List<J>();
            for (int id = 0; id < 16; id++)
            {
                uint b; int h; if (!Read(id, out b, out h)) continue;
                var c = new CAPS(); if (joyGetDevCaps((IntPtr)id, ref c, Marshal.SizeOf(typeof(CAPS))) != 0) continue;
                if (c.mid == 0x06A3 && c.pid == 0x0D67) continue; // samotny Switch Panel
                o.Add(new J { Id = id, Name = Name(c) });
            }
            return o;
        }
        // na pozadi, dotaz na chybejici joystick umi trvat dlouho
        public static volatile List<J> Now = new List<J>(); public static event Action Changed; static string was = "";
        public static void Watch()
        {
            new Thread(delegate()
            {
                while (true)
                {
                    try
                    {
                        var l = Scan(); string s = ""; foreach (var j in l) s += j.Id + j.Name + "|"; Now = l;
                        if (s != was) { was = s; lock (Slots) Slots.Clear(); var h = Changed; if (h != null) h(); }
                    }
                    catch (Exception ex) { Program.Trace("joysticky: " + ex.Message); return; }
                    Thread.Sleep(3000);
                }
            }) { IsBackground = true }.Start();
        }
    }

    // ---------- Prirazeni ve hre ----------
    class GameKeys
    {
        public class Act { public string Map, Name, Label, DefKb, DefJs; }
        static List<Act> all;
        public static List<Act> All
        {
            get
            {
                if (all != null) return all;
                var o = new List<Act>();
                foreach (var line in Catalog.Text.Split(new[] { '\n' }))
                {
                    var f = line.Trim().Split(new[] { '|' }); if (f.Length != 5) continue;
                    o.Add(new Act { Map = f[0], Name = f[1], Label = f[2] == "" ? Pretty(f[1]) : f[2], DefKb = f[3], DefJs = f[4] });
                }
                return all = o;
            }
        }
        static string Pretty(string n) { return (n.StartsWith("v_") ? n.Substring(2) : n).Replace('_', ' '); }
        static readonly string[] groups = {
            "seat_general", "Sedadlo a režimy", "spaceship_general", "Loď obecně", "vehicle_mfd", "Obrazovky MFD", "spaceship_view", "Pohled z lodi", "spaceship_movement", "Let", "spaceship_quantum", "Kvantový skok", "spaceship_docking", "Dokování",
            "spaceship_targeting", "Zaměřování", "spaceship_targeting_advanced", "Zaměřování podrobně", "spaceship_target_hailing", "Volání cíle", "spaceship_radar", "Radar", "spaceship_scanning", "Skenování", "spaceship_mining", "Těžba lodí", "spaceship_salvage", "Salvage",
            "turret_movement", "Věž: pohyb", "turret_advanced", "Věž: ostatní", "spaceship_weapons", "Zbraně", "spaceship_missiles", "Rakety", "spaceship_defensive", "Štíty a klamné cíle", "spaceship_auto_weapons", "Automatické zbraně", "spaceship_power", "Energie a pipy", "spaceship_hud", "HUD", "lights_controller", "Světla",
            "stopwatch", "Stopky", "player", "Postava", "prone", "Plížení", "mapui", "Mapa", "tractor_beam", "Tažný paprsek", "mining", "Ruční těžba", "incapacitated", "Bezvědomí", "zero_gravity_eva", "EVA", "zero_gravity_traversal", "EVA: přitahování", "vehicle_general", "Vozidlo obecně", "vehicle_driver", "Vozidlo: řízení",
            "spectator", "Divák", "default", "Nabídky", "ui_notification", "Oznámení", "player_emotes", "Gesta", "player_input_optical_tracking", "FOIP a sledování hlavy", "player_choice", "Interakce", "view_director_mode", "Kamera" };
        public static string Group(string map) { int i = Array.IndexOf(groups, map); return i >= 0 && i % 2 == 0 ? groups[i + 1] : map; }

        // ---- slozka hry ----
        public const string ProfileName = "MEKTOS", LayoutFile = "layout_MEKTOS_exported.xml", BackupFile = "layout_MEKTOS_zaloha_exported.xml", OldFile = "layout_McFlightBuddy_exported.xml";
        // prijme slozku LIVE, StarCitizen i primo user\client\0
        public static string Client(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            foreach (var s in new[] { "", @"user\client\0", @"LIVE\user\client\0", @"StarCitizen\LIVE\user\client\0" })
            {
                string p = s == "" ? dir : Path.Combine(dir, s.Replace('\\', Path.DirectorySeparatorChar));
                if (File.Exists(MapsIn(p))) return p;
            }
            return null;
        }
        static string MapsIn(string client) { return Path.Combine(client, "Profiles", "default", "actionmaps.xml"); }
        public static string Find(string saved)
        {
            string c = Client(saved); if (c != null) return c;
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed) continue;
                    foreach (var s in new[] { @"Program Files\Roberts Space Industries", "Roberts Space Industries", @"Games\Roberts Space Industries", @"Program Files (x86)\Roberts Space Industries", @"Games", "" })
                    { c = Client(Path.Combine(d.RootDirectory.FullName, s, "StarCitizen")); if (c != null) return c; }
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            return null;
        }

        public static GameKeys OpenLive(string client) { var k = new GameKeys { Dir = client }; k.Use(Load(MapsIn(client))); return k; } // jen to, co hra opravdu ma
        // ---- cteni a zmeny ----
        XmlDocument doc; XmlElement root; public string Dir; public bool Pending, Dirty; // Pending = ulozeny profil je novejsi nez to, co ma hra
        readonly Dictionary<string, XmlElement> index = new Dictionary<string, XmlElement>();
        // Latin1 kvuli nazvum zarizeni, ktere hra zapisuje v kodovani Windows; pri ulozeni vzniknou stejne bajty
        static readonly Encoding Raw = Encoding.GetEncoding(28591);
        static XmlDocument Load(string path) { var d = new XmlDocument { XmlResolver = null }; d.LoadXml(File.ReadAllText(path, Raw).TrimStart('\u00EF', '\u00BB', '\u00BF')); return d; }
        public static GameKeys Open(string client)
        {
            var k = new GameKeys { Dir = client }; string maps = MapsIn(client), dir = Path.Combine(client, "Controls", "Mappings"), mine = Path.Combine(dir, LayoutFile);
            bool older = !File.Exists(mine); if (older) mine = Path.Combine(dir, OldFile); // profil ulozeny pred prejmenovanim programu
            if (File.Exists(mine) && File.GetLastWriteTimeUtc(mine) > File.GetLastWriteTimeUtc(maps)) { maps = mine; if (older) k.Dirty = true; else k.Pending = true; } // stary se musi ulozit znovu pod novym jmenem
            k.Use(Load(maps)); return k;
        }
        public static GameKeys FromText(string xml) { var k = new GameKeys(); var d = new XmlDocument { XmlResolver = null }; d.LoadXml(xml); k.Use(d); return k; }
        void Use(XmlDocument d)
        {
            doc = d; root = (XmlElement)d.SelectSingleNode("//ActionProfiles[@profileName='default']") ?? (XmlElement)d.SelectSingleNode("//ActionProfiles") ?? d.DocumentElement; index.Clear();
            foreach (XmlElement a in root.SelectNodes("actionmap/action")) index[((XmlElement)a.ParentNode).GetAttribute("name") + "|" + a.GetAttribute("name")] = a;
        }
        static bool Is(string input, bool joy) { return joy ? input.StartsWith("js") : input.StartsWith("kb") || input.StartsWith("mo"); }
        // null = hrac nic nemenil (plati vychozi), "" = zruseno, jinak hodnota bez "kb1_", u joysticku cela ("js2_button5")
        public string Own(Act a, bool joy)
        {
            XmlElement e; if (!index.TryGetValue(a.Map + "|" + a.Name, out e)) return null;
            string res = null;
            foreach (XmlElement r in e.SelectNodes("rebind"))
            {
                string i = r.GetAttribute("input"); if (!Is(i, joy)) continue;
                int u = i.IndexOf('_'); string v = u < 0 ? "" : i.Substring(u + 1).Trim(); if (v != "") return joy ? i.Trim() : v; res = "";
            }
            return res;
        }
        public string Current(Act a, bool joy) { string v = Own(a, joy); return v ?? (joy ? a.DefJs == "" ? "" : "js1_" + a.DefJs : a.DefKb); }
        public void Set(Act a, bool joy, string value)
        {
            string key = a.Map + "|" + a.Name; XmlElement e;
            if (!index.TryGetValue(key, out e))
            {
                XmlElement map = null; foreach (XmlElement m in root.SelectNodes("actionmap")) if (m.GetAttribute("name") == a.Map) map = m;
                if (map == null) { map = doc.CreateElement("actionmap"); map.SetAttribute("name", a.Map); root.AppendChild(map); }
                e = doc.CreateElement("action"); e.SetAttribute("name", a.Name); map.AppendChild(e); index[key] = e;
            }
            var old = new List<XmlElement>(); foreach (XmlElement r in e.SelectNodes("rebind")) if (Is(r.GetAttribute("input"), joy)) old.Add(r);
            string dev = "js1"; if (joy && old.Count > 0) { string i = old[0].GetAttribute("input"); int u = i.IndexOf('_'); if (u > 0) dev = i.Substring(0, u); }
            foreach (var r in old) e.RemoveChild(r);
            var n = doc.CreateElement("rebind");
            n.SetAttribute("input", value == "" ? (joy ? dev : "kb1") + "_ " : joy ? value : (Mouse(value) ? "mo1_" : "kb1_") + value); e.AppendChild(n); Dirty = true;
        }
        static bool Mouse(string v) { return v.Contains("mouse") || v.Contains("mwheel") || v.Contains("maxis"); }
        // do profilu se da zapsat jen konkretni hodnota, proto se vychozi zapise doslova
        public void Restore(Act a, bool joy) { Set(a, joy, joy ? a.DefJs == "" ? "" : "js1_" + a.DefJs : a.DefKb); }
        // klavesova zkratka, kterou ve hre nic nepouziva
        public string Free()
        {
            var used = new HashSet<string>(); foreach (var a in All) { used.Add(Norm(Current(a, false))); used.Add(Norm(a.DefKb)); }
            // pravy Alt az nakonec, na ceske klavesnici je to AltGr
            var l = new List<string>(); for (int i = 5; i <= 12; i++) l.Add("rctrl+f" + i); for (int i = 0; i <= 9; i++) l.Add("rctrl+np_" + i); for (int i = 5; i <= 12; i++) l.Add("rshift+f" + i); for (int i = 5; i <= 12; i++) l.Add("ralt+f" + i);
            foreach (var x in l) if (!used.Contains(Norm(x))) return x;
            return null;
        }
        // doplni do profilu volne klavesy funkcim, ktere zadnou nemaji
        public static void Fill(Form own, string dir, List<KeyValuePair<string, Act>> want)
        {
            if (dir == null) { MessageBox.Show(own, "Nenašel jsem složku hry. Otevři jednou Klávesy ve hře a vyber ji."); return; }
            try
            {
                var k = Open(dir); var done = new List<string>(); int left = 0;
                foreach (var w in want) { if (ToCombo(k.Current(w.Value, false)) != null) continue; string free = k.Free(); if (free == null) { left++; continue; } k.Set(w.Value, false, free); done.Add(w.Key + ": " + Show(free, false)); }
                if (done.Count == 0) { MessageBox.Show(own, left > 0 ? "Došly volné klávesy, zbytek nastav ručně v Klávesy ve hře." : k.Pending ? "Klávesy už jsou v uloženém profilu, jen ho načti ve hře:\nOptions → Keybindings → Control Profiles → MEKTOS." : "Žádná klávesa nechybí."); return; }
                if (MessageBox.Show(own, "Do profilu pro hru přidám volné klávesy:\n\n" + string.Join("\n", done.ToArray()) + "\n\nJoysticky se nezmění. Pokračovat?", Program.Title, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                k.Save(); MessageBox.Show(own, "Hotovo. Teď profil jednou načti ve hře:\nOptions → Keybindings → Control Profiles → MEKTOS.");
            }
            catch (UnauthorizedAccessException) { MessageBox.Show(own, "Windows nedovolil zápis do složky hry. Spusť program jako správce a zkus to znovu."); } catch (Exception ex) { MessageBox.Show(own, "Nepovedlo se to: " + ex.Message); }
        }
        public List<Act> Same(Act a, bool joy)
        {
            var o = new List<Act>(); string v = Current(a, joy); if (v == "") return o; v = Norm(v);
            foreach (var x in All) if (x != a && x.Map == a.Map && Norm(Current(x, joy)) == v) o.Add(x);
            return o;
        }
        static string Norm(string v) { var p = v.ToLowerInvariant().Split(new[] { '+' }); Array.Sort(p, StringComparer.Ordinal); return string.Join("+", p); }

        public string Layout()
        {
            var o = new XmlDocument(); var m = o.CreateElement("ActionMaps"); o.AppendChild(m);
            foreach (var n in new[] { "version", "optionsVersion", "rebindVersion" }) { string v = root.GetAttribute(n); m.SetAttribute(n, v == "" ? n == "version" ? "1" : "2" : v); }
            m.SetAttribute("profileName", ProfileName);
            var h = o.CreateElement("CustomisationUIHeader"); h.SetAttribute("label", ProfileName); h.SetAttribute("description", ""); h.SetAttribute("image", ""); m.AppendChild(h);
            var ds = o.CreateElement("devices"); h.AppendChild(ds); h.AppendChild(o.CreateElement("categories"));
            var dev = new SortedDictionary<string, bool>(StringComparer.Ordinal) { { "a|keyboard|1", true }, { "b|mouse|1", true } };
            foreach (XmlElement r in root.SelectNodes("actionmap/action/rebind")) { string i = r.GetAttribute("input"); if (i.Length > 2 && i.StartsWith("js") && char.IsDigit(i[2])) dev["c|joystick|" + i[2]] = true; if (i.StartsWith("gp")) dev["d|gamepad|1"] = true; }
            foreach (var d in dev.Keys) { var p = d.Split(new[] { '|' }); var x = o.CreateElement(p[1]); x.SetAttribute("instance", p[2]); ds.AppendChild(x); }
            foreach (XmlNode c in root.ChildNodes) if (c is XmlElement && c.Name != "CustomisationUIHeader") m.AppendChild(o.ImportNode(c, true));
            var sb = new StringBuilder(); using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true, IndentChars = " ", OmitXmlDeclaration = true, NewLineChars = "\r\n" })) o.Save(w);
            return sb.ToString();
        }
        // vraci cestu k ulozenemu profilu; pred prvni zmenou schova soucasny stav hry jako zalohu
        public string Save()
        {
            string dir = Path.Combine(Dir, "Controls", "Mappings"); Directory.CreateDirectory(dir);
            var was = new GameKeys(); was.Use(Load(MapsIn(Dir))); File.WriteAllText(Path.Combine(dir, BackupFile), was.Layout().Replace("\"" + ProfileName + "\"", "\"" + ProfileName + "_zaloha\""), Raw);
            string f = Path.Combine(dir, LayoutFile); File.WriteAllText(f, Layout(), Raw); Dirty = false; Pending = true; return f;
        }

        // ---- nazvy klaves ----
        static readonly string[] keyNames = { "[", "lbracket", "]", "rbracket", ",", "comma", ".", "period", "/", "slash", ";", "semicolon", "'", "apostrophe", "`", "tilde", "\\", "backslash", "-", "minus", "Equals", "equals", "Esc", "escape", "Enter", "enter", "PageUp", "pgup", "PageDown", "pgdn",
            "NumPlus", "np_add", "NumMinus", "np_subtract", "NumMultiply", "np_multiply", "NumDivide", "np_divide", "NumDot", "np_period", "NumEnter", "np_enter", "IntlBackslash", "oem_102" };
        public static string ToGame(string combo)
        {
            var p = combo.Split(new[] { '+' });
            for (int i = 0; i < p.Length; i++)
            {
                int k = Array.IndexOf(keyNames, p[i]);
                p[i] = k >= 0 && k % 2 == 0 ? keyNames[k + 1] : p[i].Length == 4 && p[i].StartsWith("Num") && char.IsDigit(p[i][3]) ? "np_" + p[i][3] : p[i].ToLowerInvariant();
            }
            return string.Join("+", p);
        }
        // null = neni to klavesa (mys, osa) nebo ji neznam; modifikatory patri dopredu
        public static KeyCombo ToCombo(string game)
        {
            if (string.IsNullOrEmpty(game)) return null;
            var mods = new List<string>(); var rest = new List<string>();
            foreach (var raw in game.ToLowerInvariant().Split(new[] { '+' }))
            {
                int k = Array.IndexOf(keyNames, raw); string n = k > 0 && k % 2 == 1 ? keyNames[k - 1] : raw.StartsWith("np_") ? "Num" + raw.Substring(3) : raw;
                if (raw == "lalt" || raw == "ralt" || raw == "lctrl" || raw == "rctrl" || raw == "lshift" || raw == "rshift") mods.Add(n); else rest.Add(n);
            }
            mods.AddRange(rest); KeyCombo c; return KeyCombo.TryParse(string.Join("+", mods.ToArray()), out c) ? c : null;
        }
        public static string Show(string v, bool joy)
        {
            if (v == "") return "–";
            if (!joy)
            {
                var c = ToCombo(v); if (c != null) { var l = new List<string>(); foreach (int k in c.Codes) l.Add(KeyCombo.Name(k)); return string.Join(" + ", l.ToArray()); }
                return v.Replace("mouse", "tlačítko myši ").Replace("mwheel_up", "kolečko nahoru").Replace("mwheel_down", "kolečko dolů").Replace("maxis_", "osa myši ").Replace("+", " + ");
            }
            int u = v.IndexOf('_'); string n = u > 2 ? v.Substring(2, u - 2) : "?", b = u < 0 ? v : v.Substring(u + 1);
            b = b.Replace("button", "tlačítko ").Replace("hat1_up", "klobouček nahoru").Replace("hat1_down", "klobouček dolů").Replace("hat1_left", "klobouček vlevo").Replace("hat1_right", "klobouček vpravo");
            return "J" + n + ": " + (b.Length <= 7 && !b.Contains(" ") ? "osa " + b : b);
        }
    }

    // ---------- Pipy z druhe obrazovky ----------
    // Hra nema pro pipy povel v telemetrii, posila se proto klavesa. Jedno klepnuti = jeden stisk.
    static class Pips
    {
        static GameKeys keys; static DateTime at = DateTime.MinValue; static readonly object gate = new object();
        public static string Action(string what, string dir)
        {
            if (dir == "reset") return "v_engineering_assignment_reset";
            if (Array.IndexOf(new[] { "weapons", "engine", "shields" }, what) < 0 || Array.IndexOf(new[] { "increase", "decrease", "max", "min" }, dir) < 0) return null;
            return "v_engineering_assignment_" + what + "_" + dir;
        }
        // obrazovky a kurzor MFD ve hre: id z tabletu, cesky nazev, akce hry
        public static readonly string[] Mfd = { "power", "Energie", "v_mfd_select_view_resource_network_short", "self", "Stav lodi", "v_mfd_select_view_self_status_short", "ifcs", "Let (IFCS)", "v_mfd_select_view_ifcs_short", "target", "Cíl", "v_mfd_select_view_target_status_short", "scan", "Skenování", "v_mfd_select_view_scanning_short",
            "config", "Konfigurace", "v_mfd_select_view_configuration_short", "comms", "Komunikace", "v_mfd_select_view_comms_short", "diag", "Diagnostika", "v_mfd_select_view_diagnostics_short", "up", "Kurzor nahoru", "v_mfd_movement_up_short", "down", "Kurzor dolů", "v_mfd_movement_down_short", "left", "Kurzor vlevo", "v_mfd_movement_left_short", "right", "Kurzor vpravo", "v_mfd_movement_right_short",
            "main", "Hlavní MFD", "v_mfd_soft_select_mfd_primary_short", "castl", "Levá projekce", "v_mfd_soft_select_cast_left_short", "castr", "Pravá projekce", "v_mfd_soft_select_cast_right_short", "prev", "Předchozí stránka", "v_mfd_interact_cycle_backwards_short", "next", "Další stránka", "v_mfd_interact_cycle_forwards_short" };
        public static string MfdAction(string id) { for (int i = 0; i < Mfd.Length; i += 3) if (Mfd[i] == id) return Mfd[i + 2]; return null; }
        public static List<KeyValuePair<string, GameKeys.Act>> MfdKeys() { var l = new List<KeyValuePair<string, GameKeys.Act>>(); for (int i = 0; i < Mfd.Length; i += 3) { var a = GameKeys.All.Find(x => x.Name == Mfd[i + 2]); if (a != null) l.Add(new KeyValuePair<string, GameKeys.Act>("MFD " + Mfd[i + 1], a)); } return l; }
        static void Load(string client)
        {
            GameKeys k = null; bool ok = true; try { if (client != null) k = GameKeys.OpenLive(client); } catch (Exception ex) { ok = false; Program.Trace("klavesy hry: " + ex.Message); }
            lock (gate) { at = DateTime.UtcNow; if (ok) keys = k; }
        }
        // klavesa podle nastaveni hrace, jinak vychozi
        public static string Key(string action, string client) { var a = GameKeys.All.Find(x => x.Name == action); return a == null ? "" : Key(a, client); }
        public static string Key(GameKeys.Act a, string client)
        {
            lock (gate)
            {
                // poprve hned, potom se nove nastaveni cte na pozadi, at klepnuti na nic neceka
                if (at == DateTime.MinValue) Load(client);
                else if ((DateTime.UtcNow - at).TotalSeconds > 20) { at = DateTime.UtcNow; ThreadPool.QueueUserWorkItem(delegate { Load(client); }); }
                return keys == null ? a.DefKb : keys.Current(a, false);
            }
        }
    }

    // ---------- Okna ----------
    // "Vychyl joystick, kterym ridis nos lodi": podle toho program pozna, ktery je ve hre js1 a ktery js2
    class JoyLearn : Form
    {
        readonly System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer { Interval = 25 };
        // hledana osa: cim hrac ve hre opravdu ridi (z prave nacteneho nastaveni hry)
        static readonly string[] Ways = { "v_pitch", "nos lodi nahoru a dolů", "v_roll", "náklon lodi", "v_yaw", "zatáčení lodi", "v_strafe_longitudinal", "let dopředu a dozadu", "v_strafe_lateral", "let do stran" };
        public static bool Way(GameKeys live, out string what, out int js)
        {
            what = ""; js = 0;
            for (int i = 0; i < Ways.Length; i += 2)
            {
                var a = GameKeys.All.Find(x => x.Map == "spaceship_movement" && x.Name == Ways[i]); if (a == null) continue; string v = live.Current(a, true);
                if (v.Length > 4 && v.StartsWith("js") && char.IsDigit(v[2]) && v[3] == '_') { what = Ways[i + 1]; js = v[2] - '0'; return true; }
            }
            return false;
        }
        public JoyLearn(string what, int js, List<Joys.J> joys)
        {
            Text = "Který joystick je který"; Font = new Font("Segoe UI", 9f); ClientSize = new Size(440, 150); FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MaximizeBox = MinimizeBox = false;
            var l = new Label { Text = "Vychyl na kraj joystick, kterým ve hře řídíš:" }; l.SetBounds(16, 14, 408, 20);
            var b = new Label { Text = what, Font = new Font("Segoe UI", 12f, FontStyle.Bold) }; b.SetBounds(16, 38, 408, 28);
            var t = new Label { Text = "Hra a Windows je číslují různě. Takhle program pozná, který je který." }; t.SetBounds(16, 74, 408, 20);
            var no = new Button { Text = "Přeskočit", DialogResult = DialogResult.Cancel }; no.SetBounds(324, 108, 100, 28); CancelButton = no;
            Controls.AddRange(new Control[] { l, b, t, no }); Theme.Apply(this); b.ForeColor = Theme.Accent; t.ForeColor = Theme.Dim;
            var rest = new Dictionary<int, int[]>();
            tm.Tick += delegate
            {
                foreach (var j in joys)
                {
                    var a = Joys.Axes(j.Id); if (a == null) continue; int[] z; if (!rest.TryGetValue(j.Id, out z)) { rest[j.Id] = a; continue; }
                    for (int i = 0; i < 4; i++) if (i != 2 && Math.Abs(a[i] - z[i]) > 18000) { Joys.Learn(joys, j, js); tm.Stop(); DialogResult = DialogResult.OK; return; } // posuvnik (osa z) nerozhoduje
                }
            };
            Shown += delegate { tm.Start(); }; FormClosed += delegate { tm.Dispose(); };
        }
    }

    class JoyDialog : Form
    {
        public string Result = ""; readonly System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer { Interval = 25 };
        public JoyDialog(string what)
        {
            Text = "Přiřadit tlačítko joysticku"; Font = new Font("Segoe UI", 9f); ClientSize = new Size(440, 196); FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MaximizeBox = MinimizeBox = false;
            var l = new Label { Text = what + "\n\nZmáčkni tlačítko nebo klobouček na joysticku." }; l.SetBounds(16, 12, 408, 52);
            var got = new Label { Font = new Font("Segoe UI", 11f, FontStyle.Bold), Text = "Čekám…" }; got.SetBounds(16, 68, 408, 24);
            var ls = new Label { Text = "Ve hře je to joystick číslo" }; ls.SetBounds(16, 104, 160, 20);
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; cb.SetBounds(180, 101, 60, 24); for (int i = 1; i <= 8; i++) cb.Items.Add(i.ToString()); cb.SelectedIndex = 0;
            var tip = new Label { Text = "Když po načtení ve hře reaguje druhý joystick, dej Rozpoznat znovu.", ForeColor = Theme.Dim }; tip.SetBounds(16, 130, 408, 20);
            var re = new Button { Text = "Rozpoznat znovu", DialogResult = DialogResult.Retry, Visible = Joys.Now.Count > 1 }; re.SetBounds(16, 156, 130, 28);
            var ok = new Button { Text = "Použít", Enabled = false }; ok.SetBounds(324, 156, 100, 28);
            Controls.AddRange(new Control[] { l, got, ls, cb, tip, re, ok }); Theme.Apply(this); tip.ForeColor = Theme.Dim;
            var joys = Joys.Now; var before = new Dictionary<int, uint>(); var hats = new Dictionary<int, int>(); string input = "", key = "";
            tm.Tick += delegate
            {
                for (int n = 0; n < joys.Count; n++)
                {
                    uint b; int h; var j = joys[n]; if (!Joys.Read(j.Id, out b, out h)) continue;
                    uint was; if (!before.TryGetValue(j.Id, out was)) { before[j.Id] = b; hats[j.Id] = h; continue; }
                    uint fresh = b & ~was; string hit = "";
                    if (fresh != 0) for (int i = 0; i < 32 && hit == ""; i++) if ((fresh >> i & 1) == 1) hit = "button" + (i + 1);
                    if (hit == "" && h >= 0 && h != hats[j.Id]) hit = "hat1_" + new[] { "up", "right", "down", "left" }[h];
                    before[j.Id] = b; hats[j.Id] = h; if (hit == "") continue;
                    input = hit; key = Joys.Key(j); int s; cb.SelectedIndex = (Joys.Slots.TryGetValue(key, out s) ? s : Math.Min(8, n + 1)) - 1;
                    got.Text = GameKeys.Show("js" + (n + 1) + "_" + hit, true).Substring(4) + " – " + j.Name; ok.Enabled = true;
                }
            };
            ok.Click += delegate { Joys.Slots[key] = cb.SelectedIndex + 1; Result = "js" + (cb.SelectedIndex + 1) + "_" + input; DialogResult = DialogResult.OK; };
            Shown += delegate { tm.Start(); }; FormClosed += delegate { tm.Dispose(); };
        }
    }

    class KeysForm : Form
    {
        readonly Settings cfg; readonly Action save; GameKeys keys; readonly DataGridView grid = new DataGridView(); readonly TextBox find = new TextBox(); readonly ComboBox group = new ComboBox(); readonly CheckBox mine = new CheckBox();
        readonly Label info = new Label(), same = new Label(); readonly Button btKey = new Button(), btJoy = new Button(), btOff = new Button(), btDef = new Button(), btSave = new Button(); 
        public KeysForm(Settings c, Action saveCfg)
        {
            cfg = c; save = saveCfg; Text = "Klávesy ve hře"; Font = new Font("Segoe UI", 9f); ClientSize = new Size(860, 640); MinimumSize = new Size(760, 420); StartPosition = FormStartPosition.CenterParent;
            var top = new System.Windows.Forms.Panel { Dock = DockStyle.Top, Size = new Size(860, 44) }; var bot = new System.Windows.Forms.Panel { Dock = DockStyle.Bottom, Size = new Size(860, 118) };
            var l1 = new Label { Text = "Hledat:" }; l1.SetBounds(12, 14, 50, 20); find.SetBounds(64, 11, 220, 24); group.DropDownStyle = ComboBoxStyle.DropDownList; group.SetBounds(296, 11, 220, 24); mine.Text = "Jen to, co mám změněné"; mine.SetBounds(530, 11, 190, 24);
            group.Items.Add("Všechny skupiny"); foreach (var a in GameKeys.All) if (!group.Items.Contains(GameKeys.Group(a.Map))) group.Items.Add(GameKeys.Group(a.Map)); group.SelectedIndex = 0; group.MaxDropDownItems = 20;
            top.Controls.AddRange(new Control[] { l1, find, group, mine });
            btKey.Text = "Změnit klávesu"; btKey.SetBounds(12, 8, 120, 28); btJoy.Text = "Změnit tlačítko joysticku"; btJoy.SetBounds(140, 8, 170, 28); btOff.Text = "Zrušit přiřazení"; btOff.SetBounds(318, 8, 120, 28); btDef.Text = "Vrátit výchozí"; btDef.SetBounds(446, 8, 110, 28); btSave.Text = "Uložit profil pro hru"; btSave.SetBounds(690, 8, 158, 28); btSave.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            same.SetBounds(12, 42, 836, 20); same.ForeColor = Theme.Warn; same.AutoEllipsis = true; info.SetBounds(12, 64, 700, 48); info.Anchor = same.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            var btCopy = new Button { Text = "Kopírovat příkaz" }; btCopy.SetBounds(720, 72, 128, 28); btCopy.Anchor = AnchorStyles.Top | AnchorStyles.Right; btCopy.Click += delegate { try { Clipboard.SetText("pp_RebindKeys " + GameKeys.LayoutFile.Replace(".xml", "")); } catch (ExternalException) { } };
            bot.Controls.AddRange(new Control[] { btKey, btJoy, btOff, btDef, btSave, same, info, btCopy });
            grid.Dock = DockStyle.Fill; grid.ReadOnly = true; grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.AllowUserToResizeRows = false; grid.RowHeadersVisible = false; grid.MultiSelect = false; grid.SelectionMode = DataGridViewSelectionMode.CellSelect; grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            foreach (var h in new[] { "Skupina", "Akce", "Klávesnice a myš", "Joystick" }) grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = h, SortMode = DataGridViewColumnSortMode.NotSortable, FillWeight = h == "Akce" ? 160 : 100 });
            Controls.Add(grid); Controls.Add(bot); Controls.Add(top); Theme.Apply(this); Theme.Paint(btSave, true); same.ForeColor = Theme.Warn;
            find.TextChanged += delegate { Fill(); }; group.SelectedIndexChanged += delegate { Fill(); }; mine.CheckedChanged += delegate { Fill(); };
            grid.CurrentCellChanged += delegate { Pick(); }; grid.CellDoubleClick += delegate(object o, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) if (e.ColumnIndex == 3) Joy(); else Key(); };
            btKey.Click += delegate { Key(); }; btJoy.Click += delegate { Joy(); };
            btOff.Click += delegate { var a = Cur; if (a != null) { keys.Set(a, JoyCol, ""); After(); } }; btDef.Click += delegate { var a = Cur; if (a != null) { keys.Restore(a, JoyCol); After(); } };
            btSave.Click += delegate { Store(); };
            FormClosing += delegate(object o, FormClosingEventArgs e) { if (keys != null && keys.Dirty && MessageBox.Show(this, "Změny nejsou uložené. Zavřít bez uložení?", "Klávesy ve hře", MessageBoxButtons.YesNo) != DialogResult.Yes) e.Cancel = true; };
            Shown += delegate { Begin(); };
        }
        void Begin()
        {
            string dir = GameKeys.Find(cfg.GameDir);
            while (dir == null)
            {
                using (var d = new FolderBrowserDialog { Description = "Nenašel jsem Star Citizen. Vyber složku StarCitizen\\LIVE.", ShowNewFolderButton = false })
                { if (d.ShowDialog(this) != DialogResult.OK) { Close(); return; } dir = GameKeys.Client(d.SelectedPath); }
                if (dir == null) MessageBox.Show(this, "V téhle složce nastavení hry není. Vyber složku LIVE a hru aspoň jednou spusť.");
            }
            try { keys = GameKeys.Open(dir); } catch (Exception ex) { MessageBox.Show(this, "Nastavení hry nejde přečíst: " + ex.Message); Close(); return; }
            cfg.GameDir = dir; save(); btJoy.Enabled = Joys.Now.Count > 0; Fill(); Hint();
        }
        void Hint()
        {
            info.Text = keys.Dirty ? "Máš neuložené změny." : keys.Pending ? "Profil je uložený. Ve hře ho načti: Options → Keybindings → Control Profiles → MEKTOS.\nNebo v konzoli příkazem vpravo. Zpátky tě vrátí profil MEKTOS_zaloha."
                : "Dvojklik na klávesu nebo joystick ho změní. Šedé je výchozí nastavení hry (podle verze 4.10).\nHra se nezmění, dokud v ní profil sám nenačteš.";
        }
        GameKeys.Act Cur { get { return grid.CurrentCell == null || keys == null ? null : grid.Rows[grid.CurrentCell.RowIndex].Tag as GameKeys.Act; } }
        bool JoyCol { get { return grid.CurrentCell != null && grid.CurrentCell.ColumnIndex == 3; } }
        void Fill()
        {
            if (keys == null) return; string q = find.Text.Trim().ToLowerInvariant(), g = group.SelectedIndex <= 0 ? null : (string)group.SelectedItem; var rows = new List<DataGridViewRow>();
            foreach (var a in GameKeys.All)
            {
                string gn = GameKeys.Group(a.Map); if (g != null && gn != g) continue;
                string ok = keys.Own(a, false), oj = keys.Own(a, true), k = GameKeys.Show(keys.Current(a, false), false), j = GameKeys.Show(keys.Current(a, true), true);
                if (mine.Checked && string.IsNullOrEmpty(ok) && string.IsNullOrEmpty(oj)) continue;
                if (q != "" && (gn + " " + a.Label + " " + a.Name + " " + k + " " + j).ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0) continue;
                var r = new DataGridViewRow { Tag = a }; r.CreateCells(grid, gn, a.Label, k, j); if (ok == null) r.Cells[2].Style.ForeColor = Theme.Dim; if (oj == null) r.Cells[3].Style.ForeColor = Theme.Dim; r.Cells[0].Style.ForeColor = Theme.Dim; rows.Add(r);
            }
            grid.Rows.Clear(); grid.Rows.AddRange(rows.ToArray()); Pick();
        }
        void Pick()
        {
            var a = Cur; btKey.Enabled = btOff.Enabled = btDef.Enabled = a != null; btJoy.Enabled = a != null && Joys.Now.Count > 0; same.Text = ""; if (a == null) return;
            var l = keys.Same(a, JoyCol); var n = new List<string>(); foreach (var x in l) n.Add(x.Label); if (l.Count > 0) same.Text = "Stejně je nastavené i: " + string.Join(", ", n.ToArray());
        }
        void After()
        {
            var a = Cur; var r = grid.CurrentRow; if (a == null) return;
            r.Cells[2].Value = GameKeys.Show(keys.Current(a, false), false); r.Cells[3].Value = GameKeys.Show(keys.Current(a, true), true);
            r.Cells[2].Style.ForeColor = keys.Own(a, false) == null ? Theme.Dim : Theme.Text; r.Cells[3].Style.ForeColor = keys.Own(a, true) == null ? Theme.Dim : Theme.Text; Pick(); Hint();
        }
        void Key()
        {
            var a = Cur; if (a == null) return;
            using (var d = new KeyDialog(a.Label)) if (d.ShowDialog(this) == DialogResult.OK) { grid.CurrentCell = grid.CurrentRow.Cells[2]; keys.Set(a, false, GameKeys.ToGame(d.Result)); After(); }
        }
        void Joy()
        {
            var a = Cur; if (a == null || Joys.Now.Count == 0) return;
            if (GameKeys.Show(keys.Current(a, true), true).Contains("osa ")) { MessageBox.Show(this, "Tohle je osa páky. Osy nastav přímo ve hře, tady jdou měnit jen tlačítka."); return; }
            bool learn = !Joys.Known(Joys.Now);
            while (true)
            {
                if (learn && Joys.Now.Count > 1) Learn();
                using (var d = new JoyDialog(a.Label))
                {
                    var r = d.ShowDialog(this); if (r == DialogResult.Retry) { learn = true; continue; }
                    if (r == DialogResult.OK) { grid.CurrentCell = grid.CurrentRow.Cells[3]; keys.Set(a, true, d.Result); After(); }
                    return;
                }
            }
        }
        void Learn()
        {
            string what; int js; GameKeys live = keys;
            try { live = GameKeys.OpenLive(keys.Dir); } catch (IOException) { } catch (XmlException) { } catch (UnauthorizedAccessException) { }
            if (!JoyLearn.Way(live, out what, out js)) return;
            using (var d = new JoyLearn(what, js, Joys.Now)) d.ShowDialog(this);
        }
        void Store()
        {
            if (keys == null) return;
            try { keys.Save(); Hint(); }
            catch (UnauthorizedAccessException) { MessageBox.Show(this, "Windows nedovolil zápis do složky hry. Spusť MEKTOS jako správce a zkus to znovu."); }
            catch (IOException ex) { MessageBox.Show(this, "Uložení se nepovedlo: " + ex.Message); }
        }
    }

    // ---------- Znacka vlevo nahore ----------
    class Brand : Control
    {
        readonly Image pic;
        public Brand() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); var b = Program.Data("znacka.png"); if (b != null) pic = Image.FromStream(new MemoryStream(b)); AccessibleName = Program.Title; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Back); if (pic == null) { TextRenderer.DrawText(g, Program.Title, Font, ClientRectangle, Theme.Text, TextFormatFlags.VerticalCenter); return; }
            float k = Math.Min((float)Width / pic.Width, (float)Height / pic.Height); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality; g.DrawImage(pic, 0, (Height - pic.Height * k) / 2, pic.Width * k, pic.Height * k);
        }
        protected override void Dispose(bool all) { if (all && pic != null) pic.Dispose(); base.Dispose(all); }
    }

    // ---------- Sbalitelna cast hlavniho okna ----------
    class Section : System.Windows.Forms.Panel
    {
        public readonly System.Windows.Forms.Panel Body = new System.Windows.Forms.Panel(); readonly Button head = new Button(); readonly string title; readonly int full; bool open = true; public event Action Toggled; public const int Head = 26;
        public Section(string t, int bodyHeight)
        {
            title = t; full = bodyHeight; Dock = DockStyle.Top; Height = Head + full; head.Dock = DockStyle.Top; head.Height = Head; head.TextAlign = ContentAlignment.MiddleLeft; head.Tag = "head"; head.Paint += delegate(object o, PaintEventArgs e) { using (var l = new Pen(Theme.Border)) e.Graphics.DrawLine(l, 0, Head - 1, head.Width, Head - 1); Theme.Corners(e.Graphics, new Rectangle(0, 0, 0, 0)); }; head.Click += delegate { Open = !Open; var h = Toggled; if (h != null) h(); };
            Body.Dock = DockStyle.Fill; Controls.Add(Body); Controls.Add(head); Open = true;
        }
        public bool Open { get { return open; } set { open = value; Body.Visible = value; Height = Head + (value ? full : 0); head.Text = (value ? "▾  " : "▸  ") + title.ToUpper(); } }
        public void Style() { head.FlatStyle = FlatStyle.Flat; head.FlatAppearance.BorderSize = 0; head.BackColor = Theme.Card; head.FlatAppearance.MouseOverBackColor = Theme.Field; head.ForeColor = Theme.Dim; head.Font = new Font("Segoe UI", 9f, FontStyle.Bold); }
    }

    // Akce hry: skupina|akce|nazev v nabidce|vychozi klavesa|vychozi joystick (Star Citizen 4.10, podle github.com/hamlet2k/sc-mapper, MIT)
    static class Catalog
    {
        public const string Text = @"seat_general|v_emergency_exit|Emergency Exit Seat|u+lshift|
seat_general|v_eject|Eject|ralt+y|
seat_general|v_view_look_behind|Look behind|comma|
seat_general|v_toggle_mining_mode|Toggle Mining Operator Mode||
seat_general|v_toggle_salvage_mode|Toggle Salvage Operator Mode||
seat_general|v_cycle_industrial_mode|Cycle Industrial Operator Modes|m|
seat_general|v_toggle_refuel_mode|Toggle Refuel Operator Mode|m|
seat_general|v_toggle_scan_mode|Toggle Scanning Operator Mode|v|
seat_general|v_toggle_quantum_mode|Toggle Quantum Operator Mode||
seat_general|v_toggle_missile_mode|Toggle Missile Operator Mode||
seat_general|v_toggle_guns_mode|Toggle Guns Operator Mode||
seat_general|v_toggle_flight_mode|Toggle Flight Operator Mode||
seat_general|v_set_mining_mode|Set Mining Operator Mode||
seat_general|v_set_salvage_mode|Set Salvage Operator Mode||
seat_general|v_set_refuel_mode|Set Refuel Operator Mode||
seat_general|v_set_scan_mode|Set Scanning Operator Mode||
seat_general|v_set_quantum_mode|Set Quantum Operator Mode||
seat_general|v_set_missile_mode|Set Missile Operator Mode||
seat_general|v_set_guns_mode|Set Guns Operator Mode||
seat_general|v_set_flight_mode|Set Flight Operator Mode||
seat_general|v_enter_remote_turret_1|Enter Remote Turret 1||
seat_general|v_enter_remote_turret_2|Enter Remote Turret 2||
seat_general|v_enter_remote_turret_3|Enter Remote Turret 3||
seat_general|v_operator_mode_cycle_forward|Next Operator Mode|mouse3|
seat_general|v_operator_mode_cycle_back|Previous Operator Mode||
seat_general|v_light_amplification_toggle|Light Amplification Toggle|ralt+l|
seat_general|v_light_amplification_on|Light Amplification On||
seat_general|v_light_amplification_off|Light Amplification Off||
seat_general|v_toggle_all_doors|Open/Close Doors (Toggle)||
seat_general|v_open_all_doors|Open All Doors||
seat_general|v_close_all_doors|Close All Doors||
seat_general|v_toggle_all_doorlocks|Lock/Unlock Doors (Toggle)||
seat_general|v_lock_all_doors|Lock All Doors||
seat_general|v_unlock_all_doors|Unlock All Doors||
seat_general|v_toggle_all_portlocks|Port Lock Toggle All|ralt+k|
seat_general|v_lock_all_ports|Port Lock All||
seat_general|v_unlock_all_ports|Port Unlock All||
spaceship_general|v_self_destruct|Self Destruct|backspace|
spaceship_general|v_cooler_throttle_up|Increase Cooler Rate||
spaceship_general|v_cooler_throttle_down|Decrease Cooler Rate||
spaceship_general|v_flightready|Flight / Systems Ready|ralt+r|
spaceship_general|pc_conversation_option1||1|
spaceship_general|pc_conversation_option2||2|
spaceship_general|pc_conversation_option3||3|
spaceship_general|pc_conversation_option4||4|
spaceship_general|pc_conversation_option5||5|
vehicle_mfd|v_mfd_interact_cycle_forwards_short|MFD - Cycle Page - Forwards (Short Press)|lalt+e|
vehicle_mfd|v_mfd_interact_cycle_forwards_long|MFD - Cycle Page - Forwards (Long Press)||
vehicle_mfd|v_mfd_interact_cycle_backwards_short|MFD - Cycle Page - Backwards (Short Press)|lalt+q|
vehicle_mfd|v_mfd_interact_cycle_backwards_long|MFD - Cycle Page - Backwards (Long Press)||
vehicle_mfd|v_mfd_movement_up_short|MFD - Movement - Up (Short Press)||
vehicle_mfd|v_mfd_movement_up_long|MFD - Movement - Up (Long Press)||
vehicle_mfd|v_mfd_movement_down_short|MFD - Movement - Down (Short Press)||
vehicle_mfd|v_mfd_movement_down_long|MFD - Movement - Down (Long Press)||
vehicle_mfd|v_mfd_movement_left_short|MFD - Movement - Left (Short Press)||
vehicle_mfd|v_mfd_movement_left_long|MFD - Movement - Left (Long Press)||
vehicle_mfd|v_mfd_movement_right_short|MFD - Movement - Right (Short Press)||
vehicle_mfd|v_mfd_movement_right_long|MFD - Movement - Right (Long Press)||
vehicle_mfd|v_mfd_soft_select_mfd_primary_short|MFD - Select - Primary (Short Press)||
vehicle_mfd|v_mfd_soft_select_mfd_primary_long|MFD - Select - Primary (Long Press)||
vehicle_mfd|v_mfd_soft_select_cast_left_short|MFD - Select - Left Cast (Short Press)||
vehicle_mfd|v_mfd_soft_select_cast_left_long|MFD - Select - Left Cast (Long Press)||
vehicle_mfd|v_mfd_soft_select_cast_right_short|MFD - Select - Right Cast (Short Press)||
vehicle_mfd|v_mfd_soft_select_cast_right_long|MFD - Select - Right Cast (Long Press)||
vehicle_mfd|v_mfd_soft_select_mfd_1_short|MFD - Select - MFD 1 (Short Press)||
vehicle_mfd|v_mfd_soft_select_mfd_1_long|MFD - Select - MFD 1 (Long Press)||
vehicle_mfd|v_mfd_soft_select_mfd_2_short|MFD - Select - MFD 2 (Short Press)||
vehicle_mfd|v_mfd_soft_select_mfd_2_long|MFD - Select - MFD 2 (Long Press)||
vehicle_mfd|v_mfd_soft_select_mfd_3_short|MFD - Select - MFD 3 (Short Press)||
vehicle_mfd|v_mfd_soft_select_mfd_3_long|MFD - Select - MFD 3 (Long Press)||
vehicle_mfd|v_mfd_soft_select_mfd_4_short|MFD - Select - MFD 4 (Short Press)||
vehicle_mfd|v_mfd_soft_select_mfd_4_long|MFD - Select - MFD 4 (Long Press)||
vehicle_mfd|v_mfd_soft_select_mfd_5_short|MFD - Select - MFD 5 (Short Press)||
vehicle_mfd|v_mfd_soft_select_mfd_5_long|MFD - Select - MFD 5 (Long Press)||
vehicle_mfd|v_mfd_soft_select_mfd_6_short|MFD - Select - MFD 6 (Short Press)||
vehicle_mfd|v_mfd_soft_select_mfd_6_long|MFD - Select - MFD 6 (Long Press)||
vehicle_mfd|v_mfd_soft_select_mfd_7_short|MFD - Select - MFD 7 (Short Press)||
vehicle_mfd|v_mfd_soft_select_mfd_7_long|MFD - Select - MFD 7 (Long Press)||
vehicle_mfd|v_mfd_soft_select_mfd_8_short|MFD - Select - MFD 8 (Short Press)||
vehicle_mfd|v_mfd_soft_select_mfd_8_long|MFD - Select - MFD 8 (Long Press)||
vehicle_mfd|v_mfd_soft_select_mfd_9_short|MFD - Select - MFD 9 (Short Press)||
vehicle_mfd|v_mfd_soft_select_mfd_9_long|MFD - Select - MFD 9 (Long Press)||
vehicle_mfd|v_mfd_soft_select_mfd_10_short|MFD - Select - MFD 10 (Short Press)||
vehicle_mfd|v_mfd_soft_select_mfd_10_long|MFD - Select - MDF 10 (Long Press)||
vehicle_mfd|v_mfd_quick_action_repair_all|MFD - Quick Action - Self Repair All||
vehicle_mfd|v_mfd_select_view_self_status_short|MFD - Set Page - Self Status (Short Press)||
vehicle_mfd|v_mfd_select_view_self_status_long|MFD - Set Page - Self Status (Long Press)||
vehicle_mfd|v_mfd_select_view_target_status_short|MFD - Set Page - Target Status (Short Press)||
vehicle_mfd|v_mfd_select_view_target_status_long|MFD - Set Page - Target Status (Long Press)||
vehicle_mfd|v_mfd_select_view_scanning_short|MFD - Set Page - Scanning (Short Press)||
vehicle_mfd|v_mfd_select_view_scanning_long|MFD - Set Page - Scanning (Long Press)||
vehicle_mfd|v_mfd_select_view_configuration_short|MFD - Set Page - Vehicle Configuration (Short Press)||
vehicle_mfd|v_mfd_select_view_configuration_long|MFD - Set Page - Vehicle Configuration (Long Press)||
vehicle_mfd|v_mfd_select_view_comms_short|MFD - Set Page - Communications (Short Press)||
vehicle_mfd|v_mfd_select_view_comms_long|MFD - Set Page - Communications (Long Press)||
vehicle_mfd|v_mfd_select_view_ifcs_short|MFD - Set Page - IFCS (Short Press)||
vehicle_mfd|v_mfd_select_view_ifcs_long|MFD - Set Page - IFCS (Long Press)||
vehicle_mfd|v_mfd_select_view_diagnostics_short|MFD - Set Page - Diagnostics (Short Press)||
vehicle_mfd|v_mfd_select_view_diagnostics_long|MFD - Set Page - Diagnostics (Long Press)||
vehicle_mfd|v_mfd_select_view_resource_network_short|MFD - Set Page - Resource Network (Short Press)||
vehicle_mfd|v_mfd_select_view_resource_network_long|MFD - Set Page - Resource Network (Long Press)||
spaceship_view|v_view_yaw_left|Look left||
spaceship_view|v_view_yaw_right|Look right||
spaceship_view|v_view_yaw|Look left / right||x
spaceship_view|v_view_yaw_mouse|Look left / right|maxis_x|
spaceship_view|v_view_pitch_up|Look up||
spaceship_view|v_view_pitch_down|Look down||
spaceship_view|v_view_pitch|Look up / down||y
spaceship_view|v_view_pitch_mouse|Look up / down|maxis_y|
spaceship_view|v_view_cycle_fwd|Cycle camera view|f4|
spaceship_view|v_view_cycle_internal_fwd|||
spaceship_view|v_view_option|||
spaceship_view|v_view_mode|Cycle camera orbit mode||
spaceship_view|v_view_zoom_in|Zoom in (3rd person view)|mwheel_up|
spaceship_view|v_view_zoom_out|Zoom out (3rd person view)|mwheel_down|
spaceship_view|v_view_interact||f|
spaceship_view|v_view_freelook_mode|Freelook (Hold)|z|
spaceship_view|v_view_dynamic_zoom_rel|Dynamic Zoom In and Out (rel.)||
spaceship_view|v_view_dynamic_zoom_rel_in|Dynamic Zoom In (rel.)||
spaceship_view|v_view_dynamic_zoom_rel_out|Dynamic Zoom Out (rel.)||
spaceship_view|v_view_dynamic_zoom_abs|Dynamic Zoom In and Out (abs.)||
spaceship_view|v_view_dynamic_zoom_abs_toggle|Dynamic Zoom Toggle (abs.)||
spaceship_view|v_ads_hold|Precision Targeting - Hold||
spaceship_view|v_ads_toggle|Precision Targeting - Toggle On / Off|mouse2|
spaceship_view|v_ads_stable_max_zoom_hold|Precision Targeting - Maximum Zoom (hold)|mouse2|
spaceship_view|v_ads_cycle_tracking|Precision Targeting - Toggle Camera Tracking|ralt+mouse2|
spaceship_movement|v_pitch_up|Pitch up|down|
spaceship_movement|v_pitch_down|Pitch down|up|
spaceship_movement|v_pitch|Pitch||y
spaceship_movement|v_pitch_mouse|Pitch|maxis_y|
spaceship_movement|v_yaw_left|Yaw left|left|
spaceship_movement|v_yaw_right|Yaw right|right|
spaceship_movement|v_yaw|Yaw||x
spaceship_movement|v_yaw_mouse|Yaw|maxis_x|
spaceship_movement|v_roll_left|Roll left|q|
spaceship_movement|v_roll_right|Roll right|e|
spaceship_movement|v_roll|Roll||rotz
spaceship_movement|v_roll_mouse|Roll||
spaceship_movement|v_toggle_relative_mouse_mode|Cycle mouse mode (VJoy / Relative)||
spaceship_movement|v_toggle_yaw_roll_swap|Swap Yaw / Roll (Toggle)||
spaceship_movement|v_strafe_up|Strafe up (abs.)|space|button9
spaceship_movement|v_strafe_down|Strafe down (abs.)|lctrl|button10
spaceship_movement|v_strafe_vertical|Strafe up / down (abs.)||
spaceship_movement|v_strafe_left|Strafe left (abs.)|a|hat1_left
spaceship_movement|v_strafe_right|Strafe right (abs.)|d|hat1_right
spaceship_movement|v_strafe_lateral|Strafe left / right (abs.)||
spaceship_movement|v_strafe_forward|Throttle - Increase|w|
spaceship_movement|v_strafe_back|Throttle - Decrease|s|
spaceship_movement|v_strafe_longitudinal|Throttle - Forward / Back||
spaceship_movement|v_strafe_longitudinal_invert|Throttle - Forward / Back Invert||
spaceship_movement|v_ifcs_throttle_swap_mode|Throttle - Cruise Mode - Toggle|lalt+c|
spaceship_movement|v_ifcs_throttle_set_sticky|Throttle - Cruise Mode - Enable||
spaceship_movement|v_ifcs_throttle_set_normal|Throttle - Cruise Mode - Disable||
spaceship_movement|v_strafe_trim_set_long|Throttle - Trim - Set (Long Press)||
spaceship_movement|v_strafe_trim_set_short|Throttle - Trim - Set (Short Press)||
spaceship_movement|v_strafe_trim_set_100_long|Throttle - Trim - Set To 100% (Long Press)||
spaceship_movement|v_strafe_trim_set_100_short|Throttle - Trim - Set To 100% (Short Press)||
spaceship_movement|v_strafe_trim_set_50_long|Throttle - Trim - Set To 50% (Long Press)||
spaceship_movement|v_strafe_trim_set_50_short|Throttle - Trim - Set To 50% (Short Press)||
spaceship_movement|v_strafe_trim_reset_long|Throttle - Trim - Release (Long Press)|x|
spaceship_movement|v_strafe_trim_reset_short|Throttle - Trim - Release (Short Press)|x|
spaceship_movement|v_ifcs_vector_decoupling_toggle|Enable / Disable decoupled mode|c|
spaceship_movement|v_ifcs_vector_decoupling_on|Enable decoupled mode||
spaceship_movement|v_ifcs_vector_decoupling_off|Disable decoupled mode||
spaceship_movement|v_afterburner|Boost|lshift|button8
spaceship_movement|v_ifcs_speed_limiter_up|Speed Limiter - Increase (hold)||
spaceship_movement|v_ifcs_speed_limiter_down|Speed Limiter - Decrease (hold)||
spaceship_movement|v_ifcs_speed_limiter_increment|Speed Limiter - Step Up (tap)|lalt+mwheel_up|
spaceship_movement|v_ifcs_speed_limiter_decrement|Speed Limiter - Step Down (tap)|lalt+mwheel_down|
spaceship_movement|v_ifcs_speed_limiter_rel|Speed Limiter (rel)||
spaceship_movement|v_ifcs_speed_limiter_abs|Speed Limiter (abs)||
spaceship_movement|v_ifcs_speed_limiter_toggle|Speed Limiter - Enable / Disable||
spaceship_movement|v_ifcs_speed_limiter_on|Speed Limiter - Enable||
spaceship_movement|v_ifcs_speed_limiter_off|Speed Limiter - Disable||
spaceship_movement|v_accel_range_up|Acceleration Limiter - Increase (hold)||
spaceship_movement|v_accel_range_down|Acceleration Limiter - Decrease (hold)||
spaceship_movement|v_accel_range_increment|Acceleration Limiter - Step Up (tap)|ralt+mwheel_up|
spaceship_movement|v_accel_range_decrement|Acceleration Limiter - Step Down (tap)|ralt+mwheel_down|
spaceship_movement|v_accel_range_rel|Acceleration Limiter (rel)||
spaceship_movement|v_accel_range_abs|Acceleration Limiter (abs)||
spaceship_movement|v_space_brake|Spacebrake|x|
spaceship_movement|v_lock_rotation|Lock Pitch / Yaw Movement (Toggle / Hold)|rshift|
spaceship_movement|v_ifcs_gsafe_on|G-Force safety on||
spaceship_movement|v_ifcs_gsafe_off|G-Force safety off||
spaceship_movement|v_ifcs_toggle_gforce_safety|G-Force Safety On/Off (Toggle / Hold)||
spaceship_movement|v_ifcs_toggle_esp|E.S.P. - Toggle On / Off (Press)||
spaceship_movement|v_ifcs_esp_hold|E.S.P. - Enable Temporarily (Hold)||
spaceship_movement|v_toggle_landing_system|Landing System (Toggle)|n|button12
spaceship_movement|v_deploy_landing_system|Landing System (Deploy)||
spaceship_movement|v_retract_landing_system|Landing System (Retract)||
spaceship_movement|v_vtol_toggle|Toggle VTOL|k|
spaceship_movement|v_vtol_on|Enable VTOL||
spaceship_movement|v_vtol_off|Disable VTOL||
spaceship_movement|v_transform_deploy|Expand Configuration||
spaceship_movement|v_transform_retract|Retract Configuration||
spaceship_movement|v_transform_cycle|Cycle Configuration|lalt+k|
spaceship_movement|v_autoland|Autoland|n|button12
spaceship_movement|v_atc_request|Request Landing|lalt+n|
spaceship_movement|v_atc_loading_area_request|Request Cargo Loading|ralt+n|
spaceship_movement|v_master_mode_cycle|Cycle Master Mode (Short Press)||
spaceship_movement|v_master_mode_cycle_long|Cycle Master Mode (Long Press)|b|
spaceship_movement|v_master_mode_set_nav|Set Master Mode to Nav||
spaceship_movement|v_master_mode_set_scm|Set Master Mode to SCM||
spaceship_movement|v_toggle_jump_request|Jump Drive - Request Jump|mouse1|
spaceship_movement|v_ifcs_gravity_compensation_toggle|IFCS - Gravity Compensation - Toggle||
spaceship_movement|v_ifcs_gravity_compensation_on|IFCS - Gravity Compensation - Enable||
spaceship_movement|v_ifcs_gravity_compensation_off|IFCS - Gravity Compensation - Disable||
spaceship_movement|v_ifcs_wind_compensation_toggle|IFCS - Wind Compensation - Toggle||
spaceship_movement|v_ifcs_wind_compensation_on|IFCS - Wind Compensation - Enable||
spaceship_movement|v_ifcs_wind_compensation_off|IFCS - Wind Compensation - Disable||
spaceship_movement|v_auto_precision_mode_toggle|Automatic Precision Mode - Toggle||
spaceship_movement|v_auto_precision_mode_on|Automatic Precision Mode - Enable||
spaceship_movement|v_auto_precision_mode_off|Automatic Precision Mode - Disable||
spaceship_movement|v_ifcs_proximity_assist_toggle|IFCS - Proximity Assist - Toggle||
spaceship_movement|v_ifcs_proximity_assist_on|IFCS - Proximity Assist - Enable||
spaceship_movement|v_ifcs_proximity_assist_off|IFCS - Proximity Assist - Disable||
spaceship_movement|v_ifcs_stability_toggle|IFCS - Stability - Toggle||
spaceship_movement|v_ifcs_stability_on|IFCS - Stability - Enable||
spaceship_movement|v_ifcs_stability_off|IFCS - Stability - Disable||
spaceship_movement|v_ifcs_command_toggle|IFCS Command Behaviour Toggle||
spaceship_movement|v_ifcs_command_on|IFCS Command Behaviour On||
spaceship_movement|v_ifcs_command_off|IFCS Command Behaviour Off||
spaceship_movement|v_ifcs_core_toggle|IFCS - Core - Toggle On / Off||
spaceship_movement|v_ifcs_core_on|IFCS - Core - Enable||
spaceship_movement|v_ifcs_core_off|IFCS - Core - Disable||
spaceship_movement|v_ifcs_reset_gmeter_max|Reset Flight Accelerometer|ralt+c|
spaceship_movement|v_flight_advanced_hud_toggle|Advanced HUD - Toggle||
spaceship_movement|v_flight_advanced_hud_on|Advanced HUD - Enable||
spaceship_movement|v_flight_advanced_hud_off|Advanced HUD - Disable||
spaceship_quantum|v_toggle_qdrive_engagement|Engage Quantum Drive (Hold)|mouse1|button1
spaceship_docking|v_toggle_docking_request|Docking (Initiate)|ralt+n|
spaceship_docking|v_dock_toggle_view|Toggle Docking Camera|0|
spaceship_targeting|v_auto_targeting_toggle_long|Auto Targeting - Toggle On/Off (Long Press)|t|
spaceship_targeting|v_auto_targeting_toggle_short|Auto Targeting - Toggle On/Off (Short Press)||
spaceship_targeting|v_auto_targeting_enable_short|Auto Targeting - Toggle On (Short Press)||
spaceship_targeting|v_auto_targeting_enable_long|Auto Targeting - Toggle On (Long Press)||
spaceship_targeting|v_auto_targeting_disable_short|Auto Targeting - Toggle Off (Short Press)||
spaceship_targeting|v_auto_targeting_disable_long|Auto Targeting - Toggle Off (Long Press)||
spaceship_targeting|v_target_toggle_lock_index_1|Pin Index 1 - Lock / Unlock Pinned Target|1|
spaceship_targeting|v_target_toggle_lock_index_2|Pin Index 2 - Lock / Unlock Pinned Target|2|
spaceship_targeting|v_target_toggle_lock_index_3|Pin Index 3 - Lock / Unlock Pinned Target|3|
spaceship_targeting|v_target_toggle_pin_index_1|Pin Index 1 - Pin / Unpin Selected Target|lalt+1|
spaceship_targeting|v_target_toggle_pin_index_2|Pin Index 2 - Pin / Unpin Selected Target|lalt+2|
spaceship_targeting|v_target_toggle_pin_index_3|Pin Index 3 - Pin / Unpin Selected Target|lalt+3|
spaceship_targeting|v_target_toggle_pin_index_1_hold|Pin Index 1 - Pin / Unpin Selected Target (Hold)||
spaceship_targeting|v_target_toggle_pin_index_2_hold|Pin Index 2 - Pin / Unpin Selected Target (Hold)||
spaceship_targeting|v_target_toggle_pin_index_3_hold|Pin Index 3 - Pin / Unpin Selected Target (Hold)||
spaceship_targeting|v_target_pin_selected|Pin Selected Target||
spaceship_targeting|v_target_unpin_selected|Unpin Selected Target||
spaceship_targeting|v_target_pin_selected_hold|Pin Selected Target (Hold)||
spaceship_targeting|v_target_unpin_selected_hold|Unpin Selected Target (Hold)||
spaceship_targeting|v_target_remove_all_pins|Remove All Pinned Targets|0|
spaceship_targeting|v_target_lock_selected|Lock Selected Target||
spaceship_targeting|v_target_unlock|Unlock Current Target|lalt+t|
spaceship_targeting|v_look_ahead_enable|Enable / Disable Look Ahead|lalt+l|
spaceship_targeting|v_look_ahead_start_target_tracking|Enable / Disable Target Padlock (Toggle, Hold)||
spaceship_targeting|v_target_tracking_auto_zoom|Auto Zoom On Selected Target On / Off (Toggle, Hold)||
spaceship_targeting_advanced|v_target_under_reticle|Lock Target Under Reticle||
spaceship_targeting_advanced|v_target_cycle_in_view_back|Cycle Lock - In View - Back||
spaceship_targeting_advanced|v_target_cycle_in_view_fwd|Cycle Lock - In View - Forward|t|
spaceship_targeting_advanced|v_target_cycle_in_view_reset|Cycle Lock - In View - Under Reticle|t|
spaceship_targeting_advanced|v_target_cycle_pinned_back|Cycle Lock - Pinned - Back||
spaceship_targeting_advanced|v_target_cycle_pinned_fwd|Cycle Lock - Pinned - Forward||
spaceship_targeting_advanced|v_target_cycle_pinned_reset|Cycle Lock - Pinned - Reset to First||
spaceship_targeting_advanced|v_target_cycle_attacker_back|Cycle Lock - Attackers - Back||
spaceship_targeting_advanced|v_target_cycle_attacker_fwd|Cycle Lock - Attackers - Forward|4|
spaceship_targeting_advanced|v_target_cycle_attacker_reset|Cycle Lock - Attackers - Reset to Closest|4|
spaceship_targeting_advanced|v_target_cycle_hostile_back|Cycle Lock - Hostiles - Back||
spaceship_targeting_advanced|v_target_cycle_hostile_fwd|Cycle Lock - Hostiles - Forward|5|
spaceship_targeting_advanced|v_target_cycle_hostile_reset|Cycle Lock - Hostiles - Reset to Closest|5|
spaceship_targeting_advanced|v_target_cycle_friendly_back|Cycle Lock - Friendlies - Back||
spaceship_targeting_advanced|v_target_cycle_friendly_fwd|Cycle Lock - Friendlies - Forward|6|
spaceship_targeting_advanced|v_target_cycle_friendly_reset|Cycle Lock - Friendlies - Reset to Closest|6|
spaceship_targeting_advanced|v_target_cycle_all_back|Cycle Lock - All - Back||
spaceship_targeting_advanced|v_target_cycle_all_fwd|Cycle Lock - All - Forward|7|
spaceship_targeting_advanced|v_target_cycle_all_reset|Cycle Lock - All - Reset to Closest|7|
spaceship_targeting_advanced|v_target_cycle_subitem_back|Cycle Lock - Sub-Target - Back||
spaceship_targeting_advanced|v_target_cycle_subitem_fwd|Cycle Lock - Sub-Target - Forward|r|
spaceship_targeting_advanced|v_target_cycle_subitem_reset|Cycle Lock - Sub-Target - Reset to Main Target|lalt+r|
spaceship_target_hailing|v_target_hail|Hail Target|9|
spaceship_radar|v_invoke_ping|Activate Ping (Hold & Release)|tab|
spaceship_scanning|v_scanning_trigger_scan|Activate Scanning|mouse1|
spaceship_scanning|v_inc_scan_focus_level|Increase Scanning Angle|mwheel_up|button3
spaceship_scanning|v_dec_scan_focus_level|Decrease Scanning Angle|mwheel_down|button4
spaceship_mining|v_toggle_mining_laser_fire|Fire Mining Laser (Toggle)|mouse1|button1
spaceship_mining|v_toggle_mining_laser_type|Switch Mining Laser (Toggle)|lalt+mouse1|button2
spaceship_mining|v_increase_mining_throttle|Increase Mining Laser Power|maxis_z|button3
spaceship_mining|v_decrease_mining_throttle|Decrease Mining Laser Power||button4
spaceship_mining|v_mining_throttle|Increase / Decrease Mining Laser Power||
spaceship_mining|v_mining_use_consumable1|Activate Mining Module (Slot 1)|lalt+1|
spaceship_mining|v_mining_use_consumable2|Activate Mining Module (Slot 2)|lalt+2|
spaceship_mining|v_mining_use_consumable3|Activate Mining Module (Slot 3)|lalt+3|
spaceship_mining|v_mining_use_permanent_modifier|Toggle Laser Beam (High / low)|lalt+4|
spaceship_mining|v_jettison_volatile_cargo|Jettison Cargo|lalt+j|
spaceship_salvage|tractor_beam_vehicle_increase_distance|Tractor Beam Vehicle- Increase Distance|mwheel_up|
spaceship_salvage|tractor_beam_vehicle_decrease_distance|Tractor Beam Vehicle - Decrease Distance|mwheel_down|
spaceship_salvage|v_salvage_toggle_fire_focused|Toggle Fire Focused|mouse1|button1
spaceship_salvage|v_salvage_toggle_fire_left|Toggle Fire Left|ralt+a|
spaceship_salvage|v_salvage_toggle_fire_right|Toggle Fire Right|ralt+d|
spaceship_salvage|v_salvage_toggle_fire_fracture|Toggle Fire Fracture|ralt+w|
spaceship_salvage|v_salvage_toggle_fire_disintegrate|Toggle Fire Disintegrate|ralt+s|
spaceship_salvage|v_salvage_toggle_gimbal_mode|Salvage Mode Gimbal (Toggle)|g|
spaceship_salvage|v_salvage_reset_gimbal|Salvage Mode Gimbal Reset|lalt+g|
spaceship_salvage|v_salvage_increase_beam_spacing|Increase Beam Spacing||
spaceship_salvage|v_salvage_decrease_beam_spacing|Decrease Beam Spacing||
spaceship_salvage|v_salvage_beam_spacing_rel|Relative Beam Spacing|maxis_z|
spaceship_salvage|v_salvage_beam_spacing_abs|Absolute Beam Spacing||
spaceship_salvage|v_salvage_toggle_beam_spacing_axis|Salvage Beam Axis (Toggle)|lalt+mouse2|
spaceship_salvage|v_salvage_cycle_modifiers_focused|Cycle Focused Salvage Modifiers|mouse2|
spaceship_salvage|v_salvage_cycle_modifiers_left|Cycle Left Salvage Modifiers||
spaceship_salvage|v_salvage_cycle_modifiers_right|Cycle Right Salvage Modifiers||
spaceship_salvage|v_salvage_cycle_modifiers_structural|Cycle Structural Salvage Modes||
spaceship_salvage|v_salvage_focus_all_heads|Focus all salvage heads|lalt+s|
spaceship_salvage|v_salvage_focus_left|Focus left salvage head|lalt+a|
spaceship_salvage|v_salvage_focus_right|Focus right salvage head|lalt+d|
spaceship_salvage|v_salvage_focus_fracture|Focus Fracture tool|lalt+w|
spaceship_salvage|v_salvage_focus_disintegrate|Focus Disintegration tool||
spaceship_salvage|v_salvage_nudge_up__left|Nudge left salvage tool up||
spaceship_salvage|v_salvage_nudge_down__left|Nudge left salvage tool down||
spaceship_salvage|v_salvage_nudge_left__left|Nudge left salvage tool left||
spaceship_salvage|v_salvage_nudge_right__left|Nudge left salvage tool right||
spaceship_salvage|v_salvage_nudge_up__right|Nudge right salvage tool up||
spaceship_salvage|v_salvage_nudge_down__right|Nudge right salvage tool down||
spaceship_salvage|v_salvage_nudge_left__right|Nudge right salvage tool left||
spaceship_salvage|v_salvage_nudge_right__right|Nudge right salvage tool right||
turret_movement|turret_pitch_up|Pitch up||
turret_movement|turret_pitch_down|Pitch down||
turret_movement|turret_pitch|Pitch||y
turret_movement|turret_pitch_mouse|Pitch|maxis_y|
turret_movement|turret_yaw_left|Yaw left||
turret_movement|turret_yaw_right|Yaw right||
turret_movement|turret_yaw|Yaw||x
turret_movement|turret_yaw_mouse|Yaw|maxis_x|
turret_movement|turret_toggle_mouse_mode|Toggle Turret Mouse Movement (VJoy, FPS style)|q|
turret_movement|turret_mouse_mode_cycle|Turret Mouse Mode - Cycle Modes|q|
turret_movement|turret_mouse_mode_set_vjoy|Turret Mouse Mode - VJoy Dragging||
turret_movement|turret_mouse_mode_set_1to1|Turret Mouse Mode - Relative Dragging||
turret_movement|turret_mouse_mode_set_pointer|Turret Mouse Mode - Pointer||
turret_movement|turret_remote_exit|Exit Remote Turret|y|
turret_movement|turret_gyromode|Turret Gyro Stabilization (Toggle)|e|
turret_advanced|turret_esp_toggle|Turret E.S.P. Toggle On / Off||
turret_advanced|turret_esp_hold|Turret E.S.P. - Enable Temporarily (Hold)||
turret_advanced|turret_recenter|Recenter Turret (Hold)|c|
turret_advanced|turret_limiter_toggle|Turret - Speed Limiter - On/Off (Hold/Toggle)||
turret_advanced|turret_limiter_rel|Turret - Speed Limiter (rel)|lalt+maxis_z|
turret_advanced|turret_limiter_rel_increase|Turret - Speed Limiter - Increase (rel)||
turret_advanced|turret_limiter_rel_decrease|Turret - Speed Limiter - Decrease (rel)||
turret_advanced|turret_limiter_abs|Turret - Speed Limiter (abs)||
turret_advanced|turret_change_position|Change Turret Position|s|
turret_advanced|turret_remote_cycle_next|Next Remote Turret|d|
turret_advanced|turret_remote_cycle_prev|Previous Remote Turret|a|
spaceship_weapons|v_weapon_gimbals_state_toggle|Gimbal State - Toggle Locked / Unlocked|g|
spaceship_weapons|v_weapon_gimbals_state_set_locked|Gimbal State - Set Locked||
spaceship_weapons|v_weapon_gimbals_state_set_unlocked|Gimbal State - Set Unlocked||
spaceship_weapons|v_weapon_gimbals_unlocked_cycle_source|Gimbal State - Unlocked - Cycle Source (VJoy / View)||
spaceship_weapons|v_weapon_aim_type_cycle|Aim Mode - Cycle|ralt+g|
spaceship_weapons|v_weapon_aim_type_set_pip_aiming|Aim Mode - Set to PIP Aiming||
spaceship_weapons|v_weapon_aim_type_set_painting|Aim Mode - Set to Painting||
spaceship_weapons|v_weapon_aim_type_set_auto|Aim Mode - Set to Automatic||
spaceship_weapons|v_weapon_staggered_fire_toggle|Staggered Fire - Toggle On / Off||
spaceship_weapons|v_weapon_staggered_fire_on|Staggered Fire - On||
spaceship_weapons|v_weapon_staggered_fire_off|Staggered Fire - Off||
spaceship_weapons|v_weapon_suppress_aim_assists_hold|Suppress Aim Assists (Hold)||
spaceship_weapons|v_weapon_pip_toggle_lead_lag|Toggle Lead / Lag PIPs||
spaceship_weapons|v_weapon_pip_set_lag|Set Lag PIPs||
spaceship_weapons|v_weapon_pip_set_lead|Set Lead PIPs||
spaceship_weapons|v_weapon_pip_combination_type_toggle|PIP Combination Type: Toggle||
spaceship_weapons|v_weapon_pip_combination_type_set_single|PIP Combination Type: Set One PIP Per Weapon||
spaceship_weapons|v_weapon_pip_combination_type_set_combined_weapon_group|PIP Combination Type: Set One PIP Per Weapon Type||
spaceship_weapons|v_weapon_pip_prec_line_toggle|PIP Precision Lines Toggle||
spaceship_weapons|v_weapon_pip_prec_line_on|PIP Precision Lines On||
spaceship_weapons|v_weapon_pip_prec_line_off|PIP Precision Lines Off||
spaceship_weapons|v_weapon_pip_fade_toggle|PIP Fading Toggle||
spaceship_weapons|v_weapon_pip_fade_on|PIP Fading On||
spaceship_weapons|v_weapon_pip_fade_off|PIP Fading Off||
spaceship_weapons|v_weapon_ui_scale_toggle|Gunnery UI Magnification Toggle||
spaceship_weapons|v_weapon_ui_scale_on|Gunnery UI Magnification On||
spaceship_weapons|v_weapon_ui_scale_off|Gunnery UI Magnification Off||
spaceship_weapons|v_weapon_convergence_distance_rel|Manual Convergence Distance (rel.)||
spaceship_weapons|v_weapon_convergence_distance_rel_increase|Manual Convergence Distance - Increase||
spaceship_weapons|v_weapon_convergence_distance_rel_decrease|Manual Convergence Distance - Decrease||
spaceship_weapons|v_weapon_convergence_distance_abs|Manual Convergence Distance (abs.)||
spaceship_weapons|v_weapon_convergence_distance_set_default|Manual Convergence Distance - Reset||
spaceship_weapons|v_weapon_preset_attack|Weapon Preset - Fire|mouse1|button1
spaceship_weapons|v_weapon_preset_fire_guns0|Weapon Presets - Fire Guns Group 1||
spaceship_weapons|v_weapon_preset_fire_guns1|Weapon Presets - Fire Guns Group 2||
spaceship_weapons|v_weapon_preset_fire_guns2|Weapon Presets - Fire Guns Group 3||
spaceship_weapons|v_weapon_preset_fire_guns3|Weapon Presets - Fire Guns Group 4||
spaceship_weapons|v_weapon_preset_next|Weapon Presets - Next|mwheel_down|button1
spaceship_weapons|v_weapon_preset_prev|Weapon Presets - Previous|mwheel_up|button1
spaceship_weapons|v_weapon_preset_next_overflow|Weapon Presets - Next (Overflow)||
spaceship_weapons|v_weapon_preset_prev_overflow|Weapon Presets - Previous (Overflow)||
spaceship_weapons|v_weapon_preset_guns0|Weapon Presets - Set Guns Group 1||
spaceship_weapons|v_weapon_preset_guns1|Weapon Presets - Set Guns Group 2||
spaceship_weapons|v_weapon_preset_guns2|Weapon Presets - Set Guns Group 3||
spaceship_weapons|v_weapon_preset_guns3|Weapon Presets - Set Guns Group 4||
spaceship_weapons|v_weapon_preset_emp|Weapon Presets - Set EMPs||
spaceship_weapons|v_weapon_preset_qid_jammer|Weapon Presets - Set Quantum Jammers (short range)||
spaceship_weapons|v_weapon_preset_qid_pulse|Weapon Presets - Set Quantum Snares / Pulse (long range)||
spaceship_weapons|v_weapon_preset_qid|Weapon Presets - Set QIDs||
spaceship_missiles|v_weapon_toggle_launch_missile|Launch Missiles (Tap)|mouse1|button1
spaceship_missiles|v_weapon_launch_missile|Launch Missiles (Hold)||
spaceship_missiles|v_weapon_cycle_missile_fwd|Cycle Next Missile Type|mwheel_down|button2
spaceship_missiles|v_weapon_cycle_missile_back|Cycle Previous Missile Type|mwheel_up|
spaceship_missiles|v_weapon_increase_max_missiles|Increase Number of Armed Missiles|g|
spaceship_missiles|v_weapon_decrease_max_missiles|Decrease Number of Armed Missiles||
spaceship_missiles|v_weapon_reset_max_missiles|Reset Number of Armed Missiles|lalt+g|
spaceship_missiles|v_weapon_bombing_toggle_desired_impact_point|Bombs - Toggle Desired Impact Point (Tap)|lalt+b|
spaceship_missiles|v_weapon_bombing_toggle_desired_impact_point_hold|Bombs - Toggle Desired Impact Point (Hold)||
spaceship_missiles|v_weapon_bombing_hud_range_increase|Bombs - Increase HUD Range||
spaceship_missiles|v_weapon_bombing_hud_range_decrease|Bombs - Decrease HUD Range||
spaceship_missiles|v_weapon_bombing_hud_range_reset|Bombs - Reset HUD Range||
spaceship_missiles|v_weapon_launch_missile_cinematic|Enable Cinematic Camera (Toggle)||
spaceship_missiles|v_weapon_launch_missile_cinematic_hold|Enable Cinematic Camera (Hold)||
spaceship_defensive|v_weapon_countermeasure_decoy_launch|Decoy - Launch Burst (tap), Set and Launch Burst (hold)|h|button3
spaceship_defensive|v_weapon_countermeasure_decoy_burst_increase|Decoy - Increase Burst Size (tap)|ralt+h|
spaceship_defensive|v_weapon_countermeasure_decoy_burst_decrease|Decoy - Decrease Burst Size (tap)|lalt+h|
spaceship_defensive|v_weapon_countermeasure_decoy_launch_panic|Decoy - Panic Launch (tap)||
spaceship_defensive|v_weapon_countermeasure_noise_launch|Noise - Deploy (Tap)|j|button5
spaceship_defensive|v_shield_raise_level_forward|Shield raise level front||
spaceship_defensive|v_shield_raise_level_back|Shield raise level back||
spaceship_defensive|v_shield_raise_level_left|Shield raise level left||
spaceship_defensive|v_shield_raise_level_right|Shield raise level right||
spaceship_defensive|v_shield_raise_level_up|Shield raise level top||
spaceship_defensive|v_shield_raise_level_down|Shield raise level bottom||
spaceship_defensive|v_shield_reset_level|Shield reset levels||
spaceship_auto_weapons|v_weapon_toggle_ai||slash|
spaceship_power|v_power_toggle|Toggle Power - All|u|
spaceship_power|v_power_set_on|Set Power On||
spaceship_power|v_power_set_off|Set Power Off||
spaceship_power|v_power_toggle_thrusters|Toggle Power - Thrusters|i|
spaceship_power|v_power_set_thrusters_on|Set Thrusters Power On||
spaceship_power|v_power_set_thrusters_off|Set Thrusters Power Off||
spaceship_power|v_power_toggle_shields|Toggle Power - Shields|o|
spaceship_power|v_power_set_shields_on|Set Shields Power On||
spaceship_power|v_power_set_shields_off|Set Shields Power Off||
spaceship_power|v_power_toggle_weapons|Toggle Power - Weapons|p|
spaceship_power|v_power_set_weapons_on|Set Weapons Power On||
spaceship_power|v_power_set_weapons_off|Set Weapons Power Off||
spaceship_power|v_power_throttle_down|Decrease Throttle|f9|
spaceship_power|v_power_throttle_min|Decrease Throttle to Min|f9|
spaceship_power|v_power_throttle_up|Increase Throttle|f10|
spaceship_power|v_power_throttle_max|Increase Throttle to Max|f10|
spaceship_power|v_engineering_assignment_engine_increase|Engines - Increase (Tap)|f6|
spaceship_power|v_engineering_assignment_engine_decrease|Engines - Decrease (Tap)|f6+lalt|
spaceship_power|v_engineering_assignment_engine_max|Engines - Set to Max (Hold)|f6|
spaceship_power|v_engineering_assignment_engine_min|Engines - Set to Min (Hold)|f6+lalt|
spaceship_power|v_engineering_assignment_shields_increase|Shields - Increase (Tap)|f7|
spaceship_power|v_engineering_assignment_shields_decrease|Shields - Decrease (Tap)|f7+lalt|
spaceship_power|v_engineering_assignment_shields_max|Shields - Set to Max (Hold)|f7|
spaceship_power|v_engineering_assignment_shields_min|Shields - Set to Min (Hold)|f7+lalt|
spaceship_power|v_engineering_assignment_weapons_increase|Weapons - Increase (Tap)|f5|
spaceship_power|v_engineering_assignment_weapons_decrease|Weapons - Decrease (Tap)|f5+lalt|
spaceship_power|v_engineering_assignment_weapons_max|Weapons - Set to Max (Hold)|f5|
spaceship_power|v_engineering_assignment_weapons_min|Weapons - Set to Min (Hold)|f5+lalt|
spaceship_power|v_engineering_assignment_reset|Reset Assignments|f8|
spaceship_hud|v_cycle_pitch_ladder_mode|Cycle Pitch Ladder Mode||
spaceship_hud|mobiglas|mobiGlas (Toggle)|f1|
spaceship_hud|v_hud_open_scoreboard|Scoreboard|f1|
spaceship_hud|v_hud_interact_toggle|||
spaceship_hud|v_hud_focused_cycle_mode_fwd|||
spaceship_hud|v_hud_focused_cycle_mode_back|||
spaceship_hud|v_hud_left_panel_up|||
spaceship_hud|v_hud_left_panel_down|||
spaceship_hud|v_hud_left_panel_left|||
spaceship_hud|v_hud_left_panel_right|||
spaceship_hud|v_hud_confirm|||
spaceship_hud|v_hud_cancel|||
spaceship_hud|v_starmap|Map|f2|
spaceship_hud|visor_wipe|Wipe Helmet Visor|lalt+x|
lights_controller|v_lights|Headlights (Toggle)|l|
lights_controller|v_lights_on|Headlights (Enable)||
lights_controller|v_lights_off|Headlights (Enable)||
stopwatch|stopwatch_reset|Reset (Long Press)||
stopwatch|stopwatch_trigger|Start / Pause (Short Press)||
player|moveleft|Move Left|a|
player|moveright|Move Right|d|
player|moveforward|Move Forward|w|
player|moveback|Move Backwards|s|
player|gp_movex|Move Left / Right||
player|gp_movey|Move Forward / Backward||
player|gp_rotateyaw|Look (Yaw)||
player|gp_rotatepitch|Look (Pitch)||
player|jump|Jump|space|
player|jump_hold|Jump Thrusters - Activate (hold)|space|
player|jump_release|Jump Thrusters - Release|space|
player|crouch|Crouch|c|
player|gp_jump|Jump||
player|gp_crouch|Crouch||
player|prone|Prone|lctrl|
player|sprint|Sprint|lshift|
player|walk|Walk||
player|leanleft|Lean Left|q|
player|leanright|Lean Right|e|
player|ledgegrab|Climb Ledges|space|
player|attack1|Firearm - Attack|mouse1|
player|attackSecondary|Tool - Secondary Fire|mouse2|
player|melee_AttackLightLeft|Melee - Attack Light Left|mouse1|
player|melee_AttackLightRight|Melee - Attack Light Right|mouse2|
player|melee_AttackHeavyLeft|Melee - Attack Heavy Left (Hold)|mouse1|
player|melee_AttackHeavyRight|Melee - Attack Heavy Right (Hold)|mouse2|
player|melee_block|Melee - Block (Hold)|mouse1_2|
player|melee_AttackSyringeStab|Medical Pen - Inject Other|mouse2|
player|melee_dodgeLeft|Dodge left|a|
player|melee_dodgeRight|Dodge Right|d|
player|melee_dodgeBack|Dodge Back|s|
player|restrain|||
player|weapon_melee|Melee - Attack (Ranged Weapon + Takedowns)|mouse3|
player|takedown_nonLethal|Melee - Attack (Ranged Weapon + Takedowns)|mouse3|
player|takedown_lethal||mouse3|
player|throw_overhand|Throw - Overarm & Two-Handed|mouse1|
player|throw_underhand|Throw - Underarm|mouse2|
player|zoom|Aim Down Sight|mouse2|
player|interact_with_scope|Interact With Scope (ADS)|lshift|
player|toggle_lowered|Weapon Stance (Toggle)|lalt+r|
player|select_primary_pit|Select Primary Weapon|1|
player|select_secondary_pit|Select Secondary Weapon|2|
player|select_sidearm_pit|Select Sidearm|3|
player|select_meleeweapon_pit|Select Melee|v|
player|select_gadget_pit|Select Gadget|5|
player|selectUnarmedCombat|Unarmed Combat|6|
player|nextitem|||
player|prevItem|||
player|nextweapon|Next Weapon||
player|prevweapon|Previous Weapon||
player|reload|Reload|r|
player|reloadSecondary|Reload Secondary Fire|lalt+b|
player|ammoRepool|Repool Ammunition|lalt+1|
player|holster|Holster Weapon|r|
player|drop|Drop Item||
player|inspect|Inspect Item||
player|customize|Customize Weapon|j|
player|stabilize|Hold Breath (ADS)|lshift|
player|weapon_auxiliary_action|FPS Underbarrel Attachment Action|u|
player|weapon_change_firemode|Change Fire Mode|b|
player|weapon_zeroing_decrease|Weapon Zeroing Decrease|pgdn|
player|weapon_zeroing_increase|Weapon Zeroing Increase / Auto|pgup|
player|fixed_speed_increment|Default Movement Speed Increase|mwheel_up|
player|fixed_speed_decrement|Default Movement Speed Decrease|mwheel_down|
player|use||e|
player|downedRevivalRequest|Request Rescue (while Incapacitated)|m|
player|toggle_flashlight|Flashlight (Toggle)|t|
player|combathealtarget|||
player|toggleEquipHelmet|Toggle Equip Helmet|ralt+h|
player|toggleAttachHelmet|Helmet (Equip)|lalt+h|
player|toggleHelmetState|Default Movement Speed Increase||
player|visor_wipe|Wipe Helmet Visor|lalt+x|
player|thirdperson|Third Person View (Toggle)|f4|
player|free_thirdperson_camera|Free View Camera (Hold)|z|
player|zoom_out|Zoom Out|mwheel_down|
player|zoom_in|Zoom In|mwheel_up|
player|mobiglas|mobiGlas (Toggle)|f1|
player|ship_recall|Recall Last Vehicle||
player|pl_hud_open_scoreboard|Scoreboard|f1|
player|dismiss_corpse_marker|Dismiss Corpse Marker||
player|consume|Firearm - Attack|mouse1|
player|port_modification_select|Port Modification Interact|mouse1|
player|v_starmap|Map|f2|
player|force_respawn|Force Re-spawn (E.V.A. / On Foot)|backspace|
player|pc_conversation_option1||1|
player|pc_conversation_option2||2|
player|pc_conversation_option3||3|
player|pc_conversation_option4||4|
player|pc_conversation_option5||5|
player|pc_conversation_option_up||mwheel_up|
player|pc_conversation_option_down||mwheel_down|
player|pc_conversation_option_select||mouse1|
prone|prone_rollleft|Roll Left (while Prone)|q|
prone|prone_rollright|Roll Right (while Prone)|e|
mapui|mapui_pan_left||a|
mapui|mapui_pan_right||d|
mapui|mapui_pan_forward||w|
mapui|mapui_pan_back||s|
mapui|mapui_pan_up||space|
mapui|mapui_pan_down||lctrl|
mapui|mapui_cycle_section_forward||e|
mapui|mapui_cycle_section_backward||q|
mapui|mapui_cycle_zone_forward||lshift+e|
mapui|mapui_cycle_zone_backward||lshift+q|
mapui|mapui_action_planroute||r|
mapui|mapui_action_clearroute||c|
mapui|mapui_action_togglepin||t|
mapui|mapui_action_mylocation||2|
mapui|mapui_action_toggle_view_entire_zone||z|
mapui|mapui_action_goto_selection||3|
mapui|mapui_action_step_back||4|
mapui|mapui_action_goto_localmap||1|
tractor_beam|tractor_beam_increase_distance|Tractor Beam - Increase Distance|mwheel_up|button3
tractor_beam|tractor_beam_decrease_distance|Tractor Beam - Decrease Distance|mwheel_down|button4
tractor_beam|tractor_beam_rotate||r|
tractor_beam|tractor_beam_rotate_x||maxis_x|
tractor_beam|tractor_beam_rotate_z_up||mwheel_up|
tractor_beam|tractor_beam_rotate_z_down||mwheel_down|
tractor_beam|tractor_beam_detach||b|
tractor_beam|tractor_beam_throw||mouse2|
tractor_beam|tractor_beam_reset_rotation||mouse3|
mining|weapon_change_mining_throttle||lalt+maxis_z|button3
incapacitated|incapacitatedRespawn|Regen (while Incapacitated)|backspace|
zero_gravity_eva|eva_view_yaw_left|View Left||
zero_gravity_eva|eva_view_yaw_right|View Right||
zero_gravity_eva|eva_view_yaw|View Left/Right||
zero_gravity_eva|eva_view_yaw_mouse|View Left/Right|maxis_x|
zero_gravity_eva|eva_view_pitch_up|View Up||
zero_gravity_eva|eva_view_pitch_down|View Down||
zero_gravity_eva|eva_view_pitch|View Up/Down||
zero_gravity_eva|eva_view_pitch_mouse|View Up/Down|maxis_y|
zero_gravity_eva|eva_roll_left|Roll Left|q|
zero_gravity_eva|eva_roll_right|Roll Right|e|
zero_gravity_eva|eva_roll|Roll Left/Right||
zero_gravity_eva|eva_strafe_up|Strafe Up|space|
zero_gravity_eva|eva_strafe_down|Strafe Down|lctrl|
zero_gravity_eva|eva_strafe_vertical|Strafe Up/Down||
zero_gravity_eva|eva_strafe_left|Strafe Left|a|
zero_gravity_eva|eva_strafe_right|Strafe Right|d|
zero_gravity_eva|eva_strafe_lateral|Strafe Left/Right||
zero_gravity_eva|eva_strafe_forward|Strafe Forward|w|
zero_gravity_eva|eva_strafe_back|Strafe Backward|s|
zero_gravity_eva|eva_strafe_longitudinal|Strafe Forward/Backward||
zero_gravity_eva|eva_brake|Brake|x|
zero_gravity_eva|eva_boost|Boost|lshift|
zero_gravity_eva|eva_toggle_headlook_mode|Freelook (Hold)|z|
zero_gravity_traversal|zgt_launch|Launch from Surface|space|
zero_gravity_traversal|zgt_detach|Detach from Surface|y|
zero_gravity_traversal|zgt_roll_left|Roll Left|q|
zero_gravity_traversal|zgt_roll_right|Roll Right|e|
vehicle_general|v_horn|Horn|space|button8
vehicle_general|v_view_cycle_fwd|Cycle camera view|f4|
vehicle_general|v_view_zoom_in|Zoom in (3rd person view)|mwheel_up|
vehicle_general|v_view_zoom_out|Zoom out (3rd person view)|mwheel_down|
vehicle_general|v_view_yaw_mouse|Look left / right|maxis_x|
vehicle_general|v_view_pitch_mouse|Look up / down|maxis_y|
vehicle_general|v_view_yaw|Look left / right||x
vehicle_general|v_view_pitch|Look up / down||y
vehicle_general|v_view_freelook_mode|Freelook (Hold)|z|
vehicle_general|mobiglas|mobiGlas (Toggle)|f1|
vehicle_general|v_flightready|Flight / Systems Ready|ralt+r|
vehicle_general|v_starmap|Map|f2|
vehicle_general|visor_wipe|Wipe Helmet Visor|lalt+x|
vehicle_driver|v_move_forward|Drive Forward|w|
vehicle_driver|v_move_back|Drive Backward|s|
vehicle_driver|v_move|Drive Forward / Backward||slider1
vehicle_driver|v_yaw_left|Turn Left|a|
vehicle_driver|v_yaw_right|Turn Right|d|
vehicle_driver|v_yaw|Yaw Left / Right (Axis / HOTAS)||x
vehicle_driver|v_yaw_mouse|Yaw Left / Right (Mouse)||
vehicle_driver|v_pitch_up|Ground Vehicles - Pitch Up||
vehicle_driver|v_pitch_down|Ground Vehicles - Pitch Down||
vehicle_driver|v_pitch|Pitch Up / Down (Axis / HOTAS)||y
vehicle_driver|v_pitch_mouse|Pitch Up / Down (Mouse)||
vehicle_driver|v_brake|Brake|x|button7
vehicle_driver|v_view_dynamic_zoom_rel|Dynamic Zoom In and Out (rel.)||
vehicle_driver|v_view_dynamic_zoom_rel_in|Dynamic Zoom In (rel.)||
vehicle_driver|v_view_dynamic_zoom_rel_out|Dynamic Zoom Out (rel.)||
vehicle_driver|v_view_dynamic_zoom_abs|Dynamic Zoom In and Out (abs.)||
vehicle_driver|v_view_dynamic_zoom_abs_toggle|Dynamic Zoom Toggle (abs.)||
vehicle_driver|v_boost|Boost|lshift|button8
vehicle_driver|v_lock_rotation|Lock Pitch / Yaw Movement (Toggle / Hold)|rshift|
vehicle_driver|v_mgv_switch_brake_on_idle|Toggle Auto Braking On Idle|c|
spectator|spectate_next_target|Spectator Camera Target (Next)|mouse2|button1
spectator|spectate_prev_target|Spectator Camera Target (Previous)|mouse1|button2
spectator|spectate_toggle_lock_target|Spectator Camera Lock Target|1|
spectator|spectate_zoom|Spectator Camera Zoom|maxis_z|
spectator|spectate_zoom_in|Spectator Camera Zoom In|mwheel_up|hat1_up
spectator|spectate_zoom_out|Spectator Camera Zoom Out|mwheel_down|hat1_down
spectator|spectate_rotateyaw_mouse|Spectator Camera Rotate Yaw|maxis_x|x
spectator|spectate_rotatepitch_mouse|Spectator Camera Rotate Pitch|maxis_y|y
spectator|spectate_rotateyaw|Spectator Camera Rotate Yaw||x
spectator|spectate_rotatepitch|Spectator Camera Rotate Pitch||y
spectator|spectate_toggle_hud|Spectator Camera HUD (Toggle)|b|
spectator|spectate_gen_nextmode|Spectator Camera Mode (Next)|f4|
spectator|spectate_gen_prevmode|Spectator Camera Mode (Previous)||
spectator|spectate_toggle_thirdperson||f4|
spectator|spectate_speed_increment||mwheel_up|
spectator|spectate_speed_decrement||mwheel_down|
spectator|spectate_free_look||z|
default|respawn|Re-spawn|f|button1
default|retry||x|button1
default|ready||x|button1
default|pl_exit|Exit seat|y|
default|ui_select||enter|button1
default|ui_secondary_select|||button2
default|ui_hide_hint||f|button2
default|flashui_return||enter|button2
default|flashui_backspace||backspace|button3
default|flashui_kp_2|||button7
default|flashui_kp_3|||button4
default|flashui_kp_4|||button5
default|flashui_kp_7|||button6
default|flashui_up||up|hat1_up
default|flashui_down||down|hat1_down
default|flashui_left||left|hat1_left
default|flashui_right||right|hat1_right
default|notification_accept|Notifications - Accept Prompt|lbracket|
default|notification_decline|Notifications - Decline Prompt|rbracket|
default|toggle_contact|CommLink App (Toggle)|f11|
default|toggle_chat|Chat Window (Toggle)|f12|
default|cycle_chat_lobby|Cycle Chat Lobby|tab|
default|focus_on_chat_textinput|Chat Window Focus|enter|
ui_notification|ui_notification_accept|Accept Invite|lbracket|
ui_notification|ui_notification_decline|Reject Invite|rbracket|
ui_notification|ui_notification_ignore|Ignore Invite (hold)|rbracket|
player_emotes|emote_cs_forward|Forward|np_5|
player_emotes|emote_cs_left|Left|np_1|
player_emotes|emote_cs_right|Right|np_3|
player_emotes|emote_cs_stop|Stop|np_2|
player_emotes|emote_cs_yes|Yes|np_4|
player_emotes|emote_cs_no|No|np_6|
player_emotes|emote_agree|Agree||
player_emotes|emote_angry|Angry||
player_emotes|emote_atease|At Ease||
player_emotes|emote_attention|Attention||
player_emotes|emote_blah|Blah||
player_emotes|emote_bored|Bored||
player_emotes|emote_bow|Bow||
player_emotes|emote_burp|Burp||
player_emotes|emote_cheer|Cheer||
player_emotes|emote_chicken|Chicken||
player_emotes|emote_clap|Clap||
player_emotes|emote_come|Come||
player_emotes|emote_cry|Cry||
player_emotes|emote_dance|Dance||
player_emotes|emote_disagree|Disagree||
player_emotes|emote_failure|Failure||
player_emotes|emote_flex|Flex||
player_emotes|emote_flirt|Flirt||
player_emotes|emote_gasp|Gasp||
player_emotes|emote_gloat|Gloat||
player_emotes|emote_greet|Greet||
player_emotes|emote_laugh|Laugh||
player_emotes|emote_launch|Confirm Launch||
player_emotes|emote_point|Point||
player_emotes|emote_rude|Rude||
player_emotes|emote_salute|Salute||
player_emotes|emote_sit|Sit||
player_emotes|emote_sleep|Sleep||
player_emotes|emote_smell|Smell||
player_emotes|emote_taunt|Taunt||
player_emotes|emote_threaten|Threaten||
player_emotes|emote_wait|Wait||
player_emotes|emote_wave|Wave||
player_emotes|emote_whistle|Whistle||
player_input_optical_tracking|hmd_toggle|[Experimental] VR - Toggle On / Off|np_divide|
player_input_optical_tracking|hmd_recenter|[Experimental] VR - Recenter Device|np_5|
player_input_optical_tracking|hmd_theater_mode_toggle|[Experimental] VR - Toggle Theater Mode|lalt+np_5|
player_input_optical_tracking|hmd_theater_screen_move|[Experimental] VR - Move Theater Mode Screen (Hold)||
player_input_optical_tracking|hmd_lens_display_toggle|[Experimental] VR - Visor Toggle On / Off||
player_input_optical_tracking|headtrack_enabled|Enable Head Tracking (Toggle)|np_divide|
player_input_optical_tracking|headtrack_hold|Head Tracking (Hold)||
player_input_optical_tracking|headtrack_recenter_device|Recenter Head Tracking Device (except TrackIR)|np_5|
player_input_optical_tracking|headtrack_camera_enabled|Enable / Disable Head Tracking for 3rd Person Camera (Toggle)||
player_input_optical_tracking|foip_pushtotalk|VOIP Push To Talk|np_add|
player_input_optical_tracking|foip_pushtotalk_proximity|VOIP Push To Talk (Proximity only)|lalt+np_add|
player_input_optical_tracking|foip_viewownplayer|FOIP Selfie Cam|np_subtract|
player_input_optical_tracking|foip_recalibrate|FOIP Recalibrate|np_multiply|
player_input_optical_tracking|foip_cyclechannel|Cycle through audio channels|np_period|
player_choice|pc_item_primary||mouse1|
player_choice|pc_item_secondary||mouse2|
player_choice|pc_interaction_mode|Interaction Mode|f|button6
player_choice|pc_interaction_select|Activate Inner Thought|mouse2|
player_choice|pc_select|Activate Inner Thought|mouse1|button1
player_choice|pc_focus|Focus|mouse3|button7
player_choice|pc_zoom_in|Interaction Mode Zoom In|mwheel_up|
player_choice|pc_zoom_out|Interaction Mode Zoom Out|mwheel_down|
player_choice|pc_screen_focus_left|MFD Left|a|
player_choice|pc_screen_focus_right|MFD Right|d|
player_choice|pc_screen_focus_up|MFD Up|w|
player_choice|pc_screen_focus_down|MFD Down|s|
player_choice|pc_personal_thought|Personal Inner Thought (PIT)|lalt+f|
player_choice|pc_camera_orbit|Inventory Orbit Camera Mode|mouse2|
player_choice|pc_personal_back|Exit|np_0|
player_choice|pc_ui_back||mouse2|
player_choice|pc_pit_inventory|Toggle Inventory (short press)|i|
player_choice|pc_pit_looting|Toggle Loot Screen (hold)|i|
player_choice|pc_pit_looting_toggle_view|Toggle Looting View|tab|
player_choice|pc_pit_looting_toggle_weapon_attachments|Looting - Toggle Weapon Attachments|q|
player_choice|pc_pit_item_unstown|||
player_choice|pc_pit_item_drop|Drop Item||
player_choice|pc_pit_empty_backpack|Store All Commodities||
player_choice|pc_pit_player_actions|Player Actions - PIT Category||
player_choice|pc_pit_emotes|Emotes - PIT Category||
player_choice|pc_pit_ship_systems|Ship Systems - PIT Category||
player_choice|pc_pit_flight_systems|Flight Systems - PIT Category||
player_choice|pc_pit_vehicle_actions|Vehicle Actions - PIT Category||
player_choice|pc_pit_weapons_systems|Weapon Systems - PIT Category||
player_choice|pc_pit_remote_turrets|Remote Turret - PIT Category||
player_choice|pc_pit_item_actions|Item Actions - PIT Category||
player_choice|pc_pit_weapon_selection|Weapon Selection - PIT Category||
player_choice|pc_pit_mobiglas_actions|Mobiglas Actions - PIT Category||
player_choice|pc_pit_miningmode_actions|Mining Mode Actions - PIT Category|lalt+m|
player_choice|pc_qs_weapons_pit_primary|Weapon Select Radial Menu|1|
player_choice|pc_qs_weapons_pit_secondary|Weapon Select Radial Menu|2|
player_choice|pc_qs_weapons_pit_sidearm|Weapon Select Radial Menu|3|
player_choice|pc_qs_grenades|Throwable Select Radial Menu|g|
player_choice|pc_qs_consumables|Consumable Select Radial Menu|4|
view_director_mode|view_enable_camview_mode|Advanced Camera Controls Modifier (Hold)|f4|
view_director_mode|view_switch_to_alternative|Advanced Camera Controls Modifier (Hold)|z|
view_director_mode|view_save_view_1|Save View 1|np_1|
view_director_mode|view_save_view_2|Save View 2|np_2|
view_director_mode|view_save_view_3|Save View 3|np_3|
view_director_mode|view_save_view_4|Save View 4|np_4|
view_director_mode|view_save_view_5|Save View 5|np_5|
view_director_mode|view_save_view_6|Save View 6|np_6|
view_director_mode|view_save_view_7|Save View 7|np_7|
view_director_mode|view_save_view_8|Save View 8|np_8|
view_director_mode|view_save_view_9|Save View 9|np_9|
view_director_mode|view_load_view_1|Load View 1|np_1|
view_director_mode|view_load_view_2|Load View 2|np_2|
view_director_mode|view_load_view_3|Load View 3|np_3|
view_director_mode|view_load_view_4|Load View 4|np_4|
view_director_mode|view_load_view_5|Load View 5|np_5|
view_director_mode|view_load_view_6|Load View 6|np_6|
view_director_mode|view_load_view_7|Load View 7|np_7|
view_director_mode|view_load_view_8|Load View 8|np_8|
view_director_mode|view_load_view_9|Load View 9|np_9|
view_director_mode|view_reset_saved|Clear Saved View|np_0|
view_director_mode|view_move_target_X_pos|X Offset Positive|right|
view_director_mode|view_move_target_X_neg|X Offset Negative|left|
view_director_mode|view_move_target_Y_pos|Y Offset Positive / Spectator Freecam Focal Point Forward|up|
view_director_mode|view_move_target_Y_neg|Y Offset Negative / Spectator Freecam Focal Point Backward|down|
view_director_mode|view_move_target_Z_pos|Z Offset Positive|pgup|
view_director_mode|view_move_target_Z_neg|Z Offset Negative|pgdn|
view_director_mode|view_fov_in|Increase FoV|np_add|
view_director_mode|view_fov_out|Decrease FoV|np_subtract|
view_director_mode|view_fstop_in|Increase DoF|home|
view_director_mode|view_fstop_out|Decrease DoF|end|
view_director_mode|view_restore_defaults|Reset Current View|np_multiply|";
    }
}
