// Gets Bohemia's server program with SteamCMD, Valve's own download tool. No Steam account is needed for it.
// The server is never packed with this app: its license doesn't allow passing it on.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace RefHost
{
    public class Getter
    {
        public const string SteamCmdUrl = "https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip";
        public const string License = "https://store.steampowered.com/eula/1874900_eula_1";
        public const long SpaceNeeded = 15000000000;

        readonly string cmdDir, serverDir;
        public string Exe { get { return Path.Combine(serverDir, "ArmaReforgerServer.exe"); } }
        volatile bool stop;
        Runner run;

        public Getter(string home) { cmdDir = Path.Combine(home, "steamcmd"); serverDir = Path.Combine(home, "server"); }

        // A file marks a finished download, because the .exe can be there before the rest is.
        string DoneFile { get { return Path.Combine(serverDir, "download-complete.txt"); } }
        public bool Ready { get { return File.Exists(Exe) && File.Exists(DoneFile); } }

        public static long Free(string dir) { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))).AvailableFreeSpace; }

        public void Stop() { stop = true; var r = run; if (r != null) r.Stop(); }

        // Blocks until done. Safe to run again: SteamCMD carries on where it stopped, and only gets what changed.
        public void Run(Action<string, int> report, Action<string> log)
        {
            stop = false;
            Directory.CreateDirectory(cmdDir);
            Directory.CreateDirectory(serverDir);
            string cmd = Path.Combine(cmdDir, "steamcmd.exe");
            if (!File.Exists(cmd))
            {
                report("Getting Valve's download tool...", 0);
                string zip = Path.Combine(cmdDir, "steamcmd.zip");
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                using (var web = new WebClient()) web.DownloadFile(SteamCmdUrl, zip);
                using (var z = ZipFile.OpenRead(zip)) z.Entries.Single(e => e.FullName == "steamcmd.exe").ExtractToFile(cmd, true);
                File.Delete(zip);
            }

            string last = "";
            // The first run updates the tool itself and sometimes has to be started again after that.
            for (int attempt = 0; attempt < 3 && !stop; attempt++)
            {
                bool ok = false;
                run = new Runner();
                run.Line += s =>
                {
                    s = Regex.Replace(s, @"\x1b\[[0-9;]*m", "").Trim();
                    if (s == "") return;
                    log(s);
                    if (s.StartsWith("Success!")) ok = true;
                    if (s.StartsWith("ERROR") || s.Contains("Failed")) last = s;
                };
                string logFile = Path.Combine(cmdDir, @"logs\console_log.txt");
                long from = File.Exists(logFile) ? new FileInfo(logFile).Length : 0;
                run.Start(cmd, "+force_install_dir \"" + serverDir + "\" +login anonymous +app_update 1874900 +quit", cmdDir);
                while (!run.Wait(1500))
                {
                    // SteamCMD holds back its progress lines when it has no window, but writes them to its log right away.
                    // The folder size says nothing: Steam reserves all the space at the start.
                    var p = Progress(Tail(logFile, from));
                    if (p != null) report(p.Item1, p.Item2);
                }
                run.Wait(-1); // lets the last lines come in
                if (stop) break;
                if (ok && File.Exists(Exe)) { File.WriteAllText(DoneFile, "Downloaded by Reforger Server Host with SteamCMD."); return; }
            }
            throw new IOException(stop ? "Download stopped. It carries on from here next time." : "Steam couldn't download the server. " + (last == "" ? "Check your internet connection and try again." : last));
        }

        // The newest progress line, as words and a percentage.
        public static Tuple<string, int> Progress(string log)
        {
            var m = Regex.Matches(log, @"Update state \(0x\w+\) ([a-z ]+), progress: ([\d.]+)").Cast<Match>().LastOrDefault();
            if (m == null) return null;
            return Tuple.Create(m.Groups[1].Value == "downloading" ? "Downloading the server..." : "Checking files...", (int)double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
        }

        static string Tail(string file, long from)
        {
            try
            {
                using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    s.Position = Math.Max(Math.Min(from, s.Length), s.Length - 4000);
                    return new StreamReader(s).ReadToEnd();
                }
            }
            catch (IOException) { return ""; } // not there yet
        }
    }
}