# Reforger Server Host

**Host an Arma Reforger server for your friends from your own PC.** Free, unofficial Windows app. Pick a scenario and mods, press Start server, and send your friends the invite.

### [Download for Windows](https://github.com/Tantantheman123/Reforger-Server-Host/releases/latest/download/Reforger-Server-Host.zip)

> **This app was made by AI.** The code was written by Claude, an AI made by Anthropic, using Claude Code. A person came up with the idea and made the design choices. The code has automatic tests, but no professional programmer has reviewed it.

![The home page with saved setups and scenarios](screenshots/home.png)

## What it does

- **Start a server with a few clicks.** Save setups with your scenario, mods, player count and password.
- **23 of the game's own scenarios** are built in: Game Master, Combat Ops, Conflict and Capture & Hold.
- **Workshop search.** Find scenarios and mods inside the app. A mod brings the other mods it needs.
- **Works with Tailscale**, so friends can join without changes to your router. Internet and home network are options too.
- **Player list with kick, ban and unban**, and a button to change the scenario.
- **Join page and invite message** for your friends.
- **Install guide** that checks what your PC still needs.

The game itself downloads a server's mods and has voice chat for nearby players, so this app doesn't add either.

| Live server | Workshop | Install guide |
|---|---|---|
| ![Live page](screenshots/live.png) | ![Workshop search](screenshots/workshop.png) | ![Install guide](screenshots/guide.png) |

*The players and addresses in the pictures are made up.*

## What you need

- Windows 10 or 11, 64-bit
- Arma Reforger on Steam, to play (about 28 GB)
- To host: about 15 GB more. The app downloads Bohemia's free server program from Steam for you.
- [Tailscale](https://tailscale.com), recommended for playing with friends in other homes

## Install

1. Download the zip with the link above.
2. Unzip it somewhere permanent, such as Documents.
3. Open `Reforger Server Host.exe`. Windows may warn you, because the app doesn't have a paid Windows certificate.
4. The install guide opens by itself and shows what's next.

## Please read this first

- **Bohemia's server license.** To host, you accept [Bohemia's license for the server program](https://store.steampowered.com/eula/1874900_eula_1). It only allows non-commercial use. It also says not to use the server in connection with software Bohemia didn't make. Read strictly, that could include this app. The app shows this before downloading, and the choice is yours.
- **What has been tested.** Starting, stopping, mods and the control channel work with Bohemia's real server (version 1.9). **Real players joining, kicking and banning haven't been tested yet.** Please open an issue if something doesn't work.
- The app asks before it adds a Windows Firewall rule. It only opens router ports if you choose to host over the internet.
- It has no account and sends nothing to its maker. It reads Bohemia's websites for scenarios and pictures, and Steam for the server.

## Build it yourself

There's nothing to install. It uses the compiler that comes with Windows:

```powershell
powershell -ExecutionPolicy Bypass -File source\build.ps1 -Out build
```

You'll see a warning that there's no signing key. That's normal, and your build works.

To run the tests:

```powershell
powershell -ExecutionPolicy Bypass -File source\build.ps1 -Out test -Test
test\SelfTest.exe test parts
```

The other test parts are `workshop` and `window`. With the server program, there are also `real` and `realmod`, followed by the path to `ArmaReforgerServer.exe`.

## License

[MIT](LICENSE) for this app's code. You can use, change and share it for free. It comes without any warranty.

This is a fan-made app. It isn't made or approved by Bohemia Interactive, Valve or Tailscale. Arma Reforger is a trademark of Bohemia Interactive. No game or server files are included. Scenario and mod pictures belong to Bohemia Interactive or the mods' makers.