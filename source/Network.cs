// Network helpers: Windows job object, web requests, addresses, and asking the router to open a port (UPnP). From AC Server Host.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace RefHost
{
    static class Native
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, IntPtr info, uint len);
        [DllImport("kernel32.dll")] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);

        public static IntPtr KillOnCloseJob()
        {
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            // JOBOBJECT_EXTENDED_LIMIT_INFORMATION: 144 bytes on x64, LimitFlags at offset 16.
            IntPtr mem = Marshal.AllocHGlobal(144);
            for (int i = 0; i < 144; i++) Marshal.WriteByte(mem, i, 0);
            Marshal.WriteInt32(mem, 16, 0x2000); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            SetInformationJobObject(job, 9, mem, 144);
            Marshal.FreeHGlobal(mem);
            return job;
        }
    }

    static class Http
    {
        public static string Get(string url, int timeout) { return Send(url, timeout, null, null); }

        public static string Send(string url, int timeout, string soapAction, string body)
        {
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.Timeout = timeout; r.ReadWriteTimeout = timeout; r.Proxy = null;
            if (body != null)
            {
                byte[] data = Encoding.UTF8.GetBytes(body);
                r.Method = "POST";
                r.ContentType = "text/xml; charset=\"utf-8\"";
                r.Headers["SOAPAction"] = soapAction;
                using (var s = r.GetRequestStream()) s.Write(data, 0, data.Length);
            }
            using (var res = r.GetResponse())
            using (var sr = new StreamReader(res.GetResponseStream())) return sr.ReadToEnd();
        }
    }

    public static class Net
    {
        public static bool PortsFree(int gamePort, int httpPort)
        {
            var p = IPGlobalProperties.GetIPGlobalProperties();
            return !p.GetActiveTcpListeners().Any(e => e.Port == gamePort || e.Port == httpPort)
                && !p.GetActiveUdpListeners().Any(e => e.Port == gamePort);
        }

        static bool InRange(IPAddress ip, byte a, int bLow, int bHigh)
        {
            byte[] x = ip.GetAddressBytes();
            return x.Length == 4 && x[0] == a && x[1] >= bLow && x[1] <= bHigh;
        }

        // Addresses that cannot be reached from the internet (home networks, or a provider sharing one address: CGNAT).
        public static bool IsPrivate(IPAddress ip)
        {
            return InRange(ip, 10, 0, 255) || InRange(ip, 172, 16, 31) || InRange(ip, 192, 168, 168) || InRange(ip, 100, 64, 127) || InRange(ip, 0, 0, 255);
        }

        // CGNAT: the provider puts many homes behind one address, so port forwarding cannot work.
        public static bool IsProviderShared(IPAddress ip) { return InRange(ip, 100, 64, 127); }

        static IEnumerable<NetworkInterface> Up()
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up);
        }

        public static IPAddress Lan()
        {
            return Up().Where(n => n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !InRange(a, 100, 64, 127));
        }

        public static IPAddress PretendTailscale; // only set by the self-test

        // This PC's Tailscale address, or null when Tailscale is missing or turned off.
        public static IPAddress Tailscale()
        {
            if (PretendTailscale != null) return PretendTailscale;
            return Up().Where(n => (n.Name + n.Description).IndexOf("tailscale", StringComparison.OrdinalIgnoreCase) >= 0)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
                .FirstOrDefault(a => InRange(a, 100, 64, 127));
        }

        // Asks a public service which address this connection has. Nothing else is sent.
        public static IPAddress PublicIp()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            IPAddress ip;
            try { return IPAddress.TryParse(Http.Get("https://api.ipify.org", 5000).Trim(), out ip) ? ip : null; }
            catch (WebException) { return null; }
        }
    }

    // Minimal UPnP client: asks the router to forward ports, and to remove them again.
    public class Router
    {
        string control, service;
        IPAddress lan;

        public static Router Find(IPAddress lan)
        {
            if (lan == null) return null;
            using (var udp = new UdpClient(new IPEndPoint(lan, 0)))
            {
                udp.Client.ReceiveTimeout = 700;
                var to = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
                foreach (string st in new[] { "urn:schemas-upnp-org:device:InternetGatewayDevice:1", "urn:schemas-upnp-org:device:InternetGatewayDevice:2" })
                {
                    byte[] q = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: " + st + "\r\n\r\n");
                    udp.Send(q, q.Length, to);
                }
                DateTime end = DateTime.UtcNow.AddSeconds(4);
                var seen = new HashSet<string>();
                while (DateTime.UtcNow < end)
                {
                    try
                    {
                        IPEndPoint from = null;
                        string reply = Encoding.ASCII.GetString(udp.Receive(ref from));
                        var m = Regex.Match(reply, @"^LOCATION:\s*(\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
                        Uri loc;
                        if (!m.Success || !Uri.TryCreate(m.Groups[1].Value, UriKind.Absolute, out loc)) continue;
                        if (loc.Host != from.Address.ToString() || !seen.Add(loc.AbsoluteUri)) continue; // only trust a device describing itself
                        var r = Describe(loc, lan);
                        if (r != null) return r;
                    }
                    catch (SocketException) { }
                    catch (WebException) { }
                }
            }
            return null;
        }

        static Router Describe(Uri loc, IPAddress lan)
        {
            string xml = Http.Get(loc.AbsoluteUri, 3000);
            foreach (Match m in Regex.Matches(xml, @"<service>(.*?)</service>", RegexOptions.Singleline))
            {
                var type = Regex.Match(m.Groups[1].Value, @"<serviceType>\s*(urn:schemas-upnp-org:service:WAN(?:IP|PPP)Connection:\d)\s*</serviceType>");
                var ctl = Regex.Match(m.Groups[1].Value, @"<controlURL>\s*(.*?)\s*</controlURL>");
                if (!type.Success || !ctl.Success) continue;
                var url = new Uri(loc, WebUtility.HtmlDecode(ctl.Groups[1].Value));
                if (url.Host != loc.Host) continue;
                return new Router { control = url.AbsoluteUri, service = type.Groups[1].Value, lan = lan };
            }
            return null;
        }

        string Call(string action, string args)
        {
            string body = "<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body><u:"
                + action + " xmlns:u=\"" + service + "\">" + args + "</u:" + action + "></s:Body></s:Envelope>";
            return Http.Send(control, 4000, "\"" + service + "#" + action + "\"", body);
        }

        public IPAddress ExternalIp()
        {
            IPAddress ip;
            try
            {
                var m = Regex.Match(Call("GetExternalIPAddress", ""), @"<NewExternalIPAddress>\s*([\d.]+)");
                return m.Success && IPAddress.TryParse(m.Groups[1].Value, out ip) ? ip : null;
            }
            catch (WebException) { return null; }
        }

        public bool Open(int port, string proto)
        {
            try
            {
                Call("AddPortMapping", "<NewRemoteHost></NewRemoteHost><NewExternalPort>" + port + "</NewExternalPort><NewProtocol>" + proto
                    + "</NewProtocol><NewInternalPort>" + port + "</NewInternalPort><NewInternalClient>" + lan
                    + "</NewInternalClient><NewEnabled>1</NewEnabled><NewPortMappingDescription>Reforger Server Host</NewPortMappingDescription><NewLeaseDuration>0</NewLeaseDuration>");
                return true;
            }
            catch (WebException) { return false; }
        }

        public void Close(int port, string proto)
        {
            try { Call("DeletePortMapping", "<NewRemoteHost></NewRemoteHost><NewExternalPort>" + port + "</NewExternalPort><NewProtocol>" + proto + "</NewProtocol>"); }
            catch (WebException) { } // router already dropped it
        }
    }
}
