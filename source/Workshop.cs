// Finds scenarios and mods on Bohemia's public Workshop website (reforger.armaplatform.com/workshop).
// Only reads names, sizes, pictures and IDs. The server and the players' games download the mods themselves.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RefHost
{
    // Anything shown as a card. The picture loads in the background, a few at a time.
    public class Pic : INotifyPropertyChanged
    {
        static readonly SemaphoreSlim Few = new SemaphoreSlim(4);
        static readonly Dictionary<string, ImageSource> Seen = new Dictionary<string, ImageSource>(); // only used on the window's thread
        public static string Folder;    // small copies are kept here, so a picture is only downloaded once
        public static bool Allowed;     // nothing is loaded before the terms are agreed to
        ImageSource thumb;
        bool asked;
        public string Preview { get; set; }
        public string Seed { get; set; } // decides the drawn map lines behind the card
        public event PropertyChangedEventHandler PropertyChanged;

        public ImageSource Thumb
        {
            get
            {
                if (asked || Preview == null || !Allowed) return thumb;
                asked = true;
                if (!Seen.TryGetValue(Preview, out thumb)) LoadThumb();
                return thumb;
            }
        }

        async void LoadThumb()
        {
            await Few.WaitAsync();
            try { thumb = await Task.Run(() => Small(Preview)); }
            catch (Exception) { return; } // offline or a damaged picture: the drawn background stays
            finally { Few.Release(); }
            Seen[Preview] = thumb;
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs("Thumb"));
        }

        static ImageSource Small(string url)
        {
            string file = null;
            if (Folder != null)
                using (var md5 = System.Security.Cryptography.MD5.Create()) file = Path.Combine(Folder, BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(url))).Replace("-", "") + ".jpg");
            if (file != null && File.Exists(file))
                try { return Read(File.ReadAllBytes(file)); } catch (Exception) { } // damaged copy: get it again
            var img = Read(Workshop.Bytes(url));
            if (file == null) return img;
            try
            {
                Directory.CreateDirectory(Folder);
                var e = new JpegBitmapEncoder { QualityLevel = 88 };
                e.Frames.Add(BitmapFrame.Create(img));
                string part = file + "." + Guid.NewGuid().ToString("N");
                using (var f = File.Create(part)) e.Save(f);
                if (File.Exists(file)) File.Delete(file);
                File.Move(part, file);
            }
            catch (IOException) { } // only a copy
            catch (UnauthorizedAccessException) { }
            return img;
        }

        static BitmapSource Read(byte[] data)
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.DecodePixelWidth = 640;
            img.StreamSource = new MemoryStream(data);
            img.EndInit();
            img.Freeze();
            return img;
        }
    }

    // One Workshop page: the mod, everything it needs, and the scenarios inside.
    public class WorkshopItem
    {
        public Mod Mod;
        public List<Mod> Needed = new List<Mod>();
        public List<Scenario> Scenarios = new List<Scenario>();
        public string Author = "";
    }

    public class WorkshopPage
    {
        public List<WorkshopItem> Items = new List<WorkshopItem>();
        public int Count;
    }

    public static class Workshop
    {
        public const string Site = "https://reforger.armaplatform.com/workshop";
        const int Biggest = 12 * 1024 * 1024;

        public static byte[] Bytes(string url)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var uri = new Uri(url);
            // Pictures and pages only ever come from Bohemia.
            if (uri.Scheme != "https" || !(uri.Host.EndsWith(".armaplatform.com") || uri.Host.EndsWith(".bistudio.com"))) throw new IOException("Not a Workshop address.");
            var r = (HttpWebRequest)WebRequest.Create(uri);
            r.Timeout = 15000; r.ReadWriteTimeout = 15000;
            r.UserAgent = "ReforgerServerHost/1.0";
            r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var res = r.GetResponse())
            using (var s = res.GetResponseStream())
            using (var m = new MemoryStream())
            {
                var buffer = new byte[65536];
                for (int n; (n = s.Read(buffer, 0, buffer.Length)) > 0; ) { m.Write(buffer, 0, n); if (m.Length > Biggest) throw new IOException("Too big."); }
                return m.ToArray();
            }
        }

        // The ID in a pasted Workshop link, or a bare ID. null for ordinary search words.
        public static string IdIn(string text)
        {
            var m = Regex.Match((text ?? "").Trim(), @"^(?:https?://reforger\.armaplatform\.com/workshop/)?([0-9A-Fa-f]{16})(?:[-/?#].*)?$");
            return m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
        }

        public static WorkshopPage Search(string words, bool scenarios, int page)
        {
            string html = Encoding.UTF8.GetString(Bytes(Site + "?sort=subscribers&page=" + page + (scenarios ? "&tags=SCENARIOS_MP" : "") + "&search=" + Uri.EscapeDataString(words.Trim())));
            return ReadSearch(html);
        }

        public static WorkshopItem Get(string id)
        {
            if (IdIn(id) == null) throw new IOException("That isn't a Workshop ID.");
            return ReadItem(Encoding.UTF8.GetString(Bytes(Site + "/" + id)));
        }

        // The site puts the page's data in one block of JSON.
        static object Props(string html)
        {
            var m = Regex.Match(html, "id=\"__NEXT_DATA__\"[^>]*>(.*?)</script>", RegexOptions.Singleline);
            if (!m.Success) throw new IOException("The Workshop website has changed, so this app can't read it any more. It needs an update.");
            return At(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(m.Groups[1].Value), "props", "pageProps");
        }

        static object At(object o, params string[] path)
        {
            foreach (string p in path)
            {
                var d = o as Dictionary<string, object>;
                if (d == null || !d.TryGetValue(p, out o)) return null;
            }
            return o;
        }
        static string Str(object o, params string[] path) { return Convert.ToString(At(o, path)); }
        static object[] List(object o, params string[] path) { return At(o, path) as object[] ?? new object[0]; }
        static long Num(object o, params string[] path) { long n; return long.TryParse(Str(o, path), out n) ? n : 0; }

        // The smallest picture that is still sharp on a card.
        static string Picture(object image)
        {
            if (image == null) return null;
            var best = List(image, "thumbnails", "image/jpeg").Where(t => Num(t, "width") >= 280).OrderBy(t => Num(t, "width")).FirstOrDefault();
            string url = best != null ? Str(best, "url") : Str(image, "url");
            return url == "" ? null : url;
        }

        // Some names are the game's own translation keys, which only the game can look up.
        public static string Clean(string name, string instead)
        {
            name = Regex.Replace(name ?? "", @"#[A-Za-z]+[-_]\S*", "").Trim(' ', '-', ':');
            return name == "" ? instead : name;
        }

        public static WorkshopPage ReadSearch(string html)
        {
            var assets = At(Props(html), "assets");
            var p = new WorkshopPage { Count = (int)Num(assets, "count") };
            foreach (var r in List(assets, "rows"))
                p.Items.Add(new WorkshopItem
                {
                    Mod = new Mod { Id = Str(r, "id"), Name = Str(r, "name"), Size = Num(r, "currentVersionSize"), Preview = Picture(List(r, "previews").FirstOrDefault()) },
                    Author = Str(r, "author", "username")
                });
            return p;
        }

        public static WorkshopItem ReadItem(string html)
        {
            var props = Props(html);
            object a = At(props, "asset"), detail = At(props, "assetVersionDetail") ?? a;
            if (a == null) throw new IOException("That mod isn't on the Workshop.");
            var item = new WorkshopItem { Author = Str(a, "author", "username") };
            item.Mod = new Mod { Id = Str(a, "id"), Name = Str(a, "name"), Size = Num(a, "currentVersionSize"), Preview = Picture(List(a, "previews").FirstOrDefault()) };
            Needed(detail, item);
            item.Mod.Needs = item.Needed.Select(m => m.Id).ToList();
            foreach (var s in List(detail, "scenarios"))
                if (Str(s, "gameId") != "")
                    item.Scenarios.Add(new Scenario
                    {
                        Id = Str(s, "gameId"), Name = Clean(Str(s, "name"), item.Mod.Name), Mode = Clean(Str(s, "gameMode"), "Workshop scenario"), ModId = item.Mod.Id,
                        Players = (int)Num(s, "playerCount"), Preview = Picture(At(s, "image")) ?? item.Mod.Preview
                    });
            return item;
        }

        static void Needed(object from, WorkshopItem item)
        {
            foreach (var d in List(from, "dependencies"))
            {
                string id = Str(d, "asset", "id");
                if (id != "" && id != item.Mod.Id && item.Needed.All(m => m.Id != id)) item.Needed.Add(new Mod { Id = id, Name = Str(d, "asset", "name"), Size = Num(d, "totalFileSize"), Auto = true });
                Needed(d, item);
            }
        }
    }
}
