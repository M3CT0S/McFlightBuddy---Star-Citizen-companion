using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

// Spojeni radia se serverem Mumble (1.4 a novejsi). Protokol podle popisu projektu Mumble (licence BSD).
// Frekvence = kanal se stejnym nazvem. Hrac v kanalu nestoji: posloucha ho (channel listener) a mluvi do nej cilenym hlasem (voice target).
namespace Mektos
{
    // ---------- Zpravy protobuf, jen to, co Mumble potrebuje ----------
    class PbOut
    {
        readonly MemoryStream m = new MemoryStream();
        void Var(ulong v) { while (v > 127) { m.WriteByte((byte)(v | 128)); v >>= 7; } m.WriteByte((byte)v); }
        public PbOut Num(int field, ulong v) { Var((ulong)field << 3); Var(v); return this; }
        public PbOut Raw(int field, byte[] b) { Var((ulong)field << 3 | 2); Var((ulong)b.Length); m.Write(b, 0, b.Length); return this; }
        public PbOut Str(int field, string s) { return Raw(field, Encoding.UTF8.GetBytes(s)); }
        public byte[] Done() { return m.ToArray(); }
    }
    class PbIn
    {
        readonly byte[] b; int at; public int Field; public ulong Num; public byte[] Raw = new byte[0];
        public PbIn(byte[] data) { b = data; }
        ulong Var() { ulong v = 0; for (int s = 0; s < 64; s += 7) { if (at >= b.Length) throw new InvalidDataException("zprava je useknuta"); byte x = b[at++]; v |= (ulong)(x & 127) << s; if (x < 128) return v; } throw new InvalidDataException("spatne cislo ve zprave"); }
        public string Text { get { return Encoding.UTF8.GetString(Raw); } }
        public bool Next()
        {
            if (at >= b.Length) return false; ulong k = Var(); Field = (int)(k >> 3); Num = 0; Raw = new byte[0]; int n;
            switch ((int)(k & 7)) { case 0: Num = Var(); return true; case 1: n = 8; break; case 5: n = 4; break; case 2: { ulong l = Var(); if (l > (ulong)(b.Length - at)) throw new InvalidDataException("zprava je useknuta"); n = (int)l; break; } default: throw new InvalidDataException("neznamy typ pole"); }
            if (n > b.Length - at) throw new InvalidDataException("zprava je useknuta"); Raw = new byte[n]; Array.Copy(b, at, Raw, 0, n); at += n; return true;
        }
    }

    // ---------- Sifrovani hlasu OCB2-AES128, jak ho pouziva Mumble ----------
    class Ocb2
    {
        readonly ICryptoTransform enc, dec; readonly byte[] ei, di; readonly int[] seen = new int[256]; readonly object eg = new object(), dg = new object(); public int Good, Late, Lost;
        public Ocb2(byte[] key, byte[] encryptIv, byte[] decryptIv)
        {
            if (key.Length != 16 || encryptIv.Length != 16 || decryptIv.Length != 16) throw new InvalidDataException("spatny klic k hlasu"); ei = (byte[])encryptIv.Clone(); di = (byte[])decryptIv.Clone(); for (int i = 0; i < 256; i++) seen[i] = -1;
            var a = new AesCryptoServiceProvider { Mode = CipherMode.ECB, Padding = PaddingMode.None, Key = key }; enc = a.CreateEncryptor(); dec = a.CreateDecryptor();
        }
        static void Up(byte[] iv, int from) { for (int i = from; i < 16; i++) if (++iv[i] != 0) break; }
        static void Down(byte[] iv, int from) { for (int i = from; i < 16; i++) if (iv[i]-- != 0) break; }
        static void Twice(byte[] d) { int c = d[0] >> 7; for (int i = 0; i < 15; i++) d[i] = (byte)(d[i] << 1 | d[i + 1] >> 7); d[15] = (byte)(d[15] << 1 ^ c * 0x87); }
        static void Thrice(byte[] d) { var o = (byte[])d.Clone(); Twice(d); for (int i = 0; i < 16; i++) d[i] ^= o[i]; }
        // vrati kontrolni soucet; ok = false znamena znamy utok na OCB2 (eprint.iacr.org/2019/311)
        public static byte[] Run(ICryptoTransform aes, ICryptoTransform back, byte[] src, int from, int len, byte[] dst, int to, byte[] nonce, bool open, out bool ok)
        {
            ok = true; var delta = new byte[16]; aes.TransformBlock(nonce, 0, 16, delta, 0); var sum = new byte[16]; var t = new byte[16]; var pad = new byte[16];
            while (len > 16)
            {
                Twice(delta);
                if (open) { for (int i = 0; i < 16; i++) t[i] = (byte)(delta[i] ^ src[from + i]); back.TransformBlock(t, 0, 16, pad, 0); for (int i = 0; i < 16; i++) { byte p = (byte)(pad[i] ^ delta[i]); dst[to + i] = p; sum[i] ^= p; } }
                else
                {
                    bool flip = false; if (len <= 32) { int any = 0; for (int i = 0; i < 15; i++) any |= src[from + i]; flip = any == 0; } // nulovy blok pred koncem by utok umoznil, zmeni se v nem jeden bit
                    for (int i = 0; i < 16; i++) { byte p = src[from + i]; if (i == 0 && flip) p ^= 1; t[i] = (byte)(delta[i] ^ p); sum[i] ^= p; } aes.TransformBlock(t, 0, 16, pad, 0); for (int i = 0; i < 16; i++) dst[to + i] = (byte)(pad[i] ^ delta[i]);
                }
                len -= 16; from += 16; to += 16;
            }
            Twice(delta); for (int i = 0; i < 16; i++) t[i] = delta[i]; t[15] ^= (byte)(len * 8); aes.TransformBlock(t, 0, 16, pad, 0);
            for (int i = 0; i < 16; i++) { byte s = i < len ? src[from + i] : (byte)0; byte p = open || i >= len ? (byte)(s ^ pad[i]) : s; if (i < len) dst[to + i] = (byte)(s ^ pad[i]); sum[i] ^= p; t[i] = p; }
            if (open) { bool same = true; for (int i = 0; i < 15; i++) same &= t[i] == delta[i]; if (same) ok = false; }
            Thrice(delta); for (int i = 0; i < 16; i++) t[i] = (byte)(delta[i] ^ sum[i]); var tag = new byte[16]; aes.TransformBlock(t, 0, 16, tag, 0); return tag;
        }
        public byte[] Seal(byte[] p) { lock (eg) { Up(ei, 0); var o = new byte[p.Length + 4]; bool ok; var tag = Run(enc, null, p, 0, p.Length, o, 4, ei, false, out ok); o[0] = ei[0]; o[1] = tag[0]; o[2] = tag[1]; o[3] = tag[2]; return o; } }
        // null = podvrzeny, zopakovany nebo prilis stary paket
        public byte[] Open(byte[] c, int len)
        {
            if (len < 4) return null;
            lock (dg)
            {
                var iv = (byte[])di.Clone(); byte b = c[0]; int diff = (sbyte)(b - iv[0]); if (diff == -128) diff = 128; bool late = false; int lost;
                if (diff > 0) { lost = diff - 1; if (b < iv[0]) Up(iv, 1); iv[0] = b; }
                else if (diff < 0 && diff > -30) { late = true; lost = -1; if (b > iv[0]) Down(iv, 1); iv[0] = b; } else return null;
                if (seen[iv[0]] == iv[1]) return null; var o = new byte[len - 4]; bool ok; var tag = Run(enc, dec, c, 4, len - 4, o, 0, iv, true, out ok); if (!ok || ((tag[0] ^ c[1]) | (tag[1] ^ c[2]) | (tag[2] ^ c[3])) != 0) return null;
                seen[iv[0]] = iv[1]; if (!late) Array.Copy(iv, di, 16); Good++; if (late) Late++; Lost = Math.Max(0, Lost + lost); return o;
            }
        }
        public byte[] SendIv { get { lock (eg) return (byte[])ei.Clone(); } }
        public void Resync(byte[] iv) { if (iv.Length == 16) lock (dg) Array.Copy(iv, di, 16); }
        // jen pro kontrolu proti zverejnenym hodnotam
        public static byte[] Vector(byte[] key, byte[] nonce, byte[] src, bool open, out byte[] tag) { using (var a = new AesCryptoServiceProvider { Mode = CipherMode.ECB, Padding = PaddingMode.None, Key = key }) using (var e = a.CreateEncryptor()) using (var d = a.CreateDecryptor()) { var o = new byte[src.Length]; bool ok; tag = Run(e, d, src, 0, src.Length, o, 0, nonce, open, out ok); if (!ok) tag = null; return o; } }
    }

    // ---------- Pozvanka, cisla a hlasove pakety ----------
    static class Mumble
    {
        public const int Port = 64738, Version = 1 << 16 | 4 << 8 | 255; // hlasi se jako 1.4, server pak posila hlas v podobe, kterou zna 1.4 i 1.5
        public static readonly byte[] Quiet = { 0xF8, 0xFF, 0xFE }; // 20 ms ticha v Opusu
        // mumble://jmeno:heslo@adresa:port/?cert=otisk; jmeno se nepouzije, kazdy ma vlastni
        public static bool Parse(string s, out string host, out int port, out string pass, out string cert)
        {
            host = pass = cert = ""; port = 0; s = s.Trim(); if (!s.StartsWith("mumble://", StringComparison.OrdinalIgnoreCase)) return false; Uri u; if (!Uri.TryCreate(s, UriKind.Absolute, out u) || u.Host == "") return false;
            host = u.Host; port = u.Port > 0 ? u.Port : Port; int c = u.UserInfo.IndexOf(':'); if (c >= 0) pass = Uri.UnescapeDataString(u.UserInfo.Substring(c + 1));
            foreach (var q in u.Query.TrimStart('?').Split('&')) if (q.StartsWith("cert=", StringComparison.OrdinalIgnoreCase)) { cert = q.Substring(5).ToLowerInvariant(); if (cert.Length != 64) return false; foreach (char h in cert) if (!Uri.IsHexDigit(h)) return false; } return true;
        }
        public static void Put(MemoryStream m, ulong v)
        {
            int n; if (v < 0x80) { m.WriteByte((byte)v); return; } if (v < 0x4000) { m.WriteByte((byte)(0x80 | v >> 8)); n = 1; } else if (v < 0x200000) { m.WriteByte((byte)(0xC0 | v >> 16)); n = 2; } else if (v < 0x10000000) { m.WriteByte((byte)(0xE0 | v >> 24)); n = 3; } else if (v <= uint.MaxValue) { m.WriteByte(0xF0); n = 4; } else { m.WriteByte(0xF4); n = 8; }
            for (int i = n - 1; i >= 0; i--) m.WriteByte((byte)(v >> 8 * i));
        }
        public static bool Take(byte[] b, ref int at, out ulong v)
        {
            v = 0; if (at >= b.Length) return false; int x = b[at++], n; if (x < 0x80) { v = (ulong)x; return true; } if (x < 0xC0) { v = (ulong)(x & 0x3F); n = 1; } else if (x < 0xE0) { v = (ulong)(x & 0x1F); n = 2; } else if (x < 0xF0) { v = (ulong)(x & 0x0F); n = 3; } else if ((x & 0xFC) == 0xF0) n = 4; else if ((x & 0xFC) == 0xF4) n = 8; else return false;
            if (at + n > b.Length) return false; for (int i = 0; i < n; i++) v = v << 8 | b[at++]; return true;
        }
        // cislo ramce nese i kanal a poradi relace, aby posluchac vedel, na ktere frekvenci mu hlas prisel (Mumble to sam nerekne)
        public static ulong Mark(uint channel, byte tx, int seq) { return (ulong)(channel & 0xFFFF) << 24 | (ulong)tx << 16 | (ulong)(uint)(seq * 2 & 0xFFFF); }
        public static byte[] Audio(int target, ulong frame, byte[] opus, bool last) { var m = new MemoryStream(); m.WriteByte((byte)(4 << 5 | target)); Put(m, frame); Put(m, (ulong)(uint)opus.Length | (last ? 0x2000ul : 0ul)); m.Write(opus, 0, opus.Length); return m.ToArray(); }
    }

    // ---------- Spojeni ----------
    class MumbleLink : RadioConn
    {
        class Chan { public uint Id, Parent; public string Name = ""; }
        class Man { public uint Id, At; public byte Local; public string Name = ""; public readonly HashSet<uint> Ears = new HashSet<uint>(); public byte Tx; public long Base = -1; public bool Mute; }
        Thread th; volatile bool run, up, udpOk; TcpClient tcp; SslStream tls; Socket udp; Ocb2 crypt; readonly object gate = new object(); readonly Queue<byte[]> outs = new Queue<byte[]>(); readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Dictionary<uint, Chan> chans = new Dictionary<uint, Chan>(); readonly Dictionary<uint, Man> men = new Dictionary<uint, Man>(); readonly long[] room = new long[Radio.Freqs.Length]; readonly long[] can = new long[Radio.Freqs.Length]; readonly HashSet<uint> asked = new HashSet<uint>(); volatile uint listen; uint me; volatile int cap; long udpAt, goodAt, syncAt, root = 0; bool everUp; string host, name, pass; int port;
        public volatile string Pin = "", Seen = ""; public volatile bool NewCert, NoUdp; // otisk serveru: ocekavany a skutecny; NoUdp jen pro test
        public override bool Up { get { return up; } } public override bool Running { get { return run; } } public bool Udp { get { return udpOk; } }
        // dve frekvence naraz se musi vejit do limitu serveru; ten pocita i 32 bajtu rezie na paket
        public override int Bitrate { get { int c = cap; return c <= 0 ? 24000 : Math.Max(8000, Math.Min(24000, c * 45 / 100 - 12800)); } }
        public void Start(string h, int p, string who, string password, string pin, uint mask) { host = h; port = p; name = who; pass = password; Pin = pin; listen = mask; Seen = ""; NewCert = false; Gave = false; everUp = false; run = true; Status = "Připojuju…"; th = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; th.Start(); }
        public override void Stop() { if (!run) return; run = false; Close(); if (!th.Join(3000)) Program.Trace("mumble: spojeni nedobehlo"); up = false; Status = "Nepřipojeno"; Rtt = -1; Users = new List<RadioUser>(); }
        void Close() { var t = tcp; if (t != null) t.Close(); var u = udp; if (u != null) u.Close(); wake.Set(); }
        void Give(string why) { Status = why; Gave = true; }
        void Rest(int ms) { for (int i = 0; i < ms && run; i += 50) Thread.Sleep(50); }
        void Loop()
        {
            while (run)
            {
                if (Gave) { Rest(200); continue; }
                try { Status = everUp ? Status : "Připojuju…"; Session(); if (run && !Gave && up) Status = "Spojení vypadlo, zkouším znovu"; }
                catch (Exception ex)
                {
                    if (run && !Gave) { bool net = ex is IOException || ex is SocketException || ex is ObjectDisposedException || ex is TimeoutException; if (!net) Program.Trace("mumble: " + ex.GetType().Name + " " + ex.Message); if (ex is AuthenticationException && NewCert) Give("Server má jiný certifikát než minule. Nepřipojuju se, zeptej se správce."); else Status = up ? "Spojení vypadlo, zkouším znovu" : ex is AuthenticationException ? "Zabezpečené spojení se nepovedlo navázat" : net ? "Server neodpovídá. Zkontroluj, jestli běží a jestli je pozvánka celá." : "Chyba spojení, zkouším znovu"; }
                }
                up = udpOk = false; Rtt = -1; Users = new List<RadioUser>(); Close(); if (run && !Gave) Rest(2000);
            }
        }
        bool Trust(X509Certificate c, SslPolicyErrors err)
        {
            if (c == null) return false; string h; using (var s = new SHA256Managed()) h = BitConverter.ToString(s.ComputeHash(c.GetRawCertData())).Replace("-", "").ToLowerInvariant(); Seen = h;
            if (Pin == "" || Pin == h) return true; if (err == SslPolicyErrors.None) return true; NewCert = true; return false; // obnoveny certifikat od verejne autority je v poradku
        }
        void Session()
        {
            IPAddress ip = null; if (!IPAddress.TryParse(host, out ip)) try { foreach (var a in Dns.GetHostAddresses(host)) if (a.AddressFamily == AddressFamily.InterNetwork) { ip = a; break; } } catch (SocketException) { }
            if (ip == null) { Status = "Adresa serveru neexistuje"; Rest(3000); return; }
            lock (gate) { chans.Clear(); men.Clear(); asked.Clear(); outs.Clear(); for (int i = 0; i < room.Length; i++) room[i] = can[i] = -1; crypt = null; } cap = 0; me = 0; root = 0;
            using (tcp = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true })
            {
                var ar = tcp.BeginConnect(ip, port, null, null); if (!ar.AsyncWaitHandle.WaitOne(6000)) throw new TimeoutException(); tcp.EndConnect(ar); if (!run) return; tcp.ReceiveTimeout = 9000; tcp.SendTimeout = 5000;
                using (tls = new SslStream(tcp.GetStream(), false, delegate(object o, X509Certificate c, X509Chain ch, SslPolicyErrors e) { return Trust(c, e); }))
                using (udp = RadioServer.Open())
                {
                    tls.AuthenticateAsClient(host, null, (SslProtocols)3072, false); /* TLS 1.2 */ udp.Connect(ip, port); bool live = true;
                    var writer = new Thread(delegate() { Writer(delegate { return live; }); }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; var voice = new Thread(delegate() { Voices(delegate { return live; }); }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; writer.Start();
                    try
                    {
                        Tcp(0, new PbOut().Num(1, Mumble.Version).Str(2, "MEKTOS").Str(3, "Windows").Done()); var au = new PbOut().Str(1, name); if (pass != "") au.Str(2, pass); Tcp(2, au.Num(5, 1).Done()); voice.Start(); var head = new byte[6];
                        while (run && !Gave) { Full(head, 6); int type = head[0] << 8 | head[1]; long n = (long)head[2] << 24 | (long)head[3] << 16 | (long)head[4] << 8 | head[5]; if (n > 8 << 20) throw new InvalidDataException("prilis velka zprava"); var b = new byte[n]; Full(b, (int)n); Got(type, b); }
                    }
                    finally { live = false; wake.Set(); tcp.Close(); udp.Close(); writer.Join(1000); if (voice.IsAlive) voice.Join(1000); }
                }
            }
        }
        void Full(byte[] b, int n) { int at = 0; while (at < n) { int r = tls.Read(b, at, n - at); if (r <= 0) throw new IOException("server ukoncil spojeni"); at += r; } }
        void Tcp(int type, byte[] body) { var o = new byte[6 + body.Length]; o[1] = (byte)type; o[2] = (byte)(body.Length >> 24); o[3] = (byte)(body.Length >> 16); o[4] = (byte)(body.Length >> 8); o[5] = (byte)body.Length; body.CopyTo(o, 6); lock (outs) { if (outs.Count > 500) return; outs.Enqueue(o); } wake.Set(); }
        // zapisuje jen tohle vlakno, aby pomala sit nezdrzela mikrofon
        void Writer(Func<bool> live)
        {
            try { while (live() && run) { byte[] o = null; lock (outs) if (outs.Count > 0) o = outs.Dequeue(); if (o == null) { wake.WaitOne(200); continue; } tls.Write(o, 0, o.Length); } }
            catch (IOException) { tcp.Close(); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { } catch (NotSupportedException) { }
        }
        static long Ms { get { return Radio.Now; } }
        void Voices(Func<bool> live)
        {
            var b = new byte[2048]; long ping = 0, slow = 0; goodAt = syncAt = Ms; udpAt = 0;
            while (live() && run)
            {
                try
                {
                    long now = Ms; Ocb2 c; lock (gate) c = crypt;
                    if (now - ping >= 1000) { ping = now; if (c != null && !NoUdp) { var m = new MemoryStream(); m.WriteByte(1 << 5); Mumble.Put(m, (ulong)now); udp.Send(c.Seal(m.ToArray())); } udpOk = udpAt != 0 && now - udpAt < 5000; if (up && !udpOk) Tcp(1, new byte[] { 1 << 5, 0 }); } // tim se server dozvi, ze ma hlas posilat pres TCP, i kdyz hrac jen posloucha
                    if (now - slow >= 2000) { slow = now; var p = new PbOut().Num(1, (ulong)now); if (c != null) p.Num(2, (ulong)c.Good).Num(3, (ulong)c.Late).Num(4, (ulong)c.Lost); Tcp(3, p.Done()); }
                    if (c != null && udpAt != 0 && now - goodAt > 5000 && now - syncAt > 5000) { syncAt = now; Tcp(15, new byte[0]); } // citace se rozesly, server posle novy
                    int n = 0; try { n = udp.Receive(b); } catch (SocketException) { } if (n < 5 || c == null || NoUdp) continue; var d = c.Open(b, n); if (d == null || d.Length == 0) continue; goodAt = Ms;
                    if (d[0] >> 5 == 1) { int at = 1; ulong t; if (Mumble.Take(d, ref at, out t)) { if (udpAt == 0) Rtt = -1; udpAt = Ms; Lap(t); } } else Heard(d);
                }
                catch (ObjectDisposedException) { return; } catch (SocketException) { } catch (CryptographicException) { }
            }
        }
        void Lap(ulong t) { long r = Ms - (long)t; if (r >= 0 && r < 10000) Rtt = Rtt < 0 ? (int)r : (Rtt * 3 + (int)r + 2) / 4; }
        void Got(int type, byte[] b)
        {
            if (type == 1) { Heard(b); return; } var p = new PbIn(b);
            if (type == 0) { ulong v1 = 0, v2 = 0; while (p.Next()) { if (p.Field == 1) v1 = p.Num; else if (p.Field == 5) v2 = p.Num; } int major = v2 != 0 ? (int)(v2 >> 48) : (int)(v1 >> 16), minor = v2 != 0 ? (int)(v2 >> 32 & 0xFFFF) : (int)(v1 >> 8 & 0xFF); if ((v1 | v2) != 0 && (major < 1 || major == 1 && minor < 4)) Give("Server má Mumble " + major + "." + minor + ", rádio potřebuje aspoň 1.4."); }
            else if (type == 3) { if (!udpOk) while (p.Next()) if (p.Field == 1) Lap(p.Num); }
            else if (type == 4) { int why = 0; string text = ""; while (p.Next()) { if (p.Field == 1) why = (int)p.Num; else if (p.Field == 2) text = p.Text; } Refused(why, text); }
            else if (type == 5) { while (p.Next()) { if (p.Field == 1) me = (uint)p.Num; else if (p.Field == 2) cap = (int)p.Num; else if (p.Field == 4) lock (gate) root = (long)p.Num; } up = everUp = true; Match(); People(); Note(); }
            else if (type == 6) { uint id = 0; while (p.Next()) if (p.Field == 1) id = (uint)p.Num; lock (gate) chans.Remove(id); Match(); Note(); }
            else if (type == 7)
            {
                uint id = 0; long parent = -1; string nm = null; while (p.Next()) { if (p.Field == 1) id = (uint)p.Num; else if (p.Field == 2) parent = (long)p.Num; else if (p.Field == 3) nm = p.Text; }
                lock (gate) { Chan c; if (!chans.TryGetValue(id, out c)) chans[id] = c = new Chan { Id = id }; if (parent >= 0) c.Parent = (uint)parent; if (nm != null) c.Name = nm; } if (up) { Match(); Note(); }
            }
            else if (type == 8) { uint id = 0; string text = ""; bool ban = false, by = false; while (p.Next()) { if (p.Field == 1) id = (uint)p.Num; else if (p.Field == 3) text = p.Text; else if (p.Field == 4) ban = p.Num != 0; else if (p.Field == 2) by = true; } if (id == me && up) { Give(!by && text.Contains("another device") ? "Odpojeno: se stejným jménem se přihlásil někdo ze stejné sítě. Zvol jiné jméno." : (ban ? "Správce ti zakázal přístup" : "Server tě odpojil") + (text == "" ? "." : ": " + Tidy(text, 80))); return; } lock (gate) men.Remove(id); People(); }
            else if (type == 9) { Person(p); }
            else if (type == 15) { byte[] k = null, cn = null, sn = null; while (p.Next()) { if (p.Field == 1) k = p.Raw; else if (p.Field == 2) cn = p.Raw; else if (p.Field == 3) sn = p.Raw; } lock (gate) { if (k != null && cn != null && sn != null) { crypt = new Ocb2(k, cn, sn); } else if (crypt != null) { if (sn != null) crypt.Resync(sn); else Tcp(15, new PbOut().Raw(2, crypt.SendIv).Done()); } } }
            else if (type == 20) { long ch = -1; ulong perm = 0; bool flush = false; while (p.Next()) { if (p.Field == 1) ch = (long)p.Num; else if (p.Field == 2) perm = p.Num; else if (p.Field == 3) flush = p.Num != 0; } lock (gate) { if (flush) { asked.Clear(); for (int i = 0; i < can.Length; i++) can[i] = -1; } if (ch == 0) root = (long)perm; for (int i = 0; i < room.Length; i++) if (ch >= 0 && room[i] == ch) can[i] = (long)perm; } if (flush && up) Match(); Note(); }
            else if (type == 24) { while (p.Next()) if (p.Field == 1) cap = (int)p.Num; }
        }
        void Refused(int why, string text)
        {
            if (why == 5 && everUp) { Status = "Server ještě drží staré spojení, zkouším znovu"; throw new IOException(); }
            Give(why == 1 ? "Server nepodporuje tuhle verzi rádia." : why == 2 ? "Server nepovolil tohle jméno. Zkus ho bez háčků a zvláštních znaků." : why == 3 ? "Tohle jméno má na serveru vlastní heslo. Zvol jiné." : why == 4 ? "Heslo v pozvánce nesedí. Řekni si o novou." : why == 5 ? "Tohle jméno už na serveru někdo má. Zvol jiné." : why == 6 ? "Server je plný." : why == 7 ? "Server pustí jen hráče s vlastním certifikátem, to rádio zatím neumí." : "Server tě nepustil" + (text == "" ? "." : ": " + Tidy(text, 80)));
        }
        static string Tidy(string s, int max) { var o = new StringBuilder(); foreach (char c in s) if (!char.IsControl(c) && o.Length < max) o.Append(c); return o.ToString().Trim(); }
        void Person(PbIn p)
        {
            uint id = 0; bool self = false; string nm = null; long at = -1; int mute = -1, sup = -1; var add = new List<uint>(); var del = new List<uint>();
            while (p.Next()) { if (p.Field == 1) id = (uint)p.Num; else if (p.Field == 3) nm = p.Text; else if (p.Field == 5) at = (long)p.Num; else if (p.Field == 6) mute = (int)p.Num; else if (p.Field == 8) sup = (int)p.Num; else if (p.Field == 21) add.Add((uint)p.Num); else if (p.Field == 22) del.Add((uint)p.Num); }
            lock (gate)
            {
                Man m; if (!men.TryGetValue(id, out m)) { int l = 1; while (l < 256 && Taken((byte)l)) l++; if (l > 255) return; men[id] = m = new Man { Id = id, Local = (byte)l }; } // mixer cisluje mluvci jednim bajtem
                if (nm != null) m.Name = Tidy(nm, 24); if (at >= 0) m.At = (uint)at; if (mute >= 0 || sup >= 0) m.Mute = mute > 0 || sup > 0; foreach (uint a in add) m.Ears.Add(a); foreach (uint d in del) m.Ears.Remove(d); self = id == me;
            }
            if (up) { People(); if (self) Note(); }
        }
        bool Taken(byte l) { foreach (var m in men.Values) if (m.Local == l) return true; return false; }
        void People() { var o = new List<RadioUser>(); lock (gate) foreach (var m in men.Values) { uint mask = 0; for (int i = 0; i < room.Length; i++) if (room[i] >= 0 && (m.Ears.Contains((uint)room[i]) || m.At == room[i])) mask |= 1u << i; o.Add(new RadioUser { Id = m.Local, Name = m.Name, Listen = mask }); } Users = o; }
        // najde kanaly podle nazvu frekvenci, prihlasi poslech a cile pro mluveni; pri shode jmen plati nejnizsi cislo
        void Match()
        {
            if (!up) return; var add = new List<uint>(); var drop = new List<uint>(); var tell = new List<byte[]>(); var ask = new List<byte[]>();
            lock (gate)
            {
                for (int i = 0; i < room.Length; i++)
                {
                    long found = -1; foreach (var c in chans.Values) if (string.Equals(c.Name.Trim(), Radio.Freqs[i], StringComparison.CurrentCultureIgnoreCase) && (found < 0 || c.Id < found)) found = c.Id;
                    if (found != room[i]) { room[i] = found; can[i] = -1; tell.Add(found < 0 ? new PbOut().Num(1, (ulong)(i + 1)).Done() : new PbOut().Num(1, (ulong)(i + 1)).Raw(2, new PbOut().Num(2, (ulong)found).Done()).Done()); }
                    if (found >= 0 && asked.Add((uint)found)) ask.Add(new PbOut().Num(1, (ulong)found).Done());
                }
                Man self; if (men.TryGetValue(me, out self)) for (int i = 0; i < room.Length; i++) if (room[i] >= 0) { uint r = (uint)room[i]; bool want = (listen >> i & 1) == 1; if (want && !self.Ears.Contains(r)) add.Add(r); else if (!want && self.Ears.Contains(r)) drop.Add(r); }
            }
            foreach (var t in tell) Tcp(19, t); foreach (var a in ask) Tcp(20, a);
            if (add.Count + drop.Count > 0) { var s = new PbOut().Num(1, me); foreach (uint a in add) s.Num(21, a); foreach (uint d in drop) s.Num(22, d); Tcp(9, s.Done()); }
        }
        // co hraci chybi, aby mohl na frekvenci mluvit a slyset
        void Note()
        {
            if (!up) return; var gone = new List<string>(); var deaf = new List<string>(); var mum = new List<string>(); bool mute = false;
            lock (gate) { Man self; if (men.TryGetValue(me, out self)) mute = self.Mute; for (int i = 0; i < room.Length; i++) { if (room[i] < 0) gone.Add(Radio.Freqs[i]); else if (can[i] >= 0) { if ((can[i] & 0x801) == 0) deaf.Add(Radio.Freqs[i]); if ((can[i] & 0x101) == 0) mum.Add(Radio.Freqs[i]); } } }
            string s = "Připojeno"; if (mute) s += ". Správce tě ztlumil"; if (gone.Count > 0) s += ". Na serveru chybí kanál " + string.Join(", ", gone.ToArray()); if (deaf.Count > 0) s += ". Nesmíš poslouchat " + string.Join(", ", deaf.ToArray()); if (mum.Count > 0) s += ". Nesmíš mluvit na " + string.Join(", ", mum.ToArray()); if (!Gave) Status = s;
        }
        public override void Listen(uint mask) { listen = mask; Match(); }
        // d je v podobe, kterou dela RadioEngine: 2 frekvence, 3 relace, 4 priznaky, 5-6 poradi, dal Opus
        public override void Send(byte[] d)
        {
            if (!up || d.Length < 7 || d[0] != Radio.Voice) return; int f = d[2]; long ch; Ocb2 c; lock (gate) { ch = f < room.Length ? room[f] : -1; c = crypt; } bool echo = (d[4] & 2) != 0, end = (d[4] & 1) != 0; if (ch < 0 || c == null) return;
            byte[] o = Mumble.Quiet; if (d.Length > 7) { o = new byte[d.Length - 7]; Array.Copy(d, 7, o, 0, o.Length); } var a = Mumble.Audio(echo ? 31 : f + 1, Mumble.Mark((uint)ch, d[3], d[5] | d[6] << 8), o, end);
            if (udpOk) try { udp.Send(c.Seal(a)); return; } catch (SocketException) { } catch (ObjectDisposedException) { return; } catch (NullReferenceException) { return; } Tcp(1, a);
        }
        void Heard(byte[] d)
        {
            if (d.Length < 4 || d[0] >> 5 != 4) return; int at = 1; ulong who, frame, size; if (!Mumble.Take(d, ref at, out who) || !Mumble.Take(d, ref at, out frame) || !Mumble.Take(d, ref at, out size)) return; int n = (int)(size & 0x1FFF); bool last = (size & 0x2000) != 0; if (n > d.Length - at || n > 1000) return;
            int f = -1, seq; byte tx, local;
            lock (gate)
            {
                Man m; if (!men.TryGetValue((uint)who, out m)) return; local = m.Local; uint ch = (uint)(frame >> 24);
                if (ch != 0) { for (int i = 0; i < room.Length; i++) if (room[i] >= 0 && (room[i] & 0xFFFF) == ch) f = i; tx = (byte)(frame >> 16); seq = (int)(frame & 0xFFFF) / 2; }
                else { for (int i = 0; i < room.Length; i++) if (room[i] >= 0 && room[i] == m.At) f = i; long fr = (long)frame; if (m.Base < 0 || fr < m.Base || fr - m.Base > 60000) { m.Base = fr; m.Tx++; } tx = m.Tx; seq = (int)(fr - m.Base) / 2; if (last) m.Base = -1; } // obycejny program Mumble: mluvi v kanalu, kde stoji
            }
            if (f < 0) return; bool echo = who == me; Pass(local, f, tx, echo ? 2 : 0, seq, d, at, n); if (last) Pass(local, f, tx, (echo ? 2 : 0) | 1, seq + 1, d, at, 0);
        }
        void Pass(byte who, int f, byte tx, int flags, int seq, byte[] d, int at, int n) { var o = new byte[7 + n]; o[0] = Radio.Voice; o[1] = who; o[2] = (byte)f; o[3] = tx; o[4] = (byte)flags; o[5] = (byte)seq; o[6] = (byte)(seq >> 8); Array.Copy(d, at, o, 7, n); Raise(o); }
        // zalozi chybejici kanaly, kdyz na to ma hrac pravo (jen spravce)
        public bool CanMake { get { if (!up) return false; lock (gate) { bool gone = false; foreach (long r in room) gone |= r < 0; return gone && (root & 0x41) != 0; } } }
        public void Make() { lock (gate) for (int i = 0; i < room.Length; i++) if (room[i] < 0) Tcp(7, new PbOut().Num(2, 0).Str(3, Radio.Freqs[i]).Done()); }
    }

    // ---------- Vlastni kontrola sifry a zprav. Zkouska se skutecnym serverem je zvlast v nastroje\MumbleTest.cs ----------
    static partial class RadioTest
    {
        static string Hex(byte[] b) { return b == null ? "nic" : BitConverter.ToString(b).Replace("-", ""); }
        static void MumbleUnits()
        {
            // hodnoty z draft-krovetz-ocb-00
            var key = new byte[16]; for (int i = 0; i < 16; i++) key[i] = (byte)i; var src = new byte[40]; for (int i = 0; i < 40; i++) src[i] = (byte)i; byte[] tag; Ocb2.Vector(key, key, new byte[0], false, out tag); Eq("mumble sifra: prazdna zprava", "BF3108130773AD5EC70EC69E7875A7B0", Hex(tag));
            var c = Ocb2.Vector(key, key, src, false, out tag); Eq("mumble sifra: 40 bajtu", "F75D6BC8B4DC8D66B836A2B08B32A6369F1CD3C5228D79FD6C267F5F6AA7B231C7DFB9D59951AE9C 9DB0CDF880F73E3E10D4EB3217766688", Hex(c) + " " + Hex(tag));
            bool all = true; var rnd = new Random(3); for (int n = 0; n < 128; n++) { var s = new byte[n]; rnd.NextBytes(s); byte[] t1, t2; var e = Ocb2.Vector(key, src2(16), s, false, out t1); var d = Ocb2.Vector(key, src2(16), e, true, out t2); all &= Hex(s) == Hex(d) && Hex(t1) == Hex(t2); } Eq("mumble sifra: tam a zpet, 0 az 127 bajtu", "True", all.ToString());
            // utok na OCB2: odesilatel nebezpecny blok zmeni, prijemce padelek odmitne
            { var s = new byte[32]; s[15] = 128; for (int i = 16; i < 32; i++) s[i] = 42; byte[] t1, t2; var e = Ocb2.Vector(key, key, s, false, out t1); var d = Ocb2.Vector(key, key, e, true, out t2); Eq("mumble sifra: nebezpecny blok se zmeni", "1 True", d[0] + " " + (Hex(t1) == Hex(t2))); }
            var iv = new byte[16]; for (int i = 0; i < 16; i++) iv[i] = 0x55; var a = new Ocb2(key, iv, iv); var b = new Ocb2(key, iv, iv); var msg = Encoding.ASCII.GetBytes("abcdefghi"); var l = new List<byte[]>(); for (int i = 0; i < 128; i++) l.Add(a.Seal(msg));
            int good = 0, old = 0, again = 0; for (int i = 0; i < 30; i++) if (b.Open(l[127 - i], 13) != null) good++; for (int i = 30; i < 128; i++) if (b.Open(l[127 - i], 13) != null) old++; for (int i = 0; i < 30; i++) if (b.Open(l[127 - i], 13) != null) again++; Eq("mumble sifra: prehozene, stare a zopakovane pakety", "30 0 0", good + " " + old + " " + again);
            good = again = 0; l.Clear(); for (int i = 0; i < 512; i++) l.Add(a.Seal(msg)); foreach (var p in l) if (b.Open(p, 13) != null) good++; foreach (var p in l) if (b.Open(p, 13) != null) again++; Eq("mumble sifra: 512 paketu po sobe", "512 0", good + " " + again);
            var x = a.Seal(msg); int fake = 0; for (int i = 0; i < x.Length * 8; i++) { x[i / 8] ^= (byte)(1 << i % 8); if (b.Open(x, x.Length) != null) fake++; x[i / 8] ^= (byte)(1 << i % 8); } Eq("mumble sifra: zmeneny paket neprojde", "0 True", fake + " " + (b.Open(x, x.Length) != null));
            bool num = true; foreach (ulong v in new ulong[] { 0, 127, 128, 16383, 16384, 2097151, 2097152, 268435455, 268435456, 4294967295, 4294967296, ulong.MaxValue }) { var m = new MemoryStream(); Mumble.Put(m, v); int at = 0; ulong r; num &= Mumble.Take(m.ToArray(), ref at, out r) && r == v && at == m.Length; int cut = 0; if (m.Length > 1) { var y = m.ToArray(); Array.Resize(ref y, y.Length - 1); num &= !Mumble.Take(y, ref cut, out r); } } Eq("mumble: cisla", "True", num.ToString());
            var pb = new PbIn(new PbOut().Num(1, 300).Str(3, "Žlutý").Num(21, 5).Num(21, 6).Done()); string got = ""; while (pb.Next()) got += pb.Field + ":" + (pb.Raw.Length > 0 ? pb.Text : pb.Num.ToString()) + " "; string er = ""; try { var bad2 = new PbIn(new byte[] { 0x1A, 0xFF, 0x7F, 1 }); bad2.Next(); } catch (InvalidDataException) { er = "odmitnuto"; } Eq("mumble: zpravy", "1:300 3:Žlutý 21:5 21:6 odmitnuto", got + er);
            string h, pw, cert; int port; string f64 = new string('a', 64); bool o1 = Mumble.Parse(" mumble://Nekdo:he%40slo@voice.example.com:12345/?version=1.4.0&cert=" + f64 + "\n", out h, out port, out pw, out cert); Eq("mumble: pozvanka", "True voice.example.com 12345 he@slo True", o1 + " " + h + " " + port + " " + pw + " " + (cert == f64)); bool o2 = Mumble.Parse("mumble://voice.example.com", out h, out port, out pw, out cert); Eq("mumble: pozvanka bez hesla a portu", "True 64738 []", o2 + " " + port + " [" + pw + "]"); bool o3 = Mumble.Parse("mumble://:zkouska@127.0.0.1", out h, out port, out pw, out cert); Eq("mumble: pozvanka jen s heslem", "True 127.0.0.1 64738 zkouska", o3 + " " + h + " " + port + " " + pw); Eq("mumble: spatna pozvanka", "False False False", Mumble.Parse("mektos-radio://a:1/ABC", out h, out port, out pw, out cert) + " " + Mumble.Parse("mumble://", out h, out port, out pw, out cert) + " " + Mumble.Parse("mumble://a/?cert=12", out h, out port, out pw, out cert));
        }
        static byte[] src2(int n) { var o = new byte[n]; for (int i = 0; i < n; i++) o[i] = (byte)(255 - i * 17); return o; }
    }
}
