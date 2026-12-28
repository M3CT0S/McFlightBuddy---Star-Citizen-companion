// Palubni systemy MEKTOS: hlas, ukazatel skoku, checklist, denik, posadka, casovace, signatury, druha obrazovka.
// Nic v tomto souboru neposila povely do hry. Jen cte, hlasi a zobrazuje.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Mektos
{
    // Jeden okamzik hry. NaN = hra udaj neposlala.
    class Snap
    {
        public bool Actor, Ship, Seated, OnFoot, Landed, Armistice, ShieldGen, InGame; public string Class = "", Name = "", Place = "", Dest = "", Contract = "", Objective = "";
        public GearState Gear; public int Nav, Q, OpMode, Crime, ObjDone, ObjTotal, Decoy, Noise; public long Uec;
        public double Speed, H2 = double.NaN, QFuel = double.NaN, Alt = double.NaN, Radar = double.NaN, Shield = double.NaN, Hull = double.NaN, Spool, Calib, Eta = double.NaN, Dist = double.NaN;
        public double Health = double.NaN, Oxygen = double.NaN, Hunger = double.NaN, Thirst = double.NaN, Temp = double.NaN, Outside = double.NaN, Gravity = double.NaN, Pressure = double.NaN, Vsi = double.NaN; public double HealthMax; public bool? Breath; public string Giver = "", ContractId = ""; public long EndsAt;

        static double Ratio(Pb p, int field)
        {
            Pb g = p.Sub(field); if (g == null) return double.NaN;
            double max = g.Num(2, 0); return max <= 0 ? double.NaN : g.Num(1, 0) / max;
        }
        static double Real(double v) { return double.IsNaN(v) || double.IsInfinity(v) || Math.Abs(v) > 1e30 ? double.NaN : v; }

        public static Snap Read(Pb ship, Pb actor, Pb weapons, Pb game, Pb contract = null)
        {
            var s = new Snap(); const double N = double.NaN;
            if (game != null) s.InGame = game.Int(1) == 3;
            if (ship != null)
            {
                s.Ship = true; s.Class = ship.Str(2); s.Name = s.Class.Replace('_', ' ');
                Pb fl = ship.Sub(8), st = fl == null ? null : fl.Sub(1), ins = fl == null ? null : fl.Sub(3);
                if (st != null) { s.Landed = st.Int(1) != 0; s.Gear = (GearState)st.Int(2); }
                if (ins != null) { s.Speed = ins.Num(1, 0); s.H2 = Real(ins.Num(2, 0)); s.QFuel = Real(ins.Num(3, N)); if (s.H2 == 0) s.H2 = N; if (s.QFuel == 0) s.QFuel = N; /* pri vypnutych motorech hra posila nulu */ s.Alt = Real(ins.Num(6, N)); s.Radar = Real(ins.Num(7, N)); s.Vsi = Real(ins.Num(8, 0)); }
                Pb pw = ship.Sub(9); if (pw != null) s.ShieldGen = pw.Int(8) != 0;
                Pb sh = ship.Sub(10); if (sh != null) s.Shield = Real(sh.Num(1, 0));
                s.Hull = Real(ship.Num(11, N));
                Pb mm = ship.Sub(12); if (mm != null) s.Nav = (int)mm.Int(1);
                Pb q = ship.Sub(13);
                if (q != null)
                {
                    s.Q = (int)q.Int(1); s.Spool = q.Num(2, 0); s.Calib = q.Num(3, 0); s.Eta = Real(q.Num(5, N)); s.Dist = Real(q.Num(6, N));
                    Pb d = q.Sub(4); if (d != null) s.Dest = d.Str(2);
                }
            }
            if (actor != null)
            {
                Pb v = actor.Sub(1), a = actor.Sub(2), env = actor.Sub(3);
                if (v != null)
                {
                    s.Health = Ratio(v, 1); { Pb hg = v.Sub(1); if (hg != null) s.HealthMax = hg.Num(2, 0); } s.Oxygen = Ratio(v, 2); s.Hunger = Ratio(v, 3); s.Thirst = Ratio(v, 4);
                    Pb t = v.Sub(5); if (t != null) s.Temp = Real(t.Num(1, N)); s.Gravity = Real(v.Num(8, 0)); s.Pressure = Real(v.Num(9, 0));
                }
                if (env != null) { s.Outside = Real(env.Num(1, N)); s.Breath = env.Int(3) != 0; }
                if (a != null)
                {
                    s.Actor = true; s.Seated = a.Int(1) == 3; s.OnFoot = a.Int(1) == 1; s.Uec = a.Int(4); s.OpMode = (int)a.Int(5); s.Crime = (int)a.Int(8);
                    Pb loc = a.Sub(6);
                    if (loc != null)
                    {
                        s.Armistice = loc.Int(3) != 0; var names = new List<string>();
                        foreach (var h in loc.All(1)) { string n = h.Str(2); if (n != "" && !names.Contains(n)) names.Add(n); }
                        s.Place = string.Join(" › ", names.ToArray());
                    }
                    Pb c = a.Sub(7), de = c == null ? null : c.Sub(2) ?? contract; // podrobnosti hra posle jen jednou, dal plati ty posledni
                    if (de != null)
                    {
                        s.Contract = de.Str(2); s.Giver = de.Str(3); s.ContractId = de.Str(1); s.EndsAt = de.Int(7); s.ObjDone = (int)de.Int(5); s.ObjTotal = (int)de.Int(6);
                        Pb o = de.Sub(4); if (o != null) s.Objective = o.Str(1);
                    }
                }
            }
            if (weapons != null) foreach (var c in weapons.All(5)) { if (c.Int(1) == 1) s.Decoy = (int)c.Int(2); else if (c.Int(1) == 2) s.Noise = (int)c.Int(2); }
            return s;
        }
        public string ModeText { get { return Nav == 1 ? "NAV" : Nav == 2 ? "SCM" : Nav == 3 ? "STEALTH" : "–"; } }
    }

    // ---------- Palubni hlas ----------
    class Callouts
    {
        public event Action<string, string> Say; // id vety, cesky text do vypisu
        public bool ShipOn = true, CrewOn = true;
        // ve vychozim stavu anglicky, uzivatel je muze zmenit v nastaveni.ini
        public static readonly string[] Phrases = {
            "touchdown", "Touchdown", "liftoff", "Lift off", "qfuel", "Quantum fuel low", "h2", "Hydrogen fuel low", "shields", "Shields down",
            "hull50", "Hull damage", "hull25", "Hull critical", "armin", "Entering armistice zone", "armout", "Leaving armistice zone",
            "qready", "Quantum drive ready", "arrive", "Arriving in ten seconds", "qdone", "Quantum travel complete", "toolow", "Too low. Terrain", "pullup", "Pull up. Pull up", "sinkrate", "Sink rate", "suffocating", "Suffocating. Put helmet on", "gearup", "Landing gear not down",
            "crime", "Crime stat increased", "objective", "Objective complete", "food", "Food level low", "water", "Hydration low", "oxygen", "Oxygen low", "hot", "Body temperature high", "cold", "Body temperature low",
            "refinery", "Refinery order complete", "ck.power", "Power", "ck.engines", "Engines", "ck.shields", "Shields", "ck.lights", "Lights", "ck.gear", "Landing gear down", "ck.radar", "Radar", "ck.fuel", "Fuel",
            "ck.ok", "Check", "ck.begin", "Before takeoff checklist", "ck.end", "Checklist complete. Ready for departure" };

        // jen varovani, ne bezna hlaseni (vzlet, skok, ukol...); k nim oranzove problikne kontrolka N
        static readonly HashSet<string> warnings = new HashSet<string> { "qfuel", "h2", "shields", "hull50", "hull25", "toolow", "pullup", "sinkrate", "suffocating", "gearup", "crime", "food", "water", "oxygen", "hot", "cold" };
        public static bool IsWarning(string id) { return warnings.Contains(id); }
        // trikrat probliknout; null = konec
        public static bool? WarnLight(double ms) { return ms < 0 || ms >= 1200 ? (bool?)null : (int)(ms / 200) % 2 == 0; }

        // Stity na nule: od hlaseni, dokud se nezacnou nabijet. Trup: 0 v poradku, 1 pod 50 %, 2 pod 25 %.
        bool shieldLatch; public bool ShieldsDown { get; private set; } public int HullLevel { get; private set; } DateTime hullAgain = DateTime.MinValue;
        // vsechny tri stridave oranzove a cervene
        public static byte ShieldLight(DateTime now) { return (byte)(Phase(now, 250) ? 63 : 56); }
        // jen L: oranzove, v kritickem stavu cervene a rychleji; ostatni zustavaji
        public static byte HullLight(byte led, int level, DateTime now) { return level == 0 ? led : (byte)(led & ~18 | (!Phase(now, level == 2 ? 200 : 400) ? 0 : level == 2 ? 16 : 18)); }
        static bool Phase(DateTime now, int ms) { return now.Ticks / (TimeSpan.TicksPerMillisecond * ms) % 2 == 0; }
        void HullSay() { if (HullLevel == 2) Do("hull25", "Trup v kritickém stavu"); else Do("hull50", "Poškozený trup"); }

        Snap p; DateTime modeAt = DateTime.MinValue, landAt = DateTime.MinValue, zeroShield = DateTime.MinValue, lowAt = DateTime.MinValue, pAt;
        readonly HashSet<string> told = new HashSet<string>(); double qMax, hMax, oMax, sMax, sink, drop; public const double LowAlt = 100, PullAlt = 40, GearAlt = 20; public Func<string, bool> On = delegate { return true; }; DateTime fallAt = DateTime.MinValue, sinkAt = DateTime.MinValue; public bool Falling { get; private set; } DateTime pullAt = DateTime.MinValue, tooAt = DateTime.MinValue, nearAt = DateTime.MinValue; readonly Dictionary<string, double> floor = new Dictionary<string, double>(); bool gearArmed = true, terrainArmed = true, landed, wasQ;

        void Do(string id, string text) { var h = Say; if (h != null && On(id)) h(id, text); }
        // jednou pod hranici, znovu az po navratu nad druhou hranici
        void Low(string id, string text, double v, double low, double high)
        {
            if (double.IsNaN(v)) return;
            if (v > high) told.Remove(id); else if (v < low && told.Add(id)) Do(id, text);
        }
        // palivo muze hra poslat jako podil i jako mnozstvi, proto se meri proti nejvyssi videne hodnote
        public static double Fuel(double v, ref double max) { if (double.IsNaN(v)) return v; max = Math.Max(max, v); return max < 0.05 ? double.NaN : max <= 1.001 ? v : v / max; }

        public void Tick(Snap s, DateTime now)
        {
            Snap o = p; double dt = (now - pAt).TotalSeconds; p = s; pAt = now;
            if (o == null || !s.Ship || !o.Ship || o.Class != s.Class)
            {
                qMax = hMax = sMax = sink = 0; landed = s.Landed; landAt = DateTime.MinValue; zeroShield = DateTime.MinValue; modeAt = now; gearArmed = true; terrainArmed = !s.Landed; wasQ = s.Spool >= 0.99;
                foreach (var id in new[] { "qfuel", "h2" }) told.Remove(id); shieldLatch = ShieldsDown = false; HullLevel = 0; hullAgain = DateTime.MinValue;
            }
            else if (ShipOn) Flight(o, s, now, dt);
            if (o == null || !s.Actor || !o.Actor) return;
            if (ShipOn)
            {
                if (s.Place != "" && o.Place != "" && s.Armistice != o.Armistice) Do(s.Armistice ? "armin" : "armout", s.Armistice ? "Vstup do zóny příměří" : "Konec zóny příměří");
                if (s.Crime > o.Crime) Do("crime", "CrimeStat stoupl na " + s.Crime);
                if (s.Contract != "" && s.Contract == o.Contract && s.ObjDone > o.ObjDone) Do("objective", "Úkol splněn: " + s.ObjDone + "/" + s.ObjTotal);
            }
            if (CrewOn)
            {
                Low("food", "Dochází jídlo", s.Hunger, 0.25, 0.4); Low("water", "Dochází pití", s.Thirst, 0.25, 0.4);
                if (!double.IsNaN(s.Oxygen)) { oMax = Math.Max(oMax, s.Oxygen); if (oMax > 0.5) Low("oxygen", "Dochází kyslík", s.Oxygen, 0.3, 0.5); }
                if (s.Temp > 25) { Low("cold", "Podchlazení", s.Temp, 34.5, 35.5); Low("hot", "Přehřátí", -s.Temp, -39.5, -38.5); }
            }
        }

        void Flight(Snap o, Snap s, DateTime now, double dt)
        {
            if (s.Nav != o.Nav || s.Q != o.Q) modeAt = now;
            // pristani a vzlet az po vterine stejneho stavu
            if (s.Landed == landed) landAt = DateTime.MinValue;
            else if (landAt == DateTime.MinValue) landAt = now;
            else if ((now - landAt).TotalSeconds >= 1) { landed = s.Landed; landAt = DateTime.MinValue; Do(landed ? "touchdown" : "liftoff", landed ? "Dosednutí" : "Vzlet"); }

            Low("qfuel", "Dochází kvantové palivo", Fuel(s.QFuel, ref qMax), 0.25, 0.35); Low("h2", "Dochází vodík", Fuel(s.H2, ref hMax), 0.2, 0.3);
            // trup se ohlasi hned a jeste jednou za 10 s, pak uz jen blika L
            if (s.Hull > 0.7) HullLevel = 0; else if (s.Hull > 0.4 && HullLevel == 2) HullLevel = 1;
            int lv = s.Hull < 0.25 ? 2 : s.Hull < 0.5 ? 1 : 0;
            if (lv > HullLevel) { HullLevel = lv; hullAgain = now.AddSeconds(10); HullSay(); }
            else if (hullAgain != DateTime.MinValue && now >= hullAgain) { hullAgain = DateTime.MinValue; if (HullLevel > 0) HullSay(); }

            // stity: v NAV a pri skoku je hra vypina sama, to neni poplach
            if (!double.IsNaN(s.Shield)) sMax = Math.Max(sMax, s.Shield);
            if (s.Nav != 2 || !s.ShieldGen || s.Q == 4 || (now - modeAt).TotalSeconds < 8) { sMax = 0; zeroShield = DateTime.MinValue; shieldLatch = false; }
            else if (sMax > 0.2 && s.Shield < 0.02) { if (zeroShield == DateTime.MinValue) zeroShield = now; else if ((now - zeroShield).TotalSeconds >= 0.5) { sMax = 0; shieldLatch = true; Do("shields", "Štíty jsou dole"); } }
            else zeroShield = DateTime.MinValue;
            if (s.Shield > 0.2) shieldLatch = false; ShieldsDown = shieldLatch && s.Shield < 0.02; // pod palbou muzou zase spadnout, pak se blika dal

            // kvantovy skok
            bool q = s.Spool >= 0.99; if (q && !wasQ && s.Q != 4) Do("qready", "Kvantový pohon nabitý"); if (q || s.Spool < 0.5) wasQ = q;
            if (s.Q == 4) { if (!double.IsNaN(s.Eta) && s.Eta > 30) told.Remove("arrive"); if (s.Eta <= 10 && s.Eta > 1 && o.Eta > s.Eta && told.Add("arrive")) Do("arrive", "Přílet za 10 sekund"); }
            else if (o.Q == 4) { told.Remove("arrive"); Do("qdone", "Skok dokončen"); }

            // zem: rychlost klesani pocitam z radarove vysky, at nezalezi na znamenku pristroje
            if (dt > 0.01 && dt < 1 && !double.IsNaN(s.Radar) && !double.IsNaN(o.Radar) && s.Q != 4)
            {
                sink = sink * 0.6 + (o.Radar - s.Radar) / dt * 0.4;
                // skok vysky nad hranou utesu neni klesani: rychleji nez leti, lod klesat nemuze
                drop = drop * 0.6 + Math.Min((o.Radar - s.Radar) / dt, s.Speed * 1.1 + 3) * 0.4;
                // hra meri od stredu lodi: vyska po pristani je nula pro danou lod
                if (s.Landed && s.Radar < 60) floor[s.Class] = s.Radar;
                double zero, h = s.Radar - (floor.TryGetValue(s.Class, out zero) ? zero : 0);
                // po vzletu ticho, dokud lod nevystoupa nebo se nerozleti vodorovne; pak jen nizko, za letu a s podvozkem uvnitr
                if (s.Landed) terrainArmed = false; else if (h > LowAlt + 5 || s.Speed > 40 && sink > -1) terrainArmed = true;
                if (h > LowAlt + 5 && (now - tooAt).TotalSeconds >= 10) tooAt = DateTime.MinValue;
                bool near = terrainArmed && !s.Landed && s.Radar > 0 && h < LowAlt && s.Gear == GearState.Retracted;
                if (near && On("pullup") && h <= PullAlt && sink > 6 && (now - pullAt).TotalSeconds >= 4) { pullAt = tooAt = now; Do("pullup", "PULL UP – klesáš, " + Math.Max(0, (int)h) + " m nad zemí"); }
                else if (near && s.Speed > 15 && sink > -1) { if (nearAt == DateTime.MinValue) nearAt = now; if ((now - nearAt).TotalSeconds >= 0.4 && (now - tooAt).TotalSeconds >= 30) { tooAt = now; Do("toolow", "NÍZKO – " + Math.Max(0, (int)h) + " m nad zemí"); } }
                else nearAt = DateTime.MinValue;
                // slabsi varovani: takhle rychle dolu jsi do 6 s na zemi
                bool fall = terrainArmed && !s.Landed && h > PullAlt && h < 2000 && drop > 25 && h / drop < 6 && !(Math.Abs(s.Vsi) < 15 && s.Vsi != 0) && s.Gear == GearState.Retracted;
                if (!fall) fallAt = DateTime.MinValue; else if (fallAt == DateTime.MinValue) fallAt = now;
                Falling = fall && (now - fallAt).TotalSeconds >= 0.6; if (Falling && (now - sinkAt).TotalSeconds >= 6 && (now - pullAt).TotalSeconds >= 4) { sinkAt = now; Do("sinkrate", "Klesáš moc rychle: " + (int)drop + " m/s, " + (int)h + " m nad zemí"); }
                if (s.Radar > 200) gearArmed = true;
                bool low = gearArmed && !s.Landed && s.Radar > 0 && h < GearAlt && s.Speed <= 15 && sink > 0.5 && s.Gear == GearState.Retracted && s.OpMode != 6 && s.OpMode != 7 && s.OpMode != 11;
                if (!low) lowAt = DateTime.MinValue; else if (lowAt == DateTime.MinValue) lowAt = now;
                else if ((now - lowAt).TotalSeconds >= 2) { gearArmed = false; Do("gearup", "Podvozek není venku"); }
            }
            else { sink = drop = 0; Falling = false; }
        }
    }

    // ---------- Predletovy checklist ----------
    class Checklist
    {
        public class Item { public string Id, Text; public Func<bool?> Done; } // null = lod ani panel to neumi, preskoci se
        public event Action<string> Say; public event Action Changed;
        public readonly List<Item> Items = new List<Item>(); public int At = -1; public bool Finished;
        DateTime spoken, okAt; bool acked;
        public bool Running { get { return At >= 0; } }
        void Voice(string id) { var h = Say; if (h != null) h(id); }
        void Change() { var h = Changed; if (h != null) h(); }
        public void Start(DateTime now) { At = 0; Finished = false; acked = true; okAt = now.AddSeconds(1.6); Voice("ck.begin"); At = -2; Change(); }
        public void Stop() { At = -1; Change(); }
        public bool Active { get { return At != -1; } }
        public string Text { get { return Finished && At == -1 ? "Checklist hotový, můžeš letět." : At == -1 ? "Checklist neběží." : At == -2 ? "Začínám…" : "Zkontroluj: " + Items[At].Text; } }
        void Next(DateTime now)
        {
            int i = At == -2 ? 0 : At + 1;
            while (i < Items.Count && Items[i].Done() == null) i++;
            if (i >= Items.Count) { At = -1; Finished = true; Voice("ck.end"); }
            else { At = i; acked = false; spoken = now; Voice(Items[i].Id); }
            Change();
        }
        public void Tick(DateTime now)
        {
            if (At == -1) return;
            if (acked) { if (now >= okAt) Next(now); return; }
            bool? d = Items[At].Done();
            if (d == null) { Next(now); return; }
            if (d == true && (now - spoken).TotalSeconds >= 1.1) { acked = true; okAt = now.AddSeconds(0.9); Voice("ck.ok"); }
            else if (d == false && (now - spoken).TotalSeconds >= 12) { spoken = now; Voice(Items[At].Id); }
        }
    }

    // ---------- Kontrolky pri skoku ----------
    static class JumpLeds
    {
        // null = nic zvlastniho, plati podvozek. Bity: N 1, L 2, R 4 zelena; oranzova = + stejne bity << 3
        public static byte? Get(Snap s, DateTime now)
        {
            if (!s.Ship || s.Gear == GearState.Deployed || s.Gear == GearState.Deploying || s.Gear == GearState.Retracting) return null;
            byte[] step = { 0, 2, 3, 7 };
            if (s.Q == 4) return (byte)new[] { 2, 1, 4, 0 }[now.Ticks / (TimeSpan.TicksPerMillisecond * 180) % 4]; // za letu bezici svetlo
            if (s.OpMode != 8 || s.Q == 5) return null;
            if (s.Spool < 0.99) { int g = step[Math.Min(3, (int)(s.Spool * 3) + (s.Spool > 0.02 ? 1 : 0))]; return (byte)(g | g << 3); }
            int c = s.Calib >= 0.99 ? 7 : step[Math.Min(2, (int)(s.Calib * 3))];
            return (byte)(c | (7 & ~c) << 3 | (7 & ~c)); // co jeste neni zamerene, zustava oranzove
        }
    }

    // Zkouska samotnych kontrolek (bez zvuku a bez povelu do hry)
    static class LedDemo
    {
        public static readonly string[] Items = { "", "Zkouška kontrolek…", "jump", "Kvantový skok celý", "charge", "Nabíjení quanta", "calib", "Zaměřování quanta", "fly", "Let quantem",
            "shield", "Štíty dole", "hull", "Poškozený trup", "caution", "Běžné varování", "lock", "Zaměření (lock)", "missile", "Raketa", "down", "Podvozek venku", "move", "Podvozek se hýbe", "warn", "Podvozek nesouhlasí", "red", "Všechny červené" };
        static bool Blink(DateTime now, int ms) { return now.Ticks / (TimeSpan.TicksPerMillisecond * ms) % 2 == 0; }
        // null = konec zkousky
        public static byte? Get(string id, double t, DateTime now)
        {
            if (id == "jump") { if (t < 4) id = "charge"; else if (t < 8) { id = "calib"; t -= 4; } else { id = "fly"; t -= 8; } }
            if (t >= (id == "lock" || id == "caution" ? 1.5 : 4)) return null;
            var s = new Snap { Ship = true, OpMode = 8, Gear = GearState.Retracted };
            if (id == "charge") { s.Spool = Math.Min(0.98, t / 4); return JumpLeds.Get(s, now); }
            if (id == "calib") { s.Spool = 1; s.Calib = t / 3.5; return JumpLeds.Get(s, now); }
            if (id == "fly") { s.Q = 4; return JumpLeds.Get(s, now); }
            if (id == "shield") return Callouts.ShieldLight(now);
            if (id == "hull") return Callouts.HullLight(0, t < 2 ? 1 : 2, now);
            if (id == "missile") return (byte)(Blink(now, 200) ? 56 : 0);
            if (id == "warn") return t >= 2.06 ? (byte?)null : (byte)(Sound.GearLight(t * 1000) ? 63 : 0);
            return (byte)(id == "down" ? 7 : id == "move" ? 63 : id == "red" ? 56 : 0);
        }
    }

    // Obrazek tri kontrolek podvozku tak, jak prave sviti na panelu
    class LedView : Control
    {
        int bits;
        public int Bits { get { return bits; } set { if (bits != value) { bits = value; Invalidate(); } } }
        public LedView() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        // bit: N 1, L 2, R 4 zelena; << 3 cervena; obe = oranzova
        public static string Name(int bits, int led) { bool g = (bits & led) != 0, r = (bits & led << 3) != 0; return g && r ? "oranzova" : g ? "zelena" : r ? "cervena" : "zhasnuta"; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Back); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            string[] text = { "L", "N", "R" }; int[] led = { 2, 1, 4 };
            for (int i = 0; i < 3; i++)
            {
                string n = Name(bits, led[i]); Color c = n == "zelena" ? Color.FromArgb(70, 220, 95) : n == "cervena" ? Color.FromArgb(255, 60, 50) : n == "oranzova" ? Color.FromArgb(255, 160, 30) : Color.FromArgb(48, 51, 56);
                int x = 8 + i * 34, y = i == 1 ? 3 : 15; // N nahore uprostred jako na panelu
                if (n != "zhasnuta") using (var halo = new SolidBrush(Color.FromArgb(60, c))) g.FillEllipse(halo, x - 3, y - 3, 24, 24);
                using (var b = new SolidBrush(c)) g.FillEllipse(b, x, y, 18, 18);
                TextRenderer.DrawText(g, text[i], Font, new Rectangle(x - 4, y, 26, 18), n == "zhasnuta" ? Theme.Dim : Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    // ---------- Zivy obrazek panelu: poloha kazdeho prvku a co dela ----------
    class PanelView : Control
    {
        public Func<string, string> Text2 = delegate { return ""; }; // id radku (BAT_ON) -> funkce, "" = nic
        public event Action<string> Picked;
        int state = -1, bits; string layer = "OFF"; // -1 = panel neni pripojeny, polohy nejsou znat
        public int State { get { return state; } set { if (state != value) { state = value; Invalidate(); } } }
        public int Bits { get { return bits; } set { if (bits != value) { bits = value; Invalidate(); } } }
        public string Layer { get { return layer; } set { if (layer != value) { layer = value; Invalidate(); } } }
        static readonly string[] sw = { "BAT", "ALT", "AVIONICS", "FUEL PUMP", "DE-ICE", "PITOT HEAT", "COWL", "PANEL", "BEACON", "NAV", "STROBE", "TAXI", "LANDING" };
        static readonly string[] knob = { "OFF", "R", "L", "BOTH", "START" }; // poradi na panelu
        static readonly Color Case = Color.FromArgb(19, 20, 27), Cell = Color.FromArgb(26, 33, 48), Line = Color.FromArgb(71, 85, 105), On = Color.FromArgb(147, 197, 253);
        readonly Font tiny = new Font("Segoe UI", 7.5f), name = new Font("Segoe UI", 7.5f, FontStyle.Bold), head = new Font("Segoe UI", 8.25f, FontStyle.Bold);
        readonly List<KeyValuePair<Rectangle, string>> spots = new List<KeyValuePair<Rectangle, string>>(); readonly ToolTip tip = new ToolTip(); string over = "";
        public PanelView() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }

        // "Stity: zapnout" + "Stity: vypnout" -> spolecny nadpis a kratke popisky k obema poloham
        public static string[] Split(string up, string down)
        {
            int a = up.IndexOf(": "), b = down.IndexOf(": "); string ta = a > 0 ? up.Substring(0, a) : "", tb = b > 0 ? down.Substring(0, b) : "";
            if (up == "" && down == "") return new[] { "nic", "", "" };
            if (up == down) return a > 0 ? new[] { ta, up.Substring(a + 2), up.Substring(a + 2) } : new[] { up, "povel", "povel" };
            if (ta != "" && (ta == tb || down == "")) return new[] { ta, up.Substring(a + 2), down == "" ? "–" : down.Substring(b + 2) };
            if (tb != "" && up == "") return new[] { tb, "–", down.Substring(b + 2) };
            if (down == "") return new[] { up, "povel", "–" }; if (up == "") return new[] { down, "–", "povel" };
            return new[] { "", up, down };
        }
        // true nahoru, false dolu, null neznamo
        bool? Up(int bit) { return state < 0 ? (bool?)null : (state >> bit & 1) == 1; }
        public static string KnobAt(int state) { string[] n = { "OFF", "R", "L", "BOTH", "START" }; if (state >= 0) for (int i = 0; i < 5; i++) if ((state >> 13 + i & 1) == 1) return n[i]; return ""; }

        const TextFormatFlags Mid = TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis, Left1 = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis;
        static void Box(Graphics g, Rectangle r, int d, Color fill, Color edge)
        {
            using (var p = new System.Drawing.Drawing2D.GraphicsPath())
            {
                p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
                using (var b = new SolidBrush(fill)) g.FillPath(b, p); using (var e = new Pen(edge)) g.DrawPath(e, p);
            }
        }
        static void Dot(Graphics g, Color c, int x, int y, int d) { using (var b = new SolidBrush(c)) g.FillEllipse(b, x, y, d, d); }
        void Side(Graphics g, string t, Rectangle r, bool? on) { TextRenderer.DrawText(g, t, on == true ? name : tiny, r, on == true ? On : Theme.Dim, Left1); }
        void Switch(Graphics g, int i, Rectangle r)
        {
            spots.Add(new KeyValuePair<Rectangle, string>(r, sw[i])); Box(g, r, 8, Cell, over == sw[i] ? Theme.Dim : Cell); bool? up = Up(i); var t = Split(Text2(sw[i] + "_ON"), Text2(sw[i] + "_OFF"));
            TextRenderer.DrawText(g, sw[i], tiny, new Rectangle(r.X, r.Y + 3, r.Width, 13), Theme.Dim, Mid);
            int th = r.Height - 82; TextRenderer.DrawText(g, t[0].Replace(" / transformace", ""), head, new Rectangle(r.X + 3, r.Y + 16, r.Width - 6, th), t[0] == "nic" ? Theme.Dim : Theme.Text, Mid);
            bool red = i < 2; var b = new Rectangle(r.X + 6, r.Bottom - 63, 24, 56); Box(g, b, 6, Color.FromArgb(9, 10, 11), Line);
            // horni nebo dolni pulka je vykyvnuta, bez panelu je packa uprostred
            var k = new Rectangle(b.X + 3, up == null ? b.Y + 14 : up.Value ? b.Y + 3 : b.Y + 25, 18, 28); Box(g, k, 5, red ? Color.FromArgb(200, 42, 36) : Color.FromArgb(74, 79, 87), red ? Color.FromArgb(240, 90, 80) : Color.FromArgb(120, 126, 136));
            using (var p = new Pen(up == null ? Theme.Dim : up.Value ? On : Color.FromArgb(150, 156, 166), 2)) g.DrawLine(p, k.X + 4, k.Y + 14, k.Right - 4, k.Y + 14);
            int x = b.Right + 5, w = r.Right - x - 2; Side(g, t[1], new Rectangle(x, b.Y - 2, w, 30), up); Side(g, t[2], new Rectangle(x, b.Y + 29, w, 30), up == null ? up : !up);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Back); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; spots.Clear();
            int W = Width, H = Height; Box(g, new Rectangle(8, 4, W - 17, H - 9), 16, Case, Line);
            foreach (int sx in new[] { 13, W - 21 }) foreach (int sy in new[] { 9, H - 17 }) Dot(g, Line, sx, sy, 7);
            const int lw = 196, rw = 112; int x0 = 24 + lw + 6, x1 = W - 24 - rw - 6, cw = (x1 - x0) / 6, rh = (H - 30) / 2;
            for (int i = 0; i < 6; i++) { Switch(g, i, new Rectangle(x0 + i * cw, 13, cw - 5, rh - 3)); Switch(g, i + 7, new Rectangle(x0 + i * cw, 16 + rh, cw - 5, rh - 3)); }

            // otocny knoflik
            string at = state < 0 ? "" : KnobAt(state); int cx = 24 + lw / 2, cy = 66; spots.Add(new KeyValuePair<Rectangle, string>(new Rectangle(24, 13, lw, 168), "ROT"));
            for (int i = 0; i < 5; i++)
            {
                double a = (-76 + i * 38) * Math.PI / 180; int lx = cx + (int)(Math.Sin(a) * (i == 0 || i == 4 ? 54 : 46)), ly = cy - (int)(Math.Cos(a) * 42); bool now = knob[i] == at;
                TextRenderer.DrawText(g, knob[i], now ? head : tiny, new Rectangle(lx - 24, ly - 8, 48, 16), now ? On : Theme.Dim, Mid);
                if (now) using (var p = new Pen(On, 3)) g.DrawLine(p, cx + (int)(Math.Sin(a) * 10), cy - (int)(Math.Cos(a) * 10), cx + (int)(Math.Sin(a) * 31), cy - (int)(Math.Cos(a) * 31));
            }
            Dot(g, Color.FromArgb(120, 126, 136), cx - 24, cy - 24, 48); Dot(g, Color.FromArgb(74, 79, 87), cx - 20, cy - 20, 40);
            if (at != "") { double a = (-76 + Array.IndexOf(knob, at) * 38) * Math.PI / 180; using (var p = new Pen(On, 3)) g.DrawLine(p, cx, cy, cx + (int)(Math.Sin(a) * 20), cy - (int)(Math.Cos(a) * 20)); }
            for (int i = 0; i < 5; i++)
            {
                bool now = knob[i] == at; string t = Text2("ROT_" + knob[i]).Replace("Obrazovka: ", ""); int pz = t.IndexOf(" ("); if (pz > 0) t = t.Substring(0, pz); if (t != "") t = char.ToUpper(t[0]) + t.Substring(1); int y = 98 + i * 16;
                TextRenderer.DrawText(g, knob[i], now ? name : tiny, new Rectangle(26, y, 38, 16), now ? On : Theme.Dim, Left1); TextRenderer.DrawText(g, t == "" ? "–" : t, now ? name : tiny, new Rectangle(64, y, lw - 42, 16), now ? On : Theme.Text, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
            Switch(g, 6, new Rectangle(24 + (lw - 130) / 2, 184, 130, H - 184 - 17));

            // kontrolky a paka podvozku
            int rx = x1 + 4; TextRenderer.DrawText(g, "KONTROLKY", tiny, new Rectangle(rx, 14, rw, 14), Theme.Dim, Mid);
            string[] ln = { "N", "L", "R" }; int[] lb = { 1, 2, 4 }, lx2 = { 0, -26, 26 }, ly2 = { 32, 62, 62 };
            for (int i = 0; i < 3; i++)
            {
                string n = LedView.Name(bits, lb[i]); Color c = n == "zelena" ? Color.FromArgb(70, 220, 95) : n == "cervena" ? Color.FromArgb(255, 60, 50) : n == "oranzova" ? Color.FromArgb(255, 160, 30) : Color.FromArgb(48, 51, 56); int x = rx + rw / 2 + lx2[i] - 11;
                if (n != "zhasnuta") Dot(g, Color.FromArgb(60, c), x - 3, ly2[i] - 3, 28); Dot(g, c, x, ly2[i], 22); TextRenderer.DrawText(g, ln[i], name, new Rectangle(x, ly2[i], 22, 22), n == "zhasnuta" ? Theme.Dim : Color.Black, Mid);
            }
            var gr = new Rectangle(rx, 100, rw, H - 117); spots.Add(new KeyValuePair<Rectangle, string>(gr, "GEAR")); Box(g, gr, 8, Cell, over == "GEAR" ? Theme.Dim : Cell);
            bool? gu = state < 0 ? null : (state >> 18 & 1) == 1 ? true : (state >> 19 & 1) == 1 ? (bool?)false : null; var gt = Split(Text2("GEAR_UP"), Text2("GEAR_DOWN"));
            TextRenderer.DrawText(g, "GEAR", tiny, new Rectangle(gr.X, gr.Y + 3, gr.Width, 13), Theme.Dim, Mid); TextRenderer.DrawText(g, gt[0], head, new Rectangle(gr.X + 3, gr.Y + 16, gr.Width - 6, 28), Theme.Text, Mid);
            int ty = gr.Y + 50, by = gr.Bottom - 10; Box(g, new Rectangle(gr.X + 18, ty, 12, by - ty), 8, Color.FromArgb(9, 10, 11), Line);
            int hy = gu == null ? (ty + by) / 2 - 16 : gu.Value ? ty - 1 : by - 31; Box(g, new Rectangle(gr.X + 8, hy, 32, 32), 14, Color.FromArgb(150, 156, 166), Color.FromArgb(200, 205, 212));
            Side(g, gt[1], new Rectangle(gr.X + 46, ty, gr.Width - 48, 32), gu); Side(g, gt[2], new Rectangle(gr.X + 46, by - 32, gr.Width - 48, 32), gu == null ? gu : !gu);
        }
        string Hit(Point p) { foreach (var s in spots) if (s.Key.Contains(p)) return s.Value; return ""; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            string h = Hit(e.Location); if (h == over) return; over = h; Cursor = h == "" ? Cursors.Default : Cursors.Hand; Invalidate(); if (h == "") { tip.SetToolTip(this, ""); return; }
            string t = ""; Func<string, string> f = delegate(string id) { string x = Text2(id); return x == "" ? "nic" : x; };
            if (h == "ROT") foreach (var k in knob) t += (t == "" ? "" : "\n") + k + ": " + f("ROT_" + k); else t = h == "GEAR" ? "Nahoru: " + f("GEAR_UP") + "\nDolů: " + f("GEAR_DOWN") : h + "\nNahoru: " + f(h + "_ON") + "\nDolů: " + f(h + "_OFF");
            tip.SetToolTip(this, t + "\n\nKlikni a změníš to v tabulce.");
        }
        protected override void OnMouseLeave(EventArgs e) { over = ""; Invalidate(); base.OnMouseLeave(e); }
        // vybere radek pro soucasnou polohu
        protected override void OnMouseClick(MouseEventArgs e)
        {
            string h = Hit(e.Location), at = KnobAt(state); var c = Picked; if (h == "" || c == null) return;
            c(h == "ROT" ? "ROT_" + (at == "" ? "OFF" : at) : h == "GEAR" ? (state >= 0 && (state >> 18 & 1) == 1 ? "GEAR_UP" : "GEAR_DOWN") : h + (Up(Array.IndexOf(sw, h)) == false ? "_OFF" : "_ON"));
        }
        protected override void Dispose(bool all) { if (all) { tiny.Dispose(); name.Dispose(); head.Dispose(); tip.Dispose(); } base.Dispose(all); }
    }

    // ---------- Lodni denik ----------
    class Diary
    {
        public static string FilePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "denik.csv"); } }
        public string Target = FilePath; public bool On = true;
        public long Earned, Spent; public int Jumps, Landings; public TimeSpan Played;
        Snap p; DateTime last, moneyAt; long money, pending; bool known, landed; string from = "";
        public double PerHour { get { return Played.TotalMinutes < 5 ? double.NaN : (Earned - Spent) / Played.TotalHours; } }
        void Row(DateTime now, string what, Snap s, string note)
        {
            if (!On) return;
            try
            {
                bool isNew = !File.Exists(Target);
                using (var w = new StreamWriter(Target, true, new UTF8Encoding(isNew)))
                {
                    if (isNew) w.WriteLine("Čas;Událost;Loď;Místo;Zůstatek aUEC;Poznámka");
                    var f = new[] { now.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), what, s.Name, s.Place, s.Uec > 0 ? s.Uec.ToString(CultureInfo.InvariantCulture) : "", note };
                    for (int i = 0; i < f.Length; i++) f[i] = "\"" + f[i].Replace("\"", "\"\"") + "\"";
                    w.WriteLine(string.Join(";", f));
                }
            }
            catch (IOException) { } // otevreny v Excelu
            catch (UnauthorizedAccessException) { }
        }
        public void Death(DateTime now, Snap s) { Row(now, "Smrt", s, ""); }
        public void Tick(Snap s, DateTime now)
        {
            Snap o = p; p = s;
            if (s.Actor && last != DateTime.MinValue && (now - last).TotalSeconds < 5) Played += now - last;
            last = s.Actor ? now : DateTime.MinValue;
            if (s.Actor && s.Uec > 0)
            {
                if (!known) { known = true; money = s.Uec; }
                else if (s.Uec != money + pending) { pending = s.Uec - money; moneyAt = now; }
                else if (pending != 0 && (now - moneyAt).TotalSeconds >= 2)
                {
                    if (pending > 0) Earned += pending; else Spent -= pending;
                    Row(now, pending > 0 ? "Příjem" : "Výdaj", s, pending.ToString("+0;-0", CultureInfo.InvariantCulture)); money = s.Uec; pending = 0;
                }
            }
            if (!s.Ship) return;
            if (o == null || !o.Ship || o.Class != s.Class) { landed = s.Landed; Row(now, "Nástup do lodi", s, ""); return; }
            if (s.Q == 4 && o.Q != 4) from = o.Place;
            if (s.Q != 4 && o.Q == 4) { Jumps++; Row(now, "Kvantový skok", s, (from == "" ? "" : "z " + from + " ") + (o.Dest == "" ? "" : "do " + o.Dest)); }
            if (s.Landed != landed) { landed = s.Landed; if (landed) Landings++; Row(now, landed ? "Přistání" : "Vzlet", s, ""); }
        }
    }

    // ---------- Signatury ----------
    static class Signatures
    {
        // zaklad jednoho kamene, shodne ve dvou komunitnich databazich (prosinec 2026)
        static readonly object[] table = { "Quantainium", 3170, "Stileron", 3185, "Savrilium", 3200, "Ouratite", 3370, "Riccite", 3385, "Lindinium", 3400, "Beryl", 3540, "Taranite", 3555, "Borase", 3570, "Gold", 3585,
            "Bexalite", 3600, "Laranite", 3825, "Aslarite", 3840, "Titanium", 3855, "Tungsten", 3870, "Agricium", 3885, "Torite", 3900, "Hephaestanite", 4180, "Tin", 4195, "Quartz", 4210, "Corundum", 4225, "Copper", 4240,
            "Silicon", 4255, "Iron", 4270, "Aluminum", 4285, "Ice", 4300, "drahokamy pro ruční těžbu", 3000, "ložisko pro ROC", 4000 };
        public static string Find(int v)
        {
            if (v < 1000 || v > 200000) return "Zadej číslo ze skeneru, třeba 3185.";
            var hit = new List<string>(); string near = ""; double best = 0.004;
            for (int i = 0; i < table.Length; i += 2)
                for (int n = 1; n <= 25; n++)
                {
                    int want = (int)table[i + 1] * n; string t = table[i] + ", " + n + (n == 1 ? " kámen" : n < 5 ? " kameny" : " kamenů");
                    if (want == v) { int at = 0; hit.Insert(n < 7 ? at : hit.Count, t); }
                    else if (Math.Abs(want - v) / (double)v < best && n <= 12) { best = Math.Abs(want - v) / (double)v; near = t + " (" + want + ")"; }
                }
            return hit.Count > 0 ? string.Join(" nebo ", hit.ToArray()) : near != "" ? "Přesně nic. Nejblíž: " + near : "Tohle číslo žádné rudě neodpovídá.";
        }
    }

    // ---------- Casovace rafinerie ----------
    class Timers
    {
        public class T { public int Id; public string Name; public DateTime End; public bool Told; public int Total = 60; }
        public readonly List<T> All = new List<T>(); public event Action<T> Due; int next = 1; readonly string path;
        public Timers(string p)
        {
            path = p; if (p == null || !File.Exists(p)) return;
            foreach (var l in File.ReadAllLines(p, Encoding.UTF8))
            {
                var f = l.Split(new[] { '|' }, 3); long t;
                if (f.Length == 3 && long.TryParse(f[0], out t) && t > 0 && t < DateTime.MaxValue.Ticks) { int tot; if (f[1].Length < 3 || !int.TryParse(f[1].Substring(2), out tot) || tot < 1) tot = 60; All.Add(new T { Id = next++, End = new DateTime(t, DateTimeKind.Utc), Told = f[1].StartsWith("1"), Total = tot, Name = f[2] }); }
            }
        }
        void Save()
        {
            if (path == null) return;
            var l = new List<string>(); foreach (var t in All) l.Add(t.End.Ticks + "|" + (t.Told ? "1" : "0") + ":" + t.Total + "|" + t.Name);
            try { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllLines(path, l.ToArray(), Encoding.UTF8); } catch (IOException) { }
        }
        // "1:30" = hodiny:minuty, "45" = minuty
        public static int Minutes(string s)
        {
            var p = (s ?? "").Trim().Split(new[] { ':' }); int h, m;
            if (p.Length == 1 && int.TryParse(p[0], out m) && m > 0 && m <= 20000) return m;
            if (p.Length == 2 && int.TryParse(p[0], out h) && int.TryParse(p[1], out m) && h >= 0 && h <= 300 && m >= 0 && m < 60 && h * 60 + m > 0) return h * 60 + m;
            return 0;
        }
        public void Add(string name, int minutes, DateTime now)
        {
            name = (name ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim(); if (name == "") name = "Rafinerie"; if (name.Length > 60) name = name.Substring(0, 60);
            lock (All) { if (All.Count >= 50) return; All.Add(new T { Id = next++, Name = name, Total = minutes, End = now.AddMinutes(minutes) }); All.Sort((a, b) => a.End.CompareTo(b.End)); Save(); }
        }
        public void Remove(int id) { lock (All) { All.RemoveAll(t => t.Id == id); Save(); } }
        // co dobehlo, zatimco byl program vypnuty; davno hotove a uz ohlasene se uklidi
        public List<T> CatchUp(DateTime now)
        {
            var due = new List<T>(); lock (All) { All.RemoveAll(t => t.Told && (now - t.End).TotalHours > 24); foreach (var t in All) if (!t.Told && t.End <= now) { t.Told = true; due.Add(t); } Save(); } return due;
        }
        public void Tick(DateTime now)
        {
            var due = new List<T>();
            lock (All) { foreach (var t in All) if (!t.Told && t.End <= now) { t.Told = true; due.Add(t); } if (due.Count > 0) Save(); }
            foreach (var t in due) { var h = Due; if (h != null) h(t); }
        }
        public static string Left(T t, DateTime now) { var d = t.End - now; return d <= TimeSpan.Zero ? "hotovo" : d.TotalHours >= 1 ? (int)d.TotalHours + " h " + d.Minutes + " min" : d.Minutes + " min " + d.Seconds + " s"; }
    }

    // ---------- Druha obrazovka: maly web jen pro cteni stavu ----------
    class WebScreen
    {
        public const int Port = 8377; public string Key; public Func<string> Data; public Action<string, Dictionary<string, string>> Command; public Func<string, Dictionary<string, string>, string> Act;
        TcpListener srv; public int Listening;
        public static string NewKey() { var b = new byte[9]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return Convert.ToBase64String(b).Replace('+', 'a').Replace('/', 'b'); }
        public string Url(bool lan) { return "http://" + (lan ? LanIp() : "127.0.0.1") + ":" + Listening + "/?k=" + Key; }
        static string LanIp()
        {
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var ip = n.GetIPProperties(); bool gw = false; foreach (var g in ip.GatewayAddresses) if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) gw = true;
                    if (gw) foreach (var u in ip.UnicastAddresses) if (u.Address.AddressFamily == AddressFamily.InterNetwork) return u.Address.ToString();
                }
            }
            catch (NetworkInformationException) { }
            return "127.0.0.1";
        }
        public void Start(bool lan, int port)
        {
            Stop(); var l = new TcpListener(lan ? IPAddress.Any : IPAddress.Loopback, port); l.Start(); srv = l; Listening = ((IPEndPoint)l.LocalEndpoint).Port;
            new Thread(delegate() { while (srv == l) { try { var c = l.AcceptTcpClient(); ThreadPool.QueueUserWorkItem(delegate { Serve(c); }); } catch (SocketException) { } catch (InvalidOperationException) { return; } } }) { IsBackground = true }.Start();
        }
        public void Stop() { var l = srv; srv = null; if (l != null) l.Stop(); }

        void Serve(TcpClient c)
        {
            try
            {
                using (c)
                {
                    c.ReceiveTimeout = c.SendTimeout = 3000; var ns = c.GetStream(); var sb = new StringBuilder(); var buf = new byte[2048];
                    while (sb.Length < 8192 && sb.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0) { int n = ns.Read(buf, 0, buf.Length); if (n <= 0) return; sb.Append(Encoding.ASCII.GetString(buf, 0, n)); }
                    var line = sb.ToString().Split(new[] { '\r' })[0].Split(new[] { ' ' }); if (line.Length < 2) return;
                    int q = line[1].IndexOf('?'); string path = q < 0 ? line[1] : line[1].Substring(0, q); var a = new Dictionary<string, string>();
                    if (q >= 0) foreach (var kv in line[1].Substring(q + 1).Split(new[] { '&' })) { int e = kv.IndexOf('='); if (e > 0) a[kv.Substring(0, e)] = Uri.UnescapeDataString(kv.Substring(e + 1).Replace('+', ' ')); }
                    string k; string type = "text/plain", body = "Chybí klíč. Otevři adresu z MEKTOS celou, včetně ?k=..."; int code = 403;
                    byte[] pic = line[0] == "GET" && (path == "/icon.png" || path == "/favicon.ico") ? Program.Data("ikona.png") : line[0] == "GET" && path == "/znacka.png" ? Program.Data("znacka.png") : null; // ikona neni tajna, klic nepotrebuje
                    if (pic != null) { code = 200; type = "image/png"; }
                    else if (a.TryGetValue("k", out k) && k == Key)
                    {
                        code = 200;
                        if (path == "/" && line[0] == "GET") { type = "text/html"; body = Page; }
                        else if (path == "/data" && line[0] == "GET") { type = "application/json"; body = Data(); }
                        else if (path == "/sig" && line[0] == "GET") { int v; string t; a.TryGetValue("v", out t); int.TryParse((t ?? "").Replace(" ", "").Replace(",", ""), out v); body = Signatures.Find(v); }
                        else if (line[0] == "POST" && (path == "/checklist" || path == "/timer" || path == "/timerdel")) { Command(path, a); body = "ok"; }
                        else if (line[0] == "POST" && (path == "/pip" || path == "/power" || path == "/mfd" || path == "/sw") && Act != null) try { body = Act(path, a); } catch (Exception ex) { Program.Trace("tablet: " + ex); body = "Povel se nepovedl."; }
                        else { code = 404; body = "Nenalezeno"; }
                    }
                    var by = pic ?? Encoding.UTF8.GetBytes(body);
                    var h = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + (code == 200 ? " OK" : " Error") + "\r\nContent-Type: " + type + (pic == null ? "; charset=utf-8" : "") + "\r\nContent-Length: " + by.Length + "\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n");
                    ns.Write(h, 0, h.Length); ns.Write(by, 0, by.Length);
                }
            }
            catch (IOException) { } catch (SocketException) { } catch (ObjectDisposedException) { } catch (UriFormatException) { }
        }

        public static string J(string s)
        {
            var o = new StringBuilder("\""); foreach (char c in s ?? "") { if (c == '"' || c == '\\') o.Append('\\').Append(c); else if (c < 32) o.Append(' '); else o.Append(c); }
            return o.Append('"').ToString();
        }
        public static string J(double d) { return double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("0.####", CultureInfo.InvariantCulture); }

        // Cislice: pismo Share Tech Mono (Carrois Type Design), licence SIL OFL 1.1, viz LICENCE-TRETICH-STRAN.txt
        const string Pismo = "d09GMgABAAAAADNkABAAAAAAicwAADMHAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAGx4cgTAGYACEVAhCCZZvEQgKgeJggcNgC4M4AAE2AiQDhiQEIAWEGgcgDIELG313JWPcDe9xQBPauhqJEDYOyJ7hWfb/34+Tw9rVAP4LZTlKI2tr6A2mgZ6zoi3sVskL3lV0jKQl8nknzClKThYr/pBwPMr8XOMb1Sc9aqVnbah016Kfh3GjTSM6O5gFRqQfQ2bBeiAWJIn0xCqV/FGaLVjRZ0cbCreCS91cefOAX53FifzNxlTni4xThc/AtpE/yck7QNvsAKOxiDxQQlRaDFRASuGQEI4yscDMlWu3OV2F00W0rPp/VW7fMfeR8vDP/er+N1E8YCMwWgHU2huAFWArFg2yZwmXS/f/qDNfQVNAzwSJJVvmGCg5Vj/x2G5/GMZSDmIos2sChEhVXnQUXZYOy+P36dIZrWT4I3WVq4YWJK2BlRj6hHXt6d3rA9QCdsS9gbgN+P/q/LpPerJkmWQMgZ3kA4CH41nibvn025RztiuoaMaqZlZmVlVXA6OBYa1/Xdznt7fojFMoWGYN4pxRjBIc6+Fobc3wba+Cxxdvogae0peOiCyur3ZSKd7w/2jrZ0UJnuaG98VmEPuCZg2VBM2sFTVFna46GVxhbux9oI2bNBM1dWnSMZfl/PAR1FPFq6Jnm5Ei6NwKsIGaaOLxeryqbmhBunYJX/l3oaOhh1q3vzdVa/9bAkxOlCOdKUfqQioqko6xqe6KZvF292P3LxYgsFiCAINIUEcjUDYISD4qjI3FApwlRGmgQI/ShUzJOYGgU0zVVSlUKXW+6roUKrlzW7sp6rvG1PstoVhwZiMCUcPaIoNZ0a74EKysvjj/68/Y/I5FqeePcmnhUFoeCuK2n70rK5Fmdv2vJzqBiA6BR/BA5PSrjxJAAIAwZGSIdtdgA0IEAABgehoCAGXPVFqoWPyyvaYhNO48nc1uqmppR/4HA1c5Wef1AFEpDXFxJhJPkIBlMgQC0fIBIpQ+yHTphWSh7UZGSaUZWGG3HmAplDFzIUUJsiSmDuKRzIGANNsAVNCSFRAIQN6InAAAshURC6IkFYCsBIYWCLcvRTE3CI8cRkABSKiuutIDwNrt3X3JFwUQv+EHAKDRgASUEo8qYjwjIBRJHpqAOj91kfiyzDaN+EyscRP5GvmGFh+64SmkYRI+hj/RntOXVKVG+wrsrDQCUludRXvGhXbot37IvKfvAQrbfGo6gP/n/6X//fPJ7XxzB5p1UAn7+HD2y5sBgGQAoHUfgLgBoyMuxAL/twHSWputd85194zaaZdhN6y21wZjVtnisosu2egulHARokTDwMLBo6AC0dAlSsHFwycglC5DpizZthuxw2PjXsihppFPx8jEzMLBycWtWKkaXj51GjRq065Dpx5b3baN30nrnHHeWRPueOC5D/Xb74p97nvpkZuGLPfETB9Y4allZjhgiUFLbRIsQKBQQUKEiRQvRqw4ZAREJGgJ2BiYOFiuSSIhIpZGKlU9hVwySnJ5VLQK6UEM7KxsYAVKeJQpV6XCBZVaNWnWokutbsmq7bHbEUcdZhRYCITVWx0f0vA903arzHn5rYuIyFyBA4Hv4ihJT4m/T/F+nyIXZ3ayvFT5LiK0+2/cQDWzqfMe/ARe2bAHYQ4NBOb5skFAc/ExweFTv+Ptq9Fs9OZz9OZd+VF8+Sp62uTETTZ0kyXVGv3dnJ1v6YKvcSfsBIt8TNFS5UP3JFbJGZsXM5txV+TqLZBTSg6ylAx8GRcpNUhoJFi7uVB8FVES8CQ47xOUNzDMm9e8qjIoFjvG705E7vqRqS89CKrM//+sWj3pruDwOuZXrnuToqVKuH0bB+YEkqjyvLgCmvs9hFqIJ2vsMwGLdYhyKUrlOlGpi2iIwYUCzv6xK3V3lDancj0PF9dn0OsxOAp7XtHENyveY1sIk1mpD9b8MbfUheZaCmCkyZOYn2l1w6usVc+Q/HiCpn6aCwDLFQlRmPJ9MJJvonfm057nERGqaL3h947+hhhOFkRCPmnquickJKIL+BqivoYEXnXqGKF/7KpSF1eamFV+luNTYuUcnr6Lleth2mhvaOyHnGZzXsenb/d+511V3jxDRdJ6LyfrQlARSCwJkxAaaniAaAS0MyH1j1XFZcIaygd1GU69/UJPHldFhGsW4tREyAkRuAo5+imf3rvZCuQ2hAieevIUvQVyrNQQnXeRRIJGBBKwgsiDMlT8dotVzLxD+blmvX3+2neXUkOBiny/oUSlX1JxgvQ4SfockwGnyJDzyIjTZMwZMuH8zilWYFkbEzCDKcxxQRacIEtOkppj0nCKrDiPrDlNNpwhO5w/sAvdsSWyNzzjcg3sXR3oW6bAdgHVvo+KbE5OHxfIAaSJVB217tD8VP6Vnc4n7zvU/6K04yCFtlcE0440YpU/cAzd5FE5qa/Eh3AEsg6ti371oPoFAHh9zw7rsS/3Gk6hO5rw2AleGT9cSWdoz91pOK/XDhVdrSMvUIXbbarVCKghG3tcPkwsJTrFqfN3d0ZCf+6pPL3XcAlQweqF8vL43F+UI5HulJuzFldBtfdHYQkYEfHzQB7Zvo4/xWN97tZEWB+m4NyShio15nm0cYY5Rlh2MKIXLyOY54ZkNzfXm79zzLJzyYnf2ZnsxjjYuDt0huEYoZtAYaVZK4+5MZlH1HtYaTfnrBGBgzSqMlCrWXRfWXTkNJLrWlS8GCrI32l3Do+qbvoxEsryGLAjNBS7LRKYl7Q5Et/GVnfMu8y9X00odfs9/RjzeFoVe8nSaiWjMIGudkfdy35hOezmFI/2Y/s9HqzVWOf4TcxSU1v3fbF/VPPQ6lWRR0zr6tN/ApdGMPUZXFmZZwiUlZWb5TCYLfttvta6IFD4ydYkK2iHpPpeHFRTXdYBhu+LieUh6+hTJt+xQ+dNbfjEH3upCCo798rwtpZkcIsLrz3lwAz0GIPyqVLtabp/3sTeHlTQm58zlt/VlYuNbK8L1cjUalzqQkeB7gCKfrZiz2HvD3pkEkHBcoirh8BzsKBD5CKCpHoIGg7WAizXIUhfD8HAwUaA5yYEmeshWDjYCkjchiB7PQQHBzsBjrsQ5K6H4OE44QWsiVmO+FGPqg80+QNEiB3AkOwDSYoDpDqgNsEV6TUkw0EyHSTLQbJrhByHkOsQ8hxyso+idvGhSA5/6eoP8vrLH28lFQ4B6bSYukl+xIsjJ7VxM2vxUXUAmaSGRMc/VylJ21RmWkAsHSAMWMWBnJdSsabRz4bWsZjb0hKVffH47M6WUX5LljZxGZJrIiMnWpS2kW6dbcfDBkxBiW0EADXO0X6+5fvcAsXqwuvDLEXJRmqV/b4iliNIdTKxtlhpszgOOdQKu9VsP4zwpRFeZEfWOZ6I1pn9vr4xIxpRudDGtnBzs8YUXGjG05FR6LNvJxHfiNaZ/XYXIxmV2bFRHBUrF415puXCapVl6v4yKtkYNtow4+XmOIybclQ6jS1j66JUJo7y+qwoudTGuN8XhRkjLxE7CU99yJXz/WBQJ/1epIfO9SLmoMdBwk0S9OqEzeYey2OEnuwBJjPq2pgs03LIpzbDudvt94ac1Nrj8JH0MEzEz8ORrVQuXKXIHrncOc2Zzv1ZuHhkq5wafdIDa/P0uobrlnPugxODToldJ3AirZjHg9ke/8nErsDfqafItW9Gqk8wT1C3g9KBncg9Df7/749wZLRO8XcZmF9q/pU3Wv1FjK2UDDI1lBCMfLqyqWWHJYik4kB55mPLHQIaT+giL2U3WfGoagIjhHoLomxnl2+gwlqUgOeLh1HVhqMPcbfLgiQXMnV7kgKLKmJUXyg2xuksQnGkNLtJpciUChEhU4SRfeByWEEIEHUsgSQYzmAJ4GvTSCBKQigXtaaEl1Q2WvalFJlS2rk5wp7LvkRZVZbMtXnCjtK9pBnyvqp4NIQ8zEmGS5er64nG22tK310NbFeri0Q1SQXDBNlfmrVqSaSCUipmQRGKvjRH1QLLg1I1cah/VMfonm02JaZtVpT6fOUviLzU0yTRX4Ad+MsZK7aBMXTAEgTWWWeeCzhWqFCMtkUa3Z2nckZzZddb8/rduZZqA/KVROVMr2VI+BiGQKivicVIBu2OJGwRM8GIVkWS4SxTaizrCA1kSaqM9PRJN4oUvY+Il2yfKfC5GAfXiKjcSgNpwIv3yjKaxDxOZ75LSSMqjYvGMz+rHYFRE4tFGMK8C1lYkmDjwowOpijisrKpJPhoRaiO0cH0n3z0jOfLF48WxfFuwHt0CExqvCntLxaF8EK8Oa+TqaZVRUBPgKZ6u1PiY3CT3jVUpZDhoYP0DC+6TCFSgVqRCqRmr09+13Bb7A1WTiUh+HsWFU56H1jaZGv8jGVZnjO2ReaqBeruHfKkxggFgA5QhM/4VyslyBSSSjApIGLj0Mu/kp0oNUIIHL5fFEe49r/0bA17aJJGB79fo9weUvdqWRUqRuqF7oAiO6VcRKJxAqcsARjK/6Lo9FYSUtPnVBx35Co7UxgP/kkFokD5w1bAUThqcKKTtvGFUaFqEUzgwz/bXdRfZhxJU1bU84ooX0gvUYNr37EB6nDt9UTwFIVUS/IXllKvUFB36AsKQcjyoIZ7v49LdIx+17PNpsK0zYJUn68qCiI/ufGmjNfKB+uTrvcBLVqfsqyuXkiTrOqMgjCkBxFkayCaG9S+gyK1edRrc/0g0nMnOGxbvfU7JQH6QBP7Pnt2o6SazUEN4o6EtiGYlIOWFFQ2cbEzaegYDMksogZvnTrLcMI2DELo9chE25hSDTGiVVjmUihYp9T81lFed6g+0A1gSCPk4R4nRrDCuJHnejzD+dHux72SZMhY8T8FlLJFYTSJ2W+7Uzlw/M6vqmTrX4h/EiMZgQ9+4I/8Yw1tvv+pdx/qoZi9GJtlEa3paxoDEs0eDb+4zkxdpNnJQ+wGxausDyehL/fTGfX8lpa4M/czRSBh3WlpbxYh7B6VkBekvLhDipjHNjmRaqo0zwh1w10Yuq9h4X5+8VMA3yi2d2k4OdLejdmbmwGBiH1n1CX4ulzBZyBXopMgCh64txKDqpKGiFuuzsuFoY0I6XBYEVr5GRz2ZEaNeR7oyCtZE5sn1lt8yXbJuJUen0HjPCBIV7HCautSZWNFO6PNAK5J8V9KIENT9Gg4MOIiPh5A9eyKL87arSRIGIglYlLj4adiD9gQH9fnpmtXAO56lXUZvQekJOKLvuzm7T7Y/pzaZwlz6sh9dIVv8YQcqUGGKktMUswrG/W/dmYYlD9zZfsXrtQ/YQN8AHJRERCL/C9WcrWoatH+HzpdJzQJoXmgGSxN4A3hVr6yLETJcduY5l9G4lf4IQhDnOd3ZGr4soJi/sz0og2s2364F6PhnL24GSPShAlcFZYmKe3jN1US8uLGEYJUzW74I9IWnOMKhOZaYfDCYVSlvTUPefFl3bW+8x+Va67s6N7YivrG7YSSYvICYm6PhopJewTu69z8QOMV7sSZP7UDtjKg/MevS0KQgZmljI/DEVaM0oYNxbMKLbIBbSqDW1M/j1P/3EH2nBR/587ZLuM6tGm3+iAoWni0MzNAE7xXHXI8gYyhE/IiDO9oE5qvW7trHlO91jX/IPWG0lyKD5BrxQI/yI6i4qrSpz3G9ImWcsJYku2HzD3UE2D5tA4F/9KH86evGCK68MLwR3r+ss/kXlt80vCRbBMi4A9ognIFi+5pYBeSBKSQja4Ux63eKRrrhNcsgdU8lfciL5RKziW9gA2g8BnlxDjecxsJGlCDOmmme3jJkAdCzTw5aPKS4A7RdELEORdaS95PV/nPpv7AqDftKOuoa+9Ex64JF/MoWm+ZZZ4lxF/TzW+3ettb1hf/tJ2ztA9fVTS1lzS3ey6V++76KasiV/PNsDk2zASbx2al30UT+onO226d304lSsxx35k149vflWvjQ9y+7WYqJTksKSgpLJmSqaIFxb6PAWPexwbRWCA3qO4fTUYoKnVGBDrkH2F1RFgIZWFBZ3g4OrA1PTIsdMvaAmYX3f+lh45yjtqOTIh1h7BfrNQtwf+zRPck6nPqFUf3zLyb+cb84tt+v6so35ZVWKtIdLgrjtJZbW/bwPV0Q2hQN33G//0sEauJf7fEBvvgEptj2LCBOQkOg5PMDYZhJm8xHYwJjxUaNcEFNqi0YhOGN08oZTBhxek73dy9+/6r7uIC6zz7gW76XNYAS8RaCz7OnazJgrJSS5KfdkKdfy9vmXtyQvfHl3Uf/ftHZ/Tz8U/MU7puqCA045FhSneXJpG+SJVJFMrMn2Uvu03o+b0xNqUFeawQ+yjb4Tdq788mhN1uuWF9ucpXDmh/6wH+7jxlQ79DcF+wTqNkf1qQ7NaF69z/ujn4+ayVpk8X2FpQafLDpLcp0opKa75E3Tp0Bxpb0sI/VDfaSmyOOkMHcxJ8vQ36Mxbcg0A6/A7eBW755bQPFlWPSWl3Jlo/NqT7Qcl3Vs9gp8G/zFRjrlnsN3YmbbX4h7e0tVv8I6Nt1JDPAbQ64gQbL5DzjKKR5FCFlLXbN4KWoxLxN4ifEnrCp6bq2jxDacK3rye9FZHz1TThpa+QV6a/ZVDIjCjiNZCOEUoMYLuW46upR7ZdVihg1/syWcPL/lEe0j7dtnXoP022miTkiRIPLZg7Ycsjqh3yntIbztUdnZm2YIluyeb0/qO63EKVaIFYXOBDlFwtgQ02X7TDfwG26y3t9q10Vju2nZXAWph483U+GV6rY17tdq3s4iwOLlu2t6Bg0GBAChlJTxmlJzj8/rvvb0Wbi7RUVD5Ad6TSWW0BbawEVof4tG10p/ioX4BUfVfAyiIZHjFszO+aAeylUfONFquS81nruGGtYbyV/mF9RqA4PNbBBCeZ3J55mI5YEnEHWGCVVVVI+Mw6YMIq6eVHVsEBFlihbmmU2PzjcbX/wmZMOHuqBqrsoxM9pHCSjNRLn9BTWot0MpuO2qqhT8xOWll2qG6Lpbzph7YfSreZD9RX9gTRPtYc766Yn5DmLT7VrUkkxMmwRoBYV/SvYRnnKp0xhH/0sDOaEMxa8/OhJpbLoM7Rx29eNVMEWpiboZWOIsj2C7qZpM0o1/+DbZ5FjCGKiD1EV+/Gu32L7N5Fnrt3jHh8RVXRssjZKt+wbP3a4X3P/YvbdXiaebbHV8WdP971LrL3LYrk8QpymEjsIDaJM8mdZp3rSK3naPu4GzvNOJvIPLEH3Lte7iCyolQqWUFEoapQp5TSPmHUQeVcYaVqgBWslRcWdt7xJKuqdC72r1NvJYQkjtBzejkFV0mp8pQRqSRsvcZ4HSqCHNf98JsnXIbToodP/hnyTmf3MS3gG9DCzBTevVVs9Z650LJo7jJoLpMRRDduepmt11XZGg6Ddj7H2fzaOm/DfjNO9S6ePbveS5Er/qjNoO95VJRdCw74ilwOdaLa5SiaZ7NA9koX4Zt1wUWkk0pwL20zg8DYTPuucc5RQo/UrtPZ+fkFRsO8MAi0MMehtZ5GYgxRyrhM054R7rPFia28uyiZ9RiAEywbrut9ZXUTG90eB00BUFvaWBaecrCVFlm+DdpW1gclQnAZDMFu8SbeBmgw43GtWWl/CL1mZGNpOCnj0FIEqEonKPJOPz4HWWxqc4rRblaqIxaG/GEsXMy0gHnh2dSqDky8ecLlWYyQzQb7qAlUJe0XZBfs5+ZMuMvdy2Ohb/atgb7dJzXtzYLMUX0ZX9CvSuqeaiV0+cscKrvxx19xUPWvhD51I7aSfCrwxNEiv1t9e5AC8SbeFmi59OSz57Af7h891nDo+gSvbtUUI4KfFnn6wK3R/8UthPYyu6Zw6xhB2lvBc1DuFpPX7OOgqUFUX0jLoyFZRvxO2gN7ze8Fu6fwXwtluiLp7+Lb4fecleMhbeWU3fgB3S2rZ/SRhcCk2cBXFqYE0djTq5UJn56NWVL1SGUTPqfE9lXqc8Jz7LEmg9QyYPEiCHgNEqLTSPWamdosvDJRZpKrEPRVMDVfaSD/k2odByXv/jGdt9mqSpc6qAlrjJ2+/Hmlyqm448koo1pnuWhTa40o9g7RO1QSQi3XQENXCkEho0xXMro/HZee9wltgIKjDNA+uRoQNFNQCS10favGyD6G2ziXlv3wWKfeK/VK26fWcs3JiFr4zeepRFvjv59H7+BaVsuypvqdDe6MwRd/37wBhAf1ZTpoIymM7zW30f4MIDVB4VDFrlxDrm4tNE46jZVwU5hadY6SooKk+kXQCsJzLAO3C5Og0igUXE5hF7wzNum/HLOM1IU4NK4mPmMadaZGrW6FuvlcLVZLECvyMsIUqjQFUg9amOn0bRgpLPABkka6sBwq74V7V0Gr0rEWXA00m2/kJ8CzKZ32c1zXHDOOvdfyVh5xt6yk4SHUVq4YLu+ofWRbKw/ZHgfzfwLTeG6Sf6fJp0o6D7cddo1MzSCh/57+LnVNwZlDeaK8bFHmkNk5VZE0XrYZMfJrVdmeij2lK38cC6z2+Wn3ytrg5/E7p0pmbm/c7tjEuWr5iSmAkrmrZFl34FRR1dH5hNN1B59AJm8uw16Z+VvXc32a62vzR6xalbsXRUzLkmWgO5v1LNwCck1uWd438lMRofESbr70RIwpP25DPI3NTJ0hhv6BhkZmv8wLU76UD8pfKsPy9htS7TtLjiHdxo3hbpNiyGf3haBAKB7iT0xpgCW4CUQ3GMSP4r46CY8JLtnd9sL4wuUTrD6bCzbGG2Xb4xo3/sCIZ/wAos9FnTu45vUhRia90ycMiS3zhOVtTZAG4oRk/1fbw9KCk8xeQ/PM7ilLFr0df7364U8GvZO5XW/SuwegJSwRy0vvpjdAHnA9vYhFZw1AnXNbVf6se9dsfObofXv9HUvN894v4C8gHTQq3nHXjPnQEMy5rfmeeOjSPU6hAzI3ci45guk98sFum2OWYTFzEmyqtFsgW3OoaHsX1oBKRuNzjqv1HaTxHHG7wBvE2snuRbZ2l1Mkqk1ysxUyxhshapab1Azc0Z8fXWUU0bTHEsAeehELwWJ027rpAvqc8DKnEtK5XzOzvKrT49dhmFUZuzpZH43aoI/BPkl2/j2D3P66PFa+illwJEExqtiCna/k8tgchoIiTJNx6KryU9r1ZYr9Oiuuo9FYDu49HI7oqtFL+JrcLAZxmD9CVVC7qnBxWO/Wtja7KlMmIe0mZePv4cEcHP4ugUfppvBkfPmZ3ETyzNzkPO6XqsZvhH/fh42VLLWbWXREr/hZwQo8HBHIZAhz7QqTXpkpwyWNUlbVLt2u+EWXMDNgj7pCUUo+TcrATxLyFXL8d4RkyjqK73HM7Wr9CbRVWx3L3cs1afV9K0CiaSgzYr07Yv1wOt64ilrXn/Jtkw2r2mCLkXur44Kgc+HmdZtB+dTLXzWy1KX+Mix3mRFcVhU0/OdC/IyJH+AfShylbLKOv9jx2c9JP2lO/VpIe9v0/WYkXSx0cvx/821zvryFB0PYMNl7NlFTAfeN/rqyHy8ChcxZho6962gd2yoBye/EOl70lB/il1XXJFnhcZe740YzFo3+GrS3VwGilWHPe1bnpBCqkkV6dwstg/6ECOfXfMP+UoXNztOK8UbsexFaIkaL3mONeLE2Lxur+pL9TVJzZjmrxmGIJdPjOtKgedh50OODSazU3xt9DHH2NUpHtM6/uMZ4j1E68L7zL6eW+PsMdabHtBlzU/8uhSYh8N5KZpIj1ZrY7b+UsvvpRKXz/p/3/TCt5S9kzjipkCREw1Mh4iXtGohb3eXu9FHt2VHbLf+EMtRmJtZCG/eoW9C4BvGH3M2JP1aW/CbZp9tnByeZ/YbW50dcpdVpPTMTfaKd0WroVzTVH7tzIlClN54sVOnzA73mGtP78hszNZmbhwo+5FUKLmrzB1UxVZJXrVYPFuRNgkrupfwbVyo7lRJNmlI5qNWyP7MwdddgqWArevoNw8xJ0Eb9Aoz/Ij0FeWkfoRNurjeMGCi5+BSeRlZ0sOMo0rst5qFmeAwNZQcHdAPhN3VVOm24dk7wP+mYB42mn7PLW9EX3RtdvNc7ACWfoA5ZS3kBOQIdaRVHhAWrKKfMu/LI4eigTxTYiLBQPeWGmSfnV8fhPz+CZkI/n32E8+5dEf+MW8sdEywzZS8umXG8bsbhsqB74hLJYslgmZ+mLig3Fhp/D+9jdG4sqOJyR2dSeizU0eOPCKI9lSukIVI/W54kh6y5Mj8xhDhOkBEWV7J4twxZIPsKw90J5ZddW9ZD68fMY+ugdVvYXw4vADF2wwvWqqCZkBRflWyORw2bg+J8/wbzBpzGfWafia8fVILyPAW0yaTXwrtsBWpLfg5aTD+c+rOMKn6sWJH+WoHNLijAXIuJO0Z2stI551I07MMq1Tn5uZ47Y5gv0OW/qaP473DmHSa9dbZDkVhbiLHY9XA91M2is5Lo68EpyNS0M7mxm76SJWKVJJTKvuhyGtW2SNikd7i01YxaUAJamNXnrd2vNH6zPxMJw3DhzkL4zc7tT5s/hkzemfKOvpb+LmX0G8KTpbP5N/mz0yCxGbM49nbMIMYk1mdd9uf06ruxzIEGn10iKy/anVu4RbBViBMvFONEmHRD66JB7kf/ksN0kFI/E1qE/wqbhFuLpSxZGag+/eoXSl6Ym0rncrUKLJaL20TKiGZRebyLmqlZ45NI/t2ZdyndMfUle7aGc5993/u3cmfQpjv5ORnkDPcJUqVUm5NJzuQf16J2owlkAhpbgO3fAnlsh3PE2r7UWuzFEXp+IxfG4P21Be6drc33d+2VFplP4MoEi6XCxrpSeH9vfzf9y/lyRGHc1P6+vSRKYAQAKJYgA34FrpyfYy8jUjWA+kL6v5HvD5Qt3i8/n5ycjAcNblfA/jwBHDpfgGlri0QeUhDUvX3+414xTgXBE5I4VaUyVOKKWH8upEF043IHwv1u7513bVOzBAx2sOrOPudb4EDaNQF4SuCtkGwslqW2Xl6ZDbKb35n9IdXquPOQavIaY1k93Od/AZng1HpjFBHEOtSO6TWvWPTnxn3gbuFE4w64DKtiUv8nzV5PHw1Em8Kc7v5Yi2QlOBF4mG9FAVGIKE3lxyjHEpvGGYCEefxJcENBPIiE7DWZsAlBCrYBFNTW1GZWKU+150WMaj1aBsAYkpgo6hGmvbqF4LvuSQ2sVCORsWJxZu08LDDbQBZHWYoS9IdPJleeVAXkNgGsVLPoCyj9YUUKQrZDH6Ag/pHrdMiyRRbtzYOQI1sRtlH39u+a4Zyun5Wf/nkBL4jyByD4mwM08jMxLVj9OfWYWQyqO3/yGbq58uuOwut8+bYiXHX8l/+O4xO3CK8Wge+5jqXiY1Qcr6nx1e197s/7YDFeG9bq/s0WilTIFFfqtoBkNjexwimwuY+I6nEjqxhJbJoVQc0mosEun0EZCAG6BUgX1IP9Pz9LVEo3RCR/G7t2YgWsGTlXmblcqPGUwetpcwPcwsgiwV0e7uHeRcGM2H1lGpx67wOhcn+CCs2KKB4zYrWu1oZTcqebg2ZABZPxGAOtc0wdKQg0PO5SeivK0KQzlIxC1YxmHpomX6zOfHUwXfqZm1smzwC/Zx9fJZ4ocoAcK8c55igciMVb+2jYln8uvQLD5LYKUDQWA0xEkR4qHmIMEP08hiimQbFmgPTKCjZzznw8EQSs9M/HpgDGxZwRiVJOtxnEa9TSg3FEVgSjDyqIq5y4oca3QX9el+DkiKzSgoBU/QuEYcT9LOvPxxaE3lMPCCUOrdILRFss87QgMAGnoZqW35EHVhlAWZcvCWiyzPf+KaIQ98jdW2ahlkGckKDAa1xd4LUvsxTAG/75yp7P6oAsq7D9QV+ta7bkXJRuatFTWIfppgmlYD4Sdaffy6kTKX1w4mWr1YaF+q1BjAcLPev71xhcBeYT28B7Q9uimgNbEddvxPFZRoWm/IMER5jn/b7g8h8TAwAWdOcJT76skHO1kBDU/C43fUHGz9ssfEeHHae50SY+9bvP+2LBqkRoIrITgDfUq4jm3XH8sNeNOqud7ZnVxbXM1vNTfqN7uUl/KpjLViPjkC94X+2dy5lrC5coctCASUUwhPzkthYLml4dCIf6YvdEWRtEDgIPOCffH1mOlzBOq3SJt8Db+m5qE7y1ZNZb+goNYYZHIvQmOTtFkcERZzi7uzC4d4lQEEMbA0Kw1Z4Fm6wk+0khuy0kybHmNl22pDFtae28Ptc6e81oXbXfUWfypaCqVI9hd/NUPJ4NW91AdosFNux+b3UdKCLAbeLWT3M4MDV8HO1RqbbKaZomABHHNbLV5FVGgpKpmQkKJgPHluoNE0H97ac86tukUDOtAyMbSB8Mal1QgbOMgQlzTYdOhPgRMvMV/irpak2WgScjLWQ09VKnD8Uw07cjHbgLwtHVLvIlWpwFlgLV2WgI0t2x+FQVdFaxvI3slZktt0W4dz24OQkQJrtBSkM0xqgkUTzI6oFcq1cBcs8agIKIa4JarP7SkHYvLGw0gfOWoqWXlIk4VKOytCCK1sqTfEXtFbeNplfTZKVblKLN/bugC7JmYHFIyiRez3k2DWzT0PDBplfGZB4+saGlpnSPBIGFKNcUTXqzAe0yWFzQdCjT9CUOp4gKASm0Ul7kmObCbaPt1bZZ6RbVwvSmnCYW9OuTuM5TodbLhUmdAPBePXY7WXqFy8AlkrvVBpnO0NZo5SjJkTfH7fFUrdY12yrWem5vpG10vbouW26Lqg0FL1bMxfmZrk5ZU2RiY+ol8V3H0tVDsJbB5Q+fg2Y7ELf3y/al9D6nOOs0FmfnJ4A2bFR37GvGEp/J2+gEyrccNeOm3Pun0+np16c3/HX6eHrghm9nnsapO6gn+xxr1blPiKsNkRsg3UMzYiYz30GOea3RVlf4203c3Dzv9tPt5cu9d/XmL+yqwQUU/9MmYXaTRVPFs05RGJuTVwGRN8pKqR/1MNF9nSGcPfUvj9euvRRog/VSG0nExoN6pDNQ8RIwzCMZC3VUpI6jPIuJh3F/02tw+/0Qw0GfHcjjgTgeOGOgTWqrky6h1gZ/EZ1nA4tekxfx2nzsMgDWCuqBStzpASmAcX8LCOrE4Ig/aGUWz1+wNsz2rL3EnIBf533B8ThOl/npbLAZAEuMy4ACFTEP04JUW3QydsxF2bHWJkGUJVAREaVemKetKHWU/RpZqty0EQchEVuT0WTRxTxw1z2uSivFwucU+kfTQYzYR37wqL4aN7UuyngX0WgA1QJgErYlGaa3o2n9ug4DYagHtXaNUlIfFHwRHqI0sa65OdRHodSHLawkodMachJHRjYfXcN7iN67DzHAxyCOoEJQYINkCJH37k2uMchwhVyL4IkLt/vFY9JlT09NLuGRvlnMEsh8I1KL8Og0Na1SEqWMEG7TC7IYd1buEsd5Vj6rUCNZ5IPWywn1ysUBk6MbKzhp3Ejcbdnlit5ypocy2XLCWIRKpYOw0d0wro6tu3C8V8+bOPrYrcvRlrMcSU7ItojFvvRSqC2yzvteItkJVPMonxT8WBlJ50Qvd/zBB5pMGtnHYJcES+voOQQFP5ADOh+g2bywPViTMwSbcu12kjiwS6IiC3lI1IQaHOwvd+TER9VfTgPzIRF2r1Itg188kgERTWvUi/baux3ilM4atcdC7TnXkQg8u546VNh+cQQaH5PnqM3BzVo84UtdWhpNEG4+yo1EtUGbzfRYOb6yP0YgRgRu8ppFJwlhYSGGAziaYctFxB2usUxLOcZYDtTxQBg37enjW901/x69GCyVFyIs1NJ63HNHvQJp/Urf3ew3T9Q62DLwA5C3ll2/Jh7MG/2wUClcEpJrUGdrzZu8U+j2ZuqrnFG0wLzWxmlUhkX5lSjAqbggunXIUtuEDaLRd1t0i5Hhq25oB0iRVS8Kx6Q5JDdrRnQJxIlyC6pVdhv4FQc9HVCCs0PKhEoz64jgRgy4xoZ1IXUmOYQ7rYC1xl3xGFxqHenD9JZLWWolEf54nShGgEoxJYAMGbcTaphYBHbaGh3jffjz8zl95BkEwhUbN9lkwA2jUNtwQG9I4H1lFW74ZqzKwXfvuRETxqJOcsDVym5jMsu6OYsSuutY5DqyuAS9K4x9ZJyQeJsgkAgHLRyDKTvng9amyi+x3SdHfWxvuCqqiqEMyGd1NO8HC7S5THonOv3ORZwDHII2XQGnHpLgXfINj0jSrnIoB8MYnqgdi3dMs5FFGY9MmYnaGzPyuO8ni7z9y4mLjocRxoI6Wc2PHuL5LoyGjm2ox7irBu29QhNzSOwAZwdobHtcrdB0R0EsiFaGHYndNm+xFK5RRVhVSoBUehdhM3YIeuOoUNLiyOL2CrPTaeeD0RXcNs2fe4eLHPZhwflf6fcjP9D3GLPQU2WK5QnHjtvaFkl/YPo9A7A9kv11iWGUbv+PkFYX0V5yyTi7cUTj1D4IQfeMIue2weTywpGOvIS4XPDTbh4ECLsH6RzLIsiCJHIH+0vmFSSgDIftOHPqDsn3UY6EGRqcCbjRS7YXYOmxKVZGxZLRWrCBMGkqUWa9OpCOYIvQttZSZh3+1v4sAz9PzpNGcJJEiD2beu8CN1i0nD7EaX8hcGhLWRuAgWWfpEivZhASoBsyxXTM8XGeeZMSvZW41yEURBGuhlhSZvkWibHPlqTKZ5hztFufgojVTCLcImvuW9YzXi4jwjoU8nlSzhlnHlylopicKkl4lgYP+abZLC5HXP9pOA916eZu2jx2uwQ7mcIkOU9HsdxAfVc+BAgn4J9LtwxUN/wnZCL1how2x9fFoOFNm7rg8WVXWPGdO46+2sy8ZvA7Ga9rShzL1Nex76HLAKzZPf8312oku5rp4k3tWHa1NCy2yePN7uaZ3W4Iu/nt3j9JghnMlmazNcDNq0eNQr594guyIi9M90H2CAVor2Noz1j3bb0auRRaDFR5JfR3+3luvx/iG+TL4kMDxmv82uI0Utq+1b+wBu/Ctw/zayw+cX8nyrNMN41D37VNfak8AEcpYKyjvZEA4dpJQNRHVhfD2+bnitku9H0QIgbR4Zhxnylg6Jp8EGD/tH7oXgGaHK+7vnLioC9llxJBVnrb/1Fo8TO8vX620sf74KY5/w/4M77Z0NQQgycEEC7qCyJAF2njn4kI3yCJC7Kge2ouTkR0jnqTbq1RjWerbs6bxZcQ4RIDF+swCX6zSgeRXhmVVuKmS3NhqTlYQVd90yJ+rwesTyQQwcXQZAbrRkZY7Kc9/bvTt3ILX2enbCeBBjd7bn++iISHR7+HI6uhEVaJ+xNhopmUEiZgegn2+vjdhlsk7YKiyaZyVt5H2ZWoTnIjHeJ9YCThGdXoJV8TuPlnnUcABchLZP81HPheCz5qNb+kJUBCp6EKvNZCSA2QRGJBT6a5Kwm+dHFxGoZfHxUoC5mWNek2iqHJLTikL4n0zQRcApq0mS4Bjz3BdxlLLEtSnY0R6gSVa5oqd4VueqwG7dIgrJhQJ8mYDEybDyReuAtrob7Znb31BARIYhUm2YWAqIhhmaZZd8yyhQh/UxjadO9JLmIuRkNGUf5lCIRDKgEZuLz/VJPAhZIMmLFv/ouwCUyeW02QkNM/wjcj3rmPcmctmFUn1AMVzr2loDnXgPLka+39D8Wxakot8bUoVkjB+F7wjeDcdKkITgpceU1dOPsW6HK90aIlVtBDyXPXyVdDlrVONhkGGTprSiTgRd5dJokA79STnQBQPRsoKhnayX9j7vH7qc8cATi+CfbVIc/740Zvz3ycXymaQSa5VzpYeSOJw3xEwrPiyG56OraMNZlN0xS+uqmW9FaTNVchQSON46L+arCBOsPckHYZAljU+F28T/TlxsRTyg+xvSGNiaqZQuCh8WQW8TQI/NJIBOcT9OxOkilJm18nXuVyk7Fg7TVgBzu9iYA5RZ9rK6MnL7D4yMBo6ECKduuEbtEfyVNA5pyMJUXTlWNDtMQawK7Yte1gO4QKviC6svgpMLOhHCg9uB8GfwZNvLxwI2mAeajvvtfUWe959UglkbIQFKbVsd248K3Deod/Yxg7LlzZo1KthVppvdg3JX651jFqOYmLNyh8RxcIYs4EfXPiLPKNQFrv2+2+zRewV4ulwkvywiaPR7zqabLMzYEt9uD1CGhSLIm+MRQ3dsXVCUjbFafGhSsVNJ7dPi6dEfY7dy2Q9W9iUr26IHVNJedo0+kU/G8gbjjtaqd3DcRGM10aWJwbi+NZT+O/u/l9jnD+NLzcZnSG02aKkphNu5BnUJGpra1lMGQbEKWgarAQ2rswQhg1XkRDNMQgZaSQ+CQ2QSaBepgRTxUeJU/ZVQvcHaSbsS1dU7Hi14I7VO5PavNV3u/xxqlMK7l5kPJ9TBvCnpF8oQSRSfyek27WwK8cT0u3a4baRN14LdObXNtIGbq2DqukG2Szy5R2an9Y/ph6QKpo4iC8xMRx3WYdZlFlKb/FCi/1020kxUSywejfAgCeyoEEJD717FNkfHlunptCt5cX32rXB3YR3KQbGgGbDJDVg8tPVAnXSj1U+wODEDcFd1wqgI8U/v25peVfo4zXeWZwIAzxMchlcBwo9dTt+DrZ4Zi8ZFkjN+JezMpzJd3ILn6QdOTKCJ4teJ6jZW2MOV+eMOTlIs+V+O73gt5FWbSb55pPAfs6qI3szCsYEUIAAIQbxZsfrvWV8+co1DcAAAAPa8t+WAEA4NHnfzP92TTG3mUcACAYEgAAAALw/YH+gHqFfIZLs4mfCTKbcwL7lwtomCHsbIIiSNgvL9RDGZidg9CuDYQwCyzQARLNhP2rBSK47WVpqAbVkgoBmU6xMxUc+1elEXStF2DbP2VQpRWw4zEDlkAFaCHF6WjLajeFGlEHj2arH3SDERqWVNoHBSRCXkv5HvXZTKBKam9YAF4ogVqogz5waD3uwAd2rULTwvuAgVWwDsZACyJ4o12zcFtLClE0M2A2zIeV2kcMiCBWWy3OXc79Gu1SrQHOVufllvNaPhCMC2/NpVeUOiUyVDPPFRnFPSKY9rDWVzhrwEqGoLT1Dp+bQPLtdeb1as6xw7Dj5kEAgElLhGBBQUog0gEAZlZaISEAQDA3FEQ2FACAv/no7Y1AtXdvpCib9kaxU9sD9L0DESUrQY+pAcDKx6NdDdv8yVV8CrVoDnMVZUmvLo2qYtc923WoG04jxCNIYbEi+ORGrXxMGtVuSqm+VKWa2a5F3epSNFc+2thHG6N6XkQEhNIcF3JJWKUlhPu0o+ItKp2mJNV9nFttTCQVrSx4k64+rbcDNdYLvEhl1YfRamF1mZKkSstjw04KVflhnipQmkjt2YyHp6kcJ8kedTpHapF7bDdsvWQ1Gm3dsCZJI4+mUtrZ7TDAhmKapletiBwqwkOD7m6/+RgCMWw4DyCKQIiqw2NAYPMRIAaQ7M/7TKPIEGTIeGc6cPkpgpvvIYrMQF6hooS2MoVfHgWo7xk0eO08qhh0fpBqjpVyPmQAENnvSJXNWayM4105RQe6iIxIfkNML8SX5wWoAQ==";
        const string Page = @"<!doctype html><html lang='cs'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><title>MEKTOS</title><link rel='icon' type='image/png' href='/icon.png?v=2'><link rel='apple-touch-icon' href='/icon.png?v=2'><style>
:root{color-scheme:dark}*{box-sizing:border-box}html{font-size:17px}body{margin:0;background:#0f1214;color:#dfe5e2;font:1rem/1.4 'Segoe UI',system-ui,sans-serif;height:100vh;height:100dvh;overflow:hidden;display:flex;flex-direction:column;gap:.5rem;padding:max(.6rem,env(safe-area-inset-top)) max(.6rem,env(safe-area-inset-right)) max(.4rem,env(safe-area-inset-bottom)) max(.6rem,env(safe-area-inset-left))}
header{display:flex;gap:.4rem 1rem;align-items:baseline;flex-wrap:wrap}header button{padding:.35rem .7rem}h1{font-size:1.4rem;margin:0;font-weight:600}#mode{font-size:1.4rem;font-weight:700;color:#f0be3c}#place{color:#8f9a95;flex:1 1 6rem;min-width:0;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}
main{flex:1;min-height:0;display:flex;overflow-x:auto;overflow-y:hidden;scroll-snap-type:x mandatory;scrollbar-width:none;gap:.6rem}main::-webkit-scrollbar{display:none}.kr{flex:0 0 100%;min-width:0;scroll-snap-align:center;scroll-snap-stop:always;display:grid;grid-template:repeat(12,minmax(0,1fr))/repeat(12,minmax(0,1fr));gap:.3rem;position:relative}.sl{min-width:0;min-height:0;margin:.12rem;display:flex}
section{flex:1;background:#191e20;border-radius:6px;padding:.6rem .8rem;min-width:0;position:relative;overflow:auto;scrollbar-width:thin}.ed .sl{outline:2px dashed #55636b;outline-offset:-2px;border-radius:6px}.ed .sl.hi{outline:3px solid #f0be3c;background:#2c2a1a}.ed section{touch-action:none;cursor:grab;overflow:hidden}.ed section>.in{pointer-events:none;opacity:.5}.ed section.mv{opacity:.35}.hx{display:none}.ed .hx{display:block;position:absolute;right:.3rem;top:.3rem;z-index:2;padding:.25rem .7rem;font-size:1.1rem}
#gh{position:fixed;z-index:8;pointer-events:none;background:#f0be3c;color:#111;font-weight:700;border-radius:6px;padding:.7rem 1.1rem;transform:translate(-50%,-50%);display:none}#dt{display:flex;justify-content:center;align-items:center;gap:.2rem}#dt button{border:0;background:none;padding:.35rem .55rem;color:#6c7a80;font-size:1rem;line-height:1}#dt .on{color:#f0be3c}#sto{display:none}.ad{flex:1;border:0;background:none;color:#f0be3c;font-size:1.05rem;font-weight:600}#pk{display:none;position:fixed;inset:0;z-index:7;background:rgba(0,0,0,.7);align-items:center;justify-content:center;padding:1rem}#pk>div{background:#191e20;border:1px solid #465055;border-radius:6px;padding:1rem;width:min(100%,34rem);max-height:100%;overflow:auto}#pl{display:grid;grid-template-columns:repeat(auto-fill,minmax(9.5rem,1fr));gap:.5rem;margin-bottom:.8rem}#pl button{text-align:left}#pl small{display:block;color:#8f9a95}#pl h3{grid-column:1/-1;margin:.4rem 0 0}.bt{display:grid;grid-template-columns:repeat(auto-fit,minmax(7.5rem,1fr));gap:.45rem}.bt button{white-space:pre-line;font-weight:600;background:#141b26;border-color:#3d5a7a}.bt .on{border-color:#6ecd7d;color:#6ecd7d}#ts{display:none;position:fixed;left:50%;bottom:2.6rem;transform:translateX(-50%);z-index:6;background:#f0be3c;color:#111;font-weight:600;border-radius:6px;padding:.5rem 1rem;max-width:90vw}
.tp{position:relative;width:3.2rem;height:2.3rem;padding:0;background:#0f1214}.tp i{position:absolute;border:1px solid #8f9a95;background:#2b3235;border-radius:2px}.tp.on{border-color:#f0be3c}h2{font-size:.9rem;margin:0 0 .5rem;color:#8f9a95;font-weight:600}h3{font-size:.85rem;margin:0 0 .25rem;color:#8f9a95;font-weight:600}
.sub{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,10.5rem),1fr));gap:.8rem 1.4rem}
.r{display:flex;justify-content:space-between;gap:.6rem;font-variant-numeric:tabular-nums}.r b{font-weight:600;text-align:right;white-space:nowrap}.b{height:.5rem;background:#2b3235;border-radius:4px;margin:.2rem 0 .6rem;overflow:hidden}.b i{display:block;height:100%;background:#6ecd7d}.b i.l{background:#f0be3c}.b i.c{background:#f5605a}
.big{font-size:1.9rem;font-weight:700;font-variant-numeric:tabular-nums}#al{display:none;padding:.9rem;border-radius:6px;font-size:1.5rem;font-weight:700;background:#c4312b;color:#fff;text-align:center}
input{background:#0f1214;color:inherit;border:1px solid #465055;border-radius:4px;padding:.55rem;font:inherit;min-width:0;width:100%}button{background:#2b3235;color:inherit;border:1px solid #465055;border-radius:4px;padding:.55rem .85rem;font:inherit;cursor:pointer;touch-action:manipulation}button:focus-visible,input:focus-visible{outline:2px solid #f0be3c}button:active{background:#465055}
form{display:flex;gap:.5rem;margin-top:.5rem}ul{list-style:none;margin:0;padding:0}li{padding:.2rem 0}#ck li.d{color:#6ecd7d}#ck li.a{color:#f0be3c;font-weight:700}#lg li{color:#aab4af;font-size:.88rem}hr{border:0;border-top:1px solid #2b3235;margin:.8rem 0}
.pips{display:grid;grid-template-columns:repeat(3,1fr);gap:.5rem;text-align:center;user-select:none;-webkit-user-select:none}.pips div{display:flex;flex-direction:column;gap:.35rem;min-width:0}.pips button{padding:.6rem 0;width:100%}.pips button{background:#141b26;border-color:#3d5a7a}.pips .p{font-size:2rem;line-height:1;padding:1.1rem 0;font-weight:600;border:2px solid #7fb4e6;background:linear-gradient(#1f3550,#17263a)}.pips .of .p{border-color:#8a7a2c;background:repeating-linear-gradient(135deg,#1d1c14 0 .8rem,#2b2814 .8rem 1.6rem);color:#f0be3c}.pips button:active{background:#7fb4e6;color:#0b0d12}.pips .t{white-space:pre-line;font-size:.85rem;font-weight:600;overflow:hidden;text-overflow:ellipsis}.pips .t.on{border-color:#6ecd7d;color:#6ecd7d}.pips .t.off{border-color:#f5605a;color:#f5605a}#pm{min-height:1.4rem;color:#f0be3c;margin-top:.4rem}
#tb{display:none;gap:.4rem;flex-wrap:wrap;align-items:center;padding:.45rem;border:1px solid #f0be3c;border-radius:6px;max-height:42vh;overflow:auto}#tb button{padding:.35rem .7rem}#tb .tp{padding:0}.ed #tb{display:flex}#hid,#tpl{display:flex;gap:.4rem;flex-wrap:wrap;align-items:center}
#mfd{display:none;position:fixed;inset:0;background:#0b0d12;color:#cfe2f3;flex-direction:column;padding:max(.4rem,env(safe-area-inset-top)) max(.5rem,env(safe-area-inset-right)) max(.4rem,env(safe-area-inset-bottom)) max(.5rem,env(safe-area-inset-left));gap:.5rem;user-select:none;-webkit-user-select:none;z-index:5}.mf{overflow:hidden}.mf #mfd{display:flex}.mf #al{position:fixed;z-index:9;left:.5rem;right:.5rem;top:.4rem}
#mfd button{background:#141b26;border-color:#3d5a7a;color:inherit}#mfd button:active,#mfd .hit{background:#7fb4e6!important;color:#0b0d12!important}#mh{display:flex;align-items:center;gap:.7rem;font-size:.95rem}#mh b{color:#f0be3c}#mi{flex:1;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}#mv{flex:1;min-height:0;display:flex}.pg{display:none;flex:1;min-width:0;min-height:0}.pg.on{display:flex}
#cw{flex:1;display:flex;gap:.6rem;overflow-x:auto;overscroll-behavior:contain;scroll-snap-type:x proximity}.co{flex:1 0 6.4rem;display:flex;flex-direction:column;gap:.35rem;scroll-snap-align:start;min-height:0}.co button{padding:.45rem 0;font-weight:600}#mfd .co .bg{flex:1;min-height:3.2rem;font-size:2.4rem;line-height:1;touch-action:pan-x;border-width:2px;border-color:#7fb4e6;background:linear-gradient(#1f3550,#17263a)}.co .nm{text-align:center;font-weight:700;padding:.35rem 0;border-radius:4px;background:#1b2634;line-height:1.25}.co .nm small{display:block;font-weight:400;font-size:.8rem}.co.on .nm small{color:#6ecd7d}.co.off .nm small{color:#f5605a}#mfd .co.off .bg{border-color:#8a7a2c;background:repeating-linear-gradient(135deg,#1d1c14 0 .8rem,#2b2814 .8rem 1.6rem);color:#f0be3c}
#ms{display:flex;flex-direction:column;gap:.35rem;margin-left:.6rem;width:5.2rem}#ms button{flex:1;padding:.2rem;font-size:.85rem;font-weight:600;max-height:4.5rem}#ms .on{border-color:#6ecd7d;color:#6ecd7d}#ms .off{border-color:#f5605a;color:#f5605a}
.gd{flex:1;display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,9.5rem),1fr));gap:.6rem;overflow:auto;align-content:start;font-size:1.1rem}.gd .wd{grid-column:1/-1}.gd button{min-height:4rem;font-weight:600;white-space:pre-line}.gd .on{border-color:#6ecd7d;color:#6ecd7d}.pad{display:grid;grid-template-columns:repeat(3,minmax(4rem,7rem));gap:.5rem;justify-content:center}.pad button{min-height:3.8rem;font-size:1.5rem}
#mn{display:flex;gap:.5rem;align-items:stretch;touch-action:none}#mn button{padding:.6rem 1.3rem;font-size:1.3rem}#mt{flex:1;display:flex;flex-direction:column;align-items:center;justify-content:center;background:#1b2634;border-radius:4px;font-weight:700;letter-spacing:.06em;padding:.3rem}#mt i{font-style:normal;color:#6f89a3;letter-spacing:.4em;font-size:.7rem}#mm{min-height:1.3rem;text-align:center;color:#f0be3c;font-size:.95rem}
@media(max-height:430px){.co button{padding:.2rem 0}.co .bg{min-height:2.2rem;font-size:1.7rem}.co .nm{padding:.1rem 0;line-height:1.1}#mn button{padding:.25rem 1.1rem}#mt{padding:.1rem}#mfd{gap:.3rem}}@media(max-width:600px){#mfd .pg:first-child{flex-direction:column}#cw{gap:.45rem}.co{flex-basis:5.9rem}#ms{flex-direction:row;width:auto;margin:.5rem 0 0}#ms button{min-height:3.2rem}}
@font-face{font-family:Cisla;src:url(data:font/woff2;base64," + Pismo + @")}
/* Vzhled HUD: skoro cerne pozadi, modra = ovladani a nadpisy, zelena/oranzova/cervena jen pro stav */
body{background:#0b0b10;color:#f8fafc}#mode,#mh b,#ck li.a{color:#60a5fa}#mode{letter-spacing:.08em}#place,h2,h3,#lg li,#pl small{color:#94a3b8}#ob{color:#cbd5e1!important}hr{border-color:#26334a}
h2{text-transform:uppercase;letter-spacing:.1em;font-size:.82rem;padding-bottom:.25rem;border-bottom:1px solid #26334a;margin-bottom:.4rem}
section,#pk>div{border-radius:2px;border:1px solid #1e293b;background:linear-gradient(#60a5fa,#60a5fa) 0 0/14px 2px no-repeat,linear-gradient(#60a5fa,#60a5fa) 0 0/2px 14px no-repeat,linear-gradient(#60a5fa,#60a5fa) 100% 100%/14px 2px no-repeat,linear-gradient(#60a5fa,#60a5fa) 100% 100%/2px 14px no-repeat,#13141b}section{padding:.5rem .8rem}
.r{color:#cbd5e1}.r b,.big{font-family:Cisla,Consolas,monospace;font-weight:400;color:#f8fafc}.r b{font-size:1.12em}.big{font-size:2.2rem;color:#93c5fd}#qe,#n6{font-size:1.75rem;white-space:nowrap}
.b{height:.45rem;border-radius:0;background:#1e293b}.b i{background:#4ade80}.b i.l{background:#fbbf24}.b i.c{background:#f87171}#ck li.d{color:#4ade80}
button,.bt button,.pips button,#mfd button{border-radius:2px;background:#1a2130;border-color:#475569;min-height:44px;transition:background-color .15s,border-color .15s}input{border-radius:2px;background:#0b0b10;border-color:#64748b;min-height:44px}button:focus-visible,input:focus-visible{outline:2px solid #f8fafc;outline-offset:2px}@media(hover:hover){button:hover{border-color:#93c5fd}}button:active{background:#3b82f6;color:#000}
.pips .p,#mfd .co .bg{border:2px solid #3b82f6;background:#14233d}.bt .on,.pips .t.on,#ms .on,.gd .on{border-color:#4ade80;color:#4ade80}.pips .t.off,#ms .off,.co.off .nm small{border-color:#f87171;color:#f87171}.co.on .nm small{color:#4ade80}
#dt button{min-width:44px;color:#64748b;background:none}#dt .on{color:#60a5fa}#al{border-radius:2px;background:#b91c1c}#pm,#mm{color:#fbbf24}
#mfd{background:#0b0b10;color:#f8fafc}.co .nm,#mt{background:#1a2130;border-radius:2px}#mt i{color:#94a3b8}
.ed .sl{outline-color:#64748b;border-radius:2px}.ed .sl.hi{outline-color:#60a5fa;background:#14233d}.ad{color:#60a5fa;border:0;background:none}#gh,#ts{background:#93c5fd;color:#0b0b10;border-radius:2px}#tb{border-color:#3b82f6;border-radius:2px}.tp{background:#0b0b10}.tp.on{border-color:#60a5fa}.tp i{border-color:#94a3b8;background:#1a2130}.ed .hx{min-width:44px}
#br{height:1.7rem;align-self:center;margin-right:.3rem}@media(max-width:560px){#br{height:1.35rem}#mb{margin-left:auto}#ship,#mode,#place{order:2}h1{font-size:1.15rem}header{column-gap:.5rem}#place{flex-basis:3rem}}@media(max-height:430px){#br{height:1.35rem}h1{font-size:1.2rem}header{column-gap:.5rem;flex-wrap:nowrap}#place{flex-basis:3rem}header button{white-space:nowrap}}.b:last-child{margin-bottom:0}@media(max-height:430px){#qe,#n6{font-size:1.2rem}.sub{gap:.5rem .9rem}button,.pips button,#mfd button{min-height:36px}#dt button{min-height:30px}.co button,#mfd .co button{min-height:0}h2{margin-bottom:.25rem}}dl{margin:.4rem 0 0;display:grid;grid-template-columns:auto 1fr;gap:.15rem .8rem}dt{color:#94a3b8}dd{margin:0}.hl{color:#93c5fd;font-weight:600;font-size:1.1rem}.kl li{padding:.3rem 0;border-bottom:1px solid #1e293b}.kl li:last-child{border:0}.kl b,.kl span,.kl small{display:block}.kl span{color:#93c5fd}.kl small{color:#94a3b8}.kl .w{color:#fbbf24}.tl li{padding:.2rem 0 .2rem 1rem;text-indent:-1rem}.tl li:before{content:'•';color:#60a5fa;display:inline-block;width:1rem;text-indent:0}#hu li{color:#f87171}#hu b{color:#f8fafc}#dd{color:#94a3b8}.ga{display:grid;grid-template-columns:1fr 1fr;gap:.8rem;text-align:center;max-width:26rem;margin:auto}.ga svg{display:block;width:100%}#dt button{flex:0 1 44px}#dt .d{min-width:0;padding:.35rem 0}@media(max-height:430px){.ga svg{max-height:4.6rem}.ga{gap:.3rem}}.ga text{font-family:Cisla,Consolas,monospace;fill:#f8fafc;text-anchor:middle}.ga small{display:block;color:#94a3b8}.ga b{font-family:Cisla,Consolas,monospace;font-weight:400;font-size:1.12em}.le{display:flex;justify-content:space-around;padding:.6rem 0}.le i{width:3.4rem;height:3.4rem;border-radius:50%;background:#30333a;color:#94a3b8;display:flex;align-items:center;justify-content:center;font-style:normal;font-weight:700}.le .g{background:#46dc5f;color:#000}.le .o{background:#ffa01e;color:#000}.le .c{background:#ff3c32;color:#000}@media(prefers-reduced-motion:reduce){*{transition:none!important}}
</style></head><body><div id='al' role='alert'></div><header><img id='br' src='/znacka.png' alt='MEKTOS'><h1 id='ship'>Čekám na hru</h1><span id='mode'></span><span id='place'></span><button id='mb'>Pouze pipy</button><button id='eb'>Upravit UI</button></header>
<div id='tb'><span id='tpl'></span><button id='kp'>+ Prvek</button><button id='ka'>+ Karta</button><button id='kd'>Smazat kartu</button><span>Text</span><button id='zm' aria-label='Zmenšit text'>A−</button><b id='zv'></b><button id='zp' aria-label='Zvětšit text'>A+</button><button id='rs'>Výchozí</button></div><main></main><div id='dt'></div><div id='gh'></div><div id='sto'>
<section id='s-lod' data-w='2'><h2>Loď</h2><div class='sub'><div><h3>Let</h3><div class='r'>Rychlost<b id='sp'></b></div><div class='r'>Výška nad terénem<b id='ra'></b></div><div class='r'>Stoupání<b id='cl'></b></div><div class='r'>Podvozek<b id='ge'></b></div><div class='r'>Klamné cíle / šum<b id='cm'></b></div></div><div id='l-st'><h3>Stav</h3><div id='bars'></div></div><div id='l-kv'><h3>Kvantový skok</h3><div id='qd'></div><div class='big' id='qe'></div><div id='qs'></div><div id='qb'></div></div></div></section>
<section id='s-pip'><h2>Energie</h2><div class='pips' id='pp'></div><button id='pr' style='width:100%;margin-top:.5rem'>Vyrovnat</button><div id='pm' role='status'></div></section>
<section id='s-pos'><h2>Posádka a zranění</h2><div id='crew'></div><ul id='hu'></ul><div id='dd'></div></section>
<section id='s-uko'><h2>Sledovaný kontrakt</h2><div id='co' style='font-weight:600'></div><div id='ob' style='color:#aab4af'></div><div class='r'><span id='gi'></span><b id='en'></b></div><dl id='cd'></dl></section>
<section id='s-tez'><h2>Těžba a časovače</h2><h3>Signatura kamene</h3><form id='fs'><input id='sv' inputmode='numeric' aria-label='Číslo ze skeneru' placeholder='3185'><button>Určit</button></form><div id='so' style='margin-top:.5rem;font-weight:600'></div><hr><h3>Executive Hangar</h3><div id='hg'></div><hr><h3>Časovače</h3><ul id='ti'></ul><form id='ft'><input id='tn' aria-label='Název' placeholder='Stileron'><input id='tm' aria-label='Doba' placeholder='h:mm' style='max-width:5.5rem'><button>Přidat</button></form><button id='kt' style='margin-top:.5rem'>Tisk karty, 30 min</button></section>
<section id='s-che'><h2>Předletový checklist</h2><ul id='ck'></ul><form id='fc'><button id='cb'>Spustit</button></form></section>
<section id='s-den'><h2>Dnešní let</h2><div class='r'>Příjem<b id='ea'></b></div><div class='r'>Výdaje<b id='es'></b></div><div class='r'>Bilance za hodinu<b id='eh'></b></div><div class='r'>Skoky / přistání<b id='jl'></b></div><div class='r'>Zůstatek<b id='ue'></b></div></section>
<section id='s-hla'><h2>Hlášení</h2><ul id='lg'></ul></section>
<section id='s-ryc'><h2>Rychlost a výška</h2><div class='big' id='n1'></div><div>nad terénem</div><div class='big' id='n2'></div><div class='r'><span id='n14'></span><b id='n13'></b></div></section>
<section id='s-sta'><h2>Štíty a trup</h2><div id='n3'></div></section>
<section id='s-pal'><h2>Palivo</h2><div class='ga' id='n4'></div></section>
<section id='s-sko'><h2>Kvantový skok</h2><div id='n5'></div><div class='big' id='n6'></div><div id='n15'></div><div id='n7'></div></section>
<section id='s-cil'><h2>Cíl skoku</h2><div id='cn' class='hl'></div><dl id='cs'></dl></section>
<section id='s-kon'><h2>Přijaté kontrakty</h2><ul id='kl' class='kl'></ul></section>
<section id='s-lov'><h2>Lov blueprintů</h2><ul id='ll' class='kl'></ul></section>
<section id='s-tip'><h2>Tipy k lodi</h2><div id='tr'></div><div id='ty' class='hl'></div><ul id='tl' class='tl'></ul></section>
<section id='s-led'><h2>Kontrolky</h2><div class='le'><i id='e2'>L</i><i id='e1'>N</i><i id='e4'>R</i></div></section>
<section id='s-pre'><h2>Přepínače letu</h2><div class='bt' id='n8'></div></section>
<section id='s-mfd'><h2>MFD ve hře</h2><div class='bt' id='n9'></div></section>
<section id='s-sys'><h2>Systémy lodi</h2><ul id='n10'></ul></section>
<section id='s-hod'><h2>Hodiny</h2><div class='big' id='n11'></div><div id='n12'></div></section></div><div id='pk'><div><h2 id='pt'></h2><div id='pl'></div><button id='pz'>Zavřít</button></div></div><div id='ts' role='status'></div><script>
var K='k='+encodeURIComponent(new URLSearchParams(location.search).get('k')||''),$=function(i){return document.getElementById(i)},T=function(i,t){$(i).textContent=t},run=false,M=document.querySelector('main'),all=[].slice.call($('sto').children),el=function(t,x,c){var e=document.createElement(t);if(x!=null)e.textContent=x;if(c)e.className=c;return e};
function n(v){return v==null?'–':Math.round(v).toLocaleString('cs')}
function bars(id,a){var h=$(id);h.textContent='';a.forEach(function(x){if(x[1]==null)return;var p=Math.max(0,Math.min(1,x[1])),r=el('div',x[0],'r');r.appendChild(el('b',Math.round(p*100)+' %'));h.appendChild(r);var o=el('div',null,'b'),i=el('i');i.style.width=p*100+'%';if(!x[2])i.className=p<.2?'c':p<.4?'l':'';o.appendChild(i);h.appendChild(o)});if(!h.firstChild)h.textContent='Hra teď nic neposílá.'}
function list(id,a,f){var h=$(id);h.textContent='';a.forEach(function(x){var l=el('li');f(l,x);h.appendChild(l)})}
function post(u){return fetch(u+(u.indexOf('?')<0?'?':'&')+K,{method:'POST'}).then(function(r){tick();return r.text()})}
function dist(m){return m==null?'':m>1e9?(m/1e9).toFixed(1)+' Gm':m>1e6?(m/1e6).toFixed(1)+' Mm':n(m/1000)+' km'}
/* pipy: jedno klepnuti = jeden povel */
var P=[['weapons','Zbraně'],['engine','Motory'],['shields','Štíty']],pt;
function pip(u){clearTimeout(pt);post(u).then(function(t){T('pm',t);if(navigator.vibrate)navigator.vibrate(t?60:15);pt=setTimeout(function(){T('pm','')},4000)}).catch(function(){T('pm','MEKTOS neodpovídá')})}
P.forEach(function(p){var d=el('div'),b=function(x,c,u,l){var e=el('button',x,c);e.setAttribute('aria-label',p[1]+': '+l);e.onclick=function(){pip(u)};d.appendChild(e);return e},q='/pip?t='+p[0]+'&d=';b('MAX','',q+'max','maximum');b('+','p',q+'increase','přidat');p[2]=b(p[1],'t','/power?t='+p[0],'zapnout nebo vypnout');b('−','p',q+'decrease','ubrat');b('MIN','',q+'min','minimum');$('pp').appendChild(d)});$('pr').onclick=function(){pip('/pip?d=reset')};
/* rozlozeni: karty (stranky) s pripravenymi poli, zvlast na vysku a na sirku, kazde zarizeni ma svoje */
var L={};try{L=JSON.parse(localStorage.getItem('pb-ui'))||{}}catch(e){}L.z=L.z||100;L.b=L.b||{};
function keep(){try{localStorage.setItem('pb-ui',JSON.stringify(L))}catch(e){}}
/* pole ve dvanactinach: x, y, sirka, vyska */
var TP=[[[0,0,12,12]],[[0,0,6,12],[6,0,6,12]],[[0,0,12,6],[0,6,12,6]],[[0,0,4,12],[4,0,4,12],[8,0,4,12]],[[0,0,12,4],[0,4,12,4],[0,8,12,4]],[[0,0,6,6],[6,0,6,6],[0,6,6,6],[6,6,6,6]],[[0,0,8,12],[8,0,4,6],[8,6,4,6]],[[0,0,4,6],[0,6,4,6],[4,0,8,12]],[[0,0,12,7],[0,7,6,5],[6,7,6,5]],[[0,0,6,5],[6,0,6,5],[0,5,12,7]],[[0,0,8,6],[0,6,4,6],[4,6,4,6],[8,0,4,12]],[[0,0,4,12],[4,0,4,12],[8,0,4,6],[8,6,4,6]],[[0,0,12,4],[0,4,6,8],[6,4,6,4],[6,8,6,4]],[[0,0,4,6],[4,0,4,6],[8,0,4,6],[0,6,4,6],[4,6,4,6],[8,6,4,6]],[[0,0,6,4],[6,0,6,4],[0,4,6,4],[6,4,6,4],[0,8,6,4],[6,8,6,4]]];
function side(){return innerWidth>innerHeight?'l':'p'}
function def(){var a=side()=='l'?(innerHeight<500?[[1,'lod','pip'],[1,'pos','uko'],[1,'tez','che'],[1,'den','hla']]:[[10,'lod','pos','uko','pip'],[11,'tez','che','den','hla']]):innerWidth<600?[[0,'lod'],[0,'pip'],[2,'pos','uko'],[0,'tez'],[0,'che'],[2,'den','hla']]:[[12,'lod','pip','pos','uko'],[5,'tez','che','den','hla']];return pages(a.concat(news()))}
function news(){return innerWidth<600?[[2,'cil','tip'],[0,'kon'],[0,'lov']]:innerHeight<500?[[1,'cil','tip'],[1,'kon','lov']]:[[5,'cil','tip','kon','lov']]}
function pages(a){return a.map(function(x){return{t:x[0],c:x.slice(1).map(function(i){return's-'+i})}})}
var sd='',B,cp=0,ed=false;
function put(id,k,i){B.forEach(function(p){p.c=p.c.map(function(x){return x==id?null:x})});B[k].c[i]=id}
function draw(){sd=side();L.n=L.n||{};if(!L.b[sd])L.b[sd]=def();else if(!L.n[sd]){var U=[];L.b[sd].forEach(function(p){U=U.concat(p.c)});pages(news()).forEach(function(p){p.c=p.c.filter(function(i){return U.indexOf(i)<0});if(p.c.length)L.b[sd].push(p)})}if(!L.n[sd]){L.n[sd]=1;keep()}B=L.b[sd];cp=Math.min(cp,B.length-1);all.forEach(function(s){$('sto').appendChild(s)});M.textContent='';
B.forEach(function(p,k){var d=el('div',null,'kr');TP[p.t].forEach(function(r,i){var q=el('div',null,'sl');q.style.gridArea=(r[1]+1)+'/'+(r[0]+1)+'/span '+r[3]+'/span '+r[2];q.k=k;q.i=i;var s=p.c[i]&&$(p.c[i]);if(s)q.appendChild(s);else if(ed){var z=el('button','+ Přidat prvek','ad');z.onclick=function(){pick(k,i)};q.appendChild(z)}d.appendChild(q)});M.appendChild(d)});
var t=$('dt');t.textContent='';if(B.length>1){var a=function(x,l,f,c){var z=el('button',x,c);z.setAttribute('aria-label',l);z.onclick=f;t.appendChild(z)};a('‹','Předchozí karta',function(){turn(cp-1)});B.forEach(function(p,k){a('●','Karta '+(k+1),function(){turn(k)},'d')});a('›','Další karta',function(){turn(cp+1)})}
turn(cp,true);dots();size()}
function dots(){[].forEach.call(document.querySelectorAll('#dt .d'),function(z,k){z.className='d'+(k==cp?' on':'')});[].forEach.call($('tpl').children,function(z,k){z.classList.toggle('on',B[cp].t==k)})}
function turn(k,now){k=Math.max(0,Math.min(B.length-1,k));cp=k;var d=M.children[k];if(d)M.scrollTo({left:d.offsetLeft-M.offsetLeft,behavior:now||matchMedia('(prefers-reduced-motion:reduce)').matches?'instant':'smooth'});dots()}
var st;M.addEventListener('scroll',function(){clearTimeout(st);st=setTimeout(function(){var k=Math.round(M.scrollLeft/(M.clientWidth+1));if(k!=cp&&B[k]){cp=k;dots()}},90)});
/* text v poli se zmensi nebo zvetsi tak, aby se veslo vsechno */
function fitOne(s){var c=s.querySelector('.in');if(!c||!s.clientHeight)return;var g=getComputedStyle(s),h=s.clientHeight-parseFloat(g.paddingTop)-parseFloat(g.paddingBottom),w=s.clientWidth-parseFloat(g.paddingLeft)-parseFloat(g.paddingRight),ok=function(z){c.style.zoom=z;return c.getBoundingClientRect().height<=h+1&&s.scrollWidth<=s.clientWidth+1},a=.5,b=1.45;if(ok(b)){s.fz=b;return}for(var i=0;i<7;i++){var m=(a+b)/2;if(ok(m))a=m;else b=m}c.style.zoom=a;s.fz=a}
function size(){document.documentElement.style.fontSize=17*L.z/100+'px';T('zv',L.z+' %');all.forEach(function(s){if(s.parentNode!=$('sto'))fitOne(s)})}
function where(id){var w=-1;B.forEach(function(p,k){if(TP[p.t].some(function(r,i){return p.c[i]==id}))w=k});return w}
/* nabidka prvku pro prazdne pole; i<0 = prvni volne na karte, jinak nova karta */
function pick(k,i){var h=$('pl');h.textContent='';T('pt','Přidat prvek na kartu '+(k+1));var add=function(s,note){var z=el('button',s.dataset.n);if(note)z.appendChild(el('small',note));z.onclick=function(){var a=k,n=i;if(n<0)TP[B[a].t].forEach(function(r,m){if(n<0&&!B[a].c[m])n=m});if(n<0){B.splice(a+1,0,{t:0,c:[]});a++;n=0}put(s.id,a,n);cp=a;$('pk').style.display='none';keep();draw()};h.appendChild(z)},
f=all.filter(function(s){return where(s.id)<0}),o=all.filter(function(s){var w=where(s.id);return w>=0&&(w!=k||i>=0)});if(f.length){h.appendChild(el('h3','Ještě nepoužité'));f.forEach(function(s){add(s)})}if(o.length){h.appendChild(el('h3','Přesunout sem'));o.forEach(function(s){var w=where(s.id);add(s,w==k?'z téhle karty':'z karty '+(w+1))})}$('pk').style.display='flex'}
$('pz').onclick=function(){$('pk').style.display='none'};$('pk').onclick=function(e){if(e.target==this)this.style.display='none'};$('kp').onclick=function(){pick(cp,-1)};
TP.forEach(function(t,n){var z=el('button',null,'tp');z.setAttribute('aria-label','Rozvržení '+(n+1)+', počet polí '+t.length);t.forEach(function(r){var i=el('i');i.style.cssText='left:'+(r[0]/12*88+6)+'%;top:'+(r[1]/12*84+8)+'%;width:calc('+r[2]/12*88+'% - 2px);height:calc('+r[3]/12*84+'% - 2px)';z.appendChild(i)});z.onclick=function(){var p=B[cp],o=p.c.filter(function(x){return x}),m=t.length;p.t=n;p.c=o.slice(0,m);var rest=o.slice(m);if(rest.length)B.splice(cp+1,0,{t:rest.length==1?0:rest.length==2?(side()=='l'?1:2):rest.length<5?5:13,c:rest});keep();draw()};$('tpl').appendChild(z)});
all.forEach(function(s){var d=el('div',null,'in');s.dataset.n=s.querySelector('h2').textContent;while(s.firstChild)d.appendChild(s.firstChild);s.appendChild(d);var x=el('button','×','hx');x.setAttribute('aria-label','Skrýt: '+s.dataset.n);x.onclick=function(){B.forEach(function(p){p.c=p.c.map(function(y){return y==s.id?null:y})});keep();draw()};s.appendChild(x);
s.addEventListener('pointerdown',function(e){if(!ed||e.target==x||!e.isPrimary)return;e.preventDefault();var G=$('gh'),hit=null,et=0,X=e.clientX,Y=e.clientY,on=false;try{s.setPointerCapture(e.pointerId)}catch(q){}
var look=function(){G.style.left=X+'px';G.style.top=Y+'px';var t=document.elementFromPoint(X,Y);t=t&&t.closest('.sl');if(t!=hit){if(hit)hit.classList.remove('hi');hit=t;if(hit)hit.classList.add('hi')}},tm=setInterval(function(){if(!on)return;var v=X<26?-1:X>innerWidth-26?1:0;if(!v){et=0;return}if(++et==5){turn(cp+v);et=-4}look()},100);
var mv=function(v){if(v.pointerId!=e.pointerId)return;X=v.clientX;Y=v.clientY;if(!on){if(Math.abs(X-e.clientX)+Math.abs(Y-e.clientY)<8)return;on=true;G.textContent=s.dataset.n;G.style.display='block';s.classList.add('mv')}look()},up=function(v){if(v.pointerId!=e.pointerId)return;clearInterval(tm);removeEventListener('pointermove',mv);removeEventListener('pointerup',up);removeEventListener('pointercancel',up);G.style.display='none';s.classList.remove('mv');if(hit)hit.classList.remove('hi');
if(on&&hit&&v.type=='pointerup'&&hit!=s.parentNode){var f=s.parentNode,o=B[hit.k].c[hit.i]||null;B[f.k].c[f.i]=o;B[hit.k].c[hit.i]=s.id;cp=hit.k;keep();draw()}};addEventListener('pointermove',mv);addEventListener('pointerup',up);addEventListener('pointercancel',up)})});
$('ka').onclick=function(){B.splice(cp+1,0,{t:5,c:[]});cp++;keep();draw()};$('kd').onclick=function(){if(B.length<2){B[0].c=[]}else B.splice(cp,1);keep();draw()};
$('eb').onclick=function(){ed=!ed;document.body.classList.toggle('ed',ed);T('eb',ed?'Hotovo':'Upravit UI');if(!ed&&B.length>1){L.b[sd]=B.filter(function(p){return p.c.some(function(x){return x})});if(!L.b[sd].length)delete L.b[sd];keep()}draw()};$('zm').onclick=function(){L.z=Math.max(70,L.z-10);keep();size()};$('zp').onclick=function(){L.z=Math.min(200,L.z+10);keep();size()};$('rs').onclick=function(){delete L.b[sd];L.z=100;cp=0;keep();draw()};
var rt;addEventListener('resize',function(){clearTimeout(rt);rt=setTimeout(function(){if(side()!=sd){cp=0;draw()}else{turn(cp,true);size()}},120)});draw();
var ver,busy=false;function tick(){if(busy)return;busy=true;fetch('/data?'+K).then(function(r){if(!r.ok)throw 0;return r.json()}).then(function(d){if(ver&&d.ver!=ver&&!ed){location.reload();return}ver=d.ver;
$('al').style.display=d.alert?'block':'none';T('al',d.alert);T('ship',d.ship||'Nejsi v lodi');T('mode',d.ship?d.mode:'');T('place',(d.place||'')+(d.arm?' (zóna příměří)':''));
T('sp',d.ship?n(d.speed)+' m/s':'–');T('ra',d.radar==null||!d.ship?'–':n(d.radar)+' m');T('ge',d.gear);T('cm',d.ship?d.decoy+' / '+d.noise:'–');
var x=d.x||{};row1('sp',!on('ryc'));row1('ra',!on('ryc'));row1('cl',!on('ryc')&&x.climb!=null);T('cl',up(x.climb));var bs=[];if(!on('sta'))bs.push(['Štíty',d.shield],['Trup',d.hull]);if(!on('pal'))bs.push(['Vodík',d.h2],['Kvantové palivo',d.qf]);$('l-st').style.display=bs.length?'':'none';$('l-kv').style.display=on('sko')?'none':'';T('qs',d.q==4?x.jspeed:'');bars('bars',d.ship?bs:[]);T('qd',d.dest||(d.q==4?'Letíš':'Bez cíle'));T('qe',d.q==4&&d.eta!=null?tm(d.eta)+'  '+dist(d.dist):'');bars('qb',d.ship?[['Nabití',d.spool,1],['Zaměření',d.calib,1]]:[]);
P.forEach(function(p){var v=d.pw&&d.pw[p[0]];p[2].className='t'+(v==null?'':v?' on':' off');p[2].parentNode.className=v===false?'of':'';p[2].textContent=p[1]+'\n'+(v==null?'–':v?'zapnuto':'vypnuto')});
mfd(d);extra(d);
T('co',d.contract||'Žádný sledovaný kontrakt');T('ob',d.objective?d.objective+(d.ot?' ('+d.od+'/'+d.ot+')':''):'');bars('crew',[['Zdraví',d.health],['Kyslík',d.oxygen],['Jídlo',d.hunger],['Pití',d.thirst]]);
T('ea',n(d.earned)+' aUEC');T('es',n(d.spent)+' aUEC');T('eh',d.perhour==null?'po 5 minutách':n(d.perhour)+' aUEC');T('jl',d.jumps+' / '+d.landings);T('ue',d.uec?n(d.uec)+' aUEC':'–');
run=d.ckrun;T('cb',run?'Zastavit':'Spustit');list('ck',d.ck,function(l,x){l.textContent=(x[1]=='d'?'✓ ':x[1]=='a'?'▸ ':'')+x[0];l.className=x[1]});
T('hg',d.hg);
list('ti',d.timers,function(l,x){l.className='r';l.textContent=x[1];var b=el('b',x[2]+' '),z=el('button','×');z.setAttribute('aria-label','Smazat '+x[1]);z.style.padding='.1rem .55rem';z.onclick=function(){post('/timerdel?id='+x[0])};b.appendChild(z);l.appendChild(b)});
list('lg',d.log,function(l,x){l.textContent=x});if(!ed&&document.activeElement.tagName!='INPUT')all.forEach(function(s){var c=s.firstChild,q=c.textContent.length+'/'+c.querySelectorAll('*').length;if(s.parentNode!=$('sto')&&s.q!=q){s.q=q;fitOne(s)}})}).catch(function(){T('ship','MEKTOS neodpovídá');T('mode','')}).then(function(){busy=false})}
$('fc').onsubmit=function(e){e.preventDefault();post('/checklist?on='+(run?0:1))};
$('fs').onsubmit=function(e){e.preventDefault();fetch('/sig?v='+encodeURIComponent($('sv').value.replace(/\s/g,''))+'&'+K).then(function(r){return r.text()}).then(function(t){T('so',t)})};
$('kt').onclick=function(){post('/timer?n=Tisk%20karty&m=30')};
$('ft').onsubmit=function(e){e.preventDefault();post('/timer?n='+encodeURIComponent($('tn').value)+'&m='+encodeURIComponent($('tm').value)).then(function(){$('tn').value=$('tm').value=''})};
/* cela obrazovka ve stylu MFD */
var V=el('div');V.id='mfd';V.innerHTML=""<div id='mh'><span id='mi'></span><b id='mo'></b><button id='mx'>Zpět</button></div><div id='mv'></div><div id='mm' role='status'></div><div id='mn'><button id='ml' aria-label='Předchozí obrazovka'>‹</button><div id='mt'><span id='mq'></span><i id='mk'></i></div><button id='mr' aria-label='Další obrazovka'>›</button></div>"";document.body.appendChild(V);
var G=[],gi=0,mt2;function say(t){T('mm',t);var s=$('ts');s.textContent=t;s.style.display=t&&!L.v?'block':'none';clearTimeout(mt2);mt2=setTimeout(function(){T('mm','');s.style.display='none'},4000)}
function cmd(u,b){if(b){b.classList.add('hit');setTimeout(function(){b.classList.remove('hit')},140)}if(navigator.vibrate)navigator.vibrate(15);post(u).then(say).catch(function(){say('MEKTOS neodpovídá')})}
function page(id,name,mfd,build){var e=el('div',null,'pg');build(e);$('mv').appendChild(e);G.push({id:id,n:name,m:mfd,e:e})}
function go(i,user){gi=(i+G.length)%G.length;G.forEach(function(p,k){p.e.classList.toggle('on',k==gi)});T('mq',G[gi].n.toUpperCase());T('mk',G.map(function(p,k){return k==gi?'●':'○'}).join(''));L.p=G[gi].id;keep();if(user&&L.f&&G[gi].m)cmd('/mfd?t='+G[gi].m)}
var C={},S={};
page('pip','Energie','power',function(e){var w=el('div');w.id='cw';e.appendChild(w);
P.forEach(function(p){var c=el('div',null,'co'),q='/pip?t='+p[0]+'&d=',b=function(x,d,k,l){var z=el('button',x,k);z.setAttribute('aria-label',p[1]+': '+l);c.appendChild(z);z.onclick=function(){if(z.sw){z.sw=0;return}cmd(q+d,z)};
if(k){var y0=0,x0=0;z.onpointerdown=function(v){y0=v.clientY;x0=v.clientX;z.sw=0;z.setPointerCapture(v.pointerId)};z.onpointerup=function(v){var dy=v.clientY-y0;if(Math.abs(dy)>45&&Math.abs(dy)>Math.abs(v.clientX-x0)*1.5){z.sw=1;setTimeout(function(){z.sw=0},50);cmd(q+(dy<0?'increase':'decrease'),z)}}}return z};
b('MAX','max','','maximum');b('+','increase','bg','přidat');var m=el('div',p[1],'nm');m.appendChild(el('small','–'));c.appendChild(m);b('−','decrease','bg','ubrat');b('MIN','min','','minimum');C[p[0]]=c;w.appendChild(c)});
var s=el('div');s.id='ms';e.appendChild(s);var a=el('button','LOĎ\ndrž');a.style.whiteSpace='pre-line';a.setAttribute('aria-label','Napájení celé lodi, podrž');var h;a.onpointerdown=function(){h=setTimeout(function(){h=0;cmd('/power?t=all',a)},700)};a.onpointerup=a.onpointerleave=function(){if(h){clearTimeout(h);h=0;say('Napájení celé lodi: podrž tlačítko.')}};s.appendChild(a);
P.forEach(function(p){var b=el('button',p[1]);b.setAttribute('aria-label',p[1]+': zapnout nebo vypnout');b.onclick=function(){cmd('/power?t='+p[0],b)};S[p[0]]=b;s.appendChild(b)});var r=el('button','Vyrovnat');r.onclick=function(){cmd('/pip?d=reset',r)};s.appendChild(r)});
page('stav','Stav lodi','self',function(e){e.innerHTML=""<div class='gd'><div id='m1'></div><div id='m2'></div><div id='m9'></div></div>""});
var W=[['decoupled','Decoupled'],['gsafe','Ochrana G'],['limiter','Omezovač'],['gravity','Vyrovnání gravitace'],['vtol','VTOL'],['lights','Světla'],['night','Noční vidění']],wb={};
page('let','Let','ifcs',function(e){var g=el('div',null,'gd');e.appendChild(g);var i=el('div',null,'wd');i.innerHTML=""<div class='r'>Rychlost<b id='m3'></b></div><div class='r'>Výška nad terénem<b id='m4'></b></div><div class='r'>Podvozek<b id='m5'></b></div>"";g.appendChild(i);W.forEach(function(x){var b=el('button',x[1]);b.onclick=function(){cmd('/sw?t='+x[0],b)};wb[x[0]]=b;g.appendChild(b)})});
page('skok','Kvantový skok','',function(e){e.innerHTML=""<div class='gd'><div class='wd' id='m6' style='font-size:1.5rem'></div><div class='wd big' id='m7'></div><div class='wd' id='m8'></div></div>""});
page('hra','MFD ve hře','',function(e){var g=el('div',null,'gd');e.appendChild(g);var b=function(h,x,t,l){var z=el('button',x);if(l)z.setAttribute('aria-label',l);z.onclick=function(){cmd('/mfd?t='+t,z)};h.appendChild(z)};
[['main','Hlavní MFD'],['castl','Levá projekce'],['castr','Pravá projekce'],['power','Energie'],['self','Stav lodi'],['ifcs','Let (IFCS)'],['target','Cíl'],['scan','Skenování'],['config','Konfigurace'],['comms','Komunikace'],['diag','Diagnostika']].forEach(function(x){b(g,x[1],x[0])});
var d=el('div',null,'pad wd');g.appendChild(d);b(d,'⇤','prev','předchozí stránka');b(d,'▲','up','kurzor nahoru');b(d,'⇥','next','další stránka');b(d,'◀','left','kurzor vlevo');b(d,'▼','down','kurzor dolů');b(d,'▶','right','kurzor vpravo');
var f=el('button','');f.className='wd';var u=function(){f.textContent=(L.f?'✓ ':'')+'Listování přepíná i MFD ve hře';f.classList.toggle('on',!!L.f)};f.onclick=function(){L.f=!L.f;keep();u()};u();g.appendChild(f)});
var wt={};W.forEach(function(x){var z=el('button',x[1]);z.onclick=function(){cmd('/sw?t='+x[0],z)};wt[x[0]]=z;$('n8').appendChild(z)});
[['power','Energie'],['self','Stav lodi'],['ifcs','Let (IFCS)'],['target','Cíl'],['scan','Skenování'],['config','Konfigurace'],['comms','Komunikace'],['diag','Diagnostika']].forEach(function(x){var z=el('button',x[1]);z.onclick=function(){cmd('/mfd?t='+x[0],z)};$('n9').appendChild(z)});
function tm(s){s=Math.max(0,Math.round(s));var h=Math.floor(s/3600),m=Math.floor(s/60)%60,x=s%60;return (h?h+':'+(m<10?'0':''):'')+m+':'+(x<10?'0':'')+x}
/* co ma vlastni dlazdici na karte, to uz se v dlazdici Lod neopakuje */
function on(i){return $('s-'+i).parentNode!=$('sto')}
function row1(i,v){$(i).parentNode.style.display=v?'':'none'}
function up(v){return v==null?'':Math.abs(v)<.5?'0 m/s':(v<0?'▼ ':'▲ ')+n(Math.abs(v))+' m/s'}
function dl(i,a){var h=$(i);h.textContent='';(a||[]).forEach(function(x){h.appendChild(el('dt',x[0]));h.appendChild(el('dd',x[1]))})}
function de(v){return v.toLocaleString('cs',{maximumFractionDigits:v<10?2:1})}
/* budik: oblouk 240 stupnu, rucicka, procenta a pod tim kolik z kolika */
function gauge(h,name,v,cap,note){var o=el('div'),N='http://www.w3.org/2000/svg',g=document.createElementNS(N,'svg');g.setAttribute('viewBox','0 0 120 98');g.setAttribute('role','img');g.setAttribute('aria-label',name+(v==null?'':' '+Math.round(v*100)+' %'));
var pt=function(p,r){var a=(150+240*p)*Math.PI/180;return (60+r*Math.cos(a)).toFixed(1)+' '+(58+r*Math.sin(a)).toFixed(1)},add=function(t,q){var e=document.createElementNS(N,t);for(var k in q)e.setAttribute(k,q[k]);g.appendChild(e);return e},arc=function(a,b,c,w){add('path',{d:'M'+pt(a,48)+'A48 48 0 '+((b-a)*240>180?1:0)+' 1 '+pt(b,48),fill:'none',stroke:c,'stroke-width':w})};
arc(0,1,'#1e293b',9);arc(0,.2,'#7f1d1d',3);for(var i=0;i<=4;i++)add('path',{d:'M'+pt(i/4,40)+'L'+pt(i/4,35),stroke:'#64748b','stroke-width':2});var p=v==null?null:Math.max(0,Math.min(1,v)),c=p==null?'#64748b':p<.2?'#f87171':p<.4?'#fbbf24':'#4ade80';if(p>.004)arc(0,p,c,9);if(p!=null){add('path',{d:'M60 58L'+pt(p,34),stroke:'#f8fafc','stroke-width':2.5,'stroke-linecap':'round'});add('circle',{cx:60,cy:58,r:4,fill:'#f8fafc'})}
add('text',{x:60,y:91,'font-size':20}).textContent=p==null?'–':Math.round(p*100)+' %';o.appendChild(g);o.appendChild(el('div',name));o.appendChild(el('b',p==null?'–':cap>0?de(p*cap)+' z '+de(cap):Math.round(p*100)+' ze 100 %'));if(note)o.appendChild(el('small',note));h.appendChild(o)}
function extra(d){var u=d.ship,x=d.x||{};T('n14',u&&x.sea?x.sea:'');T('n13',u?up(x.climb):'');$('n13').style.color=x.danger?'#f87171':'';T('n15',d.q==4?x.jspeed:'');
var gh=$('n4'),gk=[u?1:0,d.h2,d.qf,x.hcap,x.qcap].join();if(gh.k!=gk){gh.k=gk;gh.textContent='';gauge(gh,'Vodík',u?d.h2:null,x.hcap);gauge(gh,'Kvantové palivo',u?d.qf:null,x.qcap,u&&d.qf!=null&&x.range>0?'dolet asi '+dist(x.range*d.qf):'')}
T('cn',x.dname||'Bez cíle');dl('cs',x.dlines);T('gi',x.giver||'');T('en',x.ends||'');dl('cd',d.contract?x.clines:[]);
list('kl',x.deals||[],function(l,y){l.appendChild(el('b',y[0]));if(y[1])l.appendChild(el('span',y[1]));if(y[2])l.appendChild(el('small',y[2],y[2][0]=='★'?'w':''))});if(!(x.deals||[]).length)T('kl','Žádný přijatý kontrakt.');
list('ll',x.hunt||[],function(l,y){l.appendChild(el('b','★ '+y[0],'w'));l.appendChild(el('small',y[1]))});if(!(x.hunt||[]).length)T('ll','Zatím nic nelovíš. Vyber si v MEKTOSu v kartě Blueprinty.');
T('tr',x.ride||(u?'Pro tuhle loď data nemám.':'Nasedni do lodi.'));T('ty',x.style||'');list('tl',x.tips||[],function(l,y){l.textContent=y});
list('hu',x.hurt||[],function(l,y){l.appendChild(el('b',y[0]+' '+y[1]+' '));l.appendChild(document.createTextNode(y[2]))});T('dd',(x.death||[]).length?'Poslední smrt: '+x.death[0]+', '+x.death[1]:'');
[2,1,4].forEach(function(b){var g=x.leds&b,r=x.leds&b*8;$('e'+b).className=g&&r?'o':g?'g':r?'c':''});T('n1',u?n(d.speed)+' m/s':'–');T('n2',!u||d.radar==null?'–':n(d.radar)+' m');bars('n3',u?[['Štíty',d.shield],['Trup',d.hull]]:[]);T('n5',d.dest||(d.q==4?'Letíš':'Bez cíle'));T('n6',d.q==4&&d.eta!=null?tm(d.eta)+'  '+dist(d.dist):'');bars('n7',u?[['Nabití',d.spool,1],['Zaměření',d.calib,1]]:[]);
W.forEach(function(x){var v=d.sw&&d.sw[x[0]];wt[x[0]].className=v?'on':'';wt[x[0]].textContent=x[1]+'\n'+(v==null?'–':v?'zapnuto':'vypnuto')});
list('n10',u?[['weapons','Zbraně'],['engine','Motory'],['shields','Štíty'],['coolers','Chlazení'],['sensors','Radar'],['life','Podpora života'],['gravgen','Gravitace']]:[],function(l,x){var v=d.pw[x[0]];l.className='r';l.textContent=x[1];l.appendChild(el('b',v==null?'–':v?'zapnuto':'vypnuto'))});if(!u)T('n10','Nejsi v lodi.');
var t=new Date();T('n11',t.toLocaleTimeString('cs',{hour:'2-digit',minute:'2-digit'}));T('n12',t.toLocaleDateString('cs',{weekday:'long',day:'numeric',month:'long'}))}
function full(on){document.body.classList.toggle('mf',on);L.v=on;keep();if(on)go(Math.max(0,G.map(function(p){return p.id}).indexOf(L.p)))}
$('mb').onclick=function(){L.p='pip';full(true);var r=document.documentElement;if(r.requestFullscreen)r.requestFullscreen().catch(function(){})};$('mx').onclick=function(){full(false);if(document.fullscreenElement)document.exitFullscreen()};
$('ml').onclick=function(){go(gi-1,1)};$('mr').onclick=function(){go(gi+1,1)};(function(){var x=null;$('mt').onpointerdown=function(e){x=e.clientX;this.setPointerCapture(e.pointerId)};$('mt').onpointerup=function(e){if(x!=null&&Math.abs(e.clientX-x)>40)go(gi+(e.clientX<x?1:-1),1);x=null}})();
function mfd(d){T('mi',d.ship||'Nejsi v lodi');T('mo',d.ship?d.mode:'');for(var k in C){var v=d.pw&&d.pw[k];C[k].classList.toggle('on',v===true);C[k].classList.toggle('off',v===false);C[k].querySelector('small').textContent=v==null?'–':v?'zapnuto':'vypnuto';if(S[k])S[k].className=v==null?'':v?'on':'off'}
list('m9',d.ship?[['coolers','Chlazení'],['sensors','Radar'],['life','Podpora života'],['gravgen','Gravitace']]:[],function(l,x){var v=d.pw[x[0]];l.className='r';l.textContent=x[1];l.appendChild(el('b',v==null?'–':v?'zapnuto':'vypnuto'))});
bars('m1',d.ship?[['Štíty',d.shield],['Trup',d.hull]]:[]);bars('m2',d.ship?[['Vodík',d.h2],['Kvantové palivo',d.qf]]:[]);T('m3',d.ship?n(d.speed)+' m/s':'–');T('m4',d.radar==null||!d.ship?'–':n(d.radar)+' m');T('m5',d.gear);W.forEach(function(x){var v=d.sw&&d.sw[x[0]];wb[x[0]].className=v?'on':'';wb[x[0]].textContent=x[1]+'\n'+(v==null?'–':v?'zapnuto':'vypnuto')});
T('m6',d.dest||(d.q==4?'Letíš':'Bez cíle'));T('m7',d.q==4&&d.eta!=null?tm(d.eta)+'  '+dist(d.dist):'');bars('m8',d.ship?[['Nabití',d.spool,1],['Zaměření',d.calib,1]]:[])}
if(L.v)full(true);
tick();setInterval(tick,500);</script></body></html>";
    }

    // ---------- Vse dohromady ----------
    class Avionics
    {
        readonly Settings cfg; readonly Telemetry tele; readonly Engine engine; readonly GearGuard guard; readonly Action<string> note; readonly Func<bool> missile;
        public readonly Callouts Voice = new Callouts(); public readonly Checklist Check = new Checklist(); public readonly Diary Log = new Diary(); public readonly Timers Refinery; public readonly WebScreen Web = new WebScreen();
        public readonly Hangar Hangar = new Hangar(); public Snap Now = new Snap(); readonly List<string> recent = new List<string>(); bool? power; double qMax, hMax; string shipWas = ""; volatile string json = "{}"; string fields = "";

        public Avionics(Settings c, Telemetry t, Engine e, GearGuard g, Func<bool> inbound, Action<string> say)
        {
            cfg = c; tele = t; engine = e; guard = g; missile = inbound; note = say;
            Refinery = new Timers(Path.Combine(Path.GetDirectoryName(Settings.DefaultPath), "casovace.txt"));
            Voice.On = cfg.On;
            Voice.Say += delegate(string id, string text) { Note(text); Speak(id); var h = Caution; if (h != null && Callouts.IsWarning(id) && cfg.On("warnled")) h(); };
            Check.Say += Speak;
            Refinery.Due += delegate(Timers.T x) { if (!cfg.On("refinery")) return; Note("Doběhlo: " + x.Name); if (cfg.Sound) Sound.Ding(); };
            Item("ck.power", "Napájení (BAT nahoru)", () => engine.SwitchOn("power")); Item("ck.engines", "Motory (ALT nahoru)", () => engine.SwitchOn("engines")); Item("ck.shields", "Štíty", () => engine.SwitchOn("shields"));
            Item("ck.radar", "Radar má proud", () => tele.State("sensors")); Item("ck.lights", "Světla", () => engine.SwitchOn("lights"));
            Item("ck.gear", "Podvozek venku", () => guard.Lever == null ? (bool?)null : guard.Lever.Value && (tele.Gear == GearState.Unknown || tele.Gear == GearState.Deployed));
            Item("ck.fuel", "Palivo", () => double.IsNaN(Now.H2) || !Now.Ship ? (bool?)null : true);
            if (cfg.WebKey == "") cfg.WebKey = WebScreen.NewKey();
            Web.Key = cfg.WebKey; Web.Data = () => json;
        }
        // po aktualizaci programu se otevrene stranky samy obnovi
        static readonly string Version = typeof(Avionics).Module.ModuleVersionId.ToString("N");
        // funkce, ktere jde prepnout ze stranky Let na druhe obrazovce
        public static readonly string[] Switches = { "decoupled", "gsafe", "limiter", "gravity", "vtol", "lights", "night" };
        void Item(string id, string text, Func<bool?> done) { Check.Items.Add(new Checklist.Item { Id = id, Text = text, Done = done }); }
        public volatile bool Choking; public volatile string Extra = "{}"; public event Action Caution, Died;
        void Speak(string id) { if (cfg.Sound) Sound.Later(id); }
        public void Note(string t) { note(t); recent.Insert(0, DateTime.Now.ToString("HH:mm") + "  " + t); if (recent.Count > 8) recent.RemoveAt(8); }

        // vola se z okna zhruba petkrat za vterinu
        public void Tick(DateTime now)
        {
            Now = cfg.Mode == OutMode.Game ? tele.Read() : new Snap(); var s = Now;
            if (s.Class != shipWas && s.Ship) { shipWas = s.Class; qMax = hMax = 0; Program.Trace("lod " + s.Class + ": " + Summary(s)); }
            Voice.Tick(s, now);
            Log.On = cfg.Opt["diary"]; Log.Tick(s, now);
            int ev; while (tele.Events.TryDequeue(out ev)) if (ev == 2) { Log.Death(now, s); var dd = Died; if (dd != null) dd(); }
            var fl = cfg.Mode == OutMode.Game ? tele.FlightFlags() : null;
            if (fl != null && flags != null) { string df = Diff(flags, fl); if (df != "") Program.Trace("let: " + df); }
            else if (fl != null) Program.Trace("let na zacatku: " + Diff(new Dictionary<string, long>(), fl));
            flags = fl;
            Check.Tick(now); Refinery.Tick(now);
            bool? pw = engine.SwitchOn("power"); if (power != null && pw != null && pw != power && cfg.Opt["cockpit"] && cfg.Sound) Sound.Power(pw.Value); power = pw;
            string f = s.Ship ? "Q" + s.Q + " nav" + s.Nav + " zem" + (s.Landed ? 1 : 0) + " stit" + (s.ShieldGen ? 1 : 0) : ""; if (f != fields) { fields = f; if (f != "") Program.Trace("stav " + Summary(s)); }
            json = Json(s, now);
        }
        Dictionary<string, long> flags;
        // chybejici pole znamena nulu (tak to hra posila)
        public static string Diff(Dictionary<string, long> a, Dictionary<string, long> b)
        {
            var k = new List<string>(b.Keys); foreach (var x in a.Keys) if (!b.ContainsKey(x)) k.Add(x);
            k.Sort(StringComparer.Ordinal); var o = new List<string>();
            foreach (var x in k) { long p, q; a.TryGetValue(x, out p); b.TryGetValue(x, out q); if (p != q) o.Add(x + " " + p + "->" + q); }
            return string.Join(", ", o.ToArray());
        }
        static string Summary(Snap s)
        {
            Func<double, string> n = WebScreen.J;
            return "Q=" + s.Q + " spool=" + n(s.Spool) + " calib=" + n(s.Calib) + " eta=" + n(s.Eta) + " dist=" + n(s.Dist) + " op=" + s.OpMode + " nav=" + s.Nav + " zem=" + s.Landed + " radarAlt=" + n(s.Radar) + " H2=" + n(s.H2) + " QF=" + n(s.QFuel) + " stit=" + n(s.Shield) + "/" + s.ShieldGen + " trup=" + n(s.Hull)
                + " jidlo=" + n(s.Hunger) + " piti=" + n(s.Thirst) + " O2=" + n(s.Oxygen) + " t=" + n(s.Temp);
        }
        public byte? Leds(DateTime now) { return cfg.Opt["qled"] && cfg.Mode == OutMode.Game ? JumpLeds.Get(Now, now) : null; }

        string Json(Snap s, DateTime now)
        {
            Func<double, string> n = WebScreen.J; Func<string, string> t = WebScreen.J; var o = new StringBuilder("{"); var ci = CultureInfo.InvariantCulture;
            string[] gear = { "–", "zasunutý", "vysouvá se", "vysunutý", "zasouvá se" }; int g = (int)s.Gear;
            o.Append("\"alert\":" + t(missile() ? "RAKETA" : Choking ? "DUSÍŠ SE, NASAĎ HELMU" : guard.Warned ? "PODVOZEK NESOUHLASÍ S PÁKOU" : "") + ",\"ship\":" + t(s.Ship ? s.Name == "" ? "Loď" : s.Name : "") + ",\"mode\":" + t(s.ModeText) + ",\"place\":" + t(s.Place) + ",\"arm\":" + (s.Armistice ? "true" : "false"));
            o.Append(",\"speed\":" + n(s.Speed) + ",\"radar\":" + n(s.Radar) + ",\"gear\":" + t(g >= 0 && g < 5 ? gear[g] : "–") + ",\"decoy\":" + s.Decoy + ",\"noise\":" + s.Noise);
            o.Append(",\"shield\":" + n(s.Shield) + ",\"hull\":" + n(s.Hull) + ",\"h2\":" + n(Callouts.Fuel(s.H2, ref hMax)) + ",\"qf\":" + n(Callouts.Fuel(s.QFuel, ref qMax)));
            Func<string, string> pw = delegate(string id) { bool? v = s.Ship ? tele.State(id) : null; return v == null ? "null" : v.Value ? "true" : "false"; };
            o.Append(",\"pw\":{\"weapons\":" + pw("weapons") + ",\"engine\":" + pw("engines") + ",\"shields\":" + pw("shields") + ",\"coolers\":" + pw("coolers") + ",\"sensors\":" + pw("sensors") + ",\"life\":" + pw("life") + ",\"gravgen\":" + pw("gravgen") + "},\"sw\":{" + string.Join(",", Array.ConvertAll(Switches, x => "\"" + x + "\":" + pw(x))) + "},\"act\":" + (cfg.On("webpips") ? "true" : "false"));
            o.Append(",\"ver\":\"" + Version + "\""); o.Append(",\"q\":" + s.Q + ",\"spool\":" + n(s.Spool) + ",\"calib\":" + n(s.Calib) + ",\"eta\":" + n(s.Eta) + ",\"dist\":" + n(s.Dist) + ",\"dest\":" + t(s.Dest));
            o.Append(",\"contract\":" + t(s.Contract) + ",\"objective\":" + t(s.Objective) + ",\"od\":" + s.ObjDone + ",\"ot\":" + s.ObjTotal + ",\"health\":" + n(s.Health) + ",\"oxygen\":" + n(s.Oxygen) + ",\"hunger\":" + n(s.Hunger) + ",\"thirst\":" + n(s.Thirst));
            o.Append(",\"earned\":" + Log.Earned.ToString(ci) + ",\"spent\":" + Log.Spent.ToString(ci) + ",\"perhour\":" + n(Log.PerHour) + ",\"jumps\":" + Log.Jumps + ",\"landings\":" + Log.Landings + ",\"uec\":" + s.Uec.ToString(ci));
            var l = new List<string>(); for (int i = 0; i < Check.Items.Count; i++) l.Add("[" + t(Check.Items[i].Text) + ",\"" + (Check.Active ? i == Check.At ? "a" : i < Check.At ? "d" : "" : Check.Finished ? "d" : "") + "\"]");
            o.Append(",\"ckrun\":" + (Check.Active ? "true" : "false") + ",\"ck\":[" + string.Join(",", l.ToArray()) + "]"); l.Clear();
            lock (Refinery.All) foreach (var x in Refinery.All) l.Add("[" + x.Id + "," + t(x.Name) + "," + t(Timers.Left(x, now)) + "]");
            o.Append(",\"x\":" + Extra + ",\"hg\":" + t(Hangar.Text(now)) + ",\"timers\":[" + string.Join(",", l.ToArray()) + "]"); l.Clear(); foreach (var x in recent) l.Add(t(x));
            return o.Append(",\"log\":[" + string.Join(",", l.ToArray()) + "]}").ToString();
        }
    }

    // ---------- Okno palubnich systemu ----------
    // Seznam funkci, ktere jde po jedne vypnout. "#" = nadpis skupiny
    static class Features
    {
        public static readonly string[] List = {
            "#", "Boj", "lock", "Zaměření raketou (Enemy lock)", "missile", "Letící raketa (Missile)", "shields", "Štíty dole", "hull", "Poškozený trup",
            "#", "Let a přistání", "toolow", "Nízko nad zemí, pod 100 m (Too low, terrain)", "pullup", "Rychlé klesání, pod 40 m (Pull up)", "sinkrate", "Klesáš moc rychle, do 6 s jsi na zemi (Sink rate)", "gearup", "Zapomenutý podvozek při přistání", "gear", "Podvozek nesouhlasí s pákou (Check gear)", "landing", "Vzlet a dosednutí",
            "#", "Kvantový skok", "qready", "Pohon nabitý", "arrive", "Přílet za 10 sekund", "qdone", "Skok dokončen", "qled", "Kontrolky ukazují průběh skoku",
            "#", "Loď a palivo", "radar", "Radar bez proudu (Radar offline)", "h2", "Dochází vodík", "qfuel", "Dochází kvantové palivo",
            "#", "Postava", "suffocating", "Dusíš se bez helmy (Suffocating)", "food", "Jídlo", "water", "Pití", "oxygen", "Kyslík", "temp", "Tělesná teplota",
            "#", "Okolí a úkoly", "armin", "Zóna příměří", "crime", "CrimeStat", "objective", "Splněný úkol", "refinery", "Hotová rafinerie a další časovače",
            "#", "Kontrolky a zvuky", "shieldled", "Štíty dole: blikají všechny kontrolky", "hullled", "Poškozený trup: bliká kontrolka L", "warnled", "N problikne oranžově při varování", "lockled", "N bliká červeně při zaměření", "cockpit", "Zvuky kokpitu při cvaknutí páčkou", "diary", "Lodní deník do souboru denik.csv",
            "#", "Druhá obrazovka", "webpips", "Ovládání energie (pipy) z tabletu",
            "#", "Overlay přes hru", "qtime", "Kvantový skok", "board", "Časovače", "boardex", "V Pyru i odpočet hangáru", "hudalt", "Výška a klesání", "hudair", "Dusíš se bez helmy", "hudinj", "Zranění a postihy", "huddest", "Co je v cíli skoku", "hudship", "Tipy k lodi (minuta po nasednutí)", "hudcon", "Sledovaný kontrakt", "huddeals", "Přijaté kontrakty", "hudhunt", "Lov blueprintů", "huddeath", "Místo poslední smrti (20 minut)", "hudled", "Kontrolky jako na panelu",
            "#", "Program", "gamelog", "Číst log hry (odhlášení, blueprinty)", "splash", "Úvodní animace" };
        // tykaji se jen Switch Panelu
        public static readonly string[] PanelOnly = { "gear", "qled", "shieldled", "hullled", "warnled", "lockled", "cockpit" };
        // vsechny vety pro nabidku Prehrat: skupina, popis, id hlaseni
        public static List<string[]> Spoken()
        {
            var o = new List<string[]>(); string group = "";
            for (int i = 0; i < List.Length; i += 2)
            {
                if (List[i] == "#") { group = List[i + 1]; continue; }
                string cz = List[i + 1]; int cut = cz.IndexOf(" ("); if (cut > 0) cz = cz.Substring(0, cut);
                for (int k = 0; k < Callouts.Phrases.Length; k += 2) if (Of(Callouts.Phrases[k]) == List[i]) o.Add(new[] { group, cz, Callouts.Phrases[k] });
            }
            for (int k = 0; k < Callouts.Phrases.Length; k += 2) if (Callouts.Phrases[k].StartsWith("ck.")) o.Add(new[] { "Checklist", "", Callouts.Phrases[k] });
            return o;
        }
        // hlaseni -> funkce, pod kterou patri
        public static string Of(string id)
        {
            return id == "hull50" || id == "hull25" ? "hull" : id == "touchdown" || id == "liftoff" ? "landing" : id == "armout" ? "armin" : id == "hot" || id == "cold" ? "temp" : id;
        }
    }

    // ---------- Cas do cile pri kvantovem skoku ----------
    // Cas posila hra. Kdyz ho neposle (nekdy v cizim sedadle), spocita se z toho, jak ubyva vzdalenost.
    class JumpTime
    {
        public bool Active, Guess; public double Left = double.NaN, Done, Total, Dist = double.NaN; public string Dest = ""; public DateTime Since;
        DateTime end, at0, at1; double d0, d1, speed; public double Speed = double.NaN;
        public void Tick(Snap s, DateTime now)
        {
            if (!s.Ship || s.Q != 4) { Active = false; return; }
            if (!Active) { Active = true; Guess = false; Since = now; Left = Speed = double.NaN; at1 = DateTime.MinValue; Total = Done = speed = 0; at0 = DateTime.MinValue; end = DateTime.MinValue; Dest = ""; }
            if (s.Dest != "") Dest = s.Dest; Dist = s.Dist;
            // skutecna rychlost skoku = jak rychle ubyva vzdalenost
            if (!double.IsNaN(s.Dist)) { if (at1 == DateTime.MinValue) { at1 = now; d1 = s.Dist; } else if ((now - at1).TotalSeconds >= 0.5) { double v1 = (d1 - s.Dist) / (now - at1).TotalSeconds; at1 = now; d1 = s.Dist; if (v1 >= 0) Speed = double.IsNaN(Speed) ? v1 : Speed * 0.4 + v1 * 0.6; } } else if (s.Speed > 10000) Speed = s.Speed;
            if (!double.IsNaN(s.Eta) && s.Eta > 0) { end = now.AddSeconds(Math.Min(s.Eta, 86400)); Guess = false; }
            else if (!double.IsNaN(s.Dist) && s.Dist > 0)
            {
                if (at0 == DateTime.MinValue) { at0 = now; d0 = s.Dist; }
                else if ((now - at0).TotalSeconds >= 1)
                {
                    double v = (d0 - s.Dist) / (now - at0).TotalSeconds; at0 = now; d0 = s.Dist;
                    if (v > 1000) { speed = speed == 0 ? v : speed * 0.6 + v * 0.4; end = now.AddSeconds(Math.Min(s.Dist / speed, 86400)); Guess = true; }
                }
            }
            if (end == DateTime.MinValue) return;
            Left = Math.Max(0, (end - now).TotalSeconds); Total = Math.Max(Total, (now - Since).TotalSeconds + Left); Done = Total <= 0 ? 0 : Math.Max(Done, 1 - Left / Total);
        }
        public string Text(DateTime now) { return double.IsNaN(Left) ? "ve skoku " + Clock((now - Since).TotalSeconds) : (Guess ? "asi " : "") + Clock(Left); }
        public static string Clock(double s) { int t = (int)Math.Round(Math.Max(0, s)); return (t >= 3600 ? t / 3600 + ":" + (t / 60 % 60).ToString("00") : (t / 60).ToString()) + ":" + (t % 60).ToString("00"); }
        public static string Fast(double v) { return double.IsNaN(v) || v < 1 ? "" : v >= 1e6 ? (v / 1e6).ToString(v >= 1e7 ? "0" : "0.0") + " Mm/s" : v >= 1000 ? (v / 1000).ToString("0") + " km/s" : v.ToString("0") + " m/s"; }
        public static string Far(double m) { return double.IsNaN(m) || m <= 0 ? "" : m >= 1e9 ? (m / 1e9).ToString("0.0") + " Gm" : m >= 1e6 ? (m / 1e6).ToString("0.0") + " Mm" : (m / 1000).ToString("0") + " km"; }
    }

    class FeaturesForm : Form
    {
        public FeaturesForm(Settings cfg, bool panel, Action changed, Action overlay)
        {
            Text = "Hlášení a funkce"; Font = new Font("Segoe UI", 9f); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
            var boxes = new List<CheckBox>(); bool bulk = false; int[] y = { 10, 10 }; int col = 0; var l = Features.List; if (!panel) { var k = new List<string>(); for (int i = 0; i < l.Length; i += 2) if (Array.IndexOf(Features.PanelOnly, l[i]) < 0) { k.Add(l[i]); k.Add(l[i + 1]); } l = k.ToArray(); }
            for (int i = 0; i < l.Length; i += 2)
            {
                if (l[i] == "#")
                {
                    col = y[1] < y[0] ? 1 : 0;
                    var h = new Label { Text = l[i + 1], Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Tag = 1 }; h.SetBounds(14 + col * 320, y[col] + 4, 300, 20); Controls.Add(h); y[col] += 28; continue;
                }
                string id = l[i]; var cb = new CheckBox { Text = l[i + 1], Checked = cfg.On(id) }; cb.SetBounds(18 + col * 320, y[col], 300, 24); y[col] += 24;
                if (i + 2 >= l.Length || l[i + 2] == "#") y[col] += 6;
                cb.CheckedChanged += delegate { cfg.Opt[id] = cb.Checked; if (!bulk) changed(); }; boxes.Add(cb); Controls.Add(cb);
            }
            int b = Math.Max(y[0], y[1]) + 8;
            var all = new Button { Text = "Zapnout vše" }; all.SetBounds(14, b, 110, 28); all.Click += delegate { bulk = true; foreach (var c in boxes) c.Checked = true; bulk = false; changed(); };
            var none = new Button { Text = "Vypnout vše" }; none.SetBounds(132, b, 110, 28); none.Click += delegate { bulk = true; foreach (var c in boxes) c.Checked = false; bulk = false; changed(); };
            var tip = new Label { Text = "Platí hned a zapamatuje se." }; tip.SetBounds(254, b + 6, 210, 20);
            var mv = new Button { Text = "Upravit overlay…" }; mv.SetBounds(476, b, 160, 28); mv.Click += delegate { overlay(); };
            Controls.AddRange(new Control[] { all, none, tip, mv }); ClientSize = new Size(650, b + 40);
            Theme.Apply(this); foreach (Control x in Controls) if (x.Tag != null) x.ForeColor = Theme.Accent;
        }
    }

    class AvionicsForm : Form
    {
        readonly Avionics av; readonly Settings cfg; readonly Action save; readonly Label ck = new Label(), sum = new Label(), url = new Label(); readonly ListBox timers = new ListBox(); readonly Button btCk = new Button();
        readonly System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer { Interval = 500 }; readonly List<int> ids = new List<int>();
        public AvionicsForm(Avionics a, Settings c, Action saveCfg, Action<bool> web, Func<string> client)
        {
            av = a; cfg = c; save = saveCfg; Text = "Palubní systémy"; Font = new Font("Segoe UI", 9f); ClientSize = new Size(470, 610); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterParent;
            int y = 6;
            Head("Předletový checklist", ref y); ck.SetBounds(14, y, 330, 34); btCk.SetBounds(354, y - 2, 100, 28); btCk.Click += delegate { if (av.Check.Active) av.Check.Stop(); else av.Check.Start(DateTime.UtcNow); Fill(); }; Controls.Add(ck); Controls.Add(btCk); y += 38;
            Head("Signatura kamene", ref y);
            var sig = new TextBox(); sig.SetBounds(14, y, 90, 24); var res = new Label { Text = "Zadej číslo ze skeneru." }; res.SetBounds(114, y + 3, 340, 36); sig.TextChanged += delegate { int v; int.TryParse(sig.Text.Replace(" ", "").Replace(",", "").Replace(".", ""), out v); res.Text = Signatures.Find(v); }; Controls.Add(sig); Controls.Add(res); y += 42;
            Head("Rafinerie", ref y);
            var tn = new TextBox { Text = "Stileron" }; tn.SetBounds(14, y, 190, 24); var tt = new TextBox { Text = "1:30" }; tt.SetBounds(212, y, 60, 24); var ta = new Button { Text = "Přidat (h:mm)" }; ta.SetBounds(280, y - 2, 100, 28); var td = new Button { Text = "Smazat" }; td.SetBounds(386, y - 2, 68, 28);
            ta.Click += delegate { int m = Timers.Minutes(tt.Text); if (m == 0) { MessageBox.Show(this, "Dobu napiš jako hodiny:minuty, třeba 1:30, nebo jen minuty."); return; } av.Refinery.Add(tn.Text, m, DateTime.UtcNow); Fill(); };
            td.Click += delegate { int i = timers.SelectedIndex; if (i >= 0 && i < ids.Count) { av.Refinery.Remove(ids[i]); Fill(); } };
            y += 32; timers.SetBounds(14, y, 440, 70); timers.IntegralHeight = false; Controls.AddRange(new Control[] { tn, tt, ta, td, timers }); y += 78;
            Head("Dnešní let", ref y); sum.SetBounds(14, y, 350, 36); var dn = new Button { Text = "Otevřít deník" }; dn.SetBounds(354, y - 2, 100, 28); dn.Click += delegate { if (File.Exists(Diary.FilePath)) Open(Diary.FilePath); else MessageBox.Show(this, "Deník zatím nemá žádný záznam."); }; Controls.Add(dn); Controls.Add(sum); y += 42;
            Head("Druhá obrazovka", ref y);
            var lan = new CheckBox { Text = "Povolit i pro tablet nebo telefon v domácí síti", Checked = cfg.Opt["weblan"] }; lan.SetBounds(14, y, 330, 24); var op = new Button { Text = "Otevřít" }; op.SetBounds(354, y - 2, 100, 28);
            lan.CheckedChanged += delegate { cfg.Opt["weblan"] = lan.Checked; save(); web(cfg.Opt["web"] || lan.Checked); ShowUrl(); };
            op.Click += delegate { web(true); ShowUrl(); if (av.Web.Listening > 0) Open(av.Web.Url(false)); };
            y += 28; url.SetBounds(14, y, 440, 22); var cp = new Button { Text = "Kopírovat adresu" }; cp.SetBounds(324, y + 22, 130, 28); cp.Click += delegate { if (av.Web.Listening > 0) try { Clipboard.SetText(av.Web.Url(cfg.Opt["weblan"])); } catch (System.Runtime.InteropServices.ExternalException) { } };
            var mk = new Button { Text = "Klávesy pro MFD…" }; mk.SetBounds(180, y + 22, 136, 28); mk.Click += delegate { GameKeys.Fill(this, client(), Pips.MfdKeys()); }; Controls.Add(mk);
            Controls.AddRange(new Control[] { lan, op, url, cp }); ClientSize = new Size(470, y + 60);
            Theme.Apply(this); foreach (Control x in Controls) if (x.Tag != null) x.ForeColor = Theme.Accent;
            tm.Tick += delegate { Fill(); }; Shown += delegate { Fill(); ShowUrl(); tm.Start(); }; FormClosed += delegate { tm.Dispose(); };
        }
        void Head(string t, ref int y) { y += 6; var l = new Label { Text = t, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Tag = 1 }; l.SetBounds(14, y, 440, 20); Controls.Add(l); y += 23; }
        static void Open(string what) { try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { } }
        void ShowUrl() { url.Text = av.Web.Listening > 0 ? av.Web.Url(cfg.Opt["weblan"]) : "Zatím vypnutá, zapne se tlačítkem Otevřít."; }
        void Fill()
        {
            ck.Text = av.Check.Text; btCk.Text = av.Check.Active ? "Zastavit" : "Spustit"; var d = av.Log;
            sum.Text = "Příjem " + d.Earned.ToString("N0") + ", výdaje " + d.Spent.ToString("N0") + " aUEC\nBilance " + (double.IsNaN(d.PerHour) ? "za hodinu po 5 minutách hry" : d.PerHour.ToString("N0") + " aUEC za hodinu");
            int sel = timers.SelectedIndex; var n = new List<string>(); ids.Clear(); lock (av.Refinery.All) foreach (var t in av.Refinery.All) { ids.Add(t.Id); n.Add(t.Name + "   " + Timers.Left(t, DateTime.UtcNow)); }
            if (timers.Items.Count != n.Count) { timers.Items.Clear(); foreach (var x in n) timers.Items.Add(x); if (sel < n.Count) timers.SelectedIndex = sel; }
            else for (int i = 0; i < n.Count; i++) if ((string)timers.Items[i] != n[i]) timers.Items[i] = n[i];
        }
    }
}
