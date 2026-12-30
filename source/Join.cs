// Joining friends' servers, and the install guide.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RefHost
{
    public static class Tail
    {
        static readonly string Exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Tailscale\tailscale.exe");
        public static bool Installed { get { return File.Exists(Exe); } }

        // Address -> name of every PC on your Tailscale that is online, including ones friends shared with you.
        public static Dictionary<string, string> Peers()
        {
            if (!Installed) return new Dictionary<string, string>();
            var si = new ProcessStartInfo(Exe, "status --json") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
            using (var p = Process.Start(si))
            {
                var read = p.StandardOutput.ReadToEndAsync();
                if (!read.Wait(4000)) { p.Kill(); return new Dictionary<string, string>(); }
                return Read(read.Result);
            }
        }

        public static Dictionary<string, string> Read(string json)
        {
            var found = new Dictionary<string, string>();
            var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>;
            object o;
            var peers = root != null && root.TryGetValue("Peer", out o) ? o as Dictionary<string, object> : null;
            if (peers == null) return found;
            foreach (var v in peers.Values.OfType<Dictionary<string, object>>())
            {
                object on, ips, name;
                if (!v.TryGetValue("Online", out on) || !(on is bool) || !(bool)on || !v.TryGetValue("TailscaleIPs", out ips) || !(ips is object[])) continue;
                string ip = ((object[])ips).Select(Convert.ToString).FirstOrDefault(x => x.Contains("."));
                if (ip != null) found[ip] = v.TryGetValue("HostName", out name) ? Convert.ToString(name) : ip;
            }
            return found;
        }
    }

    public static class Address
    {
        // Understands "100.101.102.103", "100.101.102.103:2001", and a whole invite message with one of those in it.
        public static Friend Read(string text)
        {
            var m = Regex.Match(text ?? "", @"(?<![\d.])(\d{1,3}(?:\.\d{1,3}){3})(?::(\d{1,5}))?(?![\d.]*\d)");
            if (!m.Success || m.Groups[1].Value.Split('.').Any(x => int.Parse(x) > 255)) return null;
            int port = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 2001;
            return port < 1 || port > 65535 ? null : new Friend { Host = m.Groups[1].Value, Port = port };
        }
    }

    public class FriendCard : Pic
    {
        public Friend F;
        public ServerInfo Info; // null when it doesn't answer
        public bool Saved;
        public string Title { get; set; }
        public string Where { get; set; }
        public string Detail { get; set; }
        public string PlayersText { get; set; }
        public Visibility LockShown { get { return Info != null && Info.Locked ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility ForgetShown { get { return Saved ? Visibility.Visible : Visibility.Collapsed; } }
        public bool Online { get { return Info != null; } }
        public double Fade { get { return Online ? 1 : 0.35; } }
        public string Key { get { return F.Host + ":" + F.Port + "|" + Title + "|" + Where + "|" + Detail + "|" + PlayersText + "|" + Saved; } }
    }

    public class GuideStep
    {
        public bool Ok { get; set; }
        public bool HostOnly;
        public string Title { get; set; }
        public string Text { get; set; }
        public string Button { get; set; }
        public string Command { get; set; }
        public string Mark { get { return Ok ? "\uE73E" : "\uE783"; } }
        public Brush Color { get { return (Brush)new BrushConverter().ConvertFromString(Ok ? "#5BD08A" : "#F2B84B"); } }
        public Visibility ButtonShown { get { return Ok || Button == null ? Visibility.Collapsed : Visibility.Visible; } }
    }

    public partial class HostWindow
    {
        public Action<string> OpenLink = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        public Action<string> CopyText = Clipboard.SetText;
        public Func<Dictionary<string, string>> FindPeers = Tail.Peers;
        public Func<bool> GameInstalled = () => Steam.Has(1874880);
        public Func<bool> SteamInstalled = () => Steam.Installed;
        readonly DispatcherTimer guideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; // so checks turn green by themselves
        string guideShown;
        int guideTicks;
        readonly DispatcherTimer friendTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        Task looking;
        string friendsShown;

        void WireFriends()
        {
            friendTimer.Tick += async (o, e) => { if (El("PageJoin").IsVisible) await FindFriends(); else friendTimer.Stop(); };
            guideTimer.Tick += (o, e) => { if (El("PageGuide").IsVisible) ShowGuide(++guideTicks % 5 == 0); else guideTimer.Stop(); };
            Get<TextBox>("JoinBox").KeyDown += async (o, e) => { if (e.Key == Key.Enter) await Do("joinlink", null); };
        }

        // The clipboard can be held by another program for a moment.
        bool Copy(string text)
        {
            try { CopyText(text); return true; }
            catch (Exception) { Say("The clipboard was busy. Try again.", Warn); return false; }
        }

        // ---------- joining ----------

        static FriendCard Card(Friend f, ServerInfo s, string where, bool saved)
        {
            return new FriendCard
            {
                F = f, Info = s, Where = where, Saved = saved, Seed = f.Host,
                Title = s != null && s.Name != "" ? s.Name : f.Name == "" ? f.Host : f.Name,
                Detail = s == null ? "No answer right now" : f.Host + ":" + f.Port,
                PlayersText = s == null ? "Offline?" : s.Players + " / " + s.Max
            };
        }

        public async Task FindFriends()
        {
            while (looking != null) await looking; // wait for a search that's already running, then look again
            var done = new TaskCompletionSource<bool>();
            looking = done.Task;
            try
            {
                var saved = set.Friends.ToList();
                var peers = await Task.Run(() => { try { return FindPeers(); } catch (Exception) { return new Dictionary<string, string>(); } });
                var asks = saved.Select(f => new { F = f, Where = "Saved", Saved = true })
                    .Concat(peers.Where(p => saved.All(f => f.Host != p.Key)).Select(p => new { F = new Friend { Host = p.Key }, Where = "On " + p.Value, Saved = false })).ToList();
                var infos = await Task.WhenAll(asks.Select(a => Task.Run(() => ServerInfo.Ask(a.F.Host, a.F.QueryPort, 2500))));
                var list = asks.Select((a, i) => new { a, Info = infos[i] }).Where(x => x.Info != null || x.a.Saved)
                    .Select(x => Card(x.a.F, x.Info, x.a.Where, x.a.Saved)).OrderByDescending(c => c.Online).ToList();
                foreach (var c in list.Where(c => c.Online && c.Info.Name != "")) c.F.Name = c.Info.Name;
                Get<TextBlock>("JoinEmpty").Text = Net.Tailscale() != null
                    ? "No friends are hosting right now. Servers show up here by themselves when a friend who shared their PC with you on Tailscale starts one."
                    : "Tailscale is off, so friends' servers can't show up here by themselves. Turn it on, or paste an address above.";
                Show("JoinEmpty", list.All(c => !c.Online));
                string now = string.Join("\n", list.Select(c => c.Key));
                if (now == friendsShown) return; // redrawing would make a button vanish while it's being clicked
                friendsShown = now;
                Get<ItemsControl>("Friends").ItemsSource = list;
            }
            finally { looking = null; done.SetResult(true); }
        }

        async Task JoinPasted()
        {
            var box = Get<TextBox>("JoinBox");
            var f = Address.Read(box.Text);
            if (f == null) { Say("That doesn't look like an address. It should look like 100.101.102.103:2001. You can also paste the whole invite.", Warn); return; }
            Say("Looking for that server...", Plain);
            var s = await Task.Run(() => ServerInfo.Ask(f.Host, f.QueryPort, 4000));
            // Not every host lets this question through, so no answer doesn't mean you can't join.
            if (s == null && !await Ask("No answer from there", "Your friend's server may be off, or your Tailscale isn't connected to theirs. It's also possible that it only hides its status. Try in the game anyway?", "Try anyway")) { Say("Not joined.", Plain); return; }
            var old = set.Friends.FirstOrDefault(x => x.Host == f.Host && x.Port == f.Port);
            if (old == null) set.Friends.Add(old = f);
            if (s != null) old.Name = s.Name;
            Save();
            box.Text = "";
            await JoinServer(Card(old, s, "Saved", true));
            await FindFriends();
        }

        // The game has no documented way to be started straight into a server, so the address goes on the clipboard.
        async Task JoinServer(FriendCard c)
        {
            await JoinAddress(c.Title, c.F.Host + ":" + c.F.Port);
        }

        async Task JoinAddress(string name, string address)
        {
            if (!GameInstalled()) { Say("Arma Reforger isn't installed on this PC. The install guide has a link to it.", Warn); Go("PageGuide"); return; }
            if (!Copy(address)) return;
            if (!await Ask("Join " + name, "The address " + address + " is copied. In the game:\n\n1. Open Multiplayer.\n2. Choose Direct Join.\n3. Paste the address (Ctrl+V) and join. Type the password if it asks.\n\nIf the server uses mods, the game downloads them first by itself.", "Open the game", "Close")) return;
            OpenLink("steam://rungameid/1874880");
            Say("Opening Arma Reforger. Multiplayer > Direct Join > paste " + address, Good);
        }

        async Task Forget(FriendCard c)
        {
            if (!await Ask("Remove " + c.Title + "?", "It's only removed from your list. You can add it again with its address.", "Remove")) return;
            set.Friends.Remove(c.F);
            Save();
            await FindFriends();
        }

        // ---------- install guide ----------

        public List<GuideStep> Checks()
        {
            bool steamOk = SteamInstalled(), gameOk = GameInstalled(), on = Net.Tailscale() != null, serverOk = ServerExe() != null;
            long free = Getter.Free(home);
            string room = free < 30L << 30 ? " This drive only has " + ModList.Nice(free) + " free." : "";
            return new List<GuideStep>
            {
                new GuideStep { Ok = steamOk, Title = "Steam", Button = "Get it", Command = "url:https://store.steampowered.com/about/",
                    Text = steamOk ? "Installed." : "The store the game comes from. Press Get it, install it, and log in or make a free account." },
                new GuideStep { Ok = gameOk, Title = "Arma Reforger", Button = "Show in Steam", Command = "url:https://store.steampowered.com/app/1874880",
                    Text = gameOk ? "Installed." : "Buy it on Steam, then press Install there. It needs about 28 GB, and mods need more." + room + " Everyone who plays needs their own copy." },
                new GuideStep { Ok = Tail.Installed, Title = "Tailscale", Button = "Get it", Command = "url:https://tailscale.com/download/windows",
                    Text = Tail.Installed ? "Installed." : "Free. It connects your PC to your friends' PCs without touching your router. Install it and make an account." },
                new GuideStep { Ok = on, Title = "Tailscale is on", Text = on ? "Connected. This PC's address is " + Net.Tailscale() + "." : "Click the Tailscale icon near the clock (it can hide behind the small arrow), log in and connect." },
                new GuideStep { Ok = serverOk, HostOnly = true, Title = "Server program (only if you want to host)", Button = "Download", Command = "getserver",
                    Text = serverOk ? "Ready." : "Bohemia's own server, free from Steam. About 9 GB to download and 12 GB on disk. Skip this if you only join friends." }
            };
        }

        void ShowGuide(bool peers = true)
        {
            if (peers) { var _ = ShowReachable(); }
            var steps = Checks();
            string now = string.Join("|", steps.Select(s => s.Ok + s.Text));
            if (now == guideShown) return; // redrawing would make a button vanish while it's being clicked
            guideShown = now;
            Get<ItemsControl>("GuideSteps").ItemsSource = steps;
            var left = steps.Where(s => !s.Ok && !s.HostOnly).ToList();
            Get<TextBlock>("GuideHead").Text = left.Count > 0 ? (left.Count == 1 ? "1 thing left to do" : left.Count + " things left to do") + ". Next: " + left[0].Title
                : steps.All(s => s.Ok) ? "This PC is ready to join and to host" : "This PC is ready to join friends";
        }

        // After accepting an invite, the friend's PC shows up here. That's how you know it worked.
        async Task ShowReachable()
        {
            var peers = await Task.Run(() => { try { return FindPeers(); } catch (Exception) { return new Dictionary<string, string>(); } });
            Get<TextBlock>("GuidePeers").Text = peers.Count == 0 ? "No other PCs are online on your Tailscale right now." : "PCs you can reach right now: " + string.Join(", ", peers.Values.OrderBy(x => x));
        }
        string InviteText()
        {
            string address = active == null ? "(start the server first, then copy this again)" : joinAddress == "" ? "(address not known yet)" : joinAddress;
            return "Join my Arma Reforger server!\n\n"
                + (active == null || running == "tailscale" ? "Do this once: install Tailscale and log in. Then open my invite, log in with the same account, and accept: (paste your Tailscale invite link here)\n\n" : "")
                + "To play:\n" + (active == null || running == "tailscale" ? "- Turn on Tailscale.\n" : "")
                + "- In Arma Reforger, open Multiplayer, then Direct Join.\n- Address: " + address + (joinCode != "" && active != null ? " (or use the join code " + joinCode + ")" : "")
                + (active != null && active.Password != "" ? "\n- Password: " + active.Password : "")
                + (active != null && active.Mods.Count > 0 ? "\n\nThe server uses " + active.Mods.Count + (active.Mods.Count == 1 ? " mod (" : " mods (") + ModList.Nice(active.Mods.Sum(m => m.Size)) + "). The game takes care of that by itself when you join." : "");
        }

        const string ReadMe = "REFORGER SERVER HOST\r\n\r\n1. Unzip this folder somewhere permanent, for example Documents.\r\n2. Open \"Reforger Server Host.exe\".\r\n"
            + "   Windows may say it protected your PC, because it doesn't know this app's maker.\r\n   Only continue (More info, Run anyway) if a friend you trust sent you this.\r\n"
            + "3. Press the question mark on the left for the install guide. It checks what you still need.\r\n4. Press the people icon to join a friend's server.\r\n";

        // Only the program and a short text. Never the settings, because those hold passwords, and never Bohemia's server.
        public static void PackApp(string exe, string file)
        {
            string part = file + ".part";
            try
            {
                using (var zip = ZipFile.Open(part, ZipArchiveMode.Create))
                {
                    zip.CreateEntryFromFile(exe, "Reforger Server Host/Reforger Server Host.exe");
                    using (var w = new StreamWriter(zip.CreateEntry("Reforger Server Host/Read me first.txt").Open())) w.Write(ReadMe);
                }
                if (File.Exists(file)) File.Delete(file); // the save window already asked about replacing it
                File.Move(part, file);
            }
            finally { if (File.Exists(part)) File.Delete(part); }
        }

        async Task SaveAppForFriends()
        {
            var save = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Save the app for your friends", FileName = "Reforger Server Host for friends.zip", Filter = "Zip file|*.zip",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };
            if (save.ShowDialog(Win) != true) return;
            await Task.Run(() => PackApp(Assembly.GetExecutingAssembly().Location, save.FileName));
            Say("Saved " + save.FileName + ". Your settings and passwords are not in it.", Good);
        }
    }
}
