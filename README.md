# Albion Free Market Data Client

[![Release](https://img.shields.io/github/v/release/JPCodeCraft/AlbionDataAvalonia)](https://github.com/JPCodeCraft/AlbionDataAvalonia/releases)
[![Downloads](https://img.shields.io/github/downloads/JPCodeCraft/AlbionDataAvalonia/total)](https://tooomm.github.io/github-release-stats/?username=jpcodecraft&repository=AlbionDataAvalonia)

A free, open-source companion app for Albion Online on Windows, Linux and macOS. Leave it running while you play and it:

- uploads market prices to [The Albion Online Data Project](https://www.albion-online-data.com/) (AODP), which [Albion Free Market](https://albionfreemarket.com/) and many other community sites use;
- records your combat, gathering, fishing and loot into sessions, with totals, charts and a map of where you went;
- keeps a searchable history of your market trades and awakened items.

**[Download the latest release](https://github.com/JPCodeCraft/AlbionDataAvalonia/releases/latest)** · [Installation tutorial](https://albionfreemarket.com/articles/view/albion-free-market-data-client-tutorial) · [Data Client page](https://albionfreemarket.com/data-client) · [AFM Discord](https://discord.com/invite/BPmDE3zznH)

> **Run only one data client.** If you use this client, uninstall the official AODP client, or both will upload the same data twice.

![The Main tab checking that capture is ready](docs/screenshots/main.png)

## Contents

- [Installation](#installation)
- [First start](#first-start)
- [Activity](#activity)
- [Trades](#trades)
- [Awakened items](#awakened-items)
- [Settings](#settings)
- [Signing in to AFM](#signing-in-to-afm)
- [FAQ](#faq)

## Installation

The client runs on anything that runs Albion Online; on macOS it needs macOS 14 or newer. It reads the game's network traffic, so it needs a packet capture driver: Npcap or WinPcap on Windows, libpcap on Linux, and a one-time permission on macOS. The steps below cover each one.

### Windows

1. Download `AFMDataClientSetup_v_x.x.x.x.exe` from the [latest release](https://github.com/JPCodeCraft/AlbionDataAvalonia/releases/latest).
2. Run the installer. If no capture driver is installed yet, it installs WinPcap for you.
3. The client opens when setup finishes. It starts with Windows, and closing the window keeps it running in the system tray. To quit, right-click the tray icon and choose Exit.
4. Updates download by themselves. When one is ready, the top of the window shows **Update now**; if you don't click it, the update installs the next time the client starts.

If the Main tab says the capture driver is missing, click **Download Npcap**, install [Npcap](https://npcap.com/#download) with the default options, and click **Check again**.

**Uninstall** from Windows **Installed apps**. The uninstaller asks whether to keep your history and settings.

### Linux

Install libpcap first if you don't have it (`sudo apt install libpcap0.8` or `sudo dnf install libpcap`).

**Option 1: one-line installer**

```bash
curl -s https://api.github.com/repos/JPCodeCraft/AlbionDataAvalonia/releases/latest | jq -r '.assets[] | select(.name == "AFMDataClient_Linux64_Installer.sh") | .browser_download_url' | xargs curl -L -o installer.sh && sed -i 's/\r$//' installer.sh && chmod +x installer.sh && ./installer.sh && rm installer.sh
```

**Option 2: manual installation**

1. Download `AFMDataClient_Linux64_Installer.sh` from the [latest release](https://github.com/JPCodeCraft/AlbionDataAvalonia/releases/latest).
2. Fix line endings: `sed -i 's/\r$//' AFMDataClient_Linux64_Installer.sh`
3. Make it executable: `chmod +x AFMDataClient_Linux64_Installer.sh`
4. Run it: `./AFMDataClient_Linux64_Installer.sh`

The installer gives the client permission to capture packets and adds it to your startup apps.

**Uninstall**

```bash
curl -s https://api.github.com/repos/JPCodeCraft/AlbionDataAvalonia/releases/latest | jq -r '.assets[] | select(.name == "AFMDataClient_Linux64_Uninstaller.sh") | .browser_download_url' | xargs curl -L -o uninstaller.sh && sed -i 's/\r$//' uninstaller.sh && chmod +x uninstaller.sh && ./uninstaller.sh && rm uninstaller.sh
```

> Linux doesn’t update itself. For stable updates, run the stable installer again. For a beta, download the installer attached to the [beta release](https://github.com/JPCodeCraft/AlbionDataAvalonia/releases) you want. Each beta installer installs that version.

### macOS

The macOS version needs macOS 14 or newer. On Apple Silicon download `AFMDataClient_MacOS_arm64.app.zip`; on Intel download `AFMDataClient_MacOS_x64.app.zip`.

<img width="1073" height="643" alt="Release assets for macOS" src="https://github.com/user-attachments/assets/ce781ade-d2f9-42c8-ba10-bea77bb0ba13" />

1. If Safari didn't unzip the download, double-click the `.zip`. Drag `AFMDataClient_MacOS.app` into your `Applications` folder.
2. Open `AFMDataClient_MacOS.app` from `Applications`. The app isn't signed by Apple, so macOS says `"AFMDataClient_MacOS" Not Opened`. Click **Done**.

   ![macOS blocking the app the first time](docs/screenshots/macos-not-opened.png)

3. Open **System Settings › Privacy & Security**, scroll down to **Security** and click **Open Anyway** next to `"AFMDataClient_MacOS" was blocked to protect your Mac`. The button shows for about an hour after macOS blocks the app; if it's gone, open the app again.

   ![Open Anyway in Privacy & Security](docs/screenshots/macos-open-anyway.png)

4. Click **Open Anyway** again and enter your Mac password, or use Touch ID. The client opens.

   ![macOS asking to confirm](docs/screenshots/macos-open-confirm.png)

macOS asks again each time you download a new version.

<details>
<summary>macOS says the app "is damaged and can't be opened"</summary>

Older versions don't offer **Open Anyway**. Remove the download quarantine flag in Terminal instead:

<img width="244" height="218" alt="The damaged app warning" src="https://github.com/user-attachments/assets/6db17f1c-d119-4fd6-b855-d89f40fde348" />

1. Open Terminal: press `Command + Space`, type `Terminal` and press `Return`.

   <img width="864" height="450" alt="Opening Terminal from Spotlight" src="https://github.com/user-attachments/assets/8e4bcbd0-e3f2-4840-a694-0459d2ab2e86" />

2. Remove the quarantine flag:

   ```bash
   xattr -dr com.apple.quarantine /Applications/AFMDataClient_MacOS.app
   ```

3. Open `AFMDataClient_MacOS.app` from `Applications`. If double-clicking doesn't open it, run:

   ```bash
   open /Applications/AFMDataClient_MacOS.app
   ```

</details>

The first time, the Main tab shows `Allow packet capture on this Mac` and the top of the window reads `Capture not set up`. Click **Install permissions** on the Main tab or above it, approve the administrator prompt, and let the app restart.

<img width="242" height="296" alt="The macOS administrator prompt" src="https://github.com/user-attachments/assets/35751693-36b9-459e-b9a5-fbef9a356767" />

Once it restarts, log in to the game and the Main tab checks the rest, as in [First start](#first-start).

Older installations show an **Update permissions** button instead. Run it once to replace the old permission service.

The client tells you when a new version is out, but on macOS you download and install updates yourself.

**Uninstall**

1. Quit the client from the menu bar tray icon.
2. Remove the packet capture permission service in Terminal:

   ```bash
   sudo /bin/sh "/Applications/AFMDataClient_MacOS.app/Contents/Resources/uninstall-capture-permissions.sh"
   ```

   If you kept the app somewhere other than `Applications`, change the path. It's safe to run even if permissions were never installed.

3. Move `AFMDataClient_MacOS.app` from `Applications` to the Trash.

This keeps your history, backups, settings and logs. To delete those too, run this only once you're sure you don't need them:

```bash
rm -rf "$HOME/Library/Application Support/AFMDataClient"
```

## First start

Open the client and start Albion Online. The **Main** tab checks each step for you: capture driver, network adapters, game traffic, server, character and location. It updates by itself, so you can leave the client in the tray. Uploads start once your character is detected.

If a step gets stuck, open **Not working? Troubleshooting** on the Main tab for steps for your system. **Copy diagnostics** copies a report you can paste in the [AFM Discord](https://discord.com/invite/BPmDE3zznH). It covers your setup, network adapters, uploads and recent warnings, and leaves out your character, guild, email, IP address and file paths.

The top of the window always shows the current status. Once you are signed in, the account button at the bottom left switches between public uploads and Private mode (see [Signing in to AFM](#signing-in-to-afm)).

## Activity

The **Activity** page records what you do in the game: damage and healing, fame, mob and player kills, gathering and fishing, loot pickups and silver. It all happens in the background and stays on your computer.

![A saved session in Activity › History](docs/screenshots/activity-history.png)

### How sessions work

Your activity is saved in sessions. A session starts when you leave a city, Rest, portal town or hideout for the open world, a dungeon or the Mists, or when you press **Start session** on the Activity page. Nothing you do in town, like crafting, farming or trading, starts one. Its time runs until you press **End session**, switch character, turn recording off, or stop moving for 30 minutes. Leaving the game or closing the client pauses it, and it continues if you're back within 30 minutes.

To end a session without leaving the game, set an **End session hotkey** in **Settings › Trackers**. It ends the session right away, with a short sound, and your next activity outside town starts a new one.

Each dungeon, Mists visit or stretch of open world is a **run** inside the session, from when you enter it, and each fight is an **encounter**.

**Personal** shows only you. **Party** adds the people in your party.

### Current

**Current** shows the session you're playing right now: total silver and silver per hour, damage and healing with DPS and HPS, combat fame, silver picked up, loot value, kills, and everything you gathered and fished. Switch between the whole **Session**, the **Current run** or the **Last X hours**. A chart at the bottom follows the last 5, 10 or 15 minutes. **Copy for chat** copies your party's top 5 by DPS or HPS, with their damage or healing, as one line you can paste in the game chat.

![The Current tab during a session](docs/screenshots/activity-current.png)

### Damage meter

The **Damage meter** on Current ranks you and your party by DPS while you fight, with each player's weapon, share, damage and fight time. Switch it to **Healing** or **Damage taken**, and pick a **target** to count only one mob, such as a world boss.

Fight time is each player's own: the seconds they hit, healed or were hit, without pauses longer than 7 seconds. So a player who joins late or dies is not dragged down by the party's time.

- **This fight** shows the fight in progress, or the last one. A fight ends after 7 seconds without combat.
- **Since reset** keeps counting until you press **Reset meter**, for long fights with pauses. Reset starts a new count and deletes nothing.
- The third choice follows the period above it: the **Session**, the **Current run** or the **Last X hours**.

To skip a boss, press **Pause** before the fight and **Resume** afterward. Both meter windows skip damage, healing and fight time during the pause. Earlier totals stay on the meter. Loot and History keep recording.

**Click a player** to see their damage by spell: each spell's share, hits, average and biggest hit, plus the player's biggest hit and their best 5 and 10 seconds. With **Healing** it lists the heals and how much of the healing was overheal, which is healing that landed on someone with no room for it. Click the player again, or **Hide**, to close it.

**Pop out**, or **Meter** at the top of the page, opens the meter in its own window, a normal window that is never drawn over the game. **Compact** shows only the top 5 and you.

### History

**History** lists every saved session with its zones, length and silver. Pick one to see the same totals, then choose a run to see only that part. The tabs below break the session down into charts, loot (each pickup, or grouped by item), gathering (fishing included), mobs, players, the maps you visited, encounters, your party and a timeline. **Players** lists each player's share, damage, DPS, fight time and healing, for all targets or one mob, and **Copy for chat** does the same as on Current for the session, run or fight you picked. Click a player there to see their spells for that session, as on the damage meter. Overheal is counted for fights recorded after the update that added it; older sessions show 0.

To review shared chest loot, open **Loot** and choose **Everyone**. This includes items the client saw disappear from a chest even when it couldn't identify the looter. Choose **Export loot… → AFM CSV**, then open [Loot Logger](https://albionfreemarket.com/loot-logger) and add the file and the guild chest log. A unique deposit can match an unknown pickup. The depositor and the looter can be different people.

Ctrl-click or Shift-click sessions to combine them, and use **Delete session…** to remove one.

![Activity over time for a session](docs/screenshots/activity-chart.png)

The chart shows damage or healing over time, with markers for kills, loot and gathering, and the fights along the bottom. Use **Show** to filter by gathering (fishing included), PvE or PvP, and **Replay** to play the session back.

### Items

**Items** adds up everything you looted and gathered across all your sessions. Use **Time** to see today, yesterday, the last 7 or 30 days, or a custom range of dates and times. Search by item, player or source, filter by loot or gathering (fishing counts as gathering), and use **Export loot…** to save the loot you see as a CSV file.

Loot and gathered items are valued with AFM's estimated market value (EMV). Signing in to AFM lets the client look up values for items it hasn't priced yet. Loot uses the Black Market EMV when an item has one. To match the value in-game chests show, choose **Royal EMV** under **Loot value** in Settings › Trackers. Loot picked up since this option was added switches with it, totals included. The AFM CSV export has both EMVs in its last two columns.

### Map

Click **Map** on the Activity page to open the map in its own window.

![The map replaying a run in Wyre Forest](docs/screenshots/activity-map.png)

- **Live** follows you through the zone and draws your path, kills, loot, gathering, deaths, zone exits and map icons. Choose whether they fade after 1, 5 or 15 minutes, or never.
- **History** replays any past run. Pick it from the list and press play, or drag along the timeline. Choose how fast it plays, from 1× to 64×; it starts at 2×.

### Streamer windows

Click **Streamer** on the Activity page for a small window with your numbers that you can capture in OBS or another streaming app. In **Settings › Streamer** you choose what it shows, its label, its size and a green background for chroma key.

**Add view** gives you a second and third window, each with its own settings. Each one counts its own period:

- **Current run** or **Session**: the same numbers as on the Activity page.
- **Last X hours**: from 1 to 168 hours back.
- **Today**: since midnight, your time.
- **This stream**: from when you press **Start now**, also past midnight.

The windows are called **AFM Streamer**, **AFM Streamer 2** and **AFM Streamer 3**, so your streaming app can tell them apart.

### Turning it off

Click **Recording** on the Activity page and choose **Disable recording**, or turn off **Record activity** in **Settings › Trackers**. Your saved history stays readable. To free space, delete old sessions in **Settings › Data & backups**.

## Trades

**Trades** keeps every instant buy and sell you make at the market, plus completed buy and sell orders read from your market mails. Filter by item, server, trade type, operation and location, select rows to see their total and average price, and export them to CSV. The CSV's **Order Amount** column holds each order's full size, and orders that expired with nothing filled are listed too, with an amount of 0, so you can work out what their setup fees cost. The last three columns, **Trade ID**, **Item ID** (such as `T4_BAG@1`) and **Time (UTC)**, give each row a fixed id, the game's id for the item and the time in UTC, which helps when you import the file again. The Android app's Export CSV makes the same file. Signed-in users can also send trades to their AFM Portfolio.

![The Trades page](docs/screenshots/trades.png)

## Awakened items

**Awakened** saves the awakened items you see in the game, with who they're attuned to, strain, attunement, PvP fame and traits. Open one in the AFM calculator, or, when signed in, list it for sale on AFM.

## Settings

![Settings › Uploads & sharing](docs/screenshots/settings.png)

- **General**: the update channel (**Stable** or **Beta**), what the window does when the client starts, starting with your system, and whether minimize and close hide it in the tray.
- **Uploads & sharing**: public or Private mode for market orders, sharing, character specs, the island tracker and upload speed.
- **Trackers**: turn activity recording and awakened items on or off, and choose the loot value and how many decimals short numbers such as 11.3M show.
- **Streamer**: up to three streamer windows, and what each one counts and shows.
- **Data & backups**: storage used, deleting old history, and automatic backups.
- **About**: your version, links, and a diagnostics mode for bug reports.

## Signing in to AFM

Everything above works without an account, and public uploads to AODP never need one. Click the account button at the bottom left, then **Sign in**, and use your Google account to also:

- use **Private mode**, which sends your buy and sell orders only to AFM for your flipper and website price tools instead of AODP. Market history, gold prices, bandit events and festivities stay public. You can share your private orders with other AFM users, or with up to five friends who add each other in **Settings › Uploads & sharing**;
- upload your character specs to the AFM website;
- track your island plots and farming;
- add trades to your AFM Portfolio and list awakened items for sale.

## FAQ

### Is this allowed by the Albion Online developers?

> "Our position is quite simple. As long as you just look and analyze we are ok with it. The moment you modify or manipulate something or somehow interfere with our services we will react (e.g. perma-ban, take legal action, whatever)."
>
> — MadDave, Technical Lead at Sandbox Interactive for Albion Online, 2017 ([source](https://forum.albiononline.com/index.php/Thread/51604-Is-it-allowed-to-scan-your-internet-trafic-and-pick-up-logs/?postID=512670#post512670))

The client:

- ✅ does not modify the game client
- ✅ does not inject code into memory
- ✅ does not draw overlays on the game
- 🛜 only reads the network packets the game already receives

You are responsible for following Sandbox Interactive's rules, which can change.

### It isn't detecting the game. What can I do?

Open **Not working? Troubleshooting** on the Main tab. Ping boosters and VPNs (ExitLag, WTFast, NoPing and similar) can route game traffic where the client can't see it, so pause them and change zones. When no traffic arrives, the Main tab names any it finds running. If you use ExitLag, set `Packets redirection method` to `Legacy - NDIS` under `TOOLS`:

![ExitLag settings](https://github.com/JPCodeCraft/AlbionDataAvalonia/assets/11092613/94a76ea6-6023-40df-8d6e-e816e612befe)

Still stuck? Click **Copy diagnostics** and paste it in the [AFM Discord](https://discord.com/invite/BPmDE3zznH).

### How do I get beta versions?

Choose **Beta** under **Settings › General › Update channel**. Beta builds arrive first and can have bugs. You can also download them from the [releases page](https://github.com/JPCodeCraft/AlbionDataAvalonia/releases).

### Where is my data stored, and how do I move it to another PC?

Your history, settings and backups are all in one folder:

| System | Folder |
| --- | --- |
| Windows | `C:\Users\<username>\AppData\Local\AFMDataClient` |
| Linux | `~/.local/share/AFMDataClient` (or `$XDG_DATA_HOME/AFMDataClient`) |
| macOS | `~/Library/Application Support/AFMDataClient` |

To move it, quit the client from the tray, copy the whole `AFMDataClient` folder to the same place on the new computer, and start the client.

### How do I restore a backup?

The client makes a backup every 24 hours and keeps the three newest, plus ones about 5, 10 and 15 days old. **Settings › Data & backups** opens the backup folder and shows these steps:

1. Quit the client from the tray and make sure it's no longer running.
2. Copy the current `data` folder somewhere safe.
3. Extract the backup ZIP you want.
4. In the `data` folder, move aside `afmdataclient.db` and any `afmdataclient.db-wal` or `afmdataclient.db-shm` files.
5. Copy the extracted `afmdataclient.db` into the `data` folder.
6. Start the client, check your history, and sign in again (backups don't include your sign-in).

## Links

- [Albion Free Market](https://albionfreemarket.com/)
- [The Albion Online Data Project](https://www.albion-online-data.com/)
- [Download statistics](https://tooomm.github.io/github-release-stats/?username=jpcodecraft&repository=AlbionDataAvalonia)

Made by [JP CodeCraft](https://jpcodecraft.com/), the developer behind Albion Free Market. Free and open source; see the [license](LICENSE).
