// Window logic for Reforger Server Host. Layout is in Window.xaml, the engine in Core.cs, Rcon.cs, Workshop.cs and Getter.cs.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace RefHost
{
    public class SetupCard : Pic
    {
        public Setup S;
        public string Title { get { return S.ServerName; } }
        public string ScenarioName { get { return S.Scenario.Name; } }
        public string Mode { get { return S.Scenario.Mode; } }
        public string Spots { get { return S.Players + (S.Players == 1 ? " player" : " players"); } }
        public string ModCount { get { return S.Mods.Count == 0 ? "No mods" : S.Mods.Count + (S.Mods.Count == 1 ? " mod" : " mods"); } }
    }

    // A scenario or a Workshop mod on the pick page.
    public class PickCard : Pic
    {
        public Scenario S;         // set when it's one certain scenario
        public WorkshopItem Item;  // set when it comes from the Workshop
        public string Name { get; set; }
        public string Kind { get; set; }
        public string Detail { get; set; }
        public string Button { get; set; }
    }

    public partial class HostWindow
    {
        static readonly Brush Good = Brush("#5BD08A"), Warn = Brush("#F2B84B"), Bad = Brush("#FF7B8A"), Plain = Brush("#D3DDCD");
        static readonly string[] Pages = { "PageHome", "PagePick", "PageEdit", "PageLive", "PageSettings", "PageJoin", "PageGuide" };

        public readonly Window Win;
        public Func<string, bool> AutoAnswer; // set by the self-test in place of a person clicking
        public string UseServer;              // set by the self-test: run this in place of Bohemia's server
        readonly string home, settingsFile;
        readonly Settings set;
        readonly Runner server = new Runner();
        readonly Getter getter;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        readonly DispatcherTimer logTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        readonly DispatcherTimer typing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        Setup draft, active;  // being edited / running now
        string running = "", joinAddress = "", joinCode = ""; // who can join the running server, and what they type
        Rcon rcon;
        Router router;
        TaskCompletionSource<bool> asking;
        bool stopping, polling, busy, closeNow, stalled, cancel, fetching;
        string playersShown = "", lastAnswer = "", problemLine = "", lastLine = "";
        string pickFor = "draft"; // draft, live or mods
        int run, searchRun, page; // run goes up on every start and stop, so late answers from an old run are ignored
        List<PickCard> found = new List<PickCard>();

        static Brush Brush(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
        T Get<T>(string name) where T : class { return (T)Win.FindName(name); }
        FrameworkElement El(string name) { return (FrameworkElement)Win.FindName(name); }
        void Show(string name, bool on) { El(name).Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        void Say(string text, Brush color) { var t = Get<TextBlock>("Status"); t.Text = text; t.Foreground = color; }

        public HostWindow(string homeDir)
        {
            home = homeDir;
            settingsFile = System.IO.Path.Combine(home, "settings.json");
            getter = new Getter(home);
            set = Settings.Load(settingsFile);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))
            using (var r = new StreamReader(s)) // the layout uses classes from this program, whose file name differs in the self-test
                Win = (Window)XamlReader.Parse(r.ReadToEnd().Replace("THISAPP", Assembly.GetExecutingAssembly().GetName().Name));
            Pic.Folder = System.IO.Path.Combine(home, "pictures");
            Pic.Allowed = Agreed;
            WireChrome();
            WireTerms();
            Wire();
            WireFriends();
            ShowSetups();
            Get<ItemsControl>("HomeScenarios").ItemsSource = Own("Quick start");
            ShowBans();
            ShowPlayers(new List<Player>());
            ShowOnline(0);
            Go("PageHome");
            Say(ServerExe() == null ? "To host, get the server program first: open the install guide (question mark on the left)." : "Pick a setup and press Start server.", Plain);
        }

        string ServerExe() { return UseServer ?? (getter.Ready ? getter.Exe : Steam.ServerExe()); }

        // ---------- window frame, pages, questions ----------

        void WireChrome()
        {
            Get<Button>("WinClose").Click += (o, e) => Win.Close();
            Get<Button>("WinMin").Click += (o, e) => Win.WindowState = WindowState.Minimized;
            Get<Button>("WinMax").Click += (o, e) => Win.WindowState = Win.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            // A maximized window without a normal frame hangs over the screen edge by this much.
            Win.StateChanged += (o, e) => El("Root").Margin = new Thickness(Win.WindowState == WindowState.Maximized ? 7 : 0);
            Get<Button>("AskYes").Click += (o, e) => Answer(true);
            Get<Button>("AskNo").Click += (o, e) => Answer(false);
            Win.Closing += OnClosing;
        }

        void Answer(bool yes)
        {
            Show("AskBox", false);
            var a = asking;
            asking = null;
            if (a != null) a.TrySetResult(yes);
        }

        Task<bool> Ask(string title, string text, string yes, string no = "Cancel", string link = null, string linkText = null)
        {
            if (AutoAnswer != null) return Task.FromResult(AutoAnswer(title));
            if (asking != null) Answer(false);
            asking = new TaskCompletionSource<bool>();
            var result = asking.Task;
            Get<TextBlock>("AskTitle").Text = title;
            Get<TextBlock>("AskText").Text = text;
            Get<Button>("AskYes").Content = yes;
            Get<Button>("AskNo").Content = no;
            Get<Button>("AskLink").Content = linkText;
            Get<Button>("AskLink").Tag = "url:" + link;
            Show("AskLink", link != null);
            Show("AskBox", true);
            Get<Button>("AskNo").Focus();
            return result;
        }

        public void Go(string page)
        {
            if (El(page).Visibility != Visibility.Visible) SlideIn(El(page));
            foreach (string p in Pages) Show(p, p == page);
            string nav = page == "PageLive" ? "NavLive" : page == "PageSettings" ? "NavSettings" : page == "PageHome" ? "NavHome" : page == "PageJoin" ? "NavJoin" : page == "PageGuide" ? "NavGuide" : null;
            if (nav != null) Get<RadioButton>(nav).IsChecked = true;
            if (page == "PageGuide") { ShowGuide(); guideTimer.Start(); }
            if (page == "PageJoin") { friendTimer.Start(); var _ = FindFriends(); }
        }

        void Save()
        {
            try { set.Save(settingsFile); }
            catch (Exception ex) { Say("Your changes could not be saved: " + ex.Message, Bad); }
        }

        // ---------- lists ----------

        static List<PickCard> Own(string button)
        {
            return Scenario.Official.Select(s => new PickCard { S = s, Name = s.Name, Kind = s.Mode, Detail = "Comes with the game", Button = button, Preview = s.Preview, Seed = s.Name + s.Mode }).ToList();
        }

        void ShowSetups()
        {
            Get<ItemsControl>("Setups").ItemsSource = set.Setups.Select(s => new SetupCard { S = s, Preview = Scenario.PictureOf(s.Scenario), Seed = s.Scenario.Name + s.Scenario.Mode }).ToList();
            var first = set.Setups.FirstOrDefault();
            Get<TextBlock>("QuickText").Text = first == null ? "Starts with standard settings." : "Starts with the players, password and settings from \"" + first.ServerName + "\", without its mods.";
        }

        void ShowBans()
        {
            Show("BanPart", set.Bans.Count > 0);
            Get<TextBlock>("BanHead").Text = "Banned - " + set.Bans.Count;
            Get<ListBox>("Bans").ItemsSource = set.Bans.ToList();
        }

        void ShowPlayers(List<Player> now)
        {
            Get<TextBlock>("PlayerCount").Text = now.Count.ToString();
            Get<TextBlock>("NoPlayers").Text = now.Count > 0 ? "" : active == null ? "Players show up here while your server runs." : "Nobody has joined yet.";
            // Only redraw on a change, or a button could vanish while it is being clicked.
            string shown = string.Join("|", now.Select(p => p.Number + p.Identity + p.Name));
            if (shown == playersShown) return;
            playersShown = shown;
            Get<ListBox>("Players").ItemsSource = now;
        }

        void ShowOnline(int players)
        {
            bool on = active != null;
            Get<Ellipse>("OnlineDot").Fill = on ? Good : Brush("#5E7058");
            Get<TextBlock>("OnlineText").Text = !on ? "Server off" : players + (players == 1 ? " player online" : " players online");
            Show("StopBar", on);
            Show("LiveOn", on);
            Show("LiveOff", !on);
        }

        // ---------- buttons ----------

        void Wire()
        {
            foreach (var pair in new[] { "NavHome:PageHome", "NavLive:PageLive", "NavJoin:PageJoin", "NavGuide:PageGuide", "NavSettings:PageSettings" })
            {
                var p = pair.Split(':');
                Get<RadioButton>(p[0]).Click += (o, e) => Go(p[1]);
            }
            Win.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (o, e) =>
            {
                var b = e.OriginalSource as ButtonBase;
                if (b == null || !(b.Tag is string)) return;
                try { await Do((string)b.Tag, b.DataContext); }
                catch (Exception ex) { Say("That didn't work: " + ex.Message, Bad); }
            }));

            foreach (string g in new[] { "Setups", "HomeScenarios", "PickList", "Friends" })
            {
                var grid = Get<ItemsControl>(g);
                double want = g == "Setups" ? 270 : 255;
                grid.SizeChanged += (o, e) => { if (e.WidthChanged) grid.Tag = Math.Max(1, (int)(e.NewSize.Width / want)); };
            }
            foreach (string s in new[] { "Slots", "View" }) Get<Slider>(s).ValueChanged += (o, e) => ShowNumbers();

            typing.Tick += async (o, e) => { typing.Stop(); await Search(1); };
            Get<TextBox>("PickSearch").TextChanged += (o, e) => { typing.Stop(); typing.Start(); };
            Get<RadioButton>("PickOwn").Checked += async (o, e) => await Search(1);
            Get<RadioButton>("PickShop").Checked += async (o, e) => await Search(1);

            foreach (var pair in new[] { "ReachTail:tailscale", "ReachNet:internet", "ReachHouse:house" })
            {
                var p = pair.Split(':');
                var b = Get<RadioButton>(p[0]);
                b.IsChecked = set.Reach == p[1];
                b.Click += (o, e) => { set.Reach = p[1]; Save(); ShowReach(); };
            }
            var open = Get<CheckBox>("OpenRouter"); var pub = Get<CheckBox>("PublicList");
            open.IsChecked = set.OpenRouter; pub.IsChecked = set.PublicList;
            open.Click += (o, e) => { set.OpenRouter = open.IsChecked == true; Save(); };
            pub.Click += (o, e) => { set.PublicList = pub.IsChecked == true; Save(); };
            ShowReach();
            Get<TextBlock>("AboutText").Text = "Changes apply the next time you start the server.\n\nPorts: " + set.GamePort + " for the game and " + set.QueryPort + " for the status (both UDP).\nServer program: " + (ServerExe() ?? "not downloaded yet") + "\n\nPictures of the game's scenarios: Bohemia Interactive, from their website.";

            timer.Tick += async (o, e) => await Poll();
            logTimer.Tick += (o, e) => ReadLog();
            server.Line += s => Win.Dispatcher.BeginInvoke(new Action(() => { if (logFile == null) AddLog(s); }));
            server.Exited += c => Win.Dispatcher.BeginInvoke(new Action(ServerEnded));
        }

        void ShowReach()
        {
            Show("NetPart", set.Reach == "internet");
            Get<TextBlock>("ReachText").Text = set.Reach == "tailscale" ? "Friends you shared this PC with on Tailscale, and you. Nothing changes on your router. Best choice for most people."
                : set.Reach == "internet" ? "Anyone with your address. Needs an open router port, and doesn't work with every internet provider."
                : "Only PCs on your home network.";
        }

        public async Task Do(string what, object item)
        {
            var card = item as SetupCard; var pick = item as PickCard; var player = item as Player; var ban = item as Ban; var mod = item as Mod; var friend = item as FriendCard;
            if (what == "agree") { AgreeToTerms(); return; }
            if (what == "quit") { Win.Close(); return; }
            if (!Agreed) { ShowTerms(); return; } // nothing works before that
            if (what.StartsWith("url:https://")) { OpenLink(what.Substring(4)); return; }
            switch (what)
            {
                case "terms": ShowTerms(); break;
                case "closeterms": Show("TermsBox", false); break;
                case "home": Go("PageHome"); break;
                case "join-page": Go("PageJoin"); break;
                case "recheck": ShowGuide(); break;
                case "getserver": await GetServer(); break;
                case "updateserver": await UpdateServer(); break;
                case "stopload": cancel = true; getter.Stop(); break;
                case "copyinvite":
                    if (Copy(InviteText())) Say(active != null && active.Password != "" ? "Invite copied. It has your server password in it, so only send it to friends." : "Invite copied.", Good);
                    break;
                case "copyaddress": if (joinAddress != "" && Copy(joinAddress)) Say("Copied " + joinAddress, Good); break;
                case "copycode": if (joinCode != "" && Copy(joinCode)) Say("Copied " + joinCode, Good); break;
                case "copyadmin": if (Copy("#login " + set.AdminPassword)) Say("Copied. Open the chat in the game, paste it and press Enter.", Good); break;
                case "packapp": await SaveAppForFriends(); break;
                case "joinlink": await JoinPasted(); break;
                case "joinfriend": await JoinServer(friend); break;
                case "forget": await Forget(friend); break;
                case "refreshfriends": await FindFriends(); break;
                case "joinmine": await JoinAddress("your server", joinAddress); break;

                case "new": OpenEditor(new Setup { ServerName = "New setup" }); break;
                case "edit": OpenEditor(card.S.Copy()); break;
                case "delete":
                    if (!await Ask("Delete \"" + card.Title + "\"?", "Only the saved setup goes away.", "Delete")) break;
                    set.Setups.Remove(card.S);
                    Save();
                    ShowSetups();
                    break;
                case "start": await StartOrSwitch(card.S.Copy()); break;
                case "save": if (SaveDraft()) Go("PageHome"); break;
                case "savestart": if (SaveDraft()) await StartOrSwitch(draft.Copy()); break;
                case "back": Go(pickFor == "live" ? "PageLive" : "PageEdit"); break;
                case "pickscenario": OpenPicker("draft"); break;
                case "pickmods": OpenPicker("mods"); break;
                case "switch": OpenPicker("live"); break;
                case "pick": await Pick(pick); break;
                case "more": await Search(page + 1); break;
                case "modpage": OpenLink(Workshop.Site + "/" + mod.Id); break;
                case "removemod":
                    string user = mod.Id == draft.Scenario.ModId ? "The scenario" : ModList.Remove(draft.Mods, mod.Id);
                    if (user != null) Say(user + " needs " + mod.Name + ", so it has to stay.", Warn);
                    ShowMods();
                    break;

                case "stop": await Stop(); break;
                case "kick": await Command("#kick " + player.Number, "Kicked " + player.Name + ". They can join again."); break;
                case "ban":
                    if (await Ask("Ban " + player.Name + "?", "They're removed now and can't join your servers again until you unban them.", "Ban")) await BanPlayer(player);
                    break;
                case "unban":
                    set.Bans.RemoveAll(x => x.Identity == ban.Identity);
                    if (!set.Unban.Contains(ban.Identity)) set.Unban.Add(ban.Identity);
                    Save();
                    ShowBans();
                    await SendUnbans();
                    Say(ban.Name + " can join again.", Plain);
                    break;
            }
        }

        // ---------- setup editor ----------

        int Num(string slider) { return (int)Math.Round(Get<Slider>(slider).Value); }

        void OpenEditor(Setup s)
        {
            draft = s;
            Get<TextBlock>("EditHead").Text = set.Setups.Any(x => x.Id == s.Id) ? "Edit setup" : "New setup";
            Get<TextBox>("ServerName").Text = s.ServerName;
            Get<TextBox>("Password").Text = s.Password;
            Get<Slider>("Slots").Value = s.Players;
            Get<Slider>("View").Value = s.View;
            Get<CheckBox>("ThirdPerson").IsChecked = s.ThirdPerson;
            ShowDraft();
            ShowNumbers();
            Go("PageEdit");
        }

        void ShowDraft()
        {
            var s = draft.Scenario;
            El("EditCard").DataContext = new PickCard { Name = s.Name, Kind = s.Mode, Preview = Scenario.PictureOf(s), Seed = s.Name + s.Mode };
            ShowMods();
        }

        void ShowMods()
        {
            Get<ItemsControl>("Mods").ItemsSource = draft.Mods.OrderBy(m => m.Auto).ToList();
            Get<TextBlock>("ModsHead").Text = draft.Mods.Count == 0 ? "Mods" : "Mods (" + draft.Mods.Count + ", " + ModList.Nice(draft.Mods.Sum(m => m.Size)) + ")";
            Show("NoMods", draft.Mods.Count == 0);
        }

        void ShowNumbers()
        {
            Get<TextBlock>("SlotsText").Text = "Player spots: " + Num("Slots");
            Get<TextBlock>("ViewText").Text = "How far players can see: " + Num("View") + " m";
        }

        bool SaveDraft()
        {
            string name = Get<TextBox>("ServerName").Text.Trim();
            draft.ServerName = name == "" ? "Arma with friends" : name;
            draft.Password = Get<TextBox>("Password").Text.Trim();
            draft.Players = Num("Slots");
            draft.View = Num("View");
            draft.ThirdPerson = Get<CheckBox>("ThirdPerson").IsChecked == true;
            string problem = Config.Check(draft);
            if (problem != null) { Say(problem, Bad); return false; }
            int i = set.Setups.FindIndex(x => x.Id == draft.Id);
            if (i >= 0) set.Setups[i] = draft.Copy(); else set.Setups.Add(draft.Copy());
            Save();
            ShowSetups();
            Say("Saved \"" + draft.ServerName + "\".", Good);
            return true;
        }

        // ---------- picking scenarios and mods ----------

        void OpenPicker(string why)
        {
            pickFor = why;
            Get<TextBlock>("PickHead").Text = why == "mods" ? "Add mods" : why == "live" ? "Change scenario (the server restarts)" : "Pick a scenario";
            Get<Button>("PickBack").Content = why == "mods" ? "Done" : "Back";
            Show("PickKinds", why != "mods");
            Get<TextBox>("PickSearch").Text = "";
            typing.Stop();
            Go("PagePick");
            if (why != "mods" && Get<RadioButton>("PickOwn").IsChecked != true) Get<RadioButton>("PickOwn").IsChecked = true; // this also searches
            else { var _ = Search(1); }
        }

        async Task Search(int wanted)
        {
            int mine = ++searchRun;
            string words = Get<TextBox>("PickSearch").Text;
            bool mods = pickFor == "mods", own = !mods && Get<RadioButton>("PickOwn").IsChecked == true;
            Show("PickMore", false);
            if (own)
            {
                found = Own("Use this").Where(c => words.Split(' ').All(w => (c.Name + " " + c.Kind).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                ShowFound(found.Count == 0 ? "Nothing found. Look under From the Workshop too." : "");
                return;
            }
            if (wanted == 1) { found = new List<PickCard>(); ShowFound("Looking on the Workshop..."); }
            string id = Workshop.IdIn(words), problem = null;
            WorkshopPage got = null;
            try { got = await Task.Run(() => id != null ? new WorkshopPage { Count = 1, Items = { Workshop.Get(id) } } : Workshop.Search(words, !mods, wanted)); }
            catch (WebException) { problem = "The Workshop website didn't answer. Check your internet connection and try again."; }
            catch (IOException ex) { problem = ex.Message; }
            if (mine != searchRun) return; // something newer was typed
            if (problem != null) { ShowFound(problem); return; }
            page = wanted;
            found = found.Concat(got.Items.Where(x => found.All(f => f.Item.Mod.Id != x.Mod.Id)).Select(x => new PickCard
            {
                Item = x, Name = x.Mod.Name, Kind = ModList.Nice(x.Mod.Size), Detail = x.Author == "" ? "Workshop" : "by " + x.Author, Preview = x.Mod.Preview, Seed = x.Mod.Id,
                Button = !mods ? "Use this" : draft.Mods.Any(m => m.Id == x.Mod.Id) ? "Added" : "Add"
            })).ToList();
            ShowFound(found.Count == 0 ? "Nothing found on the Workshop." : "");
            Show("PickMore", id == null && got.Items.Count > 0 && found.Count < got.Count);
        }

        void ShowFound(string note)
        {
            Get<ItemsControl>("PickList").ItemsSource = found.ToList();
            Get<TextBlock>("PickNote").Text = note;
            Show("PickNote", note != "");
        }

        async Task Pick(PickCard c)
        {
            if (c.S != null) { await UseScenario(c.S, c.Item); return; } // also the quick start cards on the first page
            Say("Reading " + c.Name + "...", Plain);
            WorkshopItem item;
            try { item = await Task.Run(() => Workshop.Get(c.Item.Mod.Id)); }
            catch (WebException) { Say("The Workshop website didn't answer. Try again in a moment.", Bad); return; }
            if (pickFor == "mods")
            {
                int before = draft.Mods.Count;
                ModList.Add(draft.Mods, item.Mod, item.Needed);
                int extra = draft.Mods.Count - before - 1;
                Say(extra < 0 ? item.Mod.Name + " is already in the list." : "Added " + item.Mod.Name + (extra > 0 ? " and " + extra + " more it needs." : ".") + " Press Done when you have them all.", Good);
                c = found.FirstOrDefault(x => x == c);
                if (c != null) { c.Button = "Added"; ShowFound(""); }
                ShowMods();
            }
            else if (item.Scenarios.Count == 0) Say(item.Mod.Name + " has no scenario inside. You can still add it under Mods in a setup.", Warn);
            else if (item.Scenarios.Count == 1) await UseScenario(item.Scenarios[0], item);
            else
            {
                searchRun++;
                found = item.Scenarios.Select(s => new PickCard { S = s, Item = item, Name = s.Name, Kind = s.Mode, Detail = "up to " + s.Players + " players", Preview = s.Preview, Seed = s.Id, Button = "Use this" }).ToList();
                Show("PickMore", false);
                ShowFound("");
                Say(item.Mod.Name + " has " + item.Scenarios.Count + " scenarios. Pick one.", Plain);
            }
        }

        async Task UseScenario(Scenario s, WorkshopItem item)
        {
            Mod mod = item == null ? null : item.Mod;
            var needed = item == null ? new List<Mod>() : item.Needed;
            bool picking = El("PagePick").Visibility == Visibility.Visible;
            if (picking && pickFor == "draft")
            {
                draft = draft.On(s, mod, needed);
                ShowDraft();
                Go("PageEdit");
                Say(draft.Mods.Count > 0 && mod != null ? "Picked " + s.Name + ". Its mods were added too." : "Picked " + s.Name + ".", Plain);
                return;
            }
            var from = active ?? set.Setups.FirstOrDefault() ?? new Setup();
            var next = from.Copy();
            if (active == null) { next.Mods.Clear(); next.ServerName = s.Mode + " - " + s.Name; next.Scenario = s; }
            await StartOrSwitch(next.On(s, mod, needed));
        }

        // ---------- Bohemia's server program ----------

        async Task<bool> GetServer()
        {
            if (getter.Ready || busy && fetching) return getter.Ready;
            long free = Getter.Free(home);
            if (free < Getter.SpaceNeeded) { Say("Not enough room: the server needs about 15 GB free, and this drive has " + ModList.Nice(free) + ".", Bad); return false; }
            if (!await Ask("Download Bohemia's server?", "It comes straight from Steam: about 9 GB to download, 12 GB on disk. No Steam login needed.\n\nBy downloading it you accept Bohemia's license. It's for non-commercial use only, and it says not to use the server together with software Bohemia didn't make, which could include this app. Read it first.",
                "I accept, download", "Cancel", Getter.License, "Read the license")) return false;
            bool ok = await Fetch();
            if (ok) Say("The server program is ready. Pick a setup and press Start server.", Good);
            ShowGuide();
            return ok;
        }

        async Task<bool> Fetch()
        {
            fetching = true;
            string problem = null;
            try
            {
                Show("LoadStop", true);
                await Step(0, "Server program", "Asking Steam...");
                await Task.Run(() => getter.Run((text, percent) => Win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!fetching) return;
                    Lights(percent / 20, "#7BE04F");
                    Get<TextBlock>("LoadText").Text = text + (percent > 0 ? " " + percent + "%" : "");
                })), s => Win.Dispatcher.BeginInvoke(new Action(() => AddLog("Steam: " + s)))));
                set.ServerChecked = DateTime.Now;
                Save();
            }
            catch (Exception ex) { problem = ex.Message; }
            fetching = false;
            Show("LoadStop", false);
            if (!busy) HideLoader();
            if (problem != null) Say(problem, Warn);
            return problem == null;
        }

        async Task UpdateServer()
        {
            if (active != null) { Say("Stop your server first, then update.", Warn); return; }
            if (!getter.Ready)
            {
                if (Steam.ServerExe() != null) Say("You installed the server through Steam, so Steam keeps it up to date.", Plain); else await GetServer();
                return;
            }
            if (await Fetch()) Say("The server program is up to date.", Good);
        }

        // ---------- server ----------

        public async Task StartOrSwitch(Setup s)
        {
            if (busy) return;
            busy = true;
            try
            {
                string problem = Config.Check(s);
                if (problem != null) { Say(problem, Bad); return; }
                if (ServerExe() == null && !await GetServer()) return;
                if (active != null)
                {
                    int n = Get<ListBox>("Players").Items.Count;
                    if (!await Ask("Switch to " + s.Scenario.Name + "?", "The server restarts." + (n == 0 ? "" : " Everyone is disconnected and has to join again.") + " The address stays the same.", "Switch")) return;
                    await EndServer();
                }
                await Start(s);
            }
            finally { busy = false; Show("LoadStop", false); HideLoader(); }
        }

        bool PortsFree()
        {
            var used = IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Select(e => e.Port).ToList();
            return !used.Contains(set.GamePort) && !used.Contains(set.QueryPort) && !used.Contains(set.RconPort);
        }

        async Task Start(Setup s)
        {
            string reach = set.Reach, title = s.Scenario.Name;
            if (reach == "tailscale" && Net.Tailscale() == null)
            {
                if (!await Ask("Tailscale is off", "Friends can't reach your server without it. Turn it on and start again, or start a server for this house only.", "House only")) { await Leave(); Say("Turn on Tailscale, then press Start server again.", Warn); return; }
                reach = "house";
            }
            var lan = Net.Lan();
            // The game's online service passes on exactly one address, so the server has to be told the one players will use.
            string address = reach == "tailscale" ? Net.Tailscale().ToString() : reach == "house" ? (lan == null ? "127.0.0.1" : lan.ToString()) : "";
            string failed = null;
            cancel = false;
            try
            {
                if (UseServer == null && getter.Ready && DateTime.Now - set.ServerChecked > TimeSpan.FromHours(20))
                {
                    await Step(0, title, "Checking for a newer server...");
                    await Fetch(); // no luck: carry on with the version that's here
                    if (cancel) { await Leave(); Say("Not started.", Plain); return; }
                }
                await Step(1, title, "Checking ports and firewall...");
                if (!PortsFree()) failed = "Another program is using port " + set.GamePort + ", " + set.QueryPort + " or " + set.RconPort + ". Is another server already running?";
                string exe = ServerExe();
                if (failed == null && !await Task.Run(() => Firewall.Allowed(exe, set.GamePort, set.QueryPort))
                    && await Ask("Let friends through the firewall?", "Windows blocks other PCs until you allow the server. It will ask for permission next. Only the server's two player ports are opened.", "Allow", "Not now"))
                    await Task.Run(() => Firewall.Allow(exe, set.GamePort, set.QueryPort));
                if (failed == null)
                {
                    await Step(2, title, "Writing the orders...");
                    Get<TextBox>("Log").Clear();
                    problemLine = lastLine = joinCode = "";
                    string config = System.IO.Path.Combine(home, "server-config.json"), profile = System.IO.Path.Combine(home, "profile");
                    Directory.CreateDirectory(profile);
                    File.WriteAllText(config, Config.Json(set, s, address), new UTF8Encoding(false));
                    stopping = false;
                    logFile = null; logRead = 0; logSince = DateTime.UtcNow.AddSeconds(-2);
                    logTimer.Start();
                    server.Start(exe, Config.Arguments(config, profile), System.IO.Path.GetDirectoryName(exe));
                    await Step(3, title, s.Mods.Count > 0 ? "Deploying. New mods are downloaded first, so this can take a while..." : "Deploying the server...");
                    Show("LoadStop", true);
                    rcon = new Rcon(set.RconPort);
                    bool? ok = null;
                    while (ok == null && server.Running && !cancel)
                    {
                        ok = await Task.Run(() => rcon.Login(set.RconPassword, 1000));
                        if (ok == null) await Task.Delay(300);
                    }
                    Show("LoadStop", false);
                    if (cancel) failed = "Start cancelled.";
                    else if (ok == null) failed = "The server stopped while starting. " + Why();
                    else if (ok == false) failed = "The server didn't accept this app's control password.";
                }
            }
            catch (Exception ex) { failed = "Could not start the server: " + ex.Message; } // file access, or the exe being blocked
            if (failed != null)
            {
                await EndServer();
                await Leave();
                Say(failed, cancel ? Plain : Bad);
                return;
            }
            run++;
            active = s;
            running = reach;
            joinAddress = address == "" ? "" : address + ":" + set.GamePort;
            await SendUnbans();
            ShowLive();
            Go("PageLive");
            timer.Start();
            await Done("Your server is live.");
            Say("Server is running. Keep this window open.", Good);
            await Poll();
            await ShareOnline(run);
        }

        // The server holds back what it prints, but its log file is up to date. So that is read, a bit at a time.
        string logFile;
        long logRead;
        DateTime logSince;
        void ReadLog()
        {
            try
            {
                if (logFile == null)
                {
                    var logs = new DirectoryInfo(System.IO.Path.Combine(home, "profile", "logs"));
                    if (!logs.Exists) return;
                    var f = logs.GetFiles("console.log", SearchOption.AllDirectories).Where(x => x.CreationTimeUtc > logSince).OrderByDescending(x => x.CreationTimeUtc).FirstOrDefault();
                    if (f == null) return;
                    logFile = f.FullName;
                }
                using (var s = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    s.Position = logRead;
                    var m = new MemoryStream();
                    s.CopyTo(m);
                    var data = m.ToArray();
                    int whole = Array.LastIndexOf(data, (byte)10) + 1; // half a line waits for the next time
                    logRead += whole;
                    foreach (string line in Encoding.UTF8.GetString(data, 0, whole).Split('\n')) AddLog(Regex.Replace(line.TrimEnd(), @"^\d\d:\d\d:\d\d\.\d+ ", ""));
                }
            }
            catch (IOException) { } // next time
        }

        string Why()
        {
            ReadLog();
            if (problemLine.Contains("mission header")) return "It doesn't know this scenario. A mod it needs may be missing or out of date.";
            string s = problemLine != "" ? problemLine : lastLine;
            return s == "" ? "" : "Its message: " + s;
        }

        void ShowLive()
        {
            ShowOnline(0);
            ShowCode();
            var s = active.Scenario;
            Get<TextBlock>("LiveName").Text = active.ServerName;
            El("LiveCard").DataContext = new PickCard { Name = s.Name, Kind = s.Mode, Preview = Scenario.PictureOf(s), Seed = s.Name + s.Mode };
            Get<TextBlock>("AddressLabel").Text = running == "tailscale" ? "Address for friends on your Tailscale" : running == "house" ? "Address for people in your house" : "Address for friends on the internet";
            Get<TextBox>("JoinAddress").Text = joinAddress;
            Get<TextBox>("AdminText").Text = "#login " + set.AdminPassword;
            Get<TextBlock>("NeedText").Text = (active.Password == "" ? "No password: anyone who can reach this address can join." : "Password: " + active.Password)
                + "\n\n" + (active.Mods.Count == 0 ? "No mods. Friends only need the game." : "Friends' games download " + (active.Mods.Count == 1 ? "this mod" : "these " + active.Mods.Count + " mods") + " when they join (" + ModList.Nice(active.Mods.Sum(m => m.Size)) + "):\n- " + string.Join("\n- ", active.Mods.Select(m => m.Name)));
        }

        void ShowCode() { Get<TextBox>("JoinCode").Text = joinCode; Show("CodePart", joinCode != ""); }

        void NetSay(string text, Brush color) { var t = Get<TextBlock>("NetText"); t.Text = text; t.Foreground = color; }

        // Says whether friends can get in, and opens the router port when asked to.
        async Task ShareOnline(int myRun)
        {
            if (running == "tailscale") { NetSay("Works for you, and for friends who accepted your Tailscale share and have Tailscale turned on. Not for others.", Good); return; }
            if (running == "house") { NetSay("Only PCs on your home network can join. For friends elsewhere, choose Tailscale in Settings and start again.", Plain); return; }
            NetSay("Checking your internet connection...", Plain);
            var lan = Net.Lan();
            bool open = set.OpenRouter, opened = false;
            Router r = null;
            IPAddress outside = null, shown = null;
            try
            {
                await Task.Run(() =>
                {
                    shown = Net.PublicIp();
                    if (!open) return;
                    r = Router.Find(lan);
                    if (r == null) return;
                    outside = r.ExternalIp();
                    opened = r.Open(set.GamePort, "UDP") & r.Open(set.QueryPort, "UDP");
                });
            }
            catch (Exception ex) { AddLog("Network check failed: " + ex.Message); }
            if (myRun != run) // stopped or restarted while we were asking
            {
                if (r != null && active == null) await Task.Run(() => ClosePorts(r));
                return;
            }
            router = r;
            var ip = shown ?? outside;
            if (ip == null) { NetSay("Could not reach the internet.", Warn); return; }
            joinAddress = ip + ":" + set.GamePort;
            Get<TextBox>("JoinAddress").Text = joinAddress;
            string ports = set.GamePort + " and " + set.QueryPort + " (UDP)";
            bool twoRouters = outside != null && Net.IsPrivate(outside) && !Net.IsProviderShared(outside);
            bool shared = outside != null && !twoRouters && (Net.IsPrivate(outside) || (shown != null && !outside.Equals(shown)));
            if (twoRouters) NetSay("You have two routers in a row, so friends can't get in until the first one lets them through. In the settings of the router your internet company gave you, forward ports " + ports + " to " + outside + (opened ? "." : ", and on your own router forward the same ports to " + lan + ".") + " Or choose Tailscale in Settings.", Warn);
            else if (shared) NetSay("This address won't work: your internet provider shares one address between homes. Choose Tailscale in Settings.", Warn);
            else if (opened) NetSay("Router ports are open. Ask a friend to try, because this PC can't test it from outside.", Good);
            else NetSay((open ? "Your router didn't open the ports by itself. " : "Automatic ports are off. ") + "In your router settings, forward ports " + ports + " to " + lan + ". Or choose Tailscale in Settings.", Warn);
        }

        void ClosePorts(Router r) { r.Close(set.GamePort, "UDP"); r.Close(set.QueryPort, "UDP"); }

        async Task Poll()
        {
            if (polling || active == null || !server.Running) return;
            polling = true;
            int mine = run;
            try
            {
                string a = await Send(mine, "#players");
                if (mine != run) return;
                if (a == null) // maybe the server dropped us: log in again
                {
                    var r = rcon;
                    if (await Task.Run(() => r.Login(set.RconPassword, 1500)) == true) a = await Send(mine, "#players");
                    if (mine != run) return;
                }
                if (a == null) { if (!stalled) Say("The server is not answering right now. Trying again...", Warn); stalled = true; return; }
                if (stalled) { stalled = false; Say("The server is answering again.", Good); }
                if (a != lastAnswer) { lastAnswer = a; AddLog("Player list: " + a.Trim().Replace("\n", "\n    ")); }
                var now = Player.Read(a);
                ShowPlayers(now);
                ShowOnline(now.Count);
                foreach (var p in now.Where(p => set.Bans.Any(b => b.Identity == p.Identity))) await Send(mine, "#ban create " + p.Identity + " 0"); // the server forgot this ban
            }
            finally { polling = false; }
        }

        async Task<string> Send(int mine, string command)
        {
            var r = rcon;
            if (r == null || mine != run) return null;
            try { return await Task.Run(() => r.Command(command)); }
            catch (ObjectDisposedException) { return null; } // stopped meanwhile
        }

        async Task Command(string command, string done)
        {
            string a = await Send(run, command);
            AddLog("> " + command + (string.IsNullOrWhiteSpace(a) ? "" : "\n    " + a.Trim()));
            bool no = a == null || Regex.IsMatch(a, "not found|unknown command|failed|error", RegexOptions.IgnoreCase);
            Say(a == null ? "The server didn't answer. Try again." : no ? "That didn't work. The server says: " + a.Trim() : done, no ? Bad : Plain);
            await Poll();
        }

        async Task BanPlayer(Player p)
        {
            // Bohemia's lasting ID keeps the ban working later. Without one, the server can still ban by today's number.
            bool lasting = Player.IsIdentity(p.Identity);
            if (lasting && set.Bans.All(x => x.Identity != p.Identity))
            {
                set.Bans.Add(new Ban { Identity = p.Identity, Name = p.Name });
                set.Unban.Remove(p.Identity);
                Save();
                ShowBans();
            }
            await Command("#ban create " + (lasting ? p.Identity : p.Number) + " 0", "Banned " + p.Name + "." + (lasting ? "" : " Their ID wasn't shown, so you can only undo this in the game."));
        }

        async Task SendUnbans()
        {
            foreach (string id in set.Unban.ToList())
            {
                string a = await Send(run, "#ban remove " + id);
                if (a == null) return; // not running: at the next start
                AddLog("> #ban remove " + id + "\n    " + a.Trim());
                set.Unban.Remove(id);
                Save();
            }
        }

        void AddLog(string line)
        {
            if (line.Trim() == "") return;
            // Bohemia's server writes hundreds of technical lines, with harmless errors in between. Only these kinds say something useful.
            // All of it is still in the profile\logs folder.
            var kind = Regex.Match(line, @"^\s*([A-Z_]+)\s*(\([A-Z]\))?\s*:");
            bool wrong = Regex.IsMatch(line, @"Unable to |is not valid|not a valid|JSON.*(invalid|error)", RegexOptions.IgnoreCase) || kind.Groups[1].Value == "BACKEND" && kind.Groups[2].Value == "(E)";
            if (wrong && problemLine == "") problemLine = line.Trim(); // the first one is the cause, the rest follows from it
            if (kind.Success && !wrong && !Regex.IsMatch(kind.Groups[1].Value, "^(BACKEND|NETWORK|PLATFORM|DEFAULT)$") || line.Contains("Game Command: #players") || line.Contains("Process Command: #players")) return;
            lastLine = line.Trim();
            var code = Regex.Match(line, @"Direct Join Code:\s*(\d+)");
            if (code.Success) { joinCode = code.Groups[1].Value; if (active != null) ShowCode(); }
            var mod = Regex.Match(line, @"Addon Download started \w+ - (.+)$");
            if (mod.Success && loaderUp && active == null) Get<TextBlock>("LoadText").Text = "Downloading a mod: " + mod.Groups[1].Value.Trim();
            var log = Get<TextBox>("Log");
            if (log.Text.Length > 60000) log.Text = log.Text.Substring(30000);
            log.AppendText(line + "\r\n");
            log.ScrollToEnd();
        }

        // Ends the program only. The router ports stay open, because a restart needs them again.
        async Task EndServer()
        {
            stopping = true;
            run++;
            timer.Stop();
            logTimer.Stop();
            var r = rcon;
            rcon = null;
            await Task.Run(() =>
            {
                // Asking nicely first lets the server save and tell Bohemia it's gone.
                if (r != null && server.Running && active != null) { r.Command("#shutdown"); server.Wait(12000); }
                server.Stop();
                if (r != null) r.Dispose();
            });
        }

        async Task Leave()
        {
            active = null;
            joinAddress = running = lastAnswer = "";
            stalled = false;
            var r = router;
            router = null;
            ShowPlayers(new List<Player>());
            ShowOnline(0);
            if (r != null) await Task.Run(() => ClosePorts(r));
        }

        public async Task Stop()
        {
            if (active == null) return;
            Say("Stopping...", Plain);
            await EndServer();
            await Leave();
            Say("Server stopped.", Plain);
        }

        async void ServerEnded()
        {
            if (stopping || active == null || server.Running) return; // we stopped it, or Start() is reporting the failure
            string why = Why();
            await EndServer();
            await Leave();
            Say("The server stopped by itself. " + why, Bad);
        }

        async void OnClosing(object o, CancelEventArgs e)
        {
            if (!closeNow && active != null)
            {
                e.Cancel = true;
                if (!await Ask("Stop the server?", "Closing this window stops the server for everyone.", "Stop and close")) return;
                await Stop();
                closeNow = true;
                Win.Close();
                return;
            }
            getter.Stop(); // a download carries on next time
            server.Stop();
        }
    }

    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            using (var one = new Mutex(false, "ReforgerServerHost.SingleWindow"))
            {
                bool first;
                try { first = one.WaitOne(0); }
                catch (AbandonedMutexException) { first = true; }
                if (!first) { MessageBox.Show("Reforger Server Host is already open.", "Reforger Server Host"); return; }
                string home = System.IO.Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                new Application().Run(new HostWindow(home).Win);
            }
        }
    }
}
