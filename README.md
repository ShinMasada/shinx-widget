# Shinx Widget

Shinx Widget is a Pokémon desktop pet for Windows. Shinx strolls over your open apps, takes naps, and plays fetch. Open **World** to pick berries, befriend Pokémon, and invite them onto your desktop.

Connect Codex or ChatGPT.com to see live activity above Shinx while you work. Turn on **Focus** to have Shinx close the distracting apps and sites you choose, or try to save them in the [chase mini-game](#play-the-chase).

[Run on Windows](#run-on-windows) · [Desktop controls](#open-settings) · [AI activity setup](#show-codex-activity-in-vs-code)

![Shinx and Pokémon visitors in Cloverbank, with berry bushes, a campsite, and the berry pouch](docs/screenshots/shinx-world.png)

*Cloverbank, one of four places to explore in Shinx’s World.*

| [Care for Shinx](#care-for-shinx) | [See live AI activity](#show-codex-activity-in-vs-code) |
| :---: | :---: |
| <img src="docs/screenshots/feeding-shinx.png" alt="Shinx eating a berry above the Feed, Play, Nap, and World buttons" width="320"> | <img src="docs/screenshots/codex-activity.png" alt="Shinx beneath a Codex activity bubble showing a running command, elapsed time, and weekly usage remaining" width="320"> |
| Hover over Shinx to feed it, play, or put it down for a nap. | See what each connected chat is doing and how long it has been running. |

## Run on Windows

Use 64-bit Windows 10 or 11 with .NET Framework 4.8. Windows PowerShell builds the app with the Windows .NET Framework compiler.

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
Start-Process .\bin\ShinxWidget.exe
~~~

The executable includes the sprites and sound. If an older widget is already running, exit it from its tray menu and relaunch after rebuilding.

## Mirror Shinx on your iPhone

1. Build and launch the updated Windows app. Connect the iPhone and the laptop to the same private Wi-Fi.
2. Right-click Shinx or its tray icon and select **Mirror Shinx on iPhone**. If Windows asks for network access, allow it for private networks.
3. Use **Copy link** and open that full link in Safari on your iPhone. In Safari, choose **Share → Add to Home Screen** to keep a shortcut.
4. Leave Shinx running on the laptop. To end sharing, open the mirror dialog again and select **Stop sharing**.

The page shows Shinx’s animation and the current Codex status while it’s open. It shares the sprite, status label and optional elapsed time or step count over the local network. Use the HTTP link on a trusted private network and keep the pairing link private. Sharing starts off each time Shinx launches. The Home Screen shortcut can reconnect after you enable sharing again if the laptop has the same network address.

If Safari cannot connect, try the next address in the mirror dialog, make sure the iPhone is on the same network, and check that Windows Firewall allows Shinx on private networks. Guest Wi-Fi can block connections between devices.

## Open Settings

Triple-click Shinx to open Settings.

- To quit, right-click Shinx or its tray icon and choose **Exit Shinx Widget**. The same button is at the bottom of Settings.
- In **Focus rules**, enter one executable per line under **Desktop apps**, such as `steam.exe`, or use **Browse for an app**. Set the delay and choose **Start focus**. The Focus rules panel shows a match countdown and the last close request. Switching windows or clicking Shinx during the approach interrupts it. Focus starts off each time you launch the widget.
- In **Shinx behavior**, choose automatic strolls, rest in place, or sleep in place between focus actions. **Shift-click** Shinx to lock it in place. **Shift-click** again to resume automatic strolls. The padlock marks Rest in place, and you can still drag Shinx to a new spot. **Walk now** starts a short stroll. Shinx starts in your drawn roaming area or near the top-right of the monitor with your pointer. **Bring Shinx back** uses the same placement. Uncheck **Use classic pixel art** for high-resolution stationary poses and softened walking frames.
- Choose **Follow my mouse** or hold **Ctrl** and click Shinx to have it run after the pointer and stop a short distance away. The care buttons are hidden while following.
- **Alt-click** Shinx to switch directly to automatic strolls. You can also right-click Shinx or the tray icon and choose **Take short strolls automatically**.
- Under **Desktop roaming area**, choose **Draw area on screen** to drag out a fixed rectangle, or use **Follow Shinx’s spot** to center roaming around where you place Shinx. Set the width and height and choose **Save roaming**. Turn on **Roam anywhere inside the rectangle** for a mix of short horizontal and angled strolls. Leave it off for short horizontal strolls. Focus chases still reach their targets.

### Play fetch

While following, hold **Ctrl** to take out a ball. Hold the left mouse button to keep Shinx and the ball in place, move the pointer to aim, and release to throw. The pointer snaps back to where you started aiming. Shinx fetches the ball and drops it beside your pointer.

![Shinx running toward an orange ball during a game of fetch](docs/screenshots/playing-fetch.png)

## Care for Shinx

Hover over Shinx or click it to open **Feed**, **Play**, **Nap**, and **World**. Feed picks a random berry type from the ones you have and restores fullness. In World, you can choose a specific berry. Play raises mood, spends energy, and starts a few seconds of happy hops. A short nap restores energy. While Shinx sleeps, select the **Wake** sun button to wake it early. Settings shows the three stats under **Shinx behavior**. Shinx remembers them and finishes any remaining nap time when you reopen the app.

New pets start with full stats. In **Settings → Shinx behavior**, **Refill stats to 100** tops up fullness, mood, and energy once. Turn on **Keep stats at 100** to pause natural decay and play without an energy cost. Turn it off to resume normal care.

## Explore Shinx’s World

Open **World** from the care menu, the tray, or **Shinx behavior**. Explore Cloverbank, Dewfall Grove, Lantern Hollow, and Tideglass Island to meet 87 Pokémon. Six visitors arrive at a time. On Tideglass Island, Pokémon like Gyarados and Lapras swim near the beach. Wild visitors are picked by chance, with fewer encounters for rare, Legendary, and Mythical Pokémon. **New visitors** brings in a fresh group. Pokémon take short walks, nap, and sometimes chat or play together. Click the seesaw to send Shinx to the playground. Use **Show Pokémon names** to toggle the labels.

A favorite berry gives two friendship points. Other berries give one. At four points the Pokémon becomes your friend, celebrates when the berry lands, and appears in the **Pokédex**. Friends have a gold heart above them even when names are hidden. Click a friend’s Pokédex entry to find it in its clearing. Tap a berry bush and Shinx walks over. When Shinx arrives, the berries pop out and fly toward your pouch. Each bush regrows in 22 seconds. The shared pouch includes Oran, Pecha, Cheri, Chesto, Rawst, Aspear, Lum, and Sitrus Berries. Berries, friendship, Pokédex entries, and the name preference persist between sessions.

Select a befriended Pokémon and choose **Bring to desktop**. Desktop friends take short walks, find new spots near Shinx, and follow along when Shinx moves. They stay where they are while Shinx is locked. Click a desktop friend or use Shinx’s **Play** button to play together. Right-click a friend to send it home, or use **Return a friend to World** in World to choose one. **Return all to World** sends the whole group home. You can also use **Return friends** next to **Open World** under **Shinx behavior**.

<img src="docs/screenshots/desktop-friends.png" alt="Shinx on the desktop with four Pokémon friends, including Piplup, Eevee, and Charmander" width="300">

**Settings → Shinx behavior → Open admin Pokédex** opens the full visitor catalog in World. Choose **Standard** or **Shiny** to invite that form directly to your desktop. Admin invites leave your friendship progress intact.

Each random arrival has a **1 in 150** chance to be shiny by default, including after you befriend that shiny form. Under **Settings → Shinx behavior**, enable **Allow shiny Pokémon in World** and choose a rate of 1 in 10, 20, 150, 256, or 512. Changes apply to new encounters. **New visitors** asks before refreshing a clearing with a shiny visitor. The Pokédex sorts species by National Pokédex number. Choose **Standard friend** or **Shiny friend** on the Pokédex card to visit that exact form and bring it to the desktop.

## Show Codex activity in VS Code

1. Open **Settings → AI activity** and choose **Install Codex hooks**. This adds Shinx’s handlers to your Codex `hooks.json` and preserves other handlers.
2. Reload the VS Code window. In Codex, open **Codex Settings → Hooks** and review and trust the Shinx hooks. If the hook review is unavailable there, use `/hooks` in the local Codex CLI for the same account and reload VS Code again.
3. Start a local Codex chat. Shinx gives each active chat its own bubble and timer, even across VS Code windows. If Shinx opens mid-reply or misses the prompt-start hook, it can recover the chat and its original elapsed time from the local session log. **Reply ready!** stays visible for about ten seconds, and **Celebrate when a reply is ready** controls the hops and sparkles.

**Preview** runs the animation with sample events. **Remove Shinx hooks** removes Shinx’s handlers. The widget receives activity labels, turn identifiers, and the active session’s local file path through a local pipe. Prompts, edits, and command text stay out of the widget’s activity feed. Run **Install Codex hooks** again if you move the executable. [Codex hooks documentation](https://learn.chatgpt.com/docs/hooks)

**Show elapsed time and completed plan steps** adds a timer to the active turn. When Codex publishes a supported plan update, the widget also shows completed versus total steps. Plan counts can change as Codex revises the plan. [Codex plan events](https://learn.chatgpt.com/docs/app-server#turn-events)

**Auto-approve Codex requests in VS Code** is off by default. Turn it on under **Settings → AI activity** to approve new permission requests handled by the trusted Shinx hook in local VS Code sessions. The setting stays on until you turn it off. Requests already on screen still need a response. [Codex permission hooks](https://developers.openai.com/codex/hooks#permissionrequest)

While a local turn is active, **Show weekly Codex usage while working** adds the remaining percentage to the newest active Codex bubble. Shinx uses weekly figures from the activity hook, local Codex logs, or a separate Codex app-server process when its login is available. The **AI activity** settings show the source or why a weekly figure could not be read. A snapshot at least five minutes old is marked **last seen** and can be shown for up to 24 hours when Codex supplied an upcoming reset time. Expired snapshots are discarded. [Codex rate limits](https://learn.chatgpt.com/docs/app-server#6-rate-limits-chatgpt)

## Show ChatGPT.com activity

Install the Shinx extension in the Chrome or Edge profile where you use ChatGPT.com. Open `chrome://extensions` or `edge://extensions`, enable **Developer mode**, and use **Load unpacked** to select the repo’s `browser` folder. Use **Reload** on the extension card after updates, then refresh any open ChatGPT.com tabs.

In **Settings → AI activity**, enable **Show activity above Shinx** and **Show ChatGPT.com replies**. If the browser is disconnected, choose **Connect browser** and click the extension’s toolbar icon. Send a prompt once Shinx shows **Watching 1 ChatGPT.com tab**. The same line shows how many replies are in progress. If Shinx asks you to refresh the page, check the extension’s access to ChatGPT.com in that profile.

Each active ChatGPT.com conversation and each Codex chat with the Shinx hooks gets its own bubble and timer. Shinx uses the browser tab title or the Codex project folder to identify the task when available. It keeps tracking replies in background tabs and briefly shows each reply’s final time once it finishes. The extension sends the tab title, reply phase, start time, and a generated identifier to the local widget.

The browser extension also detects when a ChatGPT.com reply request starts and ends. This lets it show a timer if the page uses a different control layout. It does not read network request or response bodies.

You can open or restart Shinx while a reply is running. The extension reconnects automatically and carries over its original timer. If the extension itself first sees the reply mid-stream, the bubble shows time since detection.

Click an activity bubble to bring its VS Code window or ChatGPT.com tab forward. Click it again to minimize that window, and click once more to restore it. This works for red approval bubbles and while the completion bubble is visible. Reload the browser extension and refresh your ChatGPT.com tabs after updating to enable the toggle on the web.

## Close browser tabs

1. In Chrome open `chrome://extensions`, or in Edge open `edge://extensions`. Enable **Developer mode**, choose **Load unpacked**, and select this repo’s `browser` folder. If Shinx is already installed, use **Reload** on its extension card after updating the widget. Repeat in each browser or profile where you want Shinx.
2. Enter one domain per line under **Focus rules → Websites**, such as `youtube.com`, then select **Start focus**. Shinx registers its local browser connection when focus starts with website rules. You can also use **Connect Chrome / Edge** in Settings.
3. Click the extension’s toolbar icon to reconnect. The browser status under **Websites** shows when Shinx is connected. A rule also matches its subdomains.

Shinx aims at the active tab’s visible close button. If the button is hidden, Shinx uses the visible tab when it can find it. The extension closes the matching tab by ID. When the matching tab is the last one, Shinx opens a blank tab first to keep the browser window open. Pinned tabs stay open. The extension sends the domain and tab identifiers through a local connection. Settings are stored in `%LOCALAPPDATA%\ShinxWidget`. [Chrome native messaging](https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging)

## Play the chase

Choose **Practice chase** in Focus rules and keep the test window active. **Drop a box** sends Shinx around a cardboard obstacle. **Toss a berry** lures it away from the target. Each tool works multiple times and has its own short cooldown. You can place another item while Shinx is dealing with the first. Hold out for seven seconds and the window stays open.

For live rounds, check **Let me block Shinx when it chases apps or tabs** in Focus rules and save. The game starts when focus is on and Shinx goes after an app or website on your list. A saved window or tab stays open until you switch away and revisit it.

To disconnect the desktop app, remove the unpacked extension and run the registration script with `-Unregister`. Run the registration script again if you move the checkout.

## Sprites and audio

The Settings portrait comes from the [official Shinx Pokédex entry](https://www.pokemon.com/us/pokedex/shinx). Desktop artwork for standing, resting, and sleeping is from the [Pokémon Sleep entry on Serebii](https://www.serebii.net/pokemonsleep/pokemon/shinx.shtml). The pixel-art frames are from the [PMD Sprite Repository](https://sprites.pmdcollab.org/), with [visitor sprite credits](assets/world-credits.txt) included. The berry icons are from [PokéAPI Sprites](https://github.com/PokeAPI/sprites). The embedded WAV is converted from the cry hosted by [Pokémon Showdown](https://play.pokemonshowdown.com/audio/cries/shinx.mp3). You can mute it in Settings.
