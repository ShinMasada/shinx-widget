# Shinx Widget

Shinx lives above your Windows apps. Click it to pet it, drag it to a new spot, or right-click it for focus controls. During a focus session, Shinx walks over to a matching app or browser tab, cries, taps the close target, and walks back.

## Run on Windows

Use 64-bit Windows 10 or 11 with .NET Framework 4.8. Windows PowerShell builds the app with the Windows .NET Framework compiler.

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
Start-Process .\bin\ShinxWidget.exe
~~~

Choose **Try a test window** in Settings to see the animation. Leave the test window active and it will close on the paw tap. Switch windows or click Shinx during the approach to interrupt it.

To use focus mode, add the apps you want Shinx to close under **Desktop apps**, set a delay, and choose **Start focus**. The list takes one executable per line, such as `steam.exe`. You can also browse for an executable. Focus starts off each time you launch the widget. The tray menu includes **Stop focus**, **Bring Shinx back**, and **Exit Shinx Widget**.

## Close browser tabs

1. With the desktop app built, register the local browser connection.

   ~~~powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\browser\register.ps1
   ~~~

2. In Chrome open `chrome://extensions`, or in Edge open `edge://extensions`. Enable **Developer mode**, choose **Load unpacked**, and select this repo’s `browser` folder. Repeat in each browser or profile where you want Shinx.
3. With the widget running, click the extension’s toolbar icon to connect. In the widget’s **Websites** field, enter one domain per line, such as `youtube.com`, then start focus. A domain also matches its subdomains.

Shinx uses a small X near the tab strip for the animation and closes the matching tab by ID. Pinned tabs and the last tab in a window stay open. The extension needs tab permission to read the active tab’s URL. It sends the domain and tab identifiers to the desktop widget through a local connection. Settings are stored in `%LOCALAPPDATA%\ShinxWidget`.

To disconnect the desktop app, remove the unpacked extension and run the registration script with `-Unregister`. Run the registration script again if you move the checkout.

## Sprites and audio

The bundled Shinx idle, walk, and attack frames are from the [PMD Sprite Repository](https://sprites.pmdcollab.org/#0403). The upstream credits attribute them to CHUNSOFT. The cry is hosted by [Pokémon Showdown](https://play.pokemonshowdown.com/audio/cries/shinx.mp3). You can mute it in Settings.
