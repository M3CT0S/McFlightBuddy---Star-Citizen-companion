using System;
using System.IO;

namespace Mektos
{
    // ---------- Potlaceni ruchu ----------
    // Prepis RNNoise 0.1.1 (c) 2017 Mozilla, Jean-Marc Valin, Xiph.Org, licence BSD v souboru rnnoise-licence.txt.
    // Neuronova sit odhaduje pro 22 pasem, kolik je v nich hlasu, a vraci i pravdepodobnost, ze nekdo mluvi. Ramec 10 ms pri 48 kHz.
    class Denoise
    {
        public const int N = 480; const int W = 960, F = 481, B = 22, PMin = 60, PMax = 768, PBuf = PMax + W, Ceps = 8, Dl = 6, Feat = B + 3 * Dl + 2;
        static readonly int[] band = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 14, 16, 20, 24, 28, 34, 40, 48, 60, 78, 100 };
        static readonly float[] half = new float[N], dctT = new float[B * B], tan = new float[201]; static readonly double[] twR = new double[W], twI = new double[W]; static sbyte[][] net; static readonly object gate = new object();
        readonly float[] ana = new float[N], syn = new float[N], pb = new float[PBuf], lastg = new float[B], hp = new float[2], sVad = new float[24], sNoise = new float[48], sDen = new float[96]; readonly float[][] cep = new float[Ceps][]; int memid, lastPeriod; float lastGain; public float Tone { get { return lastGain; } } // jak moc je zvuk zneli (hlasivky), 0-1
        // pracovni pole
        readonly float[] x = new float[N], w = new float[W], Xr = new float[F], Xi = new float[F], Pr = new float[F], Pi = new float[F], Ex = new float[B], Ep = new float[B], Exp = new float[B], ft = new float[Feat], g = new float[B], gf = new float[F], lp = new float[PBuf / 2], ly = new float[B], tmp = new float[B], r = new float[B], ne = new float[B];
        readonly float[] x4 = new float[W / 4], y4 = new float[(W + PMax) / 4], xc = new float[PMax / 2], yl = new float[PMax / 2 + 1], dense = new float[24], ni = new float[90], di = new float[114], vad = new float[1], gz = new float[96], gr = new float[96], gh = new float[96]; readonly double[] ir = new double[W], ii = new double[W], or = new double[W], oi = new double[W];

        public Denoise() { lock (gate) if (net == null) Setup(); for (int i = 0; i < Ceps; i++) cep[i] = new float[B]; }
        static void Setup()
        {
            for (int i = 0; i < N; i++) { double s = Math.Sin(.5 * Math.PI * (i + .5) / N); half[i] = (float)Math.Sin(.5 * Math.PI * s * s); }
            for (int i = 0; i < B; i++) for (int j = 0; j < B; j++) dctT[i * B + j] = (float)(Math.Cos((i + .5) * j * Math.PI / B) * (j == 0 ? Math.Sqrt(.5) : 1));
            for (int i = 0; i <= 200; i++) tan[i] = (float)Math.Round(Math.Tanh(.04 * i), 6); for (int i = 0; i < W; i++) { twR[i] = Math.Cos(2 * Math.PI * i / W); twI[i] = -Math.Sin(2 * Math.PI * i / W); }
            int[] len = { 1008, 24, 1728, 1728, 72, 12960, 6912, 144, 32832, 27648, 288, 2112, 22, 24, 1 }; var n = new sbyte[len.Length][];
            var src = typeof(Denoise).Assembly.GetManifestResourceStream("sumy.bin"); if (src == null) throw new FileNotFoundException("sumy.bin"); using (var b = new BinaryReader(src)) for (int i = 0; i < len.Length; i++) { var d = b.ReadBytes(len[i]); if (d.Length != len[i]) throw new InvalidDataException("sumy.bin"); n[i] = new sbyte[d.Length]; Buffer.BlockCopy(d, 0, n[i], 0, d.Length); } net = n;
        }
        // Fourierova transformace delky 960 = 4*4*4*3*5
        static readonly int[] radix = { 4, 4, 4, 3, 5 };
        static void Fft(double[] a, double[] b, int at, int step, double[] c, double[] d, int to, int n, int level)
        {
            if (n == 1) { c[to] = a[at]; d[to] = b[at]; return; } int p = radix[level], m = n / p, ts = W / n; for (int q = 0; q < p; q++) Fft(a, b, at + q * step, step * p, c, d, to + q * m, m, level + 1);
            double r0, i0; double t0r = 0, t0i = 0, t1r = 0, t1i = 0, t2r = 0, t2i = 0, t3r = 0, t3i = 0, t4r = 0, t4i = 0;
            for (int k = 0; k < m; k++)
            {
                for (int q = 0; q < p; q++) { int z = to + k + q * m, e = q * k * ts % W; double x = c[z], y = d[z]; r0 = x * twR[e] - y * twI[e]; i0 = x * twI[e] + y * twR[e]; if (q == 0) { t0r = r0; t0i = i0; } else if (q == 1) { t1r = r0; t1i = i0; } else if (q == 2) { t2r = r0; t2i = i0; } else if (q == 3) { t3r = r0; t3i = i0; } else { t4r = r0; t4i = i0; } }
                for (int u = 0; u < p; u++)
                {
                    int e1 = u * m * ts % W, e2 = 2 * e1 % W, e3 = 3 * e1 % W, e4 = 4 * e1 % W; double sr = t0r + t1r * twR[e1] - t1i * twI[e1] + t2r * twR[e2] - t2i * twI[e2], si = t0i + t1r * twI[e1] + t1i * twR[e1] + t2r * twI[e2] + t2i * twR[e2];
                    if (p > 3) { sr += t3r * twR[e3] - t3i * twI[e3]; si += t3r * twI[e3] + t3i * twR[e3]; } if (p > 4) { sr += t4r * twR[e4] - t4i * twI[e4]; si += t4r * twI[e4] + t4i * twR[e4]; } c[to + k + u * m] = sr; d[to + k + u * m] = si;
                }
            }
        }
        void Forward(float[] v, float[] re, float[] im) { for (int i = 0; i < W; i++) { ir[i] = v[i]; ii[i] = 0; } Fft(ir, ii, 0, 1, or, oi, 0, W, 0); for (int i = 0; i < F; i++) { re[i] = (float)(or[i] / W); im[i] = (float)(oi[i] / W); } }
        static void Window(float[] v) { for (int i = 0; i < N; i++) { v[i] *= half[i]; v[W - 1 - i] *= half[i]; } }
        static void Energy(float[] e, float[] ar, float[] ai, float[] br, float[] bi)
        {
            Array.Clear(e, 0, B); for (int i = 0; i < B - 1; i++) { int n = (band[i + 1] - band[i]) * 4, o = band[i] * 4; for (int j = 0; j < n; j++) { float t = ar[o + j] * br[o + j] + ai[o + j] * bi[o + j], fr = (float)j / n; e[i] += (1 - fr) * t; e[i + 1] += fr * t; } } e[0] *= 2; e[B - 1] *= 2;
        }
        static void Spread(float[] o, float[] e) { Array.Clear(o, 0, F); for (int i = 0; i < B - 1; i++) { int n = (band[i + 1] - band[i]) * 4, a = band[i] * 4; for (int j = 0; j < n; j++) { float fr = (float)j / n; o[a + j] = (1 - fr) * e[i] + fr * e[i + 1]; } } }
        static readonly float dctK = (float)Math.Sqrt(2.0 / 22);
        static void Dct(float[] o, float[] v) { for (int i = 0; i < B; i++) { float s = 0; for (int j = 0; j < B; j++) s += v[j] * dctT[j * B + i]; o[i] = s * dctK; } }
        static float Dot(float[] a, int i, float[] b, int j, int n) { float s = 0; for (int k = 0; k < n; k++) s += a[i + k] * b[j + k]; return s; }

        // ---- vyska hlasu ----
        void Down()
        {
            int n = PBuf / 2; for (int i = 1; i < n; i++) lp[i] = .5f * (.5f * (pb[2 * i - 1] + pb[2 * i + 1]) + pb[2 * i]); lp[0] = .5f * (.5f * pb[1] + pb[0]); var ac = new float[5]; for (int k = 0; k < 5; k++) ac[k] = Dot(lp, k, lp, 0, n - k); ac[0] *= 1.0001f; for (int i = 1; i < 5; i++) ac[i] -= ac[i] * (.008f * i) * (.008f * i);
            var l = new float[4]; float err = ac[0]; if (ac[0] != 0) for (int i = 0; i < 4; i++) { float rr = 0; for (int j = 0; j < i; j++) rr += l[j] * ac[i - j]; rr += ac[i + 1]; float q = -rr / err; l[i] = q; for (int j = 0; j < (i + 1) >> 1; j++) { float a = l[j], b = l[i - 1 - j]; l[j] = a + q * b; l[i - 1 - j] = b + q * a; } err -= q * q * err; if (err < .001f * ac[0]) break; }
            float t = 1; for (int i = 0; i < 4; i++) { t *= .9f; l[i] *= t; } float c0 = l[0] + .8f, c1 = l[1] + .8f * l[0], c2 = l[2] + .8f * l[1], c3 = l[3] + .8f * l[2], c4 = .8f * l[3], m0 = 0, m1 = 0, m2 = 0, m3 = 0, m4 = 0;
            for (int i = 0; i < n; i++) { float v = lp[i], s = v + c0 * m0 + c1 * m1 + c2 * m2 + c3 * m3 + c4 * m4; m4 = m3; m3 = m2; m2 = m1; m1 = m0; m0 = v; lp[i] = s; }
        }
        static void Best(float[] c, float[] y, int len, int max, out int p0, out int p1)
        {
            float n0 = -1, n1 = -1, d0 = 0, d1 = 0, s = 1; p0 = 0; p1 = 1; for (int j = 0; j < len; j++) s += y[j] * y[j];
            for (int i = 0; i < max; i++) { if (c[i] > 0) { float v = c[i] * 1e-12f, n = v * v; if (n * d1 > n1 * s) { if (n * d0 > n0 * s) { n1 = n0; d1 = d0; p1 = p0; n0 = n; d0 = s; p0 = i; } else { n1 = n; d1 = s; p1 = i; } } } s += y[i + len] * y[i + len] - y[i] * y[i]; s = Math.Max(1, s); }
        }
        int Search()
        {
            const int len = W, max = PMax - 3 * PMin, o = PMax / 2; for (int j = 0; j < len / 4; j++) x4[j] = lp[o + 2 * j]; for (int j = 0; j < (len + max) / 4; j++) y4[j] = lp[2 * j]; int a, b; for (int i = 0; i < max / 4; i++) xc[i] = Dot(x4, 0, y4, i, len / 4); Best(xc, y4, len / 4, max / 4, out a, out b);
            for (int i = 0; i < max / 2; i++) { xc[i] = 0; if (Math.Abs(i - 2 * a) > 2 && Math.Abs(i - 2 * b) > 2) continue; xc[i] = Math.Max(-1, Dot(lp, o, lp, i, len / 2)); } Best(xc, lp, len / 2, max / 2, out a, out b); int off = 0;
            if (a > 0 && a < max / 2 - 1) { float p = xc[a - 1], q = xc[a], s = xc[a + 1]; off = s - p > .7f * (q - p) ? 1 : p - s > .7f * (q - s) ? -1 : 0; } return 2 * a - off;
        }
        static float PGain(float xy, float xx, float yy) { return (float)(xy / Math.Sqrt(1 + xx * yy)); }
        static readonly int[] second = { 0, 0, 3, 2, 3, 2, 5, 2, 3, 2, 3, 2, 5, 2, 3, 2 };
        float Doubling(ref int t0, int prev, float pgain)
        {
            const int mx = PMax / 2, mn = PMin / 2, n = W / 2, o = mx; t0 /= 2; prev /= 2; if (t0 >= mx) t0 = mx - 1; int T = t0, T0 = t0; float xx = Dot(lp, o, lp, o, n), xy = Dot(lp, o, lp, o - T0, n), yy = xx; yl[0] = xx; for (int i = 1; i <= mx; i++) { yy = yy + lp[o - i] * lp[o - i] - lp[o + n - i] * lp[o + n - i]; yl[i] = Math.Max(0, yy); }
            yy = yl[T0]; float bxy = xy, byy = yy, g0 = PGain(xy, xx, yy), gg = g0;
            for (int k = 2; k <= 15; k++)
            {
                int T1 = (2 * T0 + k) / (2 * k); if (T1 < mn) break; int T2 = k == 2 ? T1 + T0 > mx ? T0 : T0 + T1 : (2 * second[k] * T0 + k) / (2 * k); xy = .5f * (Dot(lp, o, lp, o - T1, n) + Dot(lp, o, lp, o - T2, n)); yy = .5f * (yl[T1] + yl[T2]); float g1 = PGain(xy, xx, yy);
                float ct = Math.Abs(T1 - prev) <= 1 ? pgain : Math.Abs(T1 - prev) <= 2 && 5 * k * k < T0 ? .5f * pgain : 0, th = T1 < 3 * mn ? Math.Max(.4f, .85f * g0 - ct) : Math.Max(.3f, .7f * g0 - ct); if (g1 > th) { bxy = xy; byy = yy; T = T1; gg = g1; }
            }
            bxy = Math.Max(0, bxy); float pg = byy <= bxy ? 1 : bxy / (byy + 1), c0 = Dot(lp, o, lp, o - (T - 1), n), c1 = Dot(lp, o, lp, o - T, n), c2 = Dot(lp, o, lp, o - (T + 1), n); int off = c2 - c0 > .7f * (c1 - c0) ? 1 : c0 - c2 > .7f * (c1 - c2) ? -1 : 0; if (pg > gg) pg = gg; t0 = Math.Max(PMin, 2 * T + off); return pg;
        }

        // ---- sit ----
        static float Tan(float v) { if (!(v < 8)) return 1; if (!(v > -8)) return -1; float s = 1; if (v < 0) { v = -v; s = -1; } int i = (int)Math.Floor(.5f + 25 * v); v -= .04f * i; float y = tan[i], dy = 1 - y * y; return s * (y + v * dy * (1 - y * v)); }
        static float Sig(float v) { return .5f + .5f * Tan(.5f * v); }
        static void Dense(int l, float[] v, int m, float[] o, int n, bool sig) { var a = net[l]; var b = net[l + 1]; for (int i = 0; i < n; i++) { float s = b[i]; for (int j = 0; j < m; j++) s += a[j * n + i] * v[j]; s /= 256; o[i] = sig ? Sig(s) : Tan(s); } }
        void Gru(int l, float[] v, int m, float[] st)
        {
            var a = net[l]; var c = net[l + 1]; var b = net[l + 2]; int n = st.Length, d = 3 * n;
            for (int i = 0; i < n; i++) { float s = b[i], t = b[n + i]; for (int j = 0; j < m; j++) { s += a[j * d + i] * v[j]; t += a[n + j * d + i] * v[j]; } for (int j = 0; j < n; j++) { s += c[j * d + i] * st[j]; t += c[n + j * d + i] * st[j]; } gz[i] = Sig(s / 256); gr[i] = Sig(t / 256); }
            for (int i = 0; i < n; i++) { float s = b[2 * n + i]; for (int j = 0; j < m; j++) s += a[2 * n + j * d + i] * v[j]; for (int j = 0; j < n; j++) s += c[2 * n + j * d + i] * st[j] * gr[j]; s = Math.Max(0, s / 256); gh[i] = gz[i] * st[i] + (1 - gz[i]) * s; } Array.Copy(gh, st, n);
        }

        // prepise ramec vycistenym zvukem (vzorky v rozsahu 16 bitu); vraci pravdepodobnost hlasu 0-1
        public float Process(float[] io)
        {
            for (int i = 0; i < N; i++) { float v = io[i], y = v + hp[0]; hp[0] = (float)(hp[1] + (-2 * (double)v - -1.99599f * (double)y)); hp[1] = (float)(v - 0.99600f * (double)y); x[i] = y; }
            Array.Copy(ana, w, N); Array.Copy(x, 0, w, N, N); Array.Copy(x, ana, N); Window(w); Forward(w, Xr, Xi); Energy(Ex, Xr, Xi, Xr, Xi); Array.Copy(pb, N, pb, 0, PBuf - N); Array.Copy(x, 0, pb, PBuf - N, N);
            Down(); int pi = PMax - Search(); lastGain = Doubling(ref pi, lastPeriod, lastGain); lastPeriod = pi; Array.Copy(pb, PBuf - W - pi, w, 0, W); Window(w); Forward(w, Pr, Pi); Energy(Ep, Pr, Pi, Pr, Pi); Energy(Exp, Xr, Xi, Pr, Pi);
            for (int i = 0; i < B; i++) Exp[i] = (float)(Exp[i] / Math.Sqrt(.001 + Ex[i] * Ep[i])); Dct(tmp, Exp); for (int i = 0; i < Dl; i++) ft[B + 2 * Dl + i] = tmp[i]; ft[B + 2 * Dl] -= 1.3f; ft[B + 2 * Dl + 1] -= .9f; ft[B + 3 * Dl] = .01f * (pi - 300);
            float top = -2, fol = -2, E = 0; for (int i = 0; i < B; i++) { ly[i] = (float)Math.Max(top - 7, Math.Max(fol - 1.5, Math.Log10(1e-2 + Ex[i]))); top = Math.Max(top, ly[i]); fol = Math.Max(fol - 1.5f, ly[i]); E += Ex[i]; } float prob = 0;
            if (E >= .04f)
            {
                Dct(tmp, ly); tmp[0] -= 12; tmp[1] -= 4; var c0 = cep[memid]; var c1 = cep[(memid + Ceps - 1) % Ceps]; var c2 = cep[(memid + Ceps - 2) % Ceps]; Array.Copy(tmp, c0, B); Array.Copy(tmp, ft, B); for (int i = 0; i < Dl; i++) { ft[i] = c0[i] + c1[i] + c2[i]; ft[B + i] = c0[i] - c2[i]; ft[B + Dl + i] = c0[i] - 2 * c1[i] + c2[i]; } memid = (memid + 1) % Ceps;
                float sv = 0; for (int i = 0; i < Ceps; i++) { float md = 1e15f; for (int j = 0; j < Ceps; j++) if (j != i) { float dd = 0; for (int k = 0; k < B; k++) { float t = cep[i][k] - cep[j][k]; dd += t * t; } md = Math.Min(md, dd); } sv += md; } ft[B + 3 * Dl + 1] = sv / Ceps - 2.1f;
                Dense(0, ft, 42, dense, 24, false); Gru(2, dense, 24, sVad); Dense(13, sVad, 24, vad, 1, true); prob = vad[0]; Array.Copy(dense, ni, 24); Array.Copy(sVad, 0, ni, 24, 24); Array.Copy(ft, 0, ni, 48, 42); Gru(5, ni, 90, sNoise); Array.Copy(sVad, di, 24); Array.Copy(sNoise, 0, di, 24, 48); Array.Copy(ft, 0, di, 72, 42); Gru(8, di, 114, sDen); Dense(11, sDen, 96, g, B, true);
                for (int i = 0; i < B; i++) { float e = Exp[i], q = g[i]; double z = e > q ? 1 : Math.Sqrt(Math.Min(1, Math.Max(0, e * e * (1 - q * q) / (.001 + q * q * (1 - e * e))))); r[i] = (float)(z * Math.Sqrt(Ex[i] / (1e-8 + Ep[i]))); }
                Spread(gf, r); for (int i = 0; i < F; i++) { Xr[i] += gf[i] * Pr[i]; Xi[i] += gf[i] * Pi[i]; } Energy(ne, Xr, Xi, Xr, Xi); for (int i = 0; i < B; i++) { r[i] = (float)Math.Sqrt(Ex[i] / (1e-8 + ne[i])); g[i] = Math.Max(g[i], .6f * lastg[i]); lastg[i] = g[i]; }
                Spread(gf, r); for (int i = 0; i < F; i++) { Xr[i] *= gf[i]; Xi[i] *= gf[i]; } Spread(gf, g); for (int i = 0; i < F; i++) { Xr[i] *= gf[i]; Xi[i] *= gf[i]; }
            }
            for (int i = 0; i < F; i++) { ir[i] = Xr[i]; ii[i] = Xi[i]; } for (int i = F; i < W; i++) { ir[i] = Xr[W - i]; ii[i] = -Xi[W - i]; } Fft(ir, ii, 0, 1, or, oi, 0, W, 0); w[0] = (float)or[0]; for (int i = 1; i < W; i++) w[i] = (float)or[W - i]; Window(w); for (int i = 0; i < N; i++) { io[i] = w[i] + syn[i]; syn[i] = w[N + i]; } return prob;
        }
    }

    // Ramec 20 ms z mikrofonu: 0 = nic, 1 = potlaceni ruchu, 2 = navic v pauzach uplne ticho (nadechy, klavesnice mezi slovy)
    class MicClean
    {
        readonly Denoise net = new Denoise(); readonly float[] buf = new float[Denoise.N]; readonly float[][] late = { new float[Denoise.N], new float[Denoise.N], new float[Denoise.N] }; int at, hold, breath; float gain; public float Voice;
        public void Process(short[] pcm, int mode)
        {
            if (mode == 0) { Voice = 1; return; }
            for (int f = 0; f + Denoise.N <= pcm.Length; f += Denoise.N)
            {
                for (int i = 0; i < Denoise.N; i++) buf[i] = pcm[f + i]; float p = net.Process(buf); Voice = p; if (mode == 1) { gain = 1; Put(pcm, f, buf, 1, 1); continue; }
                // branka se otevre o 30 ms driv, nez hlas zacne, a zustane 220 ms po nem, at se neusekne slovo
                if (p > .6f) hold = 22; else if (hold > 0 && p < .35f) hold--;
                // nadech sit povazuje za hlas, ale chybi v nem hlasivky: kdyz se neozvou do 160 ms, je to dech a ztisi se; pred slovem je tedy slyset jen slabe
                if (net.Tone > .45f && p > .5f) breath = 0; else if (breath < 1000) breath++; float to = hold == 0 || breath > 30 ? .015f : breath > 12 && gain < .5f ? .25f : 1, was = gain; gain = to > gain ? Math.Min(to, gain + .5f) : Math.Max(to, gain * .72f); var o = late[at]; Put(pcm, f, o, was, gain); Array.Copy(buf, o, Denoise.N); at = (at + 1) % late.Length;
            }
        }
        static void Put(short[] pcm, int f, float[] v, float a, float b) { for (int i = 0; i < Denoise.N; i++) { float s = v[i] * (a + (b - a) * i / Denoise.N); pcm[f + i] = (short)Math.Max(-32768, Math.Min(32767, s)); } }
    }
}
