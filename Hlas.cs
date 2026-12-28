// MEKTOS – lepsi hlas, souhra se zvukem hry a hlasove povely.
// Povely: program posloucha jen pri drzenem tlacitku. Pozna vetu podle toho, jak ji hrac sam trikrat nahral,
// takze funguje cesky a bez internetu. Uklada se jen otisk zvuku, ne nahravka. Jeden povel = jedna akce ve hre.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Mektos
{
    // ---------- Pripravene hlasy (soubory .hlas ve slozce hlasy) ----------
    static class VoicePack
    {
        // hlasy jsou primo v programu, slozka hlasy je jen pro pripadne dalsi
        static readonly string[] Inside = { "Emma", "George", "Heart" };
        public static string Dir { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hlasy"); } }
        public static List<string> Names()
        {
            var o = new List<string>(); try { if (Directory.Exists(Dir)) foreach (var f in Directory.GetFiles(Dir, "*.hlas")) o.Add(Path.GetFileNameWithoutExtension(f)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            foreach (var n in Inside) if (!o.Contains(n) && typeof(Program).Assembly.GetManifestResourceInfo(n + ".hlas") != null) o.Add(n);
            o.Sort(StringComparer.OrdinalIgnoreCase); return o;
        }
        // veta z balicku plati, jen kdyz ji hrac v nastaveni nezmenil
        public static Dictionary<string, short[]> Load(string name, Dictionary<string, string> phrases, bool fx, bool head = false)
        {
            var o = new Dictionary<string, short[]>(); string path = Path.Combine(Dir, name + ".hlas"); if (name == "") return o;
            var src = typeof(Program).Assembly.GetManifestResourceStream(name + ".hlas"); if (src == null) { if (!File.Exists(path)) return o; src = File.OpenRead(path); }
            using (var r = new BinaryReader(src))
            {
                if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "PBV1" || r.ReadInt32() != 22050) return o;
                int n = r.ReadInt32();
                for (int i = 0; i < n; i++)
                {
                    string id = Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32())), text = Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32())), want; var b = r.ReadBytes(r.ReadInt32());
                    if (!phrases.TryGetValue(id, out want) || want != text) continue;
                    var v = Up(b); if (head && id != "pullup" && id != "toolow") v = Headset(v); o[id] = fx ? Ship(v) : v; // varovani pred zemi uz efekt v nahravce maji
                }
            }
            return o;
        }
        static short[] Up(byte[] b)
        {
            int n = b.Length / 2; var o = new short[n * 2];
            for (int i = 0; i < n; i++) { int a = BitConverter.ToInt16(b, i * 2), c = i + 1 < n ? BitConverter.ToInt16(b, i * 2 + 2) : 0; o[i * 2] = (short)a; o[i * 2 + 1] = (short)((a + c) / 2); }
            return o;
        }
        // Sluchatka pilota: uzsi pasmo bez basu a dechu, zvyraznena srozumitelnost, lehke zkresleni
        public static short[] Headset(short[] v)
        {
            int n = v.Length; var x = new double[n]; for (int i = 0; i < n; i++) x[i] = v[i];
            for (int k = 0; k < 2; k++) { Filter(x, 0, 320, 0.707, 0); Filter(x, 1, 4300, 0.8, 0); }
            Filter(x, 2, 2200, 1.0, 4.6);
            double peak = 1; foreach (double a in x) peak = Math.Max(peak, Math.Abs(a));
            var o = new short[n]; double top = Math.Tanh(1.6); for (int i = 0; i < n; i++) o[i] = (short)(27800 * Math.Tanh(1.6 * x[i] / peak) / top); return o;
        }
        // 0 horni propust, 1 dolni propust, 2 zdvih kolem kmitoctu (dB)
        static void Filter(double[] x, int kind, double f, double q, double db)
        {
            double w = 2 * Math.PI * f / 44100, c = Math.Cos(w), al = Math.Sin(w) / (2 * q), A = Math.Pow(10, db / 40), b0, b1, b2, a0 = 1 + al, a1 = -2 * c, a2 = 1 - al;
            if (kind == 0) { b0 = b2 = (1 + c) / 2; b1 = -(1 + c); } else if (kind == 1) { b0 = b2 = (1 - c) / 2; b1 = 1 - c; } else { b0 = 1 + al * A; b1 = a1; b2 = 1 - al * A; a0 = 1 + al / A; a2 = 1 - al / A; }
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < x.Length; i++) { double y = (b0 * x[i] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2) / a0; x2 = x1; x1 = x[i]; y2 = y1; y1 = y; x[i] = y; }
        }
        // lehky dozvuk kabiny a uzsi pasmo, aby hlas znel jako z reproduktoru lodi
        public static short[] Ship(short[] v)
        {
            int tail = 5000, n = v.Length + tail; var x = new double[n]; double lp = 0, hp = 0, prev = 0, peak = 1;
            for (int i = 0; i < n; i++) { double s = i < v.Length ? v[i] : 0; hp = 0.965 * (hp + s - prev); prev = s; lp += 0.55 * (hp - lp); x[i] = lp; }
            int[] d = { 310, 1130, 2270 }; double[] g = { 0.32, 0.22, 0.14 };
            var y = new double[n]; for (int i = 0; i < n; i++) { double s = x[i]; for (int k = 0; k < 3; k++) if (i >= d[k]) s += g[k] * (k == 0 ? y[i - d[k]] * 0.8 : x[i - d[k]]); y[i] = s; peak = Math.Max(peak, Math.Abs(s)); }
            var o = new short[n]; for (int i = 0; i < n; i++) o[i] = (short)(y[i] * 28000 / peak); return o;
        }
    }

    // ---------- Ztiseni hry behem hlaseni (bezny smesovac hlasitosti Windows) ----------
    static class Ducker
    {
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevEnum { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr c); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDev d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDev { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IMgr { [PreserveSig] int A(IntPtr g, int f, out IntPtr c); [PreserveSig] int B(IntPtr g, int f, out IntPtr v); [PreserveSig] int GetSessionEnumerator(out ISesEnum e); }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISesEnum { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISes
        {
            [PreserveSig] int GetState(out int s); [PreserveSig] int GetDisplayName(out IntPtr s); [PreserveSig] int SetDisplayName(IntPtr s, IntPtr g); [PreserveSig] int GetIconPath(out IntPtr s); [PreserveSig] int SetIconPath(IntPtr s, IntPtr g);
            [PreserveSig] int GetGroupingParam(out Guid g); [PreserveSig] int SetGroupingParam(IntPtr a, IntPtr b); [PreserveSig] int Register(IntPtr n); [PreserveSig] int Unregister(IntPtr n);
            [PreserveSig] int GetSessionIdentifier(out IntPtr s); [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr s); [PreserveSig] int GetProcessId(out uint pid);
        }
        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IVol { [PreserveSig] int SetMasterVolume(float v, ref Guid g); [PreserveSig] int GetMasterVolume(out float v); }

        public static volatile int Percent = 100; public static volatile string Process = "StarCitizen"; static DateTime until; static readonly object gate = new object(); static bool running, broken; static Thread worker;
        static string Mark { get { return Path.Combine(Path.GetDirectoryName(Settings.DefaultPath), "hlasitost-hry.txt"); } }

        static List<IVol> Sessions()
        {
            var o = new List<IVol>(); var en = (IDevEnum)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))); IDev dev; if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0) return o;
            var iid = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"); object m; if (dev.Activate(ref iid, 23, IntPtr.Zero, out m) != 0) return o;
            ISesEnum l; if (((IMgr)m).GetSessionEnumerator(out l) != 0) return o; int n; l.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                object s; uint pid; if (l.GetSession(i, out s) != 0 || s == null) continue; var c = s as ISes; if (c == null) continue; c.GetProcessId(out pid); if (pid == 0) continue;
                string name = ""; try { using (var p = System.Diagnostics.Process.GetProcessById((int)pid)) name = p.ProcessName; } catch (ArgumentException) { } catch (InvalidOperationException) { }
                if (string.Equals(name, Process, StringComparison.OrdinalIgnoreCase) && s is IVol) o.Add((IVol)s);
            }
            return o;
        }
        static void Set(IVol v, float x) { var g = Guid.Empty; v.SetMasterVolume(x, ref g); }

        // Kdyby program spadl zrovna pri ztiseni, Windows by si nizkou hlasitost pamatovaly. Puvodni hodnota je proto v souboru.
        public static void Recover()
        {
            if (!File.Exists(Mark)) return;
            new Thread(delegate()
            {
                try { float x; if (float.TryParse(File.ReadAllText(Mark), NumberStyles.Float, CultureInfo.InvariantCulture, out x) && x > 0 && x <= 1) { var l = Sessions(); if (l.Count == 0) return; foreach (var v in l) Set(v, x); } File.Delete(Mark); }
                catch (Exception ex) { Program.Trace("hlasitost hry: " + ex.Message); }
            }) { IsBackground = true }.Start();
        }
        public static void During(double seconds)
        {
            if (Percent >= 100 || broken || Path.DirectorySeparatorChar != '\\') return;
            lock (gate) { var u = DateTime.UtcNow.AddSeconds(seconds); if (u > until) until = u; if (running) return; running = true; }
            worker = new Thread(Work) { IsBackground = true }; worker.Start();
        }
        static void Work()
        {
            var l = new List<IVol>(); var was = new List<float>();
            try
            {
                l = Sessions(); foreach (var v in l) { float x; v.GetMasterVolume(out x); was.Add(x); }
                if (l.Count > 0) { File.WriteAllText(Mark, was[0].ToString("0.###", CultureInfo.InvariantCulture)); for (int k = 1; k <= 8; k++) { for (int i = 0; i < l.Count; i++) Set(l[i], was[i] * (100 - (100 - Percent) * k / 8f) / 100f); Thread.Sleep(8); } } // postupne, skok hlasitosti je slyset jako lupnuti
                while (true) { lock (gate) if (DateTime.UtcNow >= until) break; Thread.Sleep(30); }
            }
            catch (Exception ex) { broken = true; Program.Trace("ztiseni hry nejde: " + ex.Message); }
            finally
            {
                try { for (int i = 0; i < was.Count; i++) { for (int k = 1; k <= 40; k++) { Set(l[i], was[i] * (Percent + (100 - Percent) * k / 40f) / 100f); Thread.Sleep(10); } Set(l[i], was[i]); } if (was.Count > 0) File.Delete(Mark); } catch (Exception ex) { Program.Trace("hlasitost hry: " + ex.Message); }
                lock (gate) running = false;
            }
        }
        public static void Finish() { lock (gate) until = DateTime.MinValue; var w = worker; if (w != null) w.Join(500); }
    }

    // ---------- Mikrofon, zapnuty jen behem drzeni tlacitka ----------
    class Mic
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct FMT { public ushort tag, ch; public uint rate, bytes; public ushort block, bits, extra; }
        [StructLayout(LayoutKind.Sequential)] struct HDR { public IntPtr data; public uint len, rec; public IntPtr user; public uint flags, loops; public IntPtr next, res; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct CAPS { public ushort mid, pid; public uint ver; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; public uint formats; public ushort ch, r; }
        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, IntPtr dev, ref FMT f, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInGetNumDevs();
        [DllImport("winmm.dll", EntryPoint = "waveInGetDevCapsW", CharSet = CharSet.Unicode)] static extern int waveInGetDevCaps(IntPtr id, ref CAPS c, int size);
        public const int Rate = 16000, Len = 1600, Count = 8;

        public static List<string> Names()
        {
            var o = new List<string>(); int n = waveInGetNumDevs();
            for (int i = 0; i < n; i++) { var c = new CAPS(); o.Add(waveInGetDevCaps((IntPtr)i, ref c, Marshal.SizeOf(typeof(CAPS))) == 0 ? c.name : "Mikrofon " + (i + 1)); }
            return o;
        }
        // nahrava, dokud hold vraci true (nejdele 4 s); null = mikrofon nejde otevrit
        public static short[] Record(string name, Func<bool> hold)
        {
            int dev = name == "" ? -1 : Names().IndexOf(name); IntPtr h; var f = new FMT { tag = 1, ch = 1, rate = Rate, bytes = Rate * 2, block = 2, bits = 16 };
            if (waveInOpen(out h, (IntPtr)dev, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0) return null;
            int hs = Marshal.SizeOf(typeof(HDR)), fl = Marshal.OffsetOf(typeof(HDR), "flags").ToInt32(), rc = Marshal.OffsetOf(typeof(HDR), "rec").ToInt32(); var hd = new IntPtr[Count]; var bf = new IntPtr[Count]; var o = new List<short>();
            try
            {
                for (int i = 0; i < Count; i++)
                {
                    bf[i] = Marshal.AllocHGlobal(Len); hd[i] = Marshal.AllocHGlobal(hs); Marshal.StructureToPtr((object)new HDR { data = bf[i], len = Len }, hd[i], false);
                    waveInPrepareHeader(h, hd[i], hs); waveInAddBuffer(h, hd[i], hs);
                }
                waveInStart(h); int at = 0, tail = 3; var tmp = new short[Len / 2]; var end = DateTime.UtcNow.AddSeconds(6);
                while (tail > 0 && o.Count < Rate * 4 && DateTime.UtcNow < end)
                {
                    if ((Marshal.ReadInt32(hd[at], fl) & 1) == 0) { Thread.Sleep(5); continue; }
                    int n = Marshal.ReadInt32(hd[at], rc) / 2; Marshal.Copy(bf[at], tmp, 0, n); for (int i = 0; i < n; i++) o.Add(tmp[i]);
                    Marshal.WriteInt32(hd[at], rc, 0); Marshal.WriteInt32(hd[at], fl, Marshal.ReadInt32(hd[at], fl) & ~1); waveInAddBuffer(h, hd[at], hs); at = (at + 1) % Count;
                    if (!hold()) tail--; // po pusteni jeste 150 ms, at se neusekne konec slova
                }
            }
            finally
            {
                waveInReset(h); for (int i = 0; i < Count; i++) { if (hd[i] != IntPtr.Zero) { waveInUnprepareHeader(h, hd[i], hs); Marshal.FreeHGlobal(hd[i]); } if (bf[i] != IntPtr.Zero) Marshal.FreeHGlobal(bf[i]); }
                waveInClose(h);
            }
            return o.ToArray();
        }
    }

    // ---------- Porovnani zvuku ----------
    static class Speech
    {
        const int Frame = 400, Hop = 160, N = 512, Mel = 26, Cep = 12; static double[,] bank;
        static void Fft(double[] re, double[] im)
        {
            for (int i = 1, j = 0; i < N; i++) { int bit = N >> 1; for (; (j & bit) != 0; bit >>= 1) j ^= bit; j ^= bit; if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; } }
            for (int len = 2; len <= N; len <<= 1)
            {
                double a = -2 * Math.PI / len; for (int i = 0; i < N; i += len) for (int k = 0; k < len / 2; k++)
                { double c = Math.Cos(a * k), s = Math.Sin(a * k); int u = i + k, v = u + len / 2; double x = re[v] * c - im[v] * s, y = re[v] * s + im[v] * c; re[v] = re[u] - x; im[v] = im[u] - y; re[u] += x; im[u] += y; }
            }
        }
        static double ToMel(double f) { return 2595 * Math.Log10(1 + f / 700); }
        static void Prepare()
        {
            if (bank != null) return; var b = new double[Mel, N / 2 + 1]; double lo = ToMel(120), hi = ToMel(7000);
            Func<int, double> hz = delegate(int i) { return 700 * (Math.Pow(10, (lo + (hi - lo) * i / (Mel + 1)) / 2595) - 1); };
            for (int m = 0; m < Mel; m++) { double l = hz(m), c = hz(m + 1), r = hz(m + 2); for (int k = 0; k <= N / 2; k++) { double f = k * 16000.0 / N; b[m, k] = f <= l || f >= r ? 0 : f < c ? (f - l) / (c - l) : (r - f) / (r - c); } }
            bank = b;
        }
        // otisk vety: radky po 12 cislech; null = nic nebylo slyset
        public static float[][] Print(short[] pcm)
        {
            Prepare(); int n = pcm == null ? 0 : (pcm.Length - Frame) / Hop; if (n < 15) return null;
            var en = new double[n]; for (int i = 0; i < n; i++) { double m = 0, e = 0; for (int k = 0; k < Frame; k++) m += pcm[i * Hop + k]; m /= Frame; for (int k = 0; k < Frame; k++) { double d = pcm[i * Hop + k] - m; e += d * d; } en[i] = 10 * Math.Log10(e / Frame + 1); }
            var so = (double[])en.Clone(); Array.Sort(so); double floor = so[n / 10], peak = so[n - 1 - n / 50]; if (peak < 28 || peak - floor < 10) return null;
            double th = Math.Max(floor + (peak - floor) * 0.3, peak - 32); int a = 0, z = n - 1;
            // zacatek a konec reci: aspon 5 okenek nad prahem v rade, at to nespusti cvaknuti
            for (int run = 0; a < n; a++) { run = en[a] > th ? run + 1 : 0; if (run >= 5) { a -= 4; break; } }
            for (int run = 0; z >= 0; z--) { run = en[z] > th ? run + 1 : 0; if (run >= 5) { z += 4; break; } }
            a = Math.Max(0, a - 3); z = Math.Min(n - 1, z + 3); if (z - a < 15) return null;
            var o = new float[z - a + 1][]; var re = new double[N]; var im = new double[N]; var ml = new double[Mel]; var mean = new double[Cep];
            for (int i = a; i <= z; i++)
            {
                for (int k = 0; k < N; k++) { im[k] = 0; if (k >= Frame) { re[k] = 0; continue; } int p = i * Hop + k; double s = pcm[p] - (p > 0 ? 0.97 * pcm[p - 1] : 0); re[k] = s * (0.54 - 0.46 * Math.Cos(2 * Math.PI * k / (Frame - 1))); }
                Fft(re, im); for (int m = 0; m < Mel; m++) { double e = 0; for (int k = 0; k <= N / 2; k++) if (bank[m, k] > 0) e += bank[m, k] * (re[k] * re[k] + im[k] * im[k]); ml[m] = Math.Log(e + 2000); }
                var c = new float[Cep]; for (int q = 1; q <= Cep; q++) { double x = 0; for (int m = 0; m < Mel; m++) x += ml[m] * Math.Cos(Math.PI * q * (m + 0.5) / Mel); x *= Math.Sqrt(2.0 / Mel) * (1 + 11 * Math.Sin(Math.PI * q / 22)) / 6; c[q - 1] = (float)x; mean[q - 1] += x; } o[i - a] = c;
            }
            foreach (var c in o) for (int q = 0; q < Cep; q++) c[q] -= (float)(mean[q] / o.Length);
            return o;
        }
        static float[][] Delta(float[][] f)
        {
            var o = new float[f.Length][]; for (int i = 0; i < f.Length; i++) { var r = new float[Cep * 2]; var p = f[Math.Max(0, i - 2)]; var n = f[Math.Min(f.Length - 1, i + 2)]; for (int q = 0; q < Cep; q++) { r[q] = f[i][q]; r[q + Cep] = (n[q] - p[q]) * 0.9f; } o[i] = r; }
            return o;
        }
        // vzdalenost dvou vet s vyrovnanim tempa, mensi = podobnejsi
        public static double Dist(float[][] x, float[][] y)
        {
            int n = x.Length, m = y.Length; if (n > m * 2 || m > n * 2) return 99; var a = Delta(x); var b = Delta(y); double inf = 1e9; var d = new double[n + 1, m + 1]; for (int i = 0; i <= n; i++) for (int j = 0; j <= m; j++) d[i, j] = inf; d[0, 0] = 0; int band = Math.Max(12, Math.Max(n, m) / 4);
            for (int i = 1; i <= n; i++) for (int j = 1; j <= m; j++)
            {
                if (Math.Abs(j - (double)i * m / n) > band) continue; double e = 0; var u = a[i - 1]; var v = b[j - 1]; for (int q = 0; q < u.Length; q++) { double t = u[q] - v[q]; e += t * t; } e = Math.Sqrt(e);
                d[i, j] = Math.Min(d[i - 1, j - 1] + 2 * e, Math.Min(d[i - 1, j], d[i, j - 1]) + e);
            }
            return d[n, m] / (n + m);
        }
        public static string Pack(float[][] f) { var b = new byte[f.Length * Cep * 4]; for (int i = 0; i < f.Length; i++) Buffer.BlockCopy(f[i], 0, b, i * Cep * 4, Cep * 4); return Convert.ToBase64String(b); }
        public static float[][] Unpack(string s) { var b = Convert.FromBase64String(s); var o = new float[b.Length / (Cep * 4)][]; for (int i = 0; i < o.Length; i++) { o[i] = new float[Cep]; Buffer.BlockCopy(b, i * Cep * 4, o[i], 0, Cep * 4); } return o; }
    }

    // ---------- Povely ----------
    class Commands
    {
        public class Cmd { public string Name, Action; public List<float[][]> Prints = new List<float[][]>(); public bool Ready { get { return Prints.Count >= 3; } } }
        public readonly List<Cmd> All = new List<Cmd>(); readonly string path; public const int Need = 3;
        // api: = povel pres telemetrii, key: = klavesa, kterou ma hrac ve hre
        static readonly string[] defaults = {
            "Zbraně", "api:v_set_guns_mode", "Rakety", "key:seat_general|v_set_missile_mode", "Skenování", "api:v_set_scan_mode", "Kvantum", "api:auto_quantum", "Letový režim", "api:v_set_flight_mode", "Těžba", "api:v_set_mining_mode", "Salvage", "api:v_set_salvage_mode",
            "Klamný cíl", "key:spaceship_defensive|v_weapon_countermeasure_decoy_launch", "Rušení", "key:spaceship_defensive|v_weapon_countermeasure_noise_launch", "Radar ping", "api:v_invoke_ping",
            "Energie do štítů", "key:spaceship_power|v_engineering_assignment_shields_max", "Energie do motorů", "key:spaceship_power|v_engineering_assignment_engine_max", "Energie do zbraní", "key:spaceship_power|v_engineering_assignment_weapons_max", "Vyrovnat energii", "key:spaceship_power|v_engineering_assignment_reset",
            "Připravit loď", "api:v_flightready", "Žádost o přistání", "api:v_atc_request", "Hvězdná mapa", "api:v_starmap", "Tisk karty", "app:card" };
        // nevratne nebo nebezpecne veci hlasem spustit nejde, preslech by stal lod
        public static bool Banned(string action) { foreach (var x in new[] { "self_destruct", "eject", "emergency_exit", "jettison", "suicide" }) if (action.Contains(x)) return true; return false; }
        public Commands(string file)
        {
            path = file; bool v2 = false;
            if (path != null && File.Exists(path))
            {
                Cmd c = null; foreach (var l in File.ReadAllLines(path, Encoding.UTF8))
                {
                    var f = l.Split(new[] { '\t' }); if (f.Length == 3 && f[0] == "povel" && !Banned(f[2])) { c = new Cmd { Name = f[1], Action = f[2] }; All.Add(c); }
                    else if (f.Length == 2 && f[0] == "otisk" && c != null) try { c.Prints.Add(Speech.Unpack(f[1])); } catch (FormatException) { }
                    else if (l == "verze\t2") v2 = true;
                }
                if (!v2) All.Add(new Cmd { Name = "Tisk karty", Action = "app:card" }); // novinka verze 1.6, jen jednou
            }
            else for (int i = 0; i < defaults.Length; i += 2) All.Add(new Cmd { Name = defaults[i], Action = defaults[i + 1] });
        }
        public void Save()
        {
            if (path == null) return; var o = new List<string> { "verze\t2" }; foreach (var c in All) { o.Add("povel\t" + c.Name + "\t" + c.Action); foreach (var p in c.Prints) o.Add("otisk\t" + Speech.Pack(p)); }
            Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllLines(path, o.ToArray(), Encoding.UTF8);
        }
        public static double Spread(Cmd c) { double s = 0; int n = 0; for (int i = 0; i < c.Prints.Count; i++) for (int j = i + 1; j < c.Prints.Count; j++) { s += Speech.Dist(c.Prints[i], c.Prints[j]); n++; } return n == 0 ? 0 : s / n; }
        static double Score(Cmd c, float[][] p) { var l = new List<double>(); foreach (var x in c.Prints) l.Add(Speech.Dist(x, p)); l.Sort(); return l.Count == 1 ? l[0] : (l[0] + l[1]) / 2; }
        public const double Limit = 1.5, Lead = 1.10;
        // null = neporozumel; why rika proc
        public Cmd Match(float[][] p, out string why)
        {
            Cmd best = null, second = null; double a = 1e9, b = 1e9; foreach (var c in All) { if (!c.Ready) continue; double s = Score(c, p); if (s < a) { b = a; second = best; a = s; best = c; } else if (s < b) { b = s; second = c; } }
            why = ""; if (best == null) { why = "Zatím není naučený žádný povel."; return null; }
            double max = Math.Max(Spread(best), 1e-6) * Limit; string dbg = " [" + best.Name + " " + a.ToString("0.00") + " / " + max.ToString("0.00") + (second == null ? "" : ", " + second.Name + " " + b.ToString("0.00")) + "]";
            if (a > max) { why = "Tohle neznám." + dbg; return null; }
            if (b < a * Lead) { why = "Nejsem si jistý: " + best.Name + ", nebo " + second.Name + "?" + dbg; return null; }
            why = dbg.Trim(); return best;
        }
        public static string Title(string action)
        {
            if (action == "app:card") return "MEKTOS: časovač tisku karty (30 min)";
            if (action.StartsWith("api:")) { var a = GameAction.Find(action.Substring(4)); return a == null ? action : a.Title; }
            var k = Key(action); return k == null ? action : GameKeys.Group(k.Map) + ": " + k.Label;
        }
        public static GameKeys.Act Key(string action) { if (!action.StartsWith("key:")) return null; string s = action.Substring(4); return GameKeys.All.Find(x => x.Map + "|" + x.Name == s); }
    }

    // ---------- Tlacitko pro mluveni ----------
    // Zapis: "joy|jmeno|cislo|button5" nebo "key|0x14"
    class Talk
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetKeyNameText(int l, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern int MapVirtualKey(int code, int type);
        public volatile string Bind = "", Device = ""; public volatile bool On = true, Listening; public event Action<float[][]> Heard; public event Action<string> Trouble; public event Action<bool> State;
        static readonly string[] hats = { "up", "right", "down", "left" };
        static bool Key(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
        public static bool Down(string bind)
        {
            var f = bind.Split(new[] { '|' });
            if (f.Length == 2 && f[0] == "key") { int vk; return int.TryParse(f[1].Replace("0x", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out vk) && Key(vk); }
            if (f.Length != 4) return false; int id; if (!int.TryParse(f[2], out id)) return false;
            // po prepojeni USB dostane joystick jine cislo, pak plati prvni se stejnym jmenem
            Joys.J j = null; foreach (var x in Joys.Now) if (x.Name == f[1] && (j == null || x.Id == id)) j = x; if (j == null) return false;
            uint b; int h; if (!Joys.Read(j.Id, out b, out h)) return false; int n;
            return f[3].StartsWith("button") ? int.TryParse(f[3].Substring(6), out n) && n >= 1 && n <= 32 && (b >> (n - 1) & 1) == 1 : h >= 0 && f[3] == "hat1_" + hats[h];
        }
        public static string Show(string bind)
        {
            var f = bind.Split(new[] { '|' }); if (f.Length == 4) return GameKeys.Show("js1_" + f[3], true).Substring(4) + " – " + f[1];
            if (f.Length != 2) return "zatím žádné"; int vk = Convert.ToInt32(f[1], 16); if (vk == 5 || vk == 6) return "tlačítko myši " + (vk - 1);
            var s = new StringBuilder(40); int sc = MapVirtualKey(vk, 0); bool ext = vk >= 0x21 && vk <= 0x2E || vk == 0xA3 || vk == 0xA5; GetKeyNameText(sc << 16 | (ext ? 1 << 24 : 0), s, 40); return s.Length > 0 ? "klávesa " + s : "klávesa " + f[1];
        }
        public void Start()
        {
            new Thread(delegate()
            {
                bool was = true;
                while (true)
                {
                    try
                    {
                        string b = Bind; bool d = On && b != "" && Down(b);
                        if (d && !was)
                        {
                            Listening = true; Fire(true); short[] pcm; try { pcm = Mic.Record(Device, delegate { return Down(b); }); } finally { Listening = false; Fire(false); }
                            if (pcm == null) Tell("Mikrofon nejde otevřít. Zkontroluj ho v nastavení Windows.");
                            else if (pcm.Length > 4000) { var p = Speech.Print(pcm); if (p == null) Tell("Nic neslyším. Drž tlačítko po celou dobu, co mluvíš."); else { var h = Heard; if (h != null) h(p); } }
                            d = Down(b);
                        }
                        was = d;
                    }
                    catch (Exception ex) { Program.Trace("povely: " + ex.Message); Thread.Sleep(2000); }
                    Thread.Sleep(On && Bind != "" ? 15 : 200);
                }
            }) { IsBackground = true }.Start();
        }
        void Fire(bool on) { var h = State; if (h != null) h(on); }
        void Tell(string s) { var h = Trouble; if (h != null) h(s); }
        // prvni nove stisknute tlacitko; mys vlevo, vpravo a kolecko se nepocita
        public static string Fresh(HashSet<string> before)
        {
            string hit = null; var now = new HashSet<string>();
            for (int vk = 5; vk < 0xFF; vk++) { if (vk == 7 || vk == 0x10 || vk == 0x11 || vk == 0x12 || vk == 0x0D || vk == 0x1B) continue; if (Key(vk)) now.Add("key|0x" + vk.ToString("X2")); }
            foreach (var j in Joys.Now) { uint b; int h; if (!Joys.Read(j.Id, out b, out h)) continue; for (int i = 0; i < 32; i++) if ((b >> i & 1) == 1) now.Add("joy|" + j.Name + "|" + j.Id + "|button" + (i + 1)); if (h >= 0) now.Add("joy|" + j.Name + "|" + j.Id + "|hat1_" + hats[h]); }
            foreach (var x in now) if (!before.Contains(x)) hit = x; before.Clear(); foreach (var x in now) before.Add(x); return hit;
        }
    }

    // ---------- Okna ----------
    class TalkDialog : Form
    {
        public string Result = "";
        public TalkDialog()
        {
            Text = "Tlačítko pro mluvení"; Font = new Font("Segoe UI", 9f); ClientSize = new Size(400, 110); FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MaximizeBox = MinimizeBox = false;
            Controls.Add(new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "Zmáčkni tlačítko joysticku nebo klávesu, kterou budeš držet,\nkdyž mluvíš. Vyber takovou, která ve hře nic nedělá." }); Theme.Apply(this);
            var seen = new HashSet<string>(); bool first = true; var t = new System.Windows.Forms.Timer { Interval = 30 };
            t.Tick += delegate { string x = Talk.Fresh(seen); if (first) { first = false; return; } if (x != null) { Result = x; DialogResult = DialogResult.OK; } }; Shown += delegate { t.Start(); }; FormClosed += delegate { t.Dispose(); };
        }
        protected override bool ProcessCmdKey(ref Message m, Keys k) { return k != Keys.Escape || base.ProcessCmdKey(ref m, k); }
    }

    class PickDialog : Form
    {
        public string Result; readonly List<string> ids = new List<string>();
        public PickDialog(string current)
        {
            Text = "Co má povel udělat"; Font = new Font("Segoe UI", 9f); ClientSize = new Size(560, 460); FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MaximizeBox = MinimizeBox = false;
            var f = new TextBox(); f.SetBounds(12, 12, 536, 24); var l = new ListBox { IntegralHeight = false }; l.SetBounds(12, 44, 536, 366); var ok = new Button { Text = "Vybrat" }; ok.SetBounds(448, 420, 100, 28); var tip = new Label { Text = "Napiš část názvu. Akce s klávesou potřebují, aby na ně ve hře nějaká byla." }; tip.SetBounds(12, 426, 430, 20);
            Controls.AddRange(new Control[] { f, l, ok, tip }); Theme.Apply(this); AcceptButton = ok;
            Action fill = delegate
            {
                string q = f.Text.Trim().ToLowerInvariant(); l.BeginUpdate(); l.Items.Clear(); ids.Clear();
                foreach (var a in GameAction.All) if (!Commands.Banned(a.Name) && a.Title.ToLowerInvariant().Contains(q)) { ids.Add("api:" + a.Name); l.Items.Add(a.Title); }
                foreach (var a in GameKeys.All) { string t = GameKeys.Group(a.Map) + ": " + a.Label; if (!Commands.Banned(a.Name) && (t + " " + a.Name).ToLowerInvariant().Contains(q)) { ids.Add("key:" + a.Map + "|" + a.Name); l.Items.Add(t + "  (klávesa)"); } }
                l.EndUpdate(); int i = ids.IndexOf(current); if (l.Items.Count > 0) l.SelectedIndex = Math.Max(0, i);
            };
            f.TextChanged += delegate { fill(); }; fill(); Action done = delegate { if (l.SelectedIndex >= 0) { Result = ids[l.SelectedIndex]; DialogResult = DialogResult.OK; } }; ok.Click += delegate { done(); }; l.DoubleClick += delegate { done(); };
        }
    }

    // Nahrani jednoho povelu, trikrat
    class TeachDialog : Form
    {
        readonly Label big = new Label(), msg = new Label(); readonly List<float[][]> got = new List<float[][]>(); readonly Commands.Cmd cmd; public event Action<string> Done;
        public TeachDialog(Commands.Cmd c, string button)
        {
            cmd = c; Text = "Naučit povel"; Font = new Font("Segoe UI", 9f); ClientSize = new Size(460, 170); FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MaximizeBox = MinimizeBox = false;
            var top = new Label { Text = "Drž " + button + " a řekni:" }; top.SetBounds(16, 14, 428, 20); big.Font = new Font("Segoe UI", 17f, FontStyle.Bold); big.SetBounds(16, 38, 428, 40); big.Text = "„" + c.Name + "“"; msg.SetBounds(16, 88, 428, 40); var skip = new Button { Text = "Přeskočit", DialogResult = DialogResult.Ignore }; skip.SetBounds(238, 132, 100, 28); var no = new Button { Text = "Konec", DialogResult = DialogResult.Cancel }; no.SetBounds(344, 132, 100, 28);
            Controls.AddRange(new Control[] { top, big, msg, skip, no }); Theme.Apply(this); big.ForeColor = Theme.Accent; Show("");
        }
        void Show(string t) { msg.Text = t + (t == "" ? "" : "\n") + "Nahráno " + got.Count + " ze " + Commands.Need + "."; }
        public void Trouble(string t) { Show(t); }
        public void Take(float[][] p)
        {
            // prvni dve nahravky urci, jak moc se smi treti lisit
            if (got.Count == 1 && Speech.Dist(got[0], p) > 11 || got.Count == 2 && Math.Min(Speech.Dist(got[0], p), Speech.Dist(got[1], p)) > 1.6 * Speech.Dist(got[0], got[1])) { got.RemoveAt(0); got.Add(p); Show("Tohle znělo jinak než předtím, zkus to ještě jednou."); return; }
            got.Add(p); if (got.Count < Commands.Need) { Show("Dobře, ještě jednou."); return; }
            cmd.Prints = got; var h = Done; if (h != null) h(cmd.Name); DialogResult = DialogResult.OK;
        }
    }

    class VoiceForm : Form
    {
        readonly Settings cfg; readonly Commands cmds; readonly Talk talk; readonly Action save; readonly Func<string> client; readonly DataGridView grid = new DataGridView(); readonly Label heard = new Label(), miss = new Label(); TeachDialog teach;
        public VoiceForm(Settings c, Commands cm, Talk t, Action saveCfg, Action voice, Action sample, Func<string> gameClient)
        {
            cfg = c; cmds = cm; talk = t; save = saveCfg; client = gameClient; Text = "Hlas a povely"; Font = new Font("Segoe UI", 9f); ClientSize = new Size(720, 690); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterParent; int y = 10;
            Head("Hlas programu", ref y);
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; cb.SetBounds(14, y, 200, 24); var names = VoicePack.Names(); foreach (var n in names) cb.Items.Add(n); cb.Items.Add("Hlas z Windows"); cb.SelectedIndex = names.IndexOf(cfg.VoiceName) >= 0 ? names.IndexOf(cfg.VoiceName) : names.Count;
            var fx = new CheckBox { Text = "Znít jako z reproduktoru lodi", Checked = cfg.Opt["shipfx"] }; fx.SetBounds(228, y, 206, 24); var hs = new CheckBox { Text = "Sluchátka pilota", Checked = cfg.Opt["headset"] }; hs.SetBounds(440, y, 150, 24); hs.CheckedChanged += delegate { cfg.Opt["headset"] = hs.Checked; save(); voice(); }; var pl = new Button { Text = "Ukázka" }; pl.SetBounds(600, y - 2, 90, 28); pl.Click += delegate { sample(); };
            cb.SelectedIndexChanged += delegate { cfg.VoiceName = cb.SelectedIndex < names.Count ? names[cb.SelectedIndex] : ""; save(); voice(); }; fx.CheckedChanged += delegate { cfg.Opt["shipfx"] = fx.Checked; save(); voice(); }; y += 38;
            Head("Souhra se hrou", ref y);
            var lw = new Label { Text = "S běžným hlášením počkat na počítač lodi:" }; lw.SetBounds(14, y + 3, 250, 20); var wt = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; wt.SetBounds(270, y, 90, 24); for (int i = 0; i <= 5; i++) wt.Items.Add(i == 0 ? "nečekat" : i + " s"); wt.SelectedIndex = Math.Min(5, cfg.VoiceWait); wt.SelectedIndexChanged += delegate { cfg.VoiceWait = Sound.Wait = wt.SelectedIndex; save(); };
            var ld = new Label { Text = "Hru při hlášení ztlumit na:" }; ld.SetBounds(390, y + 3, 170, 20); var dk = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; dk.SetBounds(564, y, 90, 24); int[] dv = { 100, 80, 60, 45, 30, 15 }; foreach (int d in dv) dk.Items.Add(d == 100 ? "netlumit" : d + " %"); dk.SelectedIndex = Math.Max(0, Array.IndexOf(dv, cfg.Duck)); dk.SelectedIndexChanged += delegate { cfg.Duck = Ducker.Percent = dv[dk.SelectedIndex]; save(); }; y += 30;
            var tp = new Label { Text = "Naléhavá varování nečekají nikdy. Co hra hlásí sama, vypni ve Vybrat hlášení…", Tag = 2 }; tp.SetBounds(14, y, 690, 20); y += 26;
            Controls.AddRange(new Control[] { cb, fx, hs, pl, lw, wt, ld, dk, tp });
            Head("Hlasové povely", ref y);
            var on = new CheckBox { Text = "Zapnuto", Checked = cfg.Opt["voicecmd"] }; on.SetBounds(14, y, 80, 24); on.CheckedChanged += delegate { cfg.Opt["voicecmd"] = talk.On = on.Checked; save(); };
            var bt = new Button { Text = "Tlačítko pro mluvení…" }; bt.SetBounds(100, y - 2, 160, 28); var lb = new Label { Text = Bound() }; lb.SetBounds(268, y + 3, 230, 20); lb.AutoEllipsis = true;
            bt.Click += delegate { using (var d = new TalkDialog()) if (d.ShowDialog(this) == DialogResult.OK) { cfg.TalkKey = talk.Bind = d.Result; lb.Text = Bound(); save(); } };
            var mc = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; mc.SetBounds(504, y, 202, 24); mc.Items.Add("Výchozí mikrofon"); try { foreach (var n in Mic.Names()) mc.Items.Add(n); } catch (DllNotFoundException) { } mc.SelectedIndex = Math.Max(0, mc.Items.IndexOf(cfg.MicName)); mc.SelectedIndexChanged += delegate { cfg.MicName = talk.Device = mc.SelectedIndex == 0 ? "" : (string)mc.SelectedItem; save(); }; y += 36;
            grid.SetBounds(14, y, 692, 300); grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.AllowUserToResizeRows = false; grid.RowHeadersVisible = false; grid.MultiSelect = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            foreach (var h in new[] { "Co řekneš", "Co se stane", "Klávesa", "Stav" }) grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = h, ReadOnly = h != "Co řekneš", SortMode = DataGridViewColumnSortMode.NotSortable, FillWeight = h == "Co se stane" ? 190 : h == "Co řekneš" ? 100 : 60 }); y += 308;
            var b1 = new Button { Text = "Naučit vybraný" }; b1.SetBounds(14, y, 110, 28); var b2 = new Button { Text = "Naučit všechny" }; b2.SetBounds(130, y, 110, 28); var b3 = new Button { Text = "Změnit akci…" }; b3.SetBounds(246, y, 100, 28); var b4 = new Button { Text = "Přidat povel" }; b4.SetBounds(352, y, 100, 28); var b5 = new Button { Text = "Smazat" }; b5.SetBounds(458, y, 80, 28); var b6 = new Button { Text = "Doplnit klávesy…" }; b6.SetBounds(576, y, 130, 28); y += 36;
            heard.SetBounds(14, y, 692, 20); heard.AutoEllipsis = true; miss.SetBounds(14, y + 22, 692, 36); ClientSize = new Size(720, y + 62);
            Controls.AddRange(new Control[] { on, bt, lb, mc, grid, b1, b2, b3, b4, b5, b6, heard, miss }); Theme.Apply(this); foreach (Control x in Controls) if (x.Tag != null) x.ForeColor = 1.Equals(x.Tag) ? Theme.Accent : Theme.Dim; heard.ForeColor = Theme.Accent;
            grid.CellEndEdit += delegate(object o, DataGridViewCellEventArgs e) { var k = (Commands.Cmd)grid.Rows[e.RowIndex].Tag; string n = Convert.ToString(grid.Rows[e.RowIndex].Cells[0].Value).Replace('\t', ' ').Trim(); if (n == "" || n == k.Name) { grid.Rows[e.RowIndex].Cells[0].Value = k.Name; return; } k.Name = n; k.Prints.Clear(); var gr = grid.Rows[e.RowIndex]; gr.Cells[0].Value = n; gr.Cells[3].Value = "nenaučeno"; gr.Cells[3].Style.ForeColor = Theme.Dim; Store(); }; // radky se tady nesmi stavet znovu, tabulka prave prechazi na jinou bunku
            b1.Click += delegate { var k = Cur; if (k != null) { Teach(k); Keep(grid.CurrentRow.Index); } }; b2.Click += delegate { for (int i = 0; i < cmds.All.Count; i++) if (!cmds.All[i].Ready) { if (Teach(cmds.All[i]) == DialogResult.Cancel) break; Keep(i); } };
            b3.Click += delegate { var k = Cur; if (k == null) return; using (var d = new PickDialog(k.Action)) if (d.ShowDialog(this) == DialogResult.OK) { k.Action = d.Result; Keep(grid.CurrentRow.Index); } };
            b4.Click += delegate { using (var d = new PickDialog("")) if (d.ShowDialog(this) == DialogResult.OK) { cmds.All.Add(new Commands.Cmd { Name = "Nový povel", Action = d.Result }); Keep(cmds.All.Count - 1); grid.BeginEdit(true); } };
            b5.Click += delegate { var k = Cur; if (k == null || MessageBox.Show(this, "Smazat povel „" + k.Name + "“?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return; int i = grid.CurrentRow.Index; cmds.All.Remove(k); Keep(Math.Min(i, cmds.All.Count - 1)); };
            b6.Click += delegate { FillKeys(); }; Shown += delegate { Rows(0); heard.Text = "Dokud je tohle okno otevřené, povely se jen zkouší a do hry nic nejde."; };
        }
        void Head(string t, ref int y) { var l = new Label { Text = t, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Tag = 1 }; l.SetBounds(14, y, 500, 20); Controls.Add(l); y += 24; }
        string Bound() { try { return Talk.Show(cfg.TalkKey); } catch (DllNotFoundException) { return cfg.TalkKey; } }
        Commands.Cmd Cur { get { return grid.CurrentRow == null ? null : (Commands.Cmd)grid.CurrentRow.Tag; } }
        string KeyOf(Commands.Cmd c) { var k = Commands.Key(c.Action); return k == null ? null : Pips.Key(k, client()); }
        void Store() { try { cmds.Save(); } catch (IOException ex) { MessageBox.Show(this, "Povely se neuložily: " + ex.Message); } }
        void Keep(int row) { if (grid.IsCurrentCellInEditMode) grid.EndEdit(); Store(); Rows(row); }
        void Rows(int sel)
        {
            grid.Rows.Clear(); var l = new List<string>();
            foreach (var c in cmds.All) { string k = KeyOf(c); bool none = k != null && GameKeys.ToCombo(k) == null; if (none) l.Add(c.Name); int i = grid.Rows.Add(c.Name, Commands.Title(c.Action), k == null ? "není třeba" : none ? "CHYBÍ" : GameKeys.Show(k, false), c.Ready ? "naučeno" : "nenaučeno"); grid.Rows[i].Tag = c; grid.Rows[i].Cells[3].Style.ForeColor = c.Ready ? Theme.Good : Theme.Dim; if (none) grid.Rows[i].Cells[2].Style.ForeColor = Theme.Bad; }
            if (sel >= 0 && sel < grid.Rows.Count) grid.CurrentCell = grid.Rows[sel].Cells[0]; miss.Text = l.Count == 0 ? "" : "Bez klávesy ve hře nepůjde: " + string.Join(", ", l.ToArray()) + ". Klikni na Doplnit klávesy…";
        }
        DialogResult Teach(Commands.Cmd c)
        {
            if (cfg.TalkKey == "") { MessageBox.Show(this, "Nejdřív vyber tlačítko pro mluvení."); return DialogResult.Cancel; } if (!cfg.Opt["voicecmd"]) { MessageBox.Show(this, "Nejdřív hlasové povely zapni."); return DialogResult.Cancel; }
            using (teach = new TeachDialog(c, Bound())) { var r = teach.ShowDialog(this); teach = null; return r; }
        }
        // vola hlavni okno, kdyz mikrofon neco zachytil
        public void Hear(float[][] p) { if (teach != null) { teach.Take(p); return; } string why; var c = cmds.Match(p, out why); heard.Text = c == null ? why : "Rozuměl jsem: „" + c.Name + "“ → " + Commands.Title(c.Action) + "   " + why; }
        public void Trouble(string t) { if (teach != null) teach.Trouble(t); else heard.Text = t; }
        void FillKeys()
        {
            var l = new List<KeyValuePair<string, GameKeys.Act>>(); foreach (var c in cmds.All) { var a = Commands.Key(c.Action); if (a != null) l.Add(new KeyValuePair<string, GameKeys.Act>(c.Name, a)); } GameKeys.Fill(this, client(), l);
        }
    }
}
