using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// Radio: kodek, sifrovani, spojeni, zvuk. Cilem je pozdeji misto maleho serveru Mumble,
// proto je zvuk (Voice*, RadioMixer) oddeleny od spojeni (RadioLink, RadioServer).
namespace Mektos
{
    // ---------- Kodek Opus (opus.dll nacita OpusLib v RadioKarta.cs) ----------
    static class Opus
    {
        const string L = "opus";
        [DllImport(L, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr opus_encoder_create(int fs, int ch, int app, out int err);
        [DllImport(L, CallingConvention = CallingConvention.Cdecl)] static extern void opus_encoder_destroy(IntPtr e);
        [DllImport(L, CallingConvention = CallingConvention.Cdecl)] static extern int opus_encoder_ctl(IntPtr e, int req, int val);
        [DllImport(L, CallingConvention = CallingConvention.Cdecl)] static extern int opus_encode(IntPtr e, short[] pcm, int frame, byte[] data, int max);
        [DllImport(L, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr opus_decoder_create(int fs, int ch, out int err);
        [DllImport(L, CallingConvention = CallingConvention.Cdecl)] static extern void opus_decoder_destroy(IntPtr d);
        [DllImport(L, CallingConvention = CallingConvention.Cdecl)] static extern int opus_decode(IntPtr d, byte[] data, int len, short[] pcm, int frame, int fec);
        public class Encoder : IDisposable
        {
            IntPtr h; readonly byte[] tmp = new byte[400];
            public Encoder(int bitrate)
            {
                int err; h = opus_encoder_create(Radio.Rate, 1, 2048, out err); if (err != 0 || h == IntPtr.Zero) throw new InvalidOperationException("Opus: " + err);
                opus_encoder_ctl(h, 4002, bitrate); opus_encoder_ctl(h, 4010, 8); opus_encoder_ctl(h, 4012, 1); opus_encoder_ctl(h, 4014, 10); opus_encoder_ctl(h, 4024, 3001); // zaloha pro ztracene pakety, rec
            }
            public byte[] Encode(short[] pcm) { int n = opus_encode(h, pcm, Radio.Frame, tmp, tmp.Length); if (n < 1) throw new InvalidOperationException("Opus: " + n); var o = new byte[n]; Array.Copy(tmp, o, n); return o; }
            public void Dispose() { if (h != IntPtr.Zero) opus_encoder_destroy(h); h = IntPtr.Zero; }
        }
        public class Decoder : IDisposable
        {
            IntPtr h; public Decoder() { int err; h = opus_decoder_create(Radio.Rate, 1, out err); if (err != 0 || h == IntPtr.Zero) throw new InvalidOperationException("Opus: " + err); }
            // data null = paket chybi, domysli; fec = vytahni zalohu ztraceneho z paketu, ktery prisel po nem
            public bool Decode(byte[] data, bool fec, short[] pcm) { return opus_decode(h, data, data == null ? 0 : data.Length, pcm, Radio.Frame, fec ? 1 : 0) == Radio.Frame; }
            public void Dispose() { if (h != IntPtr.Zero) opus_decoder_destroy(h); h = IntPtr.Zero; }
        }
    }

    static class Radio
    {
        public const int Rate = 48000, Frame = 960, Port = 5010, Hello = 1, Welcome = 2, Data = 3; // ramec 20 ms
        public const byte Ping = 0, Pong = 1, Join = 2, Voice = 3, State = 4, Bye = 5;
        public static readonly string[] Freqs = { "Velení", "Letka" };
        static readonly Stopwatch clock = Stopwatch.StartNew(); public static uint Now { get { return (uint)(clock.ElapsedMilliseconds + 100000); } }
        // pozvanka: mektos-radio://adresa:port/KOD
        const string Abc = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        public static byte[] NewSecret() { var b = new byte[16]; using (var r = new RNGCryptoServiceProvider()) r.GetBytes(b); return b; }
        public static string Code(byte[] b) { var s = new StringBuilder(); int acc = 0, n = 0; foreach (byte x in b) { acc = acc << 8 | x; n += 8; while (n >= 5) { n -= 5; s.Append(Abc[acc >> n & 31]); } acc &= (1 << n) - 1; } if (n > 0) s.Append(Abc[acc << (5 - n) & 31]); return s.ToString(); }
        public static byte[] Decode(string c) { var o = new List<byte>(); int acc = 0, n = 0; foreach (char x in c.ToUpperInvariant()) { if (x == '-' || x == ' ') continue; int v = Abc.IndexOf(x); if (v < 0) return null; acc = acc << 5 | v; n += 5; if (n >= 8) { n -= 8; o.Add((byte)(acc >> n)); acc &= (1 << n) - 1; } } return o.Count == 16 ? o.ToArray() : null; }
        public static string Invite(string host, int port, byte[] secret) { return "mektos-radio://" + host + ":" + port + "/" + Code(secret); }
        public static bool Parse(string s, out string host, out int port, out byte[] secret)
        {
            host = ""; port = 0; secret = null; s = s.Trim(); const string p = "mektos-radio://"; if (s.StartsWith(p, StringComparison.OrdinalIgnoreCase)) s = s.Substring(p.Length); int sl = s.IndexOf('/'), co = sl < 0 ? -1 : s.LastIndexOf(':', sl);
            if (sl < 0 || co < 1 || !int.TryParse(s.Substring(co + 1, sl - co - 1), out port) || port < 1 || port > 65535) return false; host = s.Substring(0, co); secret = Decode(s.Substring(sl + 1).Trim()); return secret != null;
        }
    }

    // ---------- Sifrovani: AES v rezimu citace a kontrolni soucet HMAC, kazdy smer a kazde spojeni ma vlastni klice ----------
    class Seal
    {
        const int Mac = 12; readonly ICryptoTransform aes; readonly HMACSHA256 mac; ulong sent, top, seen; readonly object gate = new object();
        public static byte[] Derive(byte[] secret, string label, byte[] a, byte[] b) { using (var h = new HMACSHA256(secret)) { var l = Encoding.ASCII.GetBytes(label); var d = new byte[l.Length + a.Length + b.Length]; l.CopyTo(d, 0); a.CopyTo(d, l.Length); b.CopyTo(d, l.Length + a.Length); return h.ComputeHash(d); } }
        public Seal(byte[] secret, string dir, byte[] cn, byte[] sn)
        {
            var k = new byte[16]; Array.Copy(Derive(secret, dir + " enc", cn, sn), k, 16); var a = Aes.Create(); a.Mode = CipherMode.ECB; a.Padding = PaddingMode.None; a.Key = k; aes = a.CreateEncryptor(); mac = new HMACSHA256(Derive(secret, dir + " mac", cn, sn));
        }
        void Mix(byte[] d, int at, int n, ulong ctr)
        {
            var b = new byte[16]; var k = new byte[16]; for (int i = 0; i < 8; i++) b[i] = (byte)(ctr >> (56 - 8 * i));
            for (int i = 0; i < n; i++) { if (i % 16 == 0) { int c = i / 16; b[14] = (byte)(c >> 8); b[15] = (byte)c; aes.TransformBlock(b, 0, 16, k, 0); } d[at + i] ^= k[i % 16]; }
        }
        // typ 1 B, cislo spojeni 4 B, citac 8 B, sifrovana data, kontrolni soucet 12 B
        public byte[] Pack(uint sid, byte[] body)
        {
            lock (gate)
            {
                ulong c = ++sent; var o = new byte[13 + body.Length + Mac]; o[0] = Radio.Data; BitConverter.GetBytes(sid).CopyTo(o, 1); BitConverter.GetBytes(c).CopyTo(o, 5); body.CopyTo(o, 13); Mix(o, 13, body.Length, c);
                Array.Copy(mac.ComputeHash(o, 0, 13 + body.Length), 0, o, 13 + body.Length, Mac); return o;
            }
        }
        // null = podvrzeny, poskozeny nebo zopakovany paket
        public byte[] Open(byte[] p, int len)
        {
            lock (gate)
            {
                if (len < 14 + Mac) return null; int n = len - 13 - Mac; var h = mac.ComputeHash(p, 0, 13 + n); int bad = 0; for (int i = 0; i < Mac; i++) bad |= h[i] ^ p[13 + n + i]; if (bad != 0) return null;
                ulong c = BitConverter.ToUInt64(p, 5); if (c == 0) return null;
                if (c > top) { ulong d = c - top; seen = d >= 64 ? 0 : seen << (int)d; seen |= 1; top = c; Newest = true; } else { ulong d = top - c; if (d >= 64 || (seen >> (int)d & 1) == 1) return null; seen |= 1UL << (int)d; Newest = false; }
                var o = new byte[n]; Array.Copy(p, 13, o, 0, n); Mix(o, 0, n, c); return o;
            }
        }
        public bool Newest;
    }

    class RadioUser { public byte Id; public string Name = ""; public uint Listen; }

    // ---------- Maly zkusebni server: hlas jen preposila tem, kdo frekvenci poslouchaji; nic neuklada ----------
    class RadioServer
    {
        class Peer { public uint Sid; public byte Id; public EndPoint At; public Seal In, Out; public byte[] Cn, Reply; public string Name = "?"; public uint Listen; public bool Live; public uint Seen, Window; public int Count; }
        Socket sock; Thread th; volatile bool run; readonly Dictionary<uint, Peer> peers = new Dictionary<uint, Peer>(); byte[] secret; uint stateAt; public Func<bool> Drop; // pro test ztrat
        public volatile int Clients; public string Error = "";
        public bool Start(IPAddress bind, int port, byte[] key)
        {
            secret = key;
            try { sock = Open(); sock.ExclusiveAddressUse = true; sock.Bind(new IPEndPoint(bind, port)); } catch (SocketException ex) { Error = ex.SocketErrorCode == SocketError.AddressAlreadyInUse ? "Port " + port + " už používá jiný program." : ex.Message; if (sock != null) sock.Close(); return false; }
            run = true; th = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; th.Start(); return true;
        }
        public static Socket Open()
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = 100 }; s.ReceiveBufferSize = 1 << 18;
            if (Environment.OSVersion.Platform == PlatformID.Win32NT) try { s.IOControl(-1744830452, new byte[4], null); } catch (SocketException) { } // zavreny port druhe strany nesmi shodit prijem
            return s;
        }
        public void Stop() { run = false; if (th != null && !th.Join(1000)) Program.Trace("radio: server nedobehl"); if (sock != null) sock.Close(); lock (peers) peers.Clear(); Clients = 0; }
        void Send(Peer p, byte[] body) { try { sock.SendTo(p.Out.Pack(p.Sid, body), p.At); } catch (SocketException) { } }
        void Loop()
        {
            var b = new byte[2048];
            while (run)
            {
                EndPoint from = new IPEndPoint(IPAddress.Any, 0); int n = 0;
                try { n = sock.ReceiveFrom(b, ref from); } catch (SocketException) { n = 0; } catch (ObjectDisposedException) { return; }
                try { if (n > 0 && (Drop == null || !Drop())) lock (peers) Got(b, n, from); lock (peers) Tidy(); } catch (Exception ex) { Program.Trace("radio server: " + ex.Message); }
            }
        }
        void Tidy()
        {
            uint now = Radio.Now; List<uint> gone = null; foreach (var p in peers.Values) if (now - p.Seen > (p.Live ? 10000u : 4000u)) (gone ?? (gone = new List<uint>())).Add(p.Sid);
            if (gone != null) { foreach (uint s in gone) peers.Remove(s); stateAt = 0; }
            if (now - stateAt < 2000 && stateAt != 0) return; stateAt = now == 0 ? 1 : now; int c = 0; foreach (var p in peers.Values) if (p.Live) c++; Clients = c; if (c == 0) return;
            var m = new MemoryStream(); var w = new BinaryWriter(m); w.Write(Radio.State); w.Write((byte)c); foreach (var p in peers.Values) if (p.Live) { w.Write(p.Id); w.Write(p.Listen); w.Write(p.Name); } w.Flush(); var st = m.ToArray(); foreach (var p in peers.Values) if (p.Live) Send(p, st);
        }
        void Got(byte[] b, int n, EndPoint from)
        {
            if (b[0] == Radio.Hello) { Greet(b, n, from); return; }
            Peer p; if (b[0] != Radio.Data || n < 26 || !peers.TryGetValue(BitConverter.ToUInt32(b, 1), out p)) return; var d = p.In.Open(b, n); if (d == null || d.Length == 0) return;
            uint now = Radio.Now; p.Seen = now; if (p.In.Newest) p.At = from; if (!p.Live) { p.Live = true; stateAt = 0; }
            if (d[0] == Radio.Ping) { d[0] = Radio.Pong; Send(p, d); }
            else if (d[0] == Radio.Join && d.Length >= 6) { uint l = BitConverter.ToUInt32(d, 1); string name = Clean(Encoding.UTF8.GetString(d, 5, Math.Min(d.Length - 5, 96))); if (l != p.Listen || name != p.Name) stateAt = 0; p.Listen = l; p.Name = name; }
            else if (d[0] == Radio.Bye) { peers.Remove(p.Sid); stateAt = 0; }
            else if (d[0] == Radio.Voice && d.Length >= 7 && d.Length <= 420 && d[2] < 32)
            {
                // Voice: 1 = mluvci (doplni server), 2 = frekvence, 3 = cislo relace, 4 = priznaky (1 konec, 2 zkouska sam sobe), 5-6 poradi, dal Opus
                if (now - p.Window > 1000) { p.Window = now; p.Count = 0; } if (++p.Count > 250) return; d[1] = p.Id;
                if ((d[4] & 2) != 0) { Send(p, d); return; } foreach (var q in peers.Values) if (q != p && q.Live && (q.Listen >> d[2] & 1) == 1) Send(q, d);
            }
        }
        static string Clean(string s) { var o = new StringBuilder(); foreach (char c in s) if (!char.IsControl(c) && o.Length < 24) o.Append(c); return o.ToString().Trim() == "" ? "Pilot" : o.ToString().Trim(); }
        // Pozdrav: kdo nezna kod, nedostane zadnou odpoved. Spojeni zacne platit az prvnim spravne zasifrovanym paketem.
        void Greet(byte[] b, int n, EndPoint from)
        {
            if (n != 80) return; var cn = new byte[16]; Array.Copy(b, 1, cn, 0, 16); var ok = Seal.Derive(secret, "hello", cn, new byte[0]); int bad = 0; for (int i = 0; i < 16; i++) bad |= ok[i] ^ b[17 + i]; if (bad != 0) return;
            foreach (var q in peers.Values) if (Same(q.Cn, cn)) { if (!q.Live) try { sock.SendTo(q.Reply, from); } catch (SocketException) { } return; }
            if (peers.Count >= 64) return; var sn = Radio.NewSecret(); uint sid; do sid = BitConverter.ToUInt32(Radio.NewSecret(), 0); while (sid == 0 || peers.ContainsKey(sid));
            byte id = 1; while (Taken(id)) id++; var p = new Peer { Sid = sid, Id = id, At = from, Cn = cn, Seen = Radio.Now, In = new Seal(secret, "c2s", cn, sn), Out = new Seal(secret, "s2c", cn, sn) };
            var r = new byte[53]; r[0] = Radio.Welcome; sn.CopyTo(r, 1); BitConverter.GetBytes(sid).CopyTo(r, 17); Array.Copy(cn, 0, r, 21, 16); Array.Copy(Proof(secret, cn, sn, sid), 0, r, 37, 16); p.Reply = r; peers[sid] = p; try { sock.SendTo(r, from); } catch (SocketException) { }
        }
        public static byte[] Proof(byte[] secret, byte[] cn, byte[] sn, uint sid) { var x = new byte[20]; sn.CopyTo(x, 0); BitConverter.GetBytes(sid).CopyTo(x, 16); return Seal.Derive(secret, "welcome", cn, x); }
        bool Taken(byte id) { foreach (var p in peers.Values) if (p.Id == id) return true; return false; }
        static bool Same(byte[] a, byte[] b) { for (int i = 0; i < 16; i++) if (a[i] != b[i]) return false; return true; }
    }

    // ---------- Spojeni hrace: spolecny zaklad pro zkusebni server (RadioLink) a Mumble (MumbleLink) ----------
    abstract class RadioConn
    {
        public volatile string Status = "Nepřipojeno"; public volatile int Rtt = -1; public volatile List<RadioUser> Users = new List<RadioUser>(); public event Action<byte[]> Voice; public volatile bool Gave; // Gave: dal to nezkousi, duvod je ve Status
        public abstract bool Up { get; } public abstract bool Running { get; } public virtual int Bitrate { get { return 24000; } }
        public abstract void Stop(); public abstract void Listen(uint mask); public abstract void Send(byte[] body);
        protected void Raise(byte[] d) { var v = Voice; if (v != null) v(d); }
    }

    class RadioLink : RadioConn
    {
        Socket sock; Thread th; volatile bool run; Seal enc, dec; uint sid; volatile bool up; string host; int port; byte[] secret; EndPoint to; uint heard, pingAt; volatile uint listen; string name = "";
        public override bool Up { get { return up; } } public override bool Running { get { return run; } }
        public void Start(string h, int p, byte[] key, string who, uint mask) { host = h; port = p; secret = key; name = who; listen = mask; run = true; Status = "Připojuju…"; th = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; th.Start(); }
        public override void Stop() { if (!run) return; if (up) { Send(new[] { Radio.Bye }); Send(new[] { Radio.Bye }); } run = false; th.Join(1500); up = false; Status = "Nepřipojeno"; Rtt = -1; Users = new List<RadioUser>(); }
        public override void Listen(uint mask) { listen = mask; Tell(); }
        void Tell() { if (!up) return; var n = Encoding.UTF8.GetBytes(name); var d = new byte[5 + n.Length]; d[0] = Radio.Join; BitConverter.GetBytes(listen).CopyTo(d, 1); n.CopyTo(d, 5); Send(d); }
        public override void Send(byte[] body) { var e = enc; var s = sock; if (e == null || s == null) return; try { s.SendTo(e.Pack(sid, body), to); } catch (SocketException) { } catch (ObjectDisposedException) { } }
        void Loop()
        {
            while (run)
            {
                try
                {
                    IPAddress ip = null; if (!IPAddress.TryParse(host, out ip)) try { foreach (var a in Dns.GetHostAddresses(host)) if (a.AddressFamily == AddressFamily.InterNetwork) { ip = a; break; } } catch (SocketException) { }
                    if (ip == null) { Status = "Adresa serveru neexistuje"; Rest(3000); continue; } to = new IPEndPoint(ip, port); using (sock = RadioServer.Open()) { sock.Bind(new IPEndPoint(IPAddress.Any, 0)); if (Shake()) Talk(); }
                }
                catch (Exception ex) { Program.Trace("radio: " + ex.Message); Status = "Chyba spojení, zkouším znovu"; Rest(2000); }
                up = false; enc = null; Rtt = -1;
            }
        }
        void Rest(int ms) { for (int i = 0; i < ms && run; i += 50) Thread.Sleep(50); }
        bool Shake()
        {
            var cn = Radio.NewSecret(); var h = new byte[80]; h[0] = Radio.Hello; cn.CopyTo(h, 1); Array.Copy(Seal.Derive(secret, "hello", cn, new byte[0]), 0, h, 17, 16); var b = new byte[2048]; // pozdrav je delsi nez odpoved, aby server nesel zneuzit k zahlceni jinych
            for (int k = 0; k < 10 && run; k++)
            {
                try { sock.SendTo(h, to); } catch (SocketException) { } uint t = Radio.Now;
                while (Radio.Now - t < 500 && run)
                {
                    int n = Take(b); if (n != 53 || b[0] != Radio.Welcome) continue; var sn = new byte[16]; Array.Copy(b, 1, sn, 0, 16); uint s = BitConverter.ToUInt32(b, 17); var ok = RadioServer.Proof(secret, cn, sn, s); int bad = 0; for (int i = 0; i < 16; i++) bad |= ok[i] ^ b[37 + i]; if (bad != 0) continue;
                    sid = s; dec = new Seal(secret, "s2c", cn, sn); enc = new Seal(secret, "c2s", cn, sn); up = true; heard = Radio.Now; pingAt = 0; Status = "Připojeno"; Tell(); return true;
                }
            }
            if (run) Status = "Server neodpovídá. Zkontroluj, jestli běží a jestli je pozvánka celá."; Rest(1500); return false;
        }
        int Take(byte[] b) { EndPoint f = new IPEndPoint(IPAddress.Any, 0); try { return sock.ReceiveFrom(b, ref f); } catch (SocketException) { return 0; } }
        void Talk()
        {
            var b = new byte[2048];
            while (run)
            {
                uint now = Radio.Now; if (now - pingAt > 1000 || pingAt == 0) { pingAt = now == 0 ? 1 : now; var p = new byte[5]; p[0] = Radio.Ping; BitConverter.GetBytes(now).CopyTo(p, 1); Send(p); if (now / 1000 % 5 == 0) Tell(); }
                if (now - heard > 6000) { Status = "Spojení vypadlo, zkouším znovu"; return; }
                int n = Take(b); if (n < 26 || b[0] != Radio.Data || BitConverter.ToUInt32(b, 1) != sid) continue; var d = dec.Open(b, n); if (d == null || d.Length == 0) continue; heard = Radio.Now;
                if (d[0] == Radio.Pong && d.Length == 5) { int r = (int)(Radio.Now - BitConverter.ToUInt32(d, 1)); Rtt = Rtt < 0 ? r : (Rtt * 3 + r + 2) / 4; }
                else if (d[0] == Radio.Voice && d.Length >= 7) Raise(d);
                else if (d[0] == Radio.State) { var l = new List<RadioUser>(); using (var r = new BinaryReader(new MemoryStream(d))) { r.ReadByte(); int c = r.ReadByte(); for (int i = 0; i < c; i++) l.Add(new RadioUser { Id = r.ReadByte(), Listen = r.ReadUInt32(), Name = r.ReadString() }); } Users = l; }
            }
        }
    }

    class FreqSet { public bool Listen = true; public volatile int Volume = 100, Ear; public volatile string Bind = ""; public volatile bool Hold; } // Ear: 0 obe, 1 leve, 2 prave

    // ---------- Prijem: srovna poradi paketu, doplni ztracene, prida efekt a smicha do sluchatek ----------
    class RadioMixer
    {
        class Stream
        {
            public byte Who, Freq, Tx; public readonly SortedDictionary<int, byte[]> Buf = new SortedDictionary<int, byte[]>(); public Opus.Decoder Dec; public int Next, End = -1, Wait, Gap, Target = 3, Good; public bool Play; public uint Last; public readonly double[] F = new double[8]; public int ClickIn = -1; public bool Start, Echo;
        }
        readonly Dictionary<int, Stream> all = new Dictionary<int, Stream>(); readonly FreqSet[] set; readonly object gate = new object(); readonly short[] pcm = new short[Radio.Frame]; readonly float[] mix = new float[Radio.Frame * 2];
        readonly bool[] hist = new bool[1500]; int lost, seenN, histAt; /* poslednich 30 s */ public volatile bool Fx = true; public volatile int Beep = 1, BeepVol = 40; // pipnuti: 0 zadne, 1 jemne, 2 vysilacka, 3 NASA
        public volatile int Pulls; int localClick = -1, localFreq; bool localOn;
        public RadioMixer(FreqSet[] f) { set = f; }
        public int LossPercent { get { lock (gate) return seenN < 50 ? -1 : (int)Math.Round(lost * 100.0 / seenN); } }
        public int BufferMs { get { lock (gate) { int t = 3; foreach (var s in all.Values) t = Math.Max(t, s.Target); return t * 20; } } }
        // kdo prave mluvi na frekvenci
        public List<byte> Talking(int freq) { var o = new List<byte>(); lock (gate) foreach (var s in all.Values) if (s.Freq == freq && s.Play) o.Add(s.Who); return o; }
        void Count(bool bad) { if (seenN == hist.Length) { if (hist[histAt]) lost--; } else seenN++; hist[histAt] = bad; if (bad) lost++; histAt = (histAt + 1) % hist.Length; }
        public void Clear() { lock (gate) { foreach (var s in all.Values) s.Dec.Dispose(); all.Clear(); lost = seenN = histAt = 0; } }
        public void LocalClick(bool on, int freq) { lock (gate) { localClick = 0; localOn = on; localFreq = freq; } }
        // kmitocet Hz a delka ms, zacatek a konec relace
        static readonly int[][] beeps = { null, null, new[] { 880, 45, 1175, 60 }, new[] { 1175, 45, 880, 60 }, new[] { 1000, 75 }, new[] { 1350, 50, 1050, 75 }, new[] { 2525, 120 }, new[] { 2475, 120 } };
        // hlasitost roste s druhou mocninou; pri 100 % je pipnuti zhruba stejne silne jako tichy hlas
        float Tone(bool start, int i)
        {
            var b = beeps[Beep * 2 + (start ? 0 : 1)]; if (b == null || i < 0) return 0; int at = 0; double ph = 0; for (int k = 0; k < b.Length; k += 2)
            {
                int n = Radio.Rate * b[k + 1] / 1000; if (i < at + n) { int j = i - at; double e = Math.Min(1, Math.Min(j, n - 1 - j) / 480.0); return (float)(Math.Sin(2 * Math.PI * (ph + (double)b[k] * j / Radio.Rate)) * (0.5 - 0.5 * Math.Cos(Math.PI * e)) * 0.25 * BeepVol * BeepVol / 10000); }
                ph += (double)b[k] * n / Radio.Rate; at += n;
            }
            return 0;
        }
        public void Feed(byte[] d)
        {
            if (d[2] >= set.Length) return; int seq = d[5] | d[6] << 8, key = d[1] << 8 | d[2]; bool end = (d[4] & 1) != 0;
            lock (gate)
            {
                Stream s; if (!all.TryGetValue(key, out s)) { if (all.Count > 40) return; all[key] = s = new Stream { Who = d[1], Freq = d[2], Tx = (byte)(d[3] + 1), Dec = new Opus.Decoder() }; }
                if (s.Tx != d[3]) { if ((byte)(s.Tx - d[3]) < 8 && Radio.Now - s.Last < 2000 && s.Last != 0) return; if (s.Last != 0) { s.Dec.Dispose(); s.Dec = new Opus.Decoder(); Array.Clear(s.F, 0, s.F.Length); } s.Tx = d[3]; s.Buf.Clear(); s.Next = 0; s.End = -1; s.Play = false; s.Wait = s.Gap = 0; s.Last = 0; } // stara opozdena relace se zahodi
                if (s.End >= 0 && seq > s.End || s.Play && seq < s.Next || s.Last != 0 && s.End == -2) return; s.Last = Radio.Now | 1; s.Echo = (d[4] & 2) != 0; if (end) s.End = seq; if (d.Length > 7) { var o = new byte[d.Length - 7]; Array.Copy(d, 7, o, 0, o.Length); s.Buf[seq] = o; }
            }
        }
        // 20 ms stereo
        public void Pull(short[] stereo)
        {
            Pulls++;
            lock (gate)
            {
                Array.Clear(mix, 0, mix.Length); List<int> old = null;
                foreach (var kv in all)
                {
                    var s = kv.Value; if (!s.Play && s.Buf.Count == 0) { if (s.ClickIn >= 0) Click(s); if (Radio.Now - s.Last > 60000) (old ?? (old = new List<int>())).Add(kv.Key); continue; }
                    if (!s.Play)
                    {
                        s.Wait++; if (s.Buf.Count < s.Target && s.End < 0 && s.Wait <= s.Target) continue; s.Play = true; foreach (int k in s.Buf.Keys) { s.Next = k; break; } s.Wait = 0; s.Gap = 0; if (s.Next <= s.Target) { s.ClickIn = 0; s.Start = true; }
                    }
                    if (s.End >= 0 && s.Next >= s.End) { Finish(s); continue; }
                    // pri zpozdeni se nahromadene ramce preskoci, aby se hlas neopozdoval cim dal vic
                    if (s.Buf.Count > s.Target + 6) while (s.Buf.Count > s.Target) { int k0 = 0; foreach (int k in s.Buf.Keys) { k0 = k; break; } s.Buf.Remove(k0); s.Next = k0 + 1; }
                    byte[] p; bool have = s.Buf.TryGetValue(s.Next, out p), ok; if (have) { ok = s.Dec.Decode(p, false, pcm); s.Buf.Remove(s.Next); s.Gap = 0; if (++s.Good > 250) { s.Good = 0; if (s.Target > 2) s.Target--; } }
                    else
                    {
                        byte[] q; ok = s.Buf.TryGetValue(s.Next + 1, out q) ? s.Dec.Decode(q, true, pcm) : s.Dec.Decode(null, false, pcm); s.Gap++; s.Good = 0; if (s.Buf.Count == 0 && s.Gap == 2 && s.Target < 8) s.Target++;
                        if (s.Gap > 5) { s.Play = false; s.Wait = 0; if (Radio.Now - s.Last > 400) Finish(s); continue; }
                    }
                    Count(!have); s.Next++; if (ok) Add(s, pcm); if (s.ClickIn >= 0) Click(s);
                }
                if (old != null) foreach (int k in old) { all[k].Dec.Dispose(); all.Remove(k); }
                if (localClick >= 0) { var f = set[localFreq]; float g = f.Volume * f.Volume / 10000f; for (int i = 0; i < Radio.Frame; i++) { float v = Tone(localOn, localClick + i) * g; if (f.Ear != 2) mix[2 * i] += v; if (f.Ear != 1) mix[2 * i + 1] += v; } localClick += Radio.Frame; if (localClick > 9600) localClick = -1; }
                for (int i = 0; i < mix.Length; i++) stereo[i] = (short)(32000 * Math.Tanh(mix[i]));
            }
        }
        void Finish(Stream s) { s.Play = false; s.Buf.Clear(); s.End = -2; s.ClickIn = 0; s.Start = false; }
        // pri zkousce sam se sebou by pipnuti znelo dvakrat
        void Click(Stream s) { if (!s.Echo) for (int i = 0; i < Radio.Frame; i++) Out(s, i, Tone(s.Start, s.ClickIn + i)); s.ClickIn += Radio.Frame; if (s.ClickIn > 9600) s.ClickIn = -1; }
        void Out(Stream s, int i, float v) { var f = set[s.Freq]; if (!f.Listen) return; v *= f.Volume * f.Volume / 10000f; if (f.Ear != 2) mix[2 * i] += v; if (f.Ear != 1) mix[2 * i + 1] += v; }
        void Add(Stream s, short[] v)
        {
            var z = s.F; const double hp = 0.9490, lp = 0.3700; // pasmo zhruba 400 Hz az 3,5 kHz, dvakrat za sebou
            for (int i = 0; i < Radio.Frame; i++)
            {
                double x = v[i] / 32768.0; if (Fx) { double y = hp * (z[0] + x - z[1]); z[1] = x; z[0] = y; double w = hp * (z[2] + y - z[3]); z[3] = y; z[2] = w; z[4] += lp * (w - z[4]); z[5] += lp * (z[4] - z[5]); x = Math.Tanh(z[5] * 4.2) * 0.55; }
                Out(s, i, (float)x);
            }
        }
    }

    // ---------- Vysilani: tlacitka, kodek a odeslani ----------
    class RadioEngine : IDisposable
    {
        class Tx { public bool On; public byte Id; public int Seq, Tail; }
        public readonly FreqSet[] Set = new FreqSet[Radio.Freqs.Length]; public readonly RadioLink Own = new RadioLink(); public readonly MumbleLink Mum = new MumbleLink(); public volatile RadioConn Link; public readonly RadioMixer Mixer; readonly Tx[] tx; Opus.Encoder enc; readonly MicClean clean = new MicClean(); public readonly VoiceFx Fx = new VoiceFx(); double[] work = new double[0]; public volatile int Clean = 2; public volatile bool Echo; public volatile int Gain = 100, Level, Frames; public Func<string, bool> Pressed = Talk.Down; readonly object gate = new object();
        public RadioEngine() { for (int i = 0; i < Set.Length; i++) Set[i] = new FreqSet(); Mixer = new RadioMixer(Set); tx = new Tx[Set.Length]; byte seed = Radio.NewSecret()[0]; for (int i = 0; i < tx.Length; i++) tx[i] = new Tx { Id = seed }; Link = Own; Own.Voice += Mixer.Feed; Mum.Voice += Mixer.Feed; }
        public bool Sending(int f) { return tx[f].On; }
        public uint Mask { get { uint m = 0; for (int i = 0; i < Set.Length; i++) if (Set[i].Listen) m |= 1u << i; return m; } }
        // jeden ramec z mikrofonu; kdyz se nic nedrzi, nikam neodchazi
        public void Mic(short[] pcm)
        {
            Frames++; clean.Process(pcm, Clean); if (work.Length != pcm.Length) work = new double[pcm.Length];
            double g = Gain * Gain / 10000.0, top = 0; for (int i = 0; i < pcm.Length; i++) work[i] = pcm[i] * g; bool fx = Fx.On; if (fx) Fx.Process(work, clean.Voice);
            for (int i = 0; i < pcm.Length; i++) { double x = work[i]; if (!fx && Math.Abs(x) > 24000) x = Math.Sign(x) * (24000 + 8000 * Math.Tanh((Math.Abs(x) - 24000) / 8000)); pcm[i] = (short)x; top = Math.Max(top, Math.Abs(x)); } Level = Math.Max((int)(top * 100 / 32768), Level * 8 / 10);
            lock (gate)
            {
                bool any = false, was = false; foreach (var t in tx) was |= t.On;
                for (int i = 0; i < tx.Length; i++)
                {
                    var t = tx[i]; bool down = Link.Up && (Set[i].Hold || Set[i].Bind != "" && Pressed(Set[i].Bind)); if (down) { t.Tail = 5; if (!t.On) { t.On = true; t.Id++; t.Seq = 0; Mixer.LocalClick(true, i); } }
                    else if (t.On && (--t.Tail <= 0 || !Link.Up)) { t.On = false; Out(i, 1, null); Mixer.LocalClick(false, i); } any |= t.On; // po pusteni jeste 80 ms, at se neusekne konec slova
                }
                if (!any) return; if (!was || enc == null) { if (enc != null) enc.Dispose(); enc = new Opus.Encoder(Link.Bitrate); }
                var o = enc.Encode(pcm); for (int i = 0; i < tx.Length; i++) if (tx[i].On) { if (tx[i].Seq > 30000) { Out(i, 1, null); tx[i].Id++; tx[i].Seq = 0; } Out(i, 0, o); }
            }
        }
        void Out(int f, int flags, byte[] o)
        {
            var d = new byte[7 + (o == null ? 0 : o.Length)]; d[0] = Radio.Voice; d[2] = (byte)f; d[3] = tx[f].Id; d[4] = (byte)(flags | (Echo ? 2 : 0)); d[5] = (byte)tx[f].Seq; d[6] = (byte)(tx[f].Seq >> 8); if (o != null) { o.CopyTo(d, 7); tx[f].Seq++; } Link.Send(d); if ((flags & 1) != 0) { Link.Send(d); } // konec dvakrat, kdyby se ztratil
        }
        public void Dispose() { Link.Stop(); Mixer.Clear(); lock (gate) { if (enc != null) enc.Dispose(); enc = null; } }
    }

    // ---------- Zvukova karta (waveIn a waveOut), ramce po 20 ms ----------
    class WaveIo : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct FMT { public ushort tag, ch; public uint rate, bytes; public ushort block, bits, extra; }
        [StructLayout(LayoutKind.Sequential)] struct HDR { public IntPtr data; public uint len, rec; public IntPtr user; public uint flags, loops; public IntPtr next, res; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct OCAPS { public ushort mid, pid; public uint ver; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; public uint formats; public ushort ch, r; public uint sup; }
        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, IntPtr dev, ref FMT f, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, IntPtr dev, ref FMT f, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutGetNumDevs();
        [DllImport("winmm.dll", EntryPoint = "waveOutGetDevCapsW", CharSet = CharSet.Unicode)] static extern int waveOutGetDevCaps(IntPtr id, ref OCAPS c, int size);
        public static List<string> Outputs() { var o = new List<string>(); int n = waveOutGetNumDevs(); for (int i = 0; i < n; i++) { var c = new OCAPS(); o.Add(waveOutGetDevCaps((IntPtr)i, ref c, Marshal.SizeOf(typeof(OCAPS))) == 0 ? c.name : "Výstup " + (i + 1)); } return o; }

        readonly bool rec; readonly Thread th; volatile bool run = true; public volatile string Error = ""; public const int OutBuffers = 4;
        // mic: work dostane plny ramec; vystup: work ramec naplni
        public WaveIo(bool record, string device, Action<short[]> work) { rec = record; th = new Thread(delegate() { while (run) { try { Loop(device, work); } catch (Exception ex) { Error = ex.Message; Program.Trace("radio zvuk: " + ex.Message); } for (int i = 0; i < 20 && run; i++) Thread.Sleep(100); } }) { IsBackground = true, Priority = ThreadPriority.Highest }; th.Start(); }
        public void Dispose() { run = false; th.Join(1500); }
        void Loop(string device, Action<short[]> work)
        {
            int ch = rec ? 1 : 2, count = rec ? 6 : OutBuffers, len = Radio.Frame * 2 * ch; var names = rec ? Mektos.Mic.Names() : Outputs(); int dev = device == "" ? -1 : names.IndexOf(device); if (names.Count == 0) { Error = rec ? "Windows nevidí žádný mikrofon." : "Windows nevidí žádná sluchátka."; return; }
            var f = new FMT { tag = 1, ch = (ushort)ch, rate = Radio.Rate, bytes = (uint)(Radio.Rate * 2 * ch), block = (ushort)(2 * ch), bits = 16 }; int hs = Marshal.SizeOf(typeof(HDR)), fl = Marshal.OffsetOf(typeof(HDR), "flags").ToInt32(), rc = Marshal.OffsetOf(typeof(HDR), "rec").ToInt32(); var hd = new IntPtr[count]; var bf = new IntPtr[count]; var tmp = new short[Radio.Frame * ch]; IntPtr h;
            using (var ev = new AutoResetEvent(false))
            {
                IntPtr e = ev.SafeWaitHandle.DangerousGetHandle(); int err = rec ? waveInOpen(out h, (IntPtr)dev, ref f, e, IntPtr.Zero, 0x50000) : waveOutOpen(out h, (IntPtr)dev, ref f, e, IntPtr.Zero, 0x50000);
                if (err != 0) { Error = rec ? "Mikrofon nejde otevřít. Zkontroluj ve Windows Soukromí a zabezpečení, Mikrofon." : "Sluchátka nejdou otevřít."; return; } Error = "";
                try
                {
                    for (int i = 0; i < count; i++) { bf[i] = Marshal.AllocHGlobal(len); Marshal.Copy(tmp, 0, bf[i], tmp.Length); hd[i] = Marshal.AllocHGlobal(hs); Marshal.StructureToPtr((object)new HDR { data = bf[i], len = (uint)len }, hd[i], false); if (rec) { waveInPrepareHeader(h, hd[i], hs); waveInAddBuffer(h, hd[i], hs); } else { waveOutPrepareHeader(h, hd[i], hs); waveOutWrite(h, hd[i], hs); } }
                    if (rec) waveInStart(h); int at = 0; uint last = Radio.Now;
                    while (run)
                    {
                        if ((Marshal.ReadInt32(hd[at], fl) & 1) == 0) { ev.WaitOne(20); if (Radio.Now - last > 2000) { Error = rec ? "Mikrofon přestal posílat zvuk." : "Sluchátka přestala hrát."; return; } continue; } last = Radio.Now; // odpojene zarizeni: otevri znovu
                        if (rec) { int n = Marshal.ReadInt32(hd[at], rc) / 2; if (n == tmp.Length) { Marshal.Copy(bf[at], tmp, 0, n); work(tmp); } Marshal.WriteInt32(hd[at], rc, 0); } else { work(tmp); Marshal.Copy(tmp, 0, bf[at], tmp.Length); }
                        Marshal.WriteInt32(hd[at], fl, Marshal.ReadInt32(hd[at], fl) & ~1); int we = rec ? waveInAddBuffer(h, hd[at], hs) : waveOutWrite(h, hd[at], hs); if (we != 0) { Error = rec ? "Mikrofon se odpojil." : "Sluchátka se odpojila."; return; } at = (at + 1) % count;
                    }
                }
                finally
                {
                    if (rec) waveInReset(h); else waveOutReset(h);
                    for (int i = 0; i < count; i++) { if (hd[i] != IntPtr.Zero) { if (rec) waveInUnprepareHeader(h, hd[i], hs); else waveOutUnprepareHeader(h, hd[i], hs); Marshal.FreeHGlobal(hd[i]); } if (bf[i] != IntPtr.Zero) Marshal.FreeHGlobal(bf[i]); }
                    if (rec) waveInClose(h); else waveOutClose(h);
                }
            }
        }
    }
}
