using System;

namespace Mektos
{
    // Uprava hlasu pred odeslanim: rany do mikrofonu, ekvalizer, sykavky, vyrovnani hlasitosti, nasyceni, omezovac spicek.
    class VoiceFx
    {
        public static readonly string[] Names = { "Vyrovnání", "Nasycení", "Hloubky", "Sykavky", "Středy", "Rány (p, b)", "Výšky" };
        public static readonly string[] Presets = { "Vypnuto", "Přirozený", "Čistý", "Vysílačka", "Vlastní" };
        // poradi jako v Names; hloubky, stredy a vysky jsou v dB (-12 az 12), ostatni 0 az 100
        static readonly int[][] table = { null, new[] { 45, 0, 0, 40, 0, 40, 1 }, new[] { 70, 10, -2, 60, 2, 60, 4 }, new[] { 90, 55, -9, 50, 6, 80, -3 } };
        public static bool IsDb(int i) { return i == 2 || i == 4 || i == 6; }
        public static int[] Values(int preset, int[] own) { return (int[])(preset == 0 ? new int[Names.Length] : preset < table.Length ? table[preset] : own).Clone(); }

        // jeden filtr druheho radu (vzorce RBJ)
        class Biquad
        {
            double b0 = 1, b1, b2, a1, a2, z1, z2;
            void Put(double c0, double c1, double c2, double d0, double d1, double d2) { b0 = c0 / d0; b1 = c1 / d0; b2 = c2 / d0; a1 = d1 / d0; a2 = d2 / d0; }
            public Biquad Pass(double hz, bool high, double q = 0.70710678) { double w = 2 * Math.PI * hz / Radio.Rate, c = Math.Cos(w), a = Math.Sin(w) / (2 * q); if (high) Put((1 + c) / 2, -1 - c, (1 + c) / 2, 1 + a, -2 * c, 1 - a); else Put((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + a, -2 * c, 1 - a); return this; }
            public Biquad Peak(double hz, double q, double db) { double g = Math.Pow(10, db / 40), w = 2 * Math.PI * hz / Radio.Rate, c = Math.Cos(w), a = Math.Sin(w) / (2 * q); Put(1 + a * g, -2 * c, 1 - a * g, 1 + a / g, -2 * c, 1 - a / g); return this; }
            public Biquad Shelf(double hz, double db, bool high)
            {
                double g = Math.Pow(10, db / 40), w = 2 * Math.PI * hz / Radio.Rate, c = high ? -Math.Cos(w) : Math.Cos(w), r = 2 * Math.Sqrt(g) * Math.Sin(w) / 1.41421356, s = high ? -1 : 1;
                Put(g * (g + 1 - (g - 1) * c + r), s * 2 * g * (g - 1 - (g + 1) * c), g * (g + 1 - (g - 1) * c - r), g + 1 + (g - 1) * c + r, s * -2 * (g - 1 + (g + 1) * c), g + 1 + (g - 1) * c - r); return this;
            }
            public double Run(double x) { double y = b0 * x + z1; z1 = b1 * x - a1 * y + z2; z2 = b2 * x - a2 * y; return y; }
        }
        // sleduje silu zvuku
        struct Env { double v; public double Run(double x, double up, double down) { x *= x; v += (x - v) * (x > v ? up : down); return v; } }
        static double K(double ms) { return 1 - Math.Exp(-1000.0 / (ms * Radio.Rate)); }
        static double Db(double power) { return 10 * Math.Log10(power + 1e-6); }

        const int Ahead = 240; const double Top = 27500, Target = 72; // cil je -18 dB pod maximem
        static readonly double fast = K(2), rel = K(60), up = K(8), down = K(180), glide = K(4);
        volatile int[] want; int[] now; Biquad cut, low, mid, high; // delici filtry s q 0,5: spodek minus vrsek da dohromady puvodni zvuk, takze ztlumeni jedne casti opravdu tlumi
        readonly Biquad hiss = new Biquad().Pass(4800, true, .5), body = new Biquad().Pass(4800, false, .5), boom = new Biquad().Pass(170, false, .5), rest = new Biquad().Pass(170, true, .5);
        Env eHiss, eAll, eBoom, eRest, eVoice; double gHiss = 1, gBoom = 1, gLevel = 1, tHiss = 1, tBoom = 1, tLevel = 1; int tick;
        readonly double[] late = new double[Ahead], need = new double[Ahead], box = new double[Ahead]; int at; double least = 1, sum = Ahead;
        public VoiceFx() { for (int i = 0; i < Ahead; i++) need[i] = box[i] = 1; }
        // null = vypnuto; muze se menit za behu z okna
        public void Set(int[] v) { want = v; }
        public bool On { get { return want != null; } }

        public void Process(double[] x, double voice)
        {
            var w = want; if (w == null) return; if (w != now) { now = w; cut = new Biquad().Pass(40 + w[5] * 0.7, true); low = new Biquad().Shelf(200, w[2], false); mid = new Biquad().Peak(1800, 0.7, w[4]); high = new Biquad().Shelf(5000, w[6], true); }
            double level = w[0] / 100.0, drive = w[1] / 100.0, ess = w[3] / 100.0, pop = w[5] / 100.0;
            for (int i = 0; i < x.Length; i++)
            {
                double v = cut.Run(x[i]), b = boom.Run(v), r = rest.Run(v), pb = eBoom.Run(b, fast, rel), pr = eRest.Run(r, fast, rel); gBoom += (tBoom - gBoom) * glide; v = r - b * gBoom;
                v = high.Run(mid.Run(low.Run(v))); double h = hiss.Run(v), ph = eHiss.Run(h, fast, rel), pa = eAll.Run(v, fast, rel); gHiss += (tHiss - gHiss) * glide; v = body.Run(v) - h * gHiss;
                double pv = eVoice.Run(v, up, down); gLevel += (tLevel - gLevel) * glide; v *= gLevel;
                if (++tick >= 24) // pomale vypocty staci dvatisickrat za vterinu
                {
                    tick = 0; tBoom = Db(pb) < 45 ? 1 : Cut((Db(pb) - Db(pr) - 5) * 1.5, 18 * pop); tHiss = Db(ph) < 40 ? 1 : Cut((Db(ph) - Db(pa) + 10) * 2.5, 16 * ess);
                    double l = Db(pv), d = (Target - l) * level * 0.8; if (d > 0) d = Math.Min(d, 14) * Math.Max(0, Math.Min(1, (l - 38) / 10)) * Math.Max(0, Math.Min(1, voice * 2)); // sum a ticho se nezesiluji
                    tLevel = Math.Pow(10, d / 20);
                }
                if (drive > 0) { double k = 1 + drive * 4, s = Math.Tanh(v * k / 20000) * 20000 / Math.Pow(k, 0.75); v += (s - v) * Math.Min(1, drive * 1.5); }
                x[i] = Limit(v);
            }
        }
        static double Cut(double over, double max) { return over <= 0 || max <= 0 ? 1 : Math.Pow(10, -Math.Min(over, max) / 20); }
        // spicky pozna o 5 ms driv a hlas predem plynule ztisi, takze nikdy nechrci
        double Limit(double v)
        {
            double n = Math.Abs(v) > Top ? Top / Math.Abs(v) : 1, old = need[at]; need[at] = n; if (n <= least) least = n; else if (old <= least) { least = 1; for (int i = 0; i < Ahead; i++) if (need[i] < least) least = need[i]; }
            double o = late[at]; late[at] = v; sum += least - box[at]; box[at] = least; if (++at == Ahead) { at = 0; sum = 0; for (int i = 0; i < Ahead; i++) sum += box[i]; } return Math.Max(-Top, Math.Min(Top, o * sum / Ahead));
        }
    }
}
