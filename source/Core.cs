// Engine for Reforger Server Host: saved setups, the server's JSON config, running the server, and the firewall rule.
// C# 5 only: this is compiled with the csc.exe that ships with Windows.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace RefHost
{
    // A mission the server can run. Id is what the server calls it, like {ECC61978EDCC2B5A}Missions/23_Campaign.conf
    public class Scenario
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Mode { get; set; }
        public string Preview { get; set; } // picture address on the Workshop, or null
        public string ModId { get; set; }   // the Workshop mod it is in, or null when it comes with the game
        public int Players { get; set; }

        static Scenario Own(string id, string name, string mode, string picture) { return new Scenario { Id = id, Name = name, Mode = mode, Preview = Pictures + picture }; }

        // Bohemia's own screenshots from the news on their website. Loaded from there, never packed with the app.
        // They show the place where there is one, and otherwise something that fits.
        const string Pictures = "https://cms-cdn.bistudio.com/cms-static--reforger/images/";

        // Setups saved by an older version don't have a picture yet.
        public static string PictureOf(Scenario s) { var own = Official.FirstOrDefault(x => x.Id == s.Id); return own != null ? own.Preview : s.Preview; }

        // Exactly as Bohemia's server 1.9 lists them with -listScenarios. Left out: training, single-player missions and the Rally DLC.
        public static readonly List<Scenario> Official = new List<Scenario>
        {
            Own("{59AD59368755F41A}Missions/21_GM_Eden.conf", "Everon", "Game Master", "4d286de4-ac8e-450c-95e7-ce0f2785900c-1.2_Release_Screenshot_1_AI_Driving.jpg"),
            Own("{2BBBE828037C6F4B}Missions/22_GM_Arland.conf", "Arland", "Game Master", "d0c76936-1c61-439c-986a-712e5803c464-5a.jpg"),
            Own("{F45C6C15D31252E6}Missions/27_GM_Cain.conf", "Kolguyev", "Game Master", "dee7d846-2007-4d27-9e1b-bd50304dc6ae-kol-blog-4.jpg"),
            Own("{DFAC5FABD11F2390}Missions/26_CombatOpsEveron.conf", "Everon", "Combat Ops (co-op)", "38aa0ccd-fd58-4835-977f-472b7ef4ae12-1.2_Release_Screenshot_4_Bayonet_Gloves.jpg"),
            Own("{DAA03C6E6099D50F}Missions/24_CombatOps.conf", "Arland", "Combat Ops (co-op)", "ea087cd5-3c2b-41e9-8db7-55c37000f3c2-boot_camp_2.jpg"),
            Own("{CB347F2F10065C9C}Missions/CombatOpsCain.conf", "Kolguyev", "Combat Ops (co-op)", "4580033e-072a-42d1-8ff9-e0de0074f071-kol-blog-1.jpg"),
            Own("{ECC61978EDCC2B5A}Missions/23_Campaign.conf", "Everon", "Conflict", "5134f68f-1f3d-4aa7-ada0-a93f46279406-AR_11_Release_03_Church_Battle_full.jpg"),
            Own("{C700DB41F0C546E1}Missions/23_Campaign_NorthCentral.conf", "Northern Everon", "Conflict", "815091a8-691e-4102-9cd5-960d110bae4f-boot_camp_1.jpg"),
            Own("{28802845ADA64D52}Missions/23_Campaign_SWCoast.conf", "Southern Everon", "Conflict", "d966caa6-acc0-4ec2-afce-b9e24172657c-01.jpg"),
            Own("{94992A3D7CE4FF8A}Missions/23_Campaign_Western.conf", "Western Everon", "Conflict", "831b0866-f078-4f0a-9364-57ef4105ec7f-4.jpg"),
            Own("{FDE33AFE2ED7875B}Missions/23_Campaign_Montignac.conf", "Montignac", "Conflict", "9a64f24e-128c-4507-a5dc-4cf590ff3868-MSAR.jpg"),
            Own("{C41618FD18E9D714}Missions/23_Campaign_Arland.conf", "Arland", "Conflict", "aa99b90c-e026-45af-ad36-124771964ac8-2.jpg"),
            Own("{0220741028718E7F}Missions/23_Campaign_HQC_Everon.conf", "Everon", "Conflict: HQ Commander", "a6eae347-b4f6-4801-847f-8e85cb214fa0-HQC.jpg"),
            Own("{68D1240A11492545}Missions/23_Campaign_HQC_Arland.conf", "Arland", "Conflict: HQ Commander", "329ea35c-365d-40df-b131-bca0eaf01162-Logistics.jpg"),
            Own("{BB5345C22DD2B655}Missions/23_Campaign_HQC_Cain.conf", "Kolguyev", "Conflict: HQ Commander", "983d5f1e-87c8-41cb-b3d5-39c4c10e6c61-kol-2.jpg"),
            Own("{3F2E005F43DBD2F8}Missions/CAH_Briars_Coast.conf", "Briars", "Capture & Hold", "d8b1f1a9-c2a8-41c2-82b2-6434f337eb86-opsec.jpg"),
            Own("{F1A1BEA67132113E}Missions/CAH_Castle.conf", "Montfort Castle", "Capture & Hold", "046a22ef-f643-46d0-9333-610798c411a5-AR_Conflict_Scenario_Winter.png"),
            Own("{589945FB9FA7B97D}Missions/CAH_Concrete_Plant.conf", "Concrete Plant", "Capture & Hold", "0319339f-4fb9-4bc1-862b-edbe1ae7137d-Contact_16x10.jpg"),
            Own("{9405201CBD22A30C}Missions/CAH_Factory.conf", "Almara Factory", "Capture & Hold", "be27572c-159d-4369-b8f7-d9970f475fbe-kol-blog-3.jpg"),
            Own("{1CD06B409C6FAE56}Missions/CAH_Forest.conf", "Simon's Wood", "Capture & Hold", "ed1dbe34-12f2-4479-9dfb-b88d8b406fd1-AR_11_Release_08_US_Soldiers_in_Forest_full.jpg"),
            Own("{7C491B1FCC0FF0E1}Missions/CAH_LeMoule.conf", "Le Moule", "Capture & Hold", "4d1c15c3-6fb6-4c43-8480-689510a108f5-02.jpg"),
            Own("{6EA2E454519E5869}Missions/CAH_Military_Base.conf", "Camp Blake", "Capture & Hold", "dfbc58fe-3f26-431a-b729-a16beeeacd3e-boot_camp_3.jpg"),
            Own("{2B4183DF23E88249}Missions/CAH_Morton.conf", "Morton", "Capture & Hold", "21311a90-0f37-401f-8c41-7c8458ba1152-AR_11_Release_04_Corn_Field_Civilian_full.jpg")
        };
    }

    public class Mod
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public long Size { get; set; }
        public string Preview { get; set; }
        public bool Auto { get; set; }                  // came along because another mod needs it
        public List<string> Needs = new List<string>(); // every mod this one needs
        public string SizeText { get { return ModList.Nice(Size) + (Auto ? "  |  needed by another mod" : ""); } }
    }

    // Keeps a setup's mods complete: a mod always brings what it needs, and takes it away again.
    public static class ModList
    {
        public static void Add(List<Mod> list, Mod mod, IEnumerable<Mod> needed)
        {
            var old = list.FirstOrDefault(m => m.Id == mod.Id);
            if (old != null) old.Auto = false; else list.Add(mod);
            foreach (var n in needed) if (list.All(m => m.Id != n.Id)) { n.Auto = true; list.Add(n); }
        }

        // Returns the name of a mod that still needs it, or null when it's gone.
        public static string Remove(List<Mod> list, string id)
        {
            var user = list.FirstOrDefault(m => m.Id != id && !m.Auto && m.Needs.Contains(id));
            if (user != null) return user.Name;
            list.RemoveAll(m => m.Id == id);
            list.RemoveAll(m => m.Auto && !list.Any(x => !x.Auto && x.Needs.Contains(m.Id)));
            return null;
        }

        public static string Nice(long bytes)
        {
            return bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0") + " GB" : bytes >= 1 << 20 ? (bytes >> 20) + " MB" : Math.Max(1, bytes >> 10) + " KB";
        }
    }

    // One saved favorite: everything needed to start a server. The name is also the server name.
    public class Setup
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string ServerName = "Arma with friends";
        public string Password = "";
        public Scenario Scenario = RefHost.Scenario.Official[0];
        public List<Mod> Mods = new List<Mod>();
        public int Players = 8;
        public int View = 1600;          // metres
        public bool ThirdPerson = true;

        public Setup Copy()
        {
            var js = new JavaScriptSerializer();
            return js.Deserialize<Setup>(js.Serialize(this));
        }

        // The same setup with another scenario. The old scenario's own mod goes, other picked mods stay.
        public Setup On(Scenario s, Mod mod, List<Mod> needed)
        {
            var c = Copy();
            string old = c.Scenario.ModId;
            c.Scenario = s;
            if (old != null && old != s.ModId) ModList.Remove(c.Mods, old);
            if (mod != null) ModList.Add(c.Mods, mod, needed);
            return c;
        }
    }

    public class Ban
    {
        public string Identity { get; set; }
        public string Name { get; set; }
    }

    public class Friend
    {
        public string Name = "";
        public string Host = "";
        public int Port = 2001;
        public int QueryPort = 17777;
    }

    public class Settings
    {
        public string AdminPassword = "", RconPassword = "";
        public string Reach = "tailscale"; // who can join: tailscale, internet or house
        public bool PublicList = false, OpenRouter = true;
        public int GamePort = 2001, QueryPort = 17777, RconPort = 19999;
        public string Bind = "";           // empty listens on every network; the self-test keeps it on this PC
        public List<Setup> Setups = null;
        public List<Ban> Bans = new List<Ban>();
        public List<string> Unban = new List<string>(); // unbanned while the server was off: told to the server at the next start
        public List<Friend> Friends = new List<Friend>();
        public int TermsAgreed = 0;
        public string TermsAgreedOn = "";
        public DateTime ServerChecked = DateTime.MinValue; // last time Steam was asked for a newer server

        public static Settings Load(string file)
        {
            Settings s = null;
            try { if (File.Exists(file)) s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(file)); }
            catch (Exception) { File.Copy(file, file + ".bad", true); } // unreadable settings: keep a copy and start from defaults
            if (s == null) s = new Settings();
            if (s.Setups == null)
                s.Setups = new List<Setup>
                {
                    new Setup { ServerName = "Game Master night", Scenario = Scenario.Official[0] },
                    new Setup { ServerName = "Combat Ops with friends", Scenario = Scenario.Official.First(x => x.Id.Contains("26_CombatOpsEveron")) }
                };
            s.Bans = s.Bans ?? new List<Ban>(); s.Unban = s.Unban ?? new List<string>(); s.Friends = s.Friends ?? new List<Friend>();
            if (string.IsNullOrEmpty(s.AdminPassword)) s.AdminPassword = Secret(8);
            if (string.IsNullOrEmpty(s.RconPassword)) s.RconPassword = Secret(24);
            return s;
        }

        static string Secret(int length)
        {
            const string letters = "abcdefghjkmnpqrstuvwxyz23456789"; // no look-alikes, because the admin password is typed by hand
            var b = new byte[length];
            using (var r = System.Security.Cryptography.RandomNumberGenerator.Create()) r.GetBytes(b);
            return new string(b.Select(x => letters[x % letters.Length]).ToArray());
        }

        // Written to a second file first, so a crash can't leave half a settings file.
        public void Save(string file)
        {
            File.WriteAllText(file + ".new", new JavaScriptSerializer().Serialize(this));
            if (File.Exists(file)) File.Replace(file + ".new", file, null); else File.Move(file + ".new", file);
        }
    }

    public static class Steam
    {
        static IEnumerable<string> Libraries()
        {
            string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (steam == null) yield break;
            steam = steam.Replace('/', '\\');
            yield return steam;
            string vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (!File.Exists(vdf)) yield break;
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")) yield return m.Groups[1].Value.Replace(@"\\", @"\");
        }

        public static bool Installed
        {
            get
            {
                string dir = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir.Replace('/', '\\'), "steam.exe"));
            }
        }

        public static bool Has(int app) { return Libraries().Any(l => File.Exists(Path.Combine(l, @"steamapps\appmanifest_" + app + ".acf"))); }

        // The server tool, when it was installed through Steam itself.
        public static string ServerExe()
        {
            return Libraries().Select(l => Path.Combine(l, @"steamapps\common\Arma Reforger Server\ArmaReforgerServer.exe")).FirstOrDefault(File.Exists);
        }
    }

    public static class Config
    {
        // Returns a plain-language problem, or null when the choices work.
        public static string Check(Setup s)
        {
            if (s.Scenario == null || string.IsNullOrEmpty(s.Scenario.Id)) return "Pick a scenario first.";
            if (s.ServerName.Trim() == "") return "Give the server a name.";
            if (Regex.IsMatch(s.Password, @"\s")) return "The password can't have spaces in it.";
            if (s.Scenario.ModId != null && s.Mods.All(m => m.Id != s.Scenario.ModId)) return "This scenario comes from a mod that isn't in the mod list. Pick the scenario again.";
            return null;
        }

        // address: what players type to join. Empty lets the server find this home's internet address by itself.
        public static string Json(Settings g, Setup s, string address)
        {
            var game = new Dictionary<string, object>
            {
                { "name", s.ServerName.Trim() },
                { "password", s.Password },
                { "passwordAdmin", g.AdminPassword },
                { "scenarioId", s.Scenario.Id },
                { "maxPlayers", s.Players },
                { "visible", g.PublicList && g.Reach == "internet" },
                { "crossPlatform", false },
                { "gameProperties", new Dictionary<string, object> { { "serverMaxViewDistance", s.View }, { "networkViewDistance", Math.Min(s.View, 1500) }, { "disableThirdPerson", !s.ThirdPerson }, { "fastValidation", true }, { "battlEye", true } } },
                // No version: the server then takes the newest one, which is also what players get.
                { "mods", s.Mods.Select(m => new Dictionary<string, object> { { "modId", m.Id }, { "name", m.Name } }).ToList() }
            };
            var root = new Dictionary<string, object>
            {
                { "bindAddress", g.Bind }, { "bindPort", g.GamePort },
                { "publicAddress", address }, { "publicPort", g.GamePort },
                { "a2s", new Dictionary<string, object> { { "address", g.Bind == "" ? "0.0.0.0" : g.Bind }, { "port", g.QueryPort } } },
                // The control channel only listens on this PC, so nobody else can even try its password.
                { "rcon", new Dictionary<string, object> { { "address", "127.0.0.1" }, { "port", g.RconPort }, { "password", g.RconPassword }, { "permission", "admin" }, { "maxClients", 2 } } },
                { "game", game }
            };
            return new JavaScriptSerializer().Serialize(root);
        }

        public static string Arguments(string configFile, string profile)
        {
            return "-config \"" + configFile + "\" -profile \"" + profile + "\" -maxFPS 60";
        }
    }

    // Runs a program and passes on what it prints. The job object makes Windows stop it if this app dies, so it can't be left behind.
    public class Runner
    {
        Process proc;
        IntPtr job = IntPtr.Zero;
        public event Action<string> Line;
        public event Action<int> Exited;

        public bool Running { get { return proc != null && !proc.HasExited; } }
        public int ExitCode { get { return proc != null && proc.HasExited ? proc.ExitCode : -1; } }

        public void Start(string exe, string args, string dir)
        {
            var p = new Process();
            p.StartInfo = new ProcessStartInfo(exe, args)
            {
                WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            DataReceivedEventHandler onLine = (o, e) => { var h = Line; if (e.Data != null && h != null) h(e.Data); };
            p.OutputDataReceived += onLine;
            p.ErrorDataReceived += onLine;
            p.EnableRaisingEvents = true;
            p.Exited += (o, e) => { var h = Exited; if (h != null) h(p.ExitCode); };
            p.Start();
            proc = p;
            if (job == IntPtr.Zero) job = Native.KillOnCloseJob();
            Native.AssignProcessToJobObject(job, p.Handle);
            p.StandardInput.Close(); // nobody is there to answer questions
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }

        public bool Wait(int ms) { return proc == null || proc.WaitForExit(ms); }

        public void Stop()
        {
            if (!Running) return;
            try { proc.Kill(); proc.WaitForExit(5000); }
            catch (InvalidOperationException) { } // it ended by itself in between
        }
    }

    public static class Firewall
    {
        // True when Windows lets other PCs reach the server on every network type in use. Tailscale can count as another type than home.
        public static bool Allowed(string exe, int gamePort, int queryPort)
        {
            dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
            int profile = policy.CurrentProfileTypes, game = 0, query = 0;
            foreach (dynamic r in policy.Rules)
            {
                string app = r.ApplicationName as string;
                if (app == null || !string.Equals(app, exe, StringComparison.OrdinalIgnoreCase)) continue;
                if (!(bool)r.Enabled || (int)r.Direction != 1 || ((int)r.Profiles & profile) == 0) continue;
                if ((int)r.Action == 0) return false; // a block rule always wins
                string ports = r.LocalPorts as string;
                if ((int)r.Protocol != 17 || ports == null) continue;
                var open = ports.Split(',');
                if (open.Contains(gamePort.ToString())) game |= (int)r.Profiles;
                if (open.Contains(queryPort.ToString())) query |= (int)r.Profiles;
            }
            return (game & query & profile) == profile;
        }

        // Shows the Windows admin prompt. Opens only the two ports players use, and only for the server program.
        public static bool Allow(string exe, int gamePort, int queryPort)
        {
            string q = "\"" + exe + "\"";
            var si = new ProcessStartInfo("cmd.exe", "/c \"netsh advfirewall firewall delete rule name=all program=" + q
                + " & netsh advfirewall firewall add rule name=\"Reforger Server Host\" dir=in action=allow program=" + q
                + " enable=yes profile=any protocol=UDP localport=" + gamePort + "," + queryPort + "\"")
            { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
            try { using (var p = Process.Start(si)) { p.WaitForExit(20000); } }
            catch (System.ComponentModel.Win32Exception) { return false; } // the user said no
            return Allowed(exe, gamePort, queryPort);
        }
    }
}
