// Talks to a running server.
//   Rcon:  the control channel (player list, kick, ban). BattlEye's published protocol: battleye.com/downloads/BERConProtocol.txt
//   Query: Steam's server query (A2S_INFO), used to see friends' servers.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace RefHost
{
    public class Player
    {
        public string Number { get; set; }   // changes every time someone joins
        public string Identity { get; set; } // Bohemia's lasting ID for a person, or empty
        public string Name { get; set; }

        const string Uuid = @"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}";
        public static bool IsIdentity(string s) { return Regex.IsMatch(s ?? "", "^" + Uuid + "$"); }

        // The server sends: number ; ID ; name. Read a bit loosely, so a small change in a game update doesn't break it.
        public static List<Player> Read(string answer)
        {
            var list = new List<Player>();
            foreach (string line in (answer ?? "").Split('\n'))
            {
                var m = Regex.Match(line, @"^\W*(\d{1,6})\s*[;:|,\t]\s*(.+?)\s*$");
                if (!m.Success) continue;
                string rest = m.Groups[2].Value;
                var id = Regex.Match(rest, Uuid);
                if (id.Success) rest = rest.Remove(id.Index, id.Length);
                rest = rest.Trim(' ', ';', '|', ',', '\t', ':', '"');
                if (rest == "" && !id.Success) continue;
                list.Add(new Player { Number = m.Groups[1].Value, Identity = id.Value, Name = rest == "" ? "Player " + m.Groups[1].Value : rest });
            }
            return list;
        }
    }

    public class Rcon : IDisposable
    {
        readonly UdpClient udp = new UdpClient();
        readonly object one = new object();
        readonly Queue<string> messages = new Queue<string>();
        byte next;
        int lastMessage = -1;

        static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
        {
            uint c = (uint)n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            return c;
        }).ToArray();

        public static uint Crc(byte[] b, int from)
        {
            uint c = 0xFFFFFFFF;
            for (int i = from; i < b.Length; i++) c = Table[(c ^ b[i]) & 0xFF] ^ (c >> 8);
            return c ^ 0xFFFFFFFF;
        }

        public static byte[] Pack(params byte[][] parts)
        {
            var body = new byte[] { 0xFF }.Concat(parts.SelectMany(p => p)).ToArray();
            return new byte[] { 0x42, 0x45 }.Concat(BitConverter.GetBytes(Crc(body, 0))).Concat(body).ToArray();
        }

        // What's inside a packet, starting with its type, or null when it is damaged.
        public static byte[] Unpack(byte[] p)
        {
            if (p.Length < 8 || p[0] != 0x42 || p[1] != 0x45 || p[6] != 0xFF || BitConverter.ToUInt32(p, 2) != Crc(p, 6)) return null;
            return p.Skip(7).ToArray();
        }

        public Rcon(int port) { udp.Connect(IPAddress.Loopback, port); }

        // True: in. False: wrong password. null: nobody answers (yet).
        public bool? Login(string password, int ms)
        {
            lock (one)
            {
                Send(new byte[] { 0 }, Encoding.UTF8.GetBytes(password));
                var end = DateTime.UtcNow.AddMilliseconds(ms);
                for (byte[] r; (r = Receive(end)) != null; ) if (r[0] == 0 && r.Length > 1) return r[1] == 1;
                return null;
            }
        }

        // Sends a command and returns the answer, or null when the server doesn't react at all.
        // Bohemia's server (1.9) confirms with an empty reply first. The answer follows as one or more server messages:
        // "Processing Command: #players", then the text itself.
        public string Command(string text)
        {
            lock (one)
            {
                byte n = next++;
                while (udp.Available > 0) Receive(DateTime.UtcNow.AddMilliseconds(50)); // leftovers from before
                messages.Clear();
                bool heard = false;
                for (int attempt = 0; attempt < 3 && !heard; attempt++) // only repeated while it isn't confirmed, so nothing runs twice
                {
                    Send(new byte[] { 1, n }, Encoding.UTF8.GetBytes(text));
                    var wait = DateTime.UtcNow.AddMilliseconds(1200);
                    for (byte[] r; !heard && (r = Receive(wait)) != null; )
                    {
                        if (r[0] != 1 || r.Length < 2 || r[1] != n) continue; // a late reply to something older
                        heard = true;
                        if (r.Length > 2) return Encoding.UTF8.GetString(r, 2, r.Length - 2);
                    }
                }
                if (!heard) return null;
                var answer = new List<string>();
                bool started = false;
                var end = DateTime.UtcNow.AddMilliseconds(3000);
                while (true)
                {
                    while (messages.Count > 0)
                    {
                        string m = messages.Dequeue();
                        if (m.StartsWith("Processing Command: ")) { started = m.EndsWith(text); continue; }
                        if (!started) continue;
                        answer.Add(m);
                        end = DateTime.UtcNow.AddMilliseconds(150); // a long answer can have more parts
                    }
                    if (Receive(end, true) == null && messages.Count == 0) return string.Join("\n", answer);
                }
            }
        }
        void Send(params byte[][] parts)
        {
            var p = Pack(parts);
            try { udp.Send(p, p.Length); } catch (SocketException) { } // nothing listening yet
        }

        // The next packet that isn't a server message. Those are confirmed and kept aside. orMessage: come back for one of them too.
        byte[] Receive(DateTime end, bool orMessage = false)
        {
            while (true)
            {
                int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0) return null;
                udp.Client.ReceiveTimeout = left;
                byte[] r;
                try { IPEndPoint from = null; r = Unpack(udp.Receive(ref from)); }
                catch (SocketException ex)
                {
                    if (ex.SocketErrorCode == SocketError.TimedOut) return null;
                    System.Threading.Thread.Sleep(50); // "port closed" comes back at once
                    continue;
                }
                if (r == null || r.Length == 0) continue;
                if (r[0] == 2 && r.Length > 1)
                {
                    Send(new byte[] { 2, r[1] });
                    if (r[1] == lastMessage) continue; // sent again because our confirmation got lost
                    lastMessage = r[1];
                    messages.Enqueue(Encoding.UTF8.GetString(r, 2, r.Length - 2));
                    if (orMessage) return r;
                    continue;
                }
                return r;
            }
        }

        public void Dispose() { udp.Close(); }
    }

    // What a server says about itself.
    public class ServerInfo
    {
        public string Host, Name, Map, Version;
        public int Players, Max;
        public bool Locked;

        // null when nothing answers there.
        public static ServerInfo Ask(string host, int queryPort, int timeout)
        {
            var r = Raw(host, queryPort, timeout);
            var s = r == null ? null : Read(r);
            if (s != null) s.Host = host;
            return s;
        }

        public static byte[] Raw(string host, int queryPort, int timeout)
        {
            try
            {
                using (var udp = new UdpClient())
                {
                    udp.Client.ReceiveTimeout = timeout;
                    udp.Connect(host, queryPort);
                    var ask = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x54 }.Concat(Encoding.ASCII.GetBytes("Source Engine Query\0")).ToArray();
                    udp.Send(ask, ask.Length);
                    IPEndPoint from = null;
                    var r = udp.Receive(ref from);
                    if (r.Length >= 9 && r[4] == 0x41) // "say that again with this number", so nobody can fake the sender
                    {
                        ask = ask.Concat(r.Skip(5).Take(4)).ToArray();
                        udp.Send(ask, ask.Length);
                        r = udp.Receive(ref from);
                    }
                    return r;
                }
            }
            catch (SocketException) { return null; }
        }

        public static ServerInfo Read(byte[] r)
        {
            try
            {
                if (r.Length < 6 || r[4] != 0x49) return null;
                using (var b = new BinaryReader(new MemoryStream(r, 6, r.Length - 6)))
                {
                    var s = new ServerInfo { Name = Text(b), Map = Text(b) };
                    Text(b); Text(b); b.ReadUInt16();
                    s.Players = b.ReadByte(); s.Max = b.ReadByte();
                    b.ReadBytes(3);
                    s.Locked = b.ReadByte() == 1;
                    b.ReadByte();
                    s.Version = Text(b);
                    return s;
                }
            }
            catch (EndOfStreamException) { return null; }
        }

        static string Text(BinaryReader b)
        {
            var l = new List<byte>();
            for (byte x; (x = b.ReadByte()) != 0; ) l.Add(x);
            return Encoding.UTF8.GetString(l.ToArray());
        }
    }
}
