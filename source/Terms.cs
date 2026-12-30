// Version number and the terms everyone agrees to before using the app.
using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

// The one place the version is set. The title bar and the file's details both read it.
// Raise it with every update: last number for fixes, middle number for new features.
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]
[assembly: AssemblyTitle("Reforger Server Host")]
[assembly: AssemblyProduct("Reforger Server Host")]
[assembly: AssemblyDescription("Fan-made app to host and join Arma Reforger servers with friends")]

namespace RefHost
{
    public static class Terms
    {
        public const int Edition = 1; // raise this when the text changes in a way people should agree to again

        public const string Text =
@"THIS IS A FAN-MADE APP
Reforger Server Host is not made, approved or supported by Bohemia Interactive (the makers of Arma Reforger), Valve or Tailscale. Their names belong to them. It was made with AI. You still have to follow the terms of the game, Steam and any other program you use with it.

BOHEMIA'S SERVER PROGRAM
- To host, this app downloads Bohemia's own server program from Steam. It has its own license, and downloading it means you accept that license. The app links to it before the download starts.
- That license only allows non-commercial use, and doesn't allow passing the server files on. Send friends this app, never the server folder.
- It also says not to use the server in connection with software Bohemia didn't make. Read strictly, that could include this app. Decide for yourself if you're fine with that.
- Don't sell access, ranks or items on your server. Bohemia only allows that for servers it has approved.

MODS
- Mods come from Bohemia's Workshop. This app only tells the server which ones to use. The server and your friends' games download them from Bohemia.
- Mods are made by other people. Each has its own license, and Bohemia doesn't check them all. Only use ones you trust.

YOUR SERVER
- You decide who joins your server, and you're responsible for how you run it.
- Anyone who has your address and can reach your network can try to join. Use a password, and only send Tailscale invites to people you trust.
- With your OK, the app adds one Windows Firewall rule for the server's two player ports. If you choose friends over the internet, it can also open one port on your router while the server runs.
- No cheating, harassment, hate, threats or anything illegal. The host can kick or ban players.

IT'S ONLY A GAME
The game shows war. Follow its age rating.

YOUR INFORMATION
- The app has no account and sends nothing to its maker.
- Your settings, passwords, friends' addresses, and the names and Bohemia IDs of people you ban are saved only on this PC.
- Bohemia's server program tells Bohemia's online service about your server, including its name and address, because the game needs that to let players join. That also happens when your server isn't in the public list.
- When you look for scenarios or mods, the app reads Bohemia's Workshop website. Pictures also come from Bohemia's websites, and small copies are kept in the app's folder. To get or update the server, it talks to Steam.
- People who join your server can see your address, and you can see who joins.

NO PROMISES
The app is free and comes as it is, without any warranty. As far as the law allows, its maker isn't responsible for lost files, bans, damage or other problems from using it.

AGE
If you're under 18, or not an adult where you live, read this and Bohemia's server license with a parent or guardian and get their OK first.

By pressing I agree, you say that you've read this, that you understand it, and that you'll follow it and the laws where you live. If you don't agree, don't use the app.";
    }

    public partial class HostWindow
    {
        bool Agreed { get { return set.TermsAgreed >= Terms.Edition; } }

        void WireTerms()
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            Get<TextBlock>("VersionText").Text = "v" + v.Major + "." + v.Minor + (v.Build > 0 ? "." + v.Build : "");
            Get<TextBlock>("TermsText").Text = Terms.Text;
            var tick = Get<CheckBox>("TermsTick");
            tick.Click += (o, e) => El("TermsYes").IsEnabled = tick.IsChecked == true;
            if (!Agreed) ShowTerms();
        }

        // Before agreeing: agree or quit. Afterwards the same page is only for reading.
        void ShowTerms()
        {
            Get<CheckBox>("TermsTick").IsChecked = false;
            El("TermsYes").IsEnabled = false;
            Show("TermsTick", !Agreed);
            Show("TermsYes", !Agreed);
            Show("TermsQuit", !Agreed);
            Show("TermsClose", Agreed);
            Get<ScrollViewer>("TermsScroll").ScrollToTop();
            Show("TermsBox", true);
        }

        void AgreeToTerms()
        {
            if (Get<CheckBox>("TermsTick").IsChecked != true) return;
            bool isNew = set.TermsAgreed == 0;
            set.TermsAgreed = Terms.Edition;
            set.TermsAgreedOn = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            Save();
            Show("TermsBox", false);
            Pic.Allowed = true;
            ShowSetups();
            Get<ItemsControl>("HomeScenarios").ItemsSource = Own("Quick start");
            if (isNew) Go("PageGuide"); // someone new sees first what they still need
            Say(isNew ? "Welcome! This guide shows what you need. You can always come back to it with the question mark on the left." : "Welcome back! Pick a setup to host, or join a friend.", Plain);
        }
    }
}
