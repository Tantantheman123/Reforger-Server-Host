// Self-test: runs the real window off screen, checks the results and saves pictures.
// Never changes the router, the firewall or real settings, and only listens on this PC.
//   SelfTest.exe <folder> parts              the pieces on their own
//   SelfTest.exe <folder> window             the whole window, with a pretend server that has pretend players
//   SelfTest.exe <folder> workshop           reads Bohemia's real Workshop website
//   SelfTest.exe <app folder> get           downloads or updates the real server there
//   SelfTest.exe <folder> real <ArmaReforgerServer.exe>     starts and stops Bohemia's real server
//   SelfTest.exe <folder> realmod <ArmaReforgerServer.exe>  the same with a small Workshop mod, which it downloads
// Started with -config it plays the pretend server itself.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RefHost
{
    // The test and the pretend server use the same file, so each waits for the other.
    static class Shared
    {
        static T Try<T>(Func<T> job) { for (int i = 0; ; i++) try { return job(); } catch (IOException) { if (i > 40) throw; Thread.Sleep(25); } }
        public static string[] Lines(string file) { return Try(() => File.ReadAllLines(file)); }
        public static void Write(string file, IEnumerable<string> lines) { var l = lines.ToList(); Try(() => { File.WriteAllLines(file, l); return 0; }); }
    }
    // Speaks the same control and query protocols as the real server. Players live in a text file the test can change.
    static class PretendServer
    {
        static object At(object o, params string[] path) { foreach (string p in path) o = ((Dictionary<string, object>)o)[p]; return o; }

        public static int Run(string[] args)
        {
            string config = args[Array.IndexOf(args, "-config") + 1], profile = args[Array.IndexOf(args, "-profile") + 1];
            var c = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(config));
            string players = Path.Combine(profile, "players.txt"), commands = Path.Combine(profile, "commands.txt");
            string name = (string)At(c, "game", "name"), password = (string)At(c, "rcon", "password");
            if (name == "Broken") { Console.WriteLine("RESOURCES (E): Failed to load a harmless thing"); Console.WriteLine("ENGINE    (E): Unable to read the mission header"); Console.WriteLine("ENGINE    (E): Unable to initialize the game"); return 3; }
            if (!File.Exists(players)) File.WriteAllText(players, "");
            Console.WriteLine("RESOURCES (E): Failed to load a harmless thing"); Console.WriteLine("BACKEND      : Direct Join Code: 0123456789");
            Console.WriteLine("Pretend server up with " + At(c, "game", "scenarioId"));
            var query = new UdpClient(new IPEndPoint(IPAddress.Parse((string)At(c, "a2s", "address")), (int)At(c, "a2s", "port")));
            new Thread(() =>
            {
                while (true)
                {
                    IPEndPoint from = null;
                    byte[] q;
                    try { q = query.Receive(ref from); } catch (SocketException) { continue; }
                    byte[] a = q.Length < 29 ? new byte[] { 255, 255, 255, 255, 0x41, 9, 8, 7, 6 }
                        : new byte[] { 255, 255, 255, 255, 0x49, 17 }.Concat(Encoding.UTF8.GetBytes(name + "\0Everon\0armareforger\0Arma Reforger\0")).Concat(new byte[] { 0, 0, (byte)Shared.Lines(players).Length, (byte)(int)At(c, "game", "maxPlayers"), 0, (byte)'d', (byte)'w', (byte)((string)At(c, "game", "password") == "" ? 0 : 1), 1 })
                            .Concat(Encoding.UTF8.GetBytes("1.7\0")).Concat(new byte[] { 0x80 }).Concat(BitConverter.GetBytes((ushort)(int)At(c, "bindPort"))).ToArray();
                    query.Send(a, a.Length, from);
                }
            }) { IsBackground = true }.Start();

            var rcon = new UdpClient(new IPEndPoint(IPAddress.Parse((string)At(c, "rcon", "address")), (int)At(c, "rcon", "port")));
            IPEndPoint user = null;
            byte count = 0;
            while (true)
            {
                IPEndPoint from = null;
                byte[] r;
                try { r = Rcon.Unpack(rcon.Receive(ref from)); } catch (SocketException) { continue; }
                if (r == null) continue;
                Action<byte[]> send = b => { var p = Rcon.Pack(b); rcon.Send(p, p.Length, from); };
                if (r[0] == 0)
                {
                    bool ok = Encoding.UTF8.GetString(r, 1, r.Length - 1) == password;
                    if (ok) user = from;
                    send(new byte[] { 0, (byte)(ok ? 1 : 0) });
                    continue;
                }
                if (user == null || !from.Equals(user) || r[0] != 1) continue;
                string cmd = Encoding.UTF8.GetString(r, 2, r.Length - 2);
                var list = Shared.Lines(players).ToList();
                string answer = "ok";
                if (cmd == "#players") answer = "Players on server: [Player#] ; [Player UID] ; [Player Name]\n" + string.Join("\n", list);
                else File.AppendAllText(commands, cmd + "\n");
                // Just like Bohemia's server 1.9: an empty confirmation, then what it's doing, then the answer.
                send(new byte[] { 1, r[1] });
                Action<string> say = x => send(new byte[] { 2, count++ }.Concat(Encoding.UTF8.GetBytes(x)).ToArray());
                Thread.Sleep(60);
                say("Processing Command: " + cmd);
                if (cmd == "#shutdown") return 0;
                var m = Regex.Match(cmd, @"^#(kick|ban create) (\S+)");
                if (m.Success)
                {
                    var left = list.Where(l => !l.Split(';').Select(x => x.Trim()).Take(2).Contains(m.Groups[2].Value)).ToList();
                    if (left.Count == list.Count) answer = "Player not found";
                    Shared.Write(players, left);
                }
                Thread.Sleep(30);
                say(answer);
                if (cmd == "#players") { count--; say(answer); } // the same message twice, as when a confirmation got lost
            }
        }
    }

    public static class TestProgram
    {
        static int bad;
        static string home; static int Shift; // Shift gives each test its own ports, so they can run at the same time
        static void Check(bool ok, string what) { if (!ok) Interlocked.Increment(ref bad); Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); }

        static void Shot(Window w, string name)
        {
            w.UpdateLayout();
            var r = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            r.Render(w);
            var e = new PngBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(r));
            using (var f = File.Create(Path.Combine(home, name + ".png"))) e.Save(f);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Contains("-config")) return PretendServer.Run(args);
            if (args[1] == "get") return Get(args[0]); if (args[1] == "probe") return Probe(int.Parse(args[2]), args[3], args.Skip(4).ToArray());
            home = Path.Combine(args[0], args[1]);
            if (args[1] != "realmod" && Directory.Exists(home)) Directory.Delete(home, true);
            Directory.CreateDirectory(home);
            try
            {
                if (args[1] == "parts") Parts();
                else if (args[1] == "workshop") Shop();
                else
                {
                    var js = new JavaScriptSerializer();
                    Shift = args[1] == "real" ? 1 : args[1] == "realmod" ? 2 : 0; var s = new Settings { Bind = "127.0.0.1", GamePort = 2091 + Shift, QueryPort = 17791 + Shift, RconPort = 19991 + Shift, Reach = args[1] == "realmod" && Net.Tailscale() != null ? "tailscale" : "house", OpenRouter = false, TermsAgreed = args[1] == "window" ? 0 : Terms.Edition };
                    File.WriteAllText(Path.Combine(home, "settings.json"), js.Serialize(s));
                    var app = new Application();
                    var host = new HostWindow(home) { Pace = 0, UseServer = args.Length > 2 ? args[2] : System.Reflection.Assembly.GetExecutingAssembly().Location };
                    host.Win.WindowStartupLocation = WindowStartupLocation.Manual;
                    host.Win.Left = -9000; host.Win.ShowInTaskbar = false; host.Win.ShowActivated = false;
                    host.Win.Loaded += async (o, e) =>
                    {
                        try { if (args[1] == "window") await Window(host); else await Real(host, args[1] == "realmod"); }
                        catch (Exception ex) { Check(false, "crash: " + ex); }
                        await host.Stop();
                        app.Shutdown();
                    };
                    app.Run(host.Win);
                }
            }
            catch (Exception ex) { Check(false, "crash: " + ex); }
            Console.WriteLine(args[1] + ": " + (bad == 0 ? "ALL PASSED" : bad + " FAILED"));
            return bad;
        }

        // Shows every packet a running server sends back. For finding out how the real one answers: probe <port> <password> <commands...>
        static int Probe(int port, string password, string[] commands)
        {
            var udp = new UdpClient(); udp.Connect(IPAddress.Loopback, port);
            byte n = 0;
            Action<byte[]> send = b => { var p = Rcon.Pack(b); udp.Send(p, p.Length); };
            Action<string> read = what =>
            {
                Console.WriteLine("## " + what);
                var time = Stopwatch.StartNew();
                while (time.ElapsedMilliseconds < 1500)
                {
                    udp.Client.ReceiveTimeout = 1500;
                    byte[] x;
                    try { IPEndPoint from = null; x = Rcon.Unpack(udp.Receive(ref from)); } catch (SocketException) { return; }
                    if (x == null) { Console.WriteLine("   damaged"); continue; }
                    Console.WriteLine("   " + time.ElapsedMilliseconds + " ms, type " + x[0] + ", number " + (x.Length > 1 ? x[1] : -1) + ": " + Encoding.UTF8.GetString(x, Math.Min(2, x.Length), Math.Max(0, x.Length - 2)).Replace("\n", "\\n").Replace("\0", "\\0"));
                    if (x[0] == 2) send(new byte[] { 2, x[1] });
                }
            };
            send(new byte[] { 0 }.Concat(Encoding.ASCII.GetBytes(password)).ToArray()); read("login");
            foreach (string c in commands) { send(new byte[] { 1, n++ }.Concat(Encoding.ASCII.GetBytes(c)).ToArray()); read(c); }
            return 0;
        }
        // Downloads or updates the real server in an app folder, the way the Download button does.
        static int Get(string folder)
        {
            var g = new Getter(folder);
            string shown = "";
            try { g.Run((text, percent) => { string s = text + " " + percent + "%"; if (s != shown) Console.WriteLine(shown = s); }, s => Console.WriteLine("    " + s)); }
            catch (Exception ex) { Console.WriteLine("FAIL  " + ex.Message); return 1; }
            Console.WriteLine(g.Ready ? "PASS  server is ready: " + g.Exe : "FAIL  not ready");
            return g.Ready ? 0 : 1;
        }

        // ---------- pieces ----------

        static object At(object o, params string[] path) { foreach (string p in path) o = ((Dictionary<string, object>)o)[p]; return o; }

        static void Parts()
        {
            const string id = "0a1b2c3d-1111-2222-3333-444455556666";
            Check(Rcon.Crc(Encoding.ASCII.GetBytes("123456789"), 0) == 0xCBF43926, "checksum matches the published test value");
            var packed = Rcon.Pack(new byte[] { 1, 7 }, new byte[] { 65 });
            Check(Rcon.Unpack(packed).SequenceEqual(new byte[] { 1, 7, 65 }), "packets survive packing and unpacking");
            packed[8] ^= 1;
            Check(Rcon.Unpack(packed) == null, "damaged packets are refused");

            var p = Player.Read("Players on server:\n1 ; " + id + " ; Tan; the man\n12;Second Player;" + id.Replace('0', '9') + "\n3 | Third\n\nTotal: 3 players");
            Check(p.Count == 3 && p[0].Identity == id && p[0].Name == "Tan; the man" && p[1].Name == "Second Player" && p[1].Number == "12" && p[2].Name == "Third" && p[2].Identity == "", "player list is read, whatever order it's in");
            Check(Player.Read("").Count == 0 && Player.Read(null).Count == 0 && Player.Read("No players connected").Count == 0, "no players is no players");
            Check(Player.IsIdentity(id) && !Player.IsIdentity(id + " 0; #shutdown"), "only a real ID goes into a ban command");

            var set = new Settings { AdminPassword = "adm", RconPassword = "rc", Reach = "tailscale", PublicList = true };
            var s = new Setup { ServerName = " \"Quotes\" & Ümläut ", Password = "pw", Mods = { new Mod { Id = "59D64ADD6FC59CBF", Name = "Heli" } } };
            var c = new JavaScriptSerializer().DeserializeObject(Config.Json(set, s, "100.100.1.2"));
            Check((string)At(c, "publicAddress") == "100.100.1.2" && (int)At(c, "publicPort") == 2001, "config: friends' address goes in");
            Check((string)At(c, "rcon", "address") == "127.0.0.1", "config: control channel only listens on this PC");
            Check((string)At(c, "game", "name") == "\"Quotes\" & Ümläut" && (string)At(c, "game", "scenarioId") == "{59AD59368755F41A}Missions/21_GM_Eden.conf", "config: name and scenario");
            Check(!(bool)At(c, "game", "visible"), "config: a Tailscale server is never in the public list");
            Check((string)At(((object[])At(c, "game", "mods"))[0], "modId") == "59D64ADD6FC59CBF", "config: mods go in");
            Check(Config.Check(new Setup { Password = "two words" }) != null && Config.Check(new Setup()) == null, "a password with a space is refused");
            Check(Config.Check(new Setup { Scenario = new Scenario { Id = "{1}x.conf", ModId = "A" } }) != null, "a mod scenario without its mod is refused");

            // mods bring what they need, and take it away again
            var list = new List<Mod>();
            Func<string, string[], Mod> mod = (n, needs) => new Mod { Id = n, Name = "Mod " + n, Needs = needs.ToList() };
            ModList.Add(list, mod("A", new[] { "X", "Y" }), new[] { mod("X", new string[0]), mod("Y", new string[0]) });
            ModList.Add(list, mod("B", new[] { "Y" }), new[] { mod("Y", new string[0]) });
            Check(list.Count == 4, "needed mods come along once");
            Check(ModList.Remove(list, "Y") == "Mod A" && list.Count == 4, "a needed mod can't be taken out");
            Check(ModList.Remove(list, "A") == null && string.Join("", list.Select(m => m.Id).OrderBy(x => x)) == "BY", "taking out a mod takes what only it needed");
            var on = new Setup { Mods = list }.On(new Scenario { Id = "s", ModId = "S" }, mod("S", new[] { "Z" }), new List<Mod> { mod("Z", new string[0]) });
            Check(on.Mods.Count == 4 && list.Count == 2, "a mod scenario brings its mods, the original setup stays as it was");
            Check(on.On(Scenario.Official[0], null, null).Mods.Count == 2, "another scenario takes the old one's mods away");

            // addresses
            Check(Address.Read("100.101.102.103").Port == 2001 && Address.Read(" 100.101.102.103:2055 ").Port == 2055, "plain addresses are read");
            Check(Address.Read("Join my server!\n- Address: 100.101.102.103:2001\n- Password: a1").Host == "100.101.102.103", "an address is found inside an invite");
            Check(Address.Read("hello") == null && Address.Read("999.1.1.1") == null && Address.Read("1.2.3.4:99999") == null && Address.Read(null) == null, "nonsense is refused");
            Check(Workshop.IdIn("https://reforger.armaplatform.com/workshop/59D64ADD6FC59CBF-ProjectRedline-UH-60") == "59D64ADD6FC59CBF" && Workshop.IdIn("59d64add6fc59cbf") == "59D64ADD6FC59CBF" && Workshop.IdIn("helicopter") == null, "Workshop links are read");
            Check(Workshop.Clean("#AR-Campaign_ScenarioName_Everon PVE 4x", "x") == "PVE 4x" && Workshop.Clean("#AR-Scenario_GameMode_GameMaster", "x") == "x", "translation keys are left out of names");
            bool refused = false;
            try { Workshop.Bytes("https://example.com/a.jpg"); } catch (IOException) { refused = true; }
            Check(refused, "pictures only come from Bohemia's sites");
            Check(Tail.Read("{\"Peer\":{\"a\":{\"Online\":true,\"HostName\":\"PC\",\"TailscaleIPs\":[\"fd7a::1\",\"100.1.2.3\"]},\"b\":{\"Online\":false,\"TailscaleIPs\":[\"100.1.2.4\"]}}}").Single().Key == "100.1.2.3", "only online Tailscale PCs count");

            // settings
            string file = Path.Combine(home, "s.json");
            var first = Settings.Load(file);
            Check(first.Setups.Count == 2 && first.AdminPassword.Length == 8 && first.RconPassword.Length == 24 && first.AdminPassword != Settings.Load(file).AdminPassword, "fresh settings: two examples, own random passwords");
            first.Setups[0].Mods.Add(mod("Q", new[] { "R" }));
            first.Save(file); first.Save(file);
            Check(Settings.Load(file).Setups[0].Mods[0].Needs[0] == "R" && Settings.Load(file).RconPassword == first.RconPassword, "settings survive saving");
            File.WriteAllText(file, "{broken");
            Check(Settings.Load(file).Setups.Count == 2 && File.Exists(file + ".bad"), "broken settings are kept aside, not lost");

            var pr = Getter.Progress("[x]  Update state (0x61) downloading, progress: 9.46 (1 / 2)\n[x]  Update state (0x61) downloading, progress: 41.95 (1 / 2)\n");
            Check(pr.Item2 == 41 && pr.Item1.StartsWith("Downloading") && Getter.Progress("nothing") == null, "download progress is read from Steam's log");
            string zip = Path.Combine(home, "friends.zip");
            HostWindow.PackApp(System.Reflection.Assembly.GetExecutingAssembly().Location, zip);
            using (var z = ZipFile.OpenRead(zip)) Check(z.Entries.Count == 2 && z.Entries.All(e => !e.FullName.Contains("settings")), "the zip for friends has only the app and a read-me");
            Check(Scenario.Official.Select(x => x.Id).Distinct().Count() == Scenario.Official.Count && Scenario.Official.All(x => Regex.IsMatch(x.Id, @"^\{[0-9A-F]{16}\}Missions/\w+\.conf$")), "built-in scenario IDs look right");
        }

        // ---------- the Workshop website ----------

        static void Shop()
        {
            var s = Workshop.Search("", true, 1);
            Check(s.Items.Count > 5 && s.Count > 1000, "scenario search: " + s.Items.Count + " of " + s.Count);
            Check(s.Items.All(i => Workshop.IdIn(i.Mod.Id) != null && i.Mod.Name != "" && i.Mod.Size > 0), "every result has an ID, name and size");
            var two = Workshop.Search("", true, 2);
            Check(two.Items.Count > 0 && two.Items[0].Mod.Id != s.Items[0].Mod.Id, "second page is different");
            Check(Workshop.Search("rhs", false, 1).Items.Any(i => i.Mod.Name.Contains("RHS")), "word search works");
            Check(Workshop.Search("zzqqxxnothing", false, 1).Items.Count == 0, "no results is no results");
            var w = Workshop.Get("65E2045C60BD1259");
            Check(w.Scenarios.Count == 1 && w.Scenarios[0].Id == "{7B97A8E7BB17A849}Missions/WastelandReforged_Novka.conf" && w.Needed.Count >= 5, "Wasteland Novka: scenario and " + w.Needed.Count + " needed mods");
            Check(w.Mod.Needs.Count == w.Needed.Count && w.Needed.All(m => m.Size > 0), "needed mods have sizes");
            Check(Workshop.Bytes(w.Scenarios[0].Preview).Length > 1000, "its picture downloads");
        }

        // ---------- the window ----------

        static IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var c = VisualTreeHelper.GetChild(o, i);
                if (c is T) yield return (T)c;
                foreach (var x in All<T>(c)) yield return x;
            }
        }

        // Cards grow and buttons get a ring when the mouse is over them. Nothing of that may be cut off by a scrolling area.
        static int CutOff(Window w, string page)
        {
            w.UpdateLayout();
            int cut = 0;
            var card = w.FindResource("Card");
            foreach (var e in All<FrameworkElement>((DependencyObject)w.FindName(page)).Where(x => x.IsVisible && (x is Button || x.Style == card)))
            {
                DependencyObject up = e;
                while (up != null && !(up is ScrollContentPresenter)) up = VisualTreeHelper.GetParent(up);
                var view = up as ScrollContentPresenter;
                if (view == null || VisualTreeHelper.GetChildrenCount(view) == 0) continue;
                var content = (FrameworkElement)VisualTreeHelper.GetChild(view, 0);
                var r = e.TransformToAncestor(content).TransformBounds(new Rect(e.RenderSize));
                if (e is Button) { r.Inflate(4, 4); r.Y -= 3; } else r.Inflate(r.Width * 0.009 + 1, r.Height * 0.009 + 1);
                r.Offset(content.Margin.Left, content.Margin.Top);
                double wide = view.ActualWidth, tall = Math.Max(view.ActualHeight, content.ActualHeight + content.Margin.Top + content.Margin.Bottom);
                if (r.Left < -0.5 || r.Top < -0.5 || r.Right > wide + 0.5 || r.Bottom > tall + 0.5) { cut++; Console.WriteLine("      " + page + ": " + (e is Button ? "button " + ((Button)e).Content : "card") + " reaches " + r); }
            }
            return cut;
        }

        static async Task<bool> Until(Func<bool> ok, int ms = 9000)
        {
            for (int t = 0; t < ms; t += 100) { if (ok()) return true; await Task.Delay(100); }
            return ok();
        }

        static async Task Window(HostWindow h)
        {
            Func<string, object> f = n => h.Win.FindName(n);
            Func<string, string> text = n => { var t = f(n) as TextBlock; return t != null ? t.Text : ((TextBox)f(n)).Text; };
            Func<string, bool> seen = n => ((UIElement)f(n)).IsVisible;
            Func<List<SetupCard>> cards = () => ((ItemsControl)f("Setups")).Items.Cast<SetupCard>().ToList();
            Func<List<Player>> players = () => ((ListBox)f("Players")).Items.Cast<Player>().ToList();
            Func<List<PickCard>> picks = () => ((ItemsControl)f("PickList")).Items.Cast<PickCard>().ToList();
            string profile = Path.Combine(home, "profile"), names = Path.Combine(profile, "players.txt"), commands = Path.Combine(profile, "commands.txt");
            string lastAsk = "", copied = "", opened = "";
            const string one = "0a1b2c3d-1111-2222-3333-444455556666", two = "0a1b2c3d-1111-2222-3333-444455557777";
            h.AutoAnswer = title => { if (title.Contains("firewall")) return false; lastAsk = title; return true; };
            h.CopyText = t => copied = t;
            h.OpenLink = u => opened = u;
            bool steam = false, theGame = false;
            h.SteamInstalled = () => steam;
            h.GameInstalled = () => theGame;
            h.FindPeers = () => new Dictionary<string, string>();

            // a new user has to agree first
            Check(seen("TermsBox") && !((Button)f("TermsYes")).IsEnabled, "terms come up first");
            Check(!Directory.Exists(Path.Combine(home, "pictures")), "no pictures are loaded before agreeing");
            await Task.Delay(300);
            Shot(h.Win, "0_terms");
            await h.Do("start", cards()[0]);
            await h.Do("agree", null);
            Check(seen("TermsBox") && !seen("LiveOn"), "nothing works before agreeing, and the box must be ticked");
            ((CheckBox)f("TermsTick")).IsChecked = true;
            await h.Do("agree", null);
            Check(!seen("TermsBox") && Settings.Load(Path.Combine(home, "settings.json")).TermsAgreed == Terms.Edition, "agreeing is remembered");
            Check(seen("PageGuide") && text("GuideHead").EndsWith("Next: Steam"), "someone new gets the guide by itself: " + text("GuideHead"));
            await Task.Delay(300);
            Shot(h.Win, "6_guide_new");
            steam = true;
            Check(await Until(() => text("GuideHead").EndsWith("Next: Arma Reforger"), 5000), "checks turn green by themselves: " + text("GuideHead"));
            theGame = true;
            h.FindPeers = () => new Dictionary<string, string> { { "100.1.2.3", "friend-pc" } };
            await h.Do("recheck", null);
            Check(text("GuideHead").Contains("ready") && await Until(() => text("GuidePeers").Contains("friend-pc"), 3000), "a friend's PC shows up after accepting: " + text("GuidePeers"));
            ((ScrollViewer)f("PageGuide")).ScrollToEnd(); await Task.Delay(200); Shot(h.Win, "6_guide_end"); ((ScrollViewer)f("PageGuide")).ScrollToHome();
            h.FindPeers = () => new Dictionary<string, string>();
            h.Go("PageHome");
            Check(await Until(() => ((ItemsControl)f("HomeScenarios")).Items.Cast<PickCard>().All(c => c.Thumb != null) && cards().All(c => c.Thumb != null), 30000), "every scenario of the game has a picture");
            Check(Directory.GetFiles(Path.Combine(home, "pictures"), "*.jpg").Length == Scenario.Official.Count, "small copies are kept: " + Directory.GetFiles(Path.Combine(home, "pictures")).Sum(x => new FileInfo(x).Length) / 1024 + " KB");
            await Task.Delay(300);
            Shot(h.Win, "1_home");
            ((ScrollViewer)f("PageHome")).ScrollToVerticalOffset(560); await Task.Delay(200); Shot(h.Win, "1_home_b");
            ((ScrollViewer)f("PageHome")).ScrollToEnd(); await Task.Delay(200); Shot(h.Win, "1_home_c");

            // editor, scenario and mods from the real Workshop
            await h.Do("edit", cards()[0]);
            ((TextBox)f("ServerName")).Text = "Renamed";
            ((TextBox)f("Password")).Text = "two words";
            await h.Do("save", null);
            Check(seen("PageEdit") && text("Status").Contains("spaces"), "a bad password isn't saved");
            ((TextBox)f("Password")).Text = "abc";
            await h.Do("pickscenario", null);
            Check(seen("PagePick") && picks().Count == Scenario.Official.Count, "picker shows the game's scenarios");
            ((TextBox)f("PickSearch")).Text = "arland conflict";
            Check(await Until(() => picks().Count == 2) && picks().All(p => p.Name == "Arland"), "search narrows them down");
            await h.Do("pick", picks()[0]);
            Check(seen("PageEdit") && ((PickCard)((FrameworkElement)f("EditCard")).DataContext).Name == "Arland", "picking goes back to the editor");
            await h.Do("pickscenario", null);
            ((RadioButton)f("PickShop")).IsChecked = true;
            ((TextBox)f("PickSearch")).Text = "https://reforger.armaplatform.com/workshop/65E2045C60BD1259";
            Check(await Until(() => picks().Count == 1 && picks()[0].Name.Contains("Novka"), 20000), "a pasted Workshop link finds its mod");
            ((TextBox)f("PickSearch")).Text = "";
            Check(await Until(() => picks().Count > 5, 20000), "Workshop scenarios are listed");
            await Task.Delay(3500);
            Shot(h.Win, "2_workshop");
            Check(CutOff(h.Win, "PagePick") == 0, "nothing is cut off on hover: PagePick");
            await h.Do("pick", new PickCard { Item = Workshop.Get("65E2045C60BD1259"), Name = "Novka" });
            Check(seen("PageEdit") && ((ListBox)f("Mods")).Items.Count >= 6, "a Workshop scenario brings its mods: " + text("ModsHead"));
            await h.Do("removemod", ((ListBox)f("Mods")).Items.Cast<Mod>().First(m => !m.Auto));
            Check(text("Status").Contains("needs"), "the scenario's own mod can't be taken out");
            await h.Do("pickmods", null);
            await h.Do("pick", new PickCard { Item = new WorkshopItem { Mod = new Mod { Id = "59D64ADD6FC59CBF", Name = "UH-60" } }, Name = "UH-60" });
            Check(text("Status").Contains("and 1 more"), "adding a mod adds what it needs: " + text("Status"));
            await h.Do("back", null);
            await Task.Delay(1500);
            Shot(h.Win, "3_editor");
            await h.Do("save", null);
            Check(cards()[0].Title == "Renamed" && cards()[0].ScenarioName == "Wasteland - Novka", "setup saved");
            await h.Do("delete", cards()[1]);
            Check(cards().Count == 1 && lastAsk.StartsWith("Delete"), "delete asks first and works");

            // live server
            Directory.CreateDirectory(profile);
            Shared.Write(names, new[] { "1 ; " + one + " ; Test Player", "2 ; " + two + " ; Second Player" });
            await h.Do("start", cards()[0]);
            Check(seen("LiveOn") && text("Status").StartsWith("Server is running"), "server starts: " + text("Status"));
            Check(await Until(() => players().Count == 2) && players()[1].Name == "Second Player", "both players are listed");
            Check(text("JoinAddress").EndsWith(":2091") && text("NeedText").Contains("abc"), "address and password are shown");
            Check(text("JoinCode") == "0123456789" && seen("CodePart") && !text("Log").Contains("harmless"), "join code is shown, harmless errors are not");
            Check(text("AdminText").StartsWith("#login "), "admin login is shown");
            var info = ServerInfo.Ask("127.0.0.1", 17791, 2000);
            Check(info != null && info.Name == "Renamed" && info.Players == 2 && info.Max == 8 && info.Locked, "friends' apps can see it");
            await h.Do("copyinvite", null);
            Check(copied.Contains(text("JoinAddress")) && copied.Contains("Password: abc") && Address.Read(copied).Port == 2091, "the invite can be pasted into Join");
            await Task.Delay(1500);
            ((TextBox)f("JoinAddress")).Text = "100.100.1.2:2001"; // example address for the picture
            Shot(h.Win, "4_live");
            await h.Do("kick", players()[0]);
            Check(await Until(() => players().Count == 1) && File.ReadAllText(commands).Contains("#kick 1\n"), "kick removes only that player");
            await h.Do("kick", new Player { Number = "77", Name = "Gone" });
            Check(text("Status").Contains("not found"), "kicking someone who already left says so");
            await h.Do("ban", players()[0]);
            Check(await Until(() => players().Count == 0) && File.ReadAllText(commands).Contains("#ban create " + two + " 0\n") && seen("BanPart"), "ban uses the lasting ID and is listed");
            Shared.Write(names, new[] { "5 ; " + two + " ; New Name" });
            Check(await Until(() => Shared.Lines(names).Length == 0, 12000), "a banned player who gets in anyway is thrown out");
            foreach (var p in new[] { "PageHome", "PageLive", "PageSettings", "PageGuide", "PageJoin" }) { h.Go(p); await Task.Delay(200); Check(CutOff(h.Win, p) == 0, "nothing is cut off on hover: " + p); }

            // joining
            h.Go("PageJoin");
            ((TextBox)f("JoinBox")).Text = "nonsense";
            await h.Do("joinlink", null);
            Check(text("Status").Contains("doesn't look like"), "nonsense is refused");
            ((TextBox)f("JoinBox")).Text = "127.0.0.1:2091";
            opened = "";
            await h.Do("joinlink", null); // the query port differs from the usual one here, so nothing answers and it asks
            Check(copied == "127.0.0.1:2091" && opened == "steam://rungameid/1874880", "join copies the address and opens the game");
            h.FindPeers = () => new Dictionary<string, string> { { "127.0.0.1", "friend-pc" } };
            await h.FindFriends();
            Shot(h.Win, "5_join");
            Check(((ItemsControl)f("Friends")).Items.Count == 1, "the server is remembered");
            await h.Do("forget", ((ItemsControl)f("Friends")).Items[0]);
            Check(((ItemsControl)f("Friends")).Items.Count == 0, "and can be forgotten");

            // change scenario while running, through the loading screen
            await h.Do("switch", null);
            Check(seen("PagePick") && picks().Count == Scenario.Official.Count && text("PickHead").StartsWith("Change scenario"), "change scenario opens the picker");
            h.Pace = 300;
            var steps = new List<string>();
            var work = h.Do("pick", picks()[1]);
            while (!work.IsCompleted)
            {
                if (seen("Loader") && !steps.Contains(text("LoadText"))) { steps.Add(text("LoadText")); if (steps.Count == 3) { await Task.Delay(150); Shot(h.Win, "0_loading"); } }
                await Task.Delay(20);
            }
            h.Pace = 0;
            Check(steps.Count >= 4 && await Until(() => !seen("Loader"), 2000), "loading steps come and go: " + string.Join(" | ", steps));
            Check(((PickCard)((FrameworkElement)f("LiveCard")).DataContext).Name == "Arland" && lastAsk == "Switch to Arland?", "the server restarted on the new scenario");
            Check(File.ReadAllText(commands).Contains("#shutdown"), "it was asked to shut down nicely");
            string cfg = File.ReadAllText(Path.Combine(home, "server-config.json"));
            Check(cfg.Contains("22_GM_Arland") && !cfg.Contains("65E2045C60BD1259") && cfg.Contains("59D64ADD6FC59CBF"), "the old scenario's mod is gone, the picked mod stayed");

            // unban while off is passed on at the next start
            await h.Do("stop", null);
            Check(seen("PageLive") && !seen("LiveOn") && ServerInfo.Ask("127.0.0.1", 17791, 500) == null, "stopped");
            await h.Do("unban", ((ListBox)f("Bans")).Items[0]);
            Check(!seen("BanPart") && !File.ReadAllText(commands).Contains("#ban remove"), "unban empties the list");
            await h.Do("start", cards()[0]);
            Check(File.ReadAllText(commands).Contains("#ban remove " + two), "and the server hears about it when it starts");
            await h.Do("stop", null);

            using (new UdpClient(new IPEndPoint(IPAddress.Any, 2091)))
            {
                await h.Do("start", cards()[0]);
                Check(text("Status").StartsWith("Another program") && !seen("LiveOn"), "notices ports in use");
            }
            await h.Do("edit", cards()[0]);
            ((TextBox)f("ServerName")).Text = "Broken";
            await h.Do("savestart", null);
            Check(text("Status").Contains("doesn't know this scenario") && !seen("LiveOn"), "a failed start says why: " + text("Status"));

            h.Go("PageGuide"); await Task.Delay(300); Shot(h.Win, "6_guide");
            h.Go("PageSettings"); await Task.Delay(300); Shot(h.Win, "7_settings");
        }

        // ---------- Bohemia's real server ----------

        static async Task Real(HostWindow h, bool withMod)
        {
            Func<string, object> f = n => h.Win.FindName(n);
            Func<string, string> text = n => { var t = f(n) as TextBlock; return t != null ? t.Text : ((TextBox)f(n)).Text; };
            h.AutoAnswer = title => !title.Contains("firewall");
            var setup = new Setup { ServerName = "Self test", Password = "abc", Players = 4 };
            if (withMod) { var w = Workshop.Get("5965550F24A0C152"); ModList.Add(setup.Mods, w.Mod, w.Needed); }
            var time = Stopwatch.StartNew();
            await h.StartOrSwitch(setup);
            Check(((UIElement)f("LiveOn")).Visibility == Visibility.Visible, "Bohemia's server runs after " + time.Elapsed.TotalSeconds.ToString("0") + " s: " + text("Status"));
            File.WriteAllText(Path.Combine(home, "log.txt"), text("Log"));
            await Task.Delay(9000);
            Check(text("Status").StartsWith("Server is running"), "control channel answers: " + text("Status"));
            ServerInfo info = null;
            await Until(() => (info = ServerInfo.Ask("127.0.0.1", 17791 + Shift, 1500)) != null, 20000);
            Check(info != null && info.Max == 4, "status answers: " + (info == null ? "nothing" : info.Name + " | " + info.Map + " | " + info.Players + "/" + info.Max + " | " + info.Version));
            Check(text("Log").Contains("Server registered with address: " + text("JoinAddress")), "Bohemia registered the address the app shows" + (withMod ? " (Tailscale)" : ""));
            Check(Regex.IsMatch(text("JoinCode"), @"^\d{6,}$"), "join code arrives");
            string answer; using (var second = new Rcon(19991 + Shift)) { second.Login((string)At(new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(home, "server-config.json"))), "rcon", "password"), 2000); answer = second.Command("#players") + " | bans: " + second.Command("#ban list") + " | bad kick: " + second.Command("#kick 7"); }
            Check(answer.StartsWith("Players on server:") && answer.Contains("no bans") && answer.EndsWith("Player not found"), "real answers: " + answer.Replace("\n", " "));
            await Task.Delay(300);
            Shot(h.Win, "live");
            time.Restart();
            await h.Stop();
            File.WriteAllText(Path.Combine(home, "log.txt"), text("Log"));
            Check(ServerInfo.Ask("127.0.0.1", 17791 + Shift, 800) == null, "stopped after " + time.Elapsed.TotalSeconds.ToString("0.0") + " s");
            if (withMod) return;
            setup.Scenario = new Scenario { Id = "{1111111111111111}Missions/Nope.conf", Name = "Nope", Mode = "" };
            await h.StartOrSwitch(setup);
            Check(text("Status").Contains("doesn't know this scenario"), "a scenario that doesn't exist: " + text("Status"));
        }
    }
}
