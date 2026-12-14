# Shinx Widget

Shinx lives above your Windows apps. Click it to pet it, drag it to a new spot, or right-click it for focus controls. During a focus session, Shinx walks over to a matching app or browser tab, cries, taps the close target, and walks back.

## Run on Windows

Use 64-bit Windows 10 or 11 with .NET Framework 4.8. Windows PowerShell builds the app with the Windows .NET Framework compiler.

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
Start-Process .\bin\ShinxWidget.exe
~~~

The executable includes the sprites and sound. If an older widget is already running, exit it from its tray menu and relaunch after rebuilding.

## Open Settings

Settings opens when you launch the executable. To reopen it, double-click Shinx, double-click its tray icon, or launch the executable again. The pet’s right-click menu also has **Settings**.

- To quit, right-click Shinx or its tray icon and choose **Exit Shinx Widget**. The same button is at the bottom of Settings.
- In **Focus rules**, enter one executable per line under **Desktop apps**, such as `steam.exe`, or use **Browse for an app**. Set the delay and choose **Start focus**. Use **Try a test window** to see the close animation first. Switching windows or clicking Shinx during the approach interrupts it. Focus starts off each time you launch the widget.
- In **Shinx behavior**, choose automatic strolls, rest in place, or sleep in place between focus actions. Shinx faces forward when idle in classic pixel art. **Walk now** starts a short stroll. **Bring Shinx back** returns it to your drawn area or to the bottom corner of your current monitor. Uncheck **Use classic pixel art** for high-resolution stationary poses and softened walking frames.
- Under **Desktop roaming area**, choose **Draw area on screen** to drag out a fixed rectangle, or use **Follow Shinx’s spot** to center roaming around where you place Shinx. Set the width and height and choose **Save roaming**. Turn on **Roam anywhere inside the rectangle** for a mix of short horizontal and angled strolls. Leave it off for short horizontal strolls. Focus chases still reach their targets.

## Care for Shinx

Hover over Shinx or click it to open **Feed**, **Play**, **Nap**, and **World**. Feed tosses a berry from your pouch to Shinx and restores fullness. Play raises mood, spends energy, and starts a few seconds of happy hops. A short nap restores energy. Settings shows the three stats under **Shinx behavior**. Shinx remembers them and finishes any remaining nap time when you reopen the app.

## Explore Shinx’s World

Open **World** from the care menu, the tray, or **Shinx behavior**. Explore Cloverbank, Dewfall Grove, and Lantern Hollow to meet 51 Pokémon across the three clearings. Six visitors arrive at a time. Wild visitors are picked by chance, with fewer encounters for rare, Legendary, and Mythical Pokémon. **New visitors** brings in a fresh group. Pokémon take short walks, nap, and sometimes chat or play together. Click the seesaw to send Shinx to the playground. Use **Show Pokémon names** to toggle meadow labels.

A favorite berry gives two friendship points. Other berries give one. At four points the Pokémon becomes your friend, celebrates when the berry lands, and appears in the **Pokédex**. Friends have a gold heart above them even when names are hidden. Click a friend’s Pokédex entry to find it in its clearing. Tap a berry bush and Shinx walks over. When Shinx arrives, the berries pop out and fly toward your pouch. Each bush regrows in 22 seconds. The shared pouch includes Oran, Pecha, Cheri, Chesto, Rawst, Aspear, Lum, and Sitrus Berries. Berries, friendship, Pokédex entries, and the name preference persist between sessions.

Select a befriended Pokémon and choose **Bring to desktop**. One friend can accompany Shinx at a time. Click the desktop friend or use Shinx’s **Play** button to play together. Right-click the friend or use **Return friend to World** in World to send them back.

Each wild arrival has a **1 in 150** chance to be shiny. Shiny Pokémon sparkle on arrival and twinkle periodically. **New visitors** asks before refreshing a clearing that has a shiny visitor. Shiny and standard friendships are tracked separately within the same Pokédex entry. **Settings → Shinx behavior → Allow shiny Pokémon in World** controls future wild arrivals. Shiny friends already in your Pokédex can still visit.

## Show Codex activity in VS Code

1. Open **Settings → Codex activity** and choose **Install Codex hooks**. This adds Shinx’s handlers to your Codex `hooks.json` and preserves other handlers.
2. Reload the VS Code window. In Codex, open **Codex Settings → Hooks** and review and trust the Shinx hooks. If the hook review is unavailable there, use `/hooks` in the local Codex CLI for the same account and reload VS Code again.
3. Start a local Codex chat. Shinx shows messages such as **Thinking…**, **Editing files…**, **Running tests…**, and **Reply ready!**. The completion jump can be turned off.

**Preview** runs the animation with sample events. **Remove Shinx hooks** removes Shinx’s handlers. The widget receives activity labels, turn identifiers, and the active session’s local file path through a local pipe. Prompts, edits, and command text stay out of the widget’s activity feed. Run **Install Codex hooks** again if you move the executable. [Codex hooks documentation](https://learn.chatgpt.com/docs/hooks)

**Show elapsed time and completed plan steps** adds a timer to the active turn. When Codex publishes a supported plan update, the widget also shows completed versus total steps. Plan counts can change as Codex revises the plan. [Codex plan events](https://learn.chatgpt.com/docs/app-server#turn-events)

While a local turn is active, **Show weekly Codex usage while working** adds the remaining percentage to the bubble. Shinx uses weekly figures from the activity hook, local Codex logs, or a separate Codex app-server process when its login is available. The **Codex activity** settings show the source or why a weekly figure could not be read. A snapshot at least five minutes old is marked **last seen** and can be shown for up to 24 hours when Codex supplied an upcoming reset time. Expired snapshots are discarded. [Codex rate limits](https://learn.chatgpt.com/docs/app-server#6-rate-limits-chatgpt)

## Close browser tabs

1. With the desktop app built, register the local browser connection.

   ~~~powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\browser\register.ps1
   ~~~

2. In Chrome open `chrome://extensions`, or in Edge open `edge://extensions`. Enable **Developer mode**, choose **Load unpacked**, and select this repo’s `browser` folder. Repeat in each browser or profile where you want Shinx.
3. With the widget running, click the extension’s toolbar icon to connect. In the widget’s **Websites** field, enter one domain per line, such as `youtube.com`, then start focus. A domain also matches its subdomains.

Shinx uses a small X near the tab strip for the animation and closes the matching tab by ID. Pinned tabs and the last tab in a window stay open. The extension needs tab permission to read the active tab’s URL. It sends the domain and tab identifiers to the desktop widget through a local connection. Settings are stored in `%LOCALAPPDATA%\ShinxWidget`.

## Play the chase

Choose **Practice chase** in Focus rules and keep the test window active. **Drop a box** sends Shinx around a cardboard obstacle. **Toss a snack** sends it after a snack across the screen. Each tool works once per round. Hold out for seven seconds and the window stays open.

For live browser rounds, check **Let me save distracting tabs with the chase game** in Focus rules and save. The game starts when Shinx goes after a website on your focus list. A saved tab stays open until you switch away and revisit it. Desktop app rules continue to close the configured app windows during focus.

To disconnect the desktop app, remove the unpacked extension and run the registration script with `-Unregister`. Run the registration script again if you move the checkout.

## Sprites and audio

The Shinx artwork for standing, resting, and sleeping is from the [Pokémon Sleep entry on Serebii](https://www.serebii.net/pokemonsleep/pokemon/shinx.shtml). The pixel-art Pokémon frames are from the [PMD Sprite Repository](https://sprites.pmdcollab.org/), with [visitor sprite credits](assets/world-credits.txt) included. The berry icons are from [PokéAPI Sprites](https://github.com/PokeAPI/sprites). The embedded WAV is converted from the cry hosted by [Pokémon Showdown](https://play.pokemonshowdown.com/audio/cries/shinx.mp3). You can mute it in Settings.
