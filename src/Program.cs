using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace ShinxWidget
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] arguments)
        {
            if (arguments.Length > 0 && arguments[0].StartsWith("chrome-extension://", StringComparison.Ordinal))
            {
                if (arguments[0] == BrowserBridge.Origin) BrowserBridge.RunNativeHost();
                return;
            }
            if (arguments.Length == 1 && arguments[0] == "--codex-hook")
            {
                CodexHooks.Relay();
                return;
            }
            if (arguments.Length == 1 && (arguments[0] == "--register-browser" || arguments[0] == "--unregister-browser"))
            {
                try
                {
                    if (arguments[0] == "--register-browser") BrowserRegistration.Install();
                    else BrowserRegistration.Uninstall();
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error.Message);
                    Environment.ExitCode = 1;
                }
                return;
            }

            bool firstInstance;
            using (var settingsSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + BrowserBridge.PipeName + ".Settings"))
            using (var instance = new Mutex(true, @"Local\" + BrowserBridge.PipeName, out firstInstance))
            {
                if (!firstInstance)
                {
                    settingsSignal.Set();
                    return;
                }
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    using (var widget = new Widget())
                    {
                        var registration = ThreadPool.RegisterWaitForSingleObject(settingsSignal,
                            delegate { app.Dispatcher.BeginInvoke((Action)widget.ShowSettings); },
                            null, Timeout.Infinite, false);
                        try { app.Run(); }
                        finally { registration.Unregister(null); }
                    }
                }
                catch (Exception error)
                {
                    MessageBox.Show("Shinx Widget could not start.\n\n" + error.Message, "Shinx Widget",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
    }

    internal sealed class Widget : IDisposable
    {
        private readonly PetWindow pet;
        private readonly BrowserBridge bridge;
        private readonly FocusController focus;
        private readonly WorldState world;
        private readonly Forms.NotifyIcon tray;
        private readonly Forms.ToolStripMenuItem trayFocus;
        private readonly Forms.ToolStripMenuItem trayStay;
        private readonly MenuItem petFocus;
        private readonly MenuItem petStay;
        private readonly Drawing.Icon icon;
        private Window settingsWindow, demo;
        private WorldWindow meadow;
        private Button settingsFocus;
        private TextBlock settingsState;
        private string browserSetup;

        internal Widget()
        {
            var settings = FocusSettings.Load();
            pet = new PetWindow();
            bridge = new BrowserBridge();
            world = new WorldState();
            focus = new FocusController(pet, bridge, settings, world);
            pet.SettingsRequested += ShowSettings;
            pet.StayInPlaceRequested += ToggleStayInPlace;
            pet.FollowMouseRequested += delegate { SetPetMode(PetMode.FollowMouse); };
            pet.WorldRequested += ShowWorld;
            focus.StatusChanged += UpdateStatusLabels;

            icon = CreateIcon();
            tray = new Forms.NotifyIcon { Icon = icon, Visible = true, Text = "Shinx Widget" };
            tray.DoubleClick += delegate { ShowSettings(); };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Settings", null, delegate { ShowSettings(); });
            menu.Items.Add("World", null, delegate { ShowWorld(); });
            trayFocus = (Forms.ToolStripMenuItem)menu.Items.Add("Start focus", null, delegate { ToggleFocus(); });
            trayStay = (Forms.ToolStripMenuItem)menu.Items.Add("Stay in place", null, delegate { ToggleStayInPlace(); });
            menu.Items.Add("Try a test window", null, delegate { OpenDemo(); });
            menu.Items.Add("Practice chase", null, delegate { OpenDemo(true); });
            menu.Items.Add("Bring Shinx back", null, delegate { BringBack(); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit Shinx Widget", null, delegate { Application.Current.Shutdown(); });
            tray.ContextMenuStrip = menu;

            var petMenu = new ContextMenu();
            petMenu.Items.Add(MenuAction("Settings", ShowSettings));
            petMenu.Items.Add(MenuAction("World", ShowWorld));
            petFocus = MenuAction("Start focus", ToggleFocus);
            petMenu.Items.Add(petFocus);
            petStay = MenuAction("Stay in place", ToggleStayInPlace);
            petMenu.Items.Add(petStay);
            petMenu.Items.Add(MenuAction("Try a test window", OpenDemo));
            petMenu.Items.Add(MenuAction("Practice chase", () => OpenDemo(true)));
            petMenu.Items.Add(new Separator());
            petMenu.Items.Add(MenuAction("Exit Shinx Widget", () => Application.Current.Shutdown()));
            petMenu.Opened += delegate { focus.Interrupt(); };
            pet.ContextMenu = petMenu;
            UpdateStayInPlace();

            pet.Show();
            pet.Settle();
            focus.KeepInSelectedArea();
            ShowSettings();
        }

        private static MenuItem MenuAction(string title, Action action)
        {
            var item = new MenuItem { Header = title };
            item.Click += delegate { action(); };
            return item;
        }

        private static Drawing.Icon CreateIcon()
        {
            using (var asset = SpriteClip.OpenAsset("Idle-Anim.png"))
            using (var sheet = new Drawing.Bitmap(asset))
            using (var tile = sheet.Clone(new Drawing.Rectangle(5, 5, 30, 37), Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var bitmap = new Drawing.Bitmap(tile, new Drawing.Size(24, 29)))
            {
                var handle = bitmap.GetHicon();
                try { return (Drawing.Icon)Drawing.Icon.FromHandle(handle).Clone(); }
                finally { WindowsApi.DestroyIcon(handle); }
            }
        }

        private void ToggleFocus()
        {
            if (!focus.Active && focus.Settings.Sites.Length > 0) RegisterBrowser();
            focus.Toggle();
            UpdateFocusLabels();
        }

        private void UpdateFocusLabels()
        {
            string label = focus.Active ? "Stop focus" : "Start focus";
            trayFocus.Text = label;
            petFocus.Header = label;
            if (settingsWindow == null) return;
            settingsFocus.Content = label;
            settingsState.Text = focus.Active ? "Focus is on" : "Focus is off";
        }

        private void BringBack()
        {
            focus.Interrupt();
            pet.Settle();
            focus.ResetRoamingAnchor(clampToArea: true);
        }

        private void ToggleStayInPlace()
        {
            var unlockedMode = focus.Settings.ResumeMouseFollowing ? PetMode.FollowMouse : PetMode.Automatic;
            SetPetMode(focus.Settings.Mode == PetMode.Rest ? unlockedMode : PetMode.Rest);
        }

        private void SetPetMode(PetMode mode)
        {
            var previousMode = focus.Settings.Mode;
            if (previousMode == mode) return;
            var settings = focus.Settings.Copy();
            settings.Behavior = mode.ToString();
            settings.ResumeMouseFollowing = mode == PetMode.Rest && previousMode == PetMode.FollowMouse;
            var feedback = settingsWindow == null ? null : Setting<TextBlock>("PetFeedback");
            SaveSettings(settings, feedback, focus.UpdatePetSettings);
            UpdateStayInPlace();
        }

        private void UpdateStayInPlace()
        {
            bool locked = focus.Settings.Mode == PetMode.Rest;
            trayStay.Text = locked ? (focus.Settings.ResumeMouseFollowing ? "Resume following mouse" : "Let Shinx roam") : "Stay in place";
            petStay.Header = trayStay.Text;
            if (settingsWindow != null) Setting<RadioButton>(focus.Settings.Mode.ToString()).IsChecked = true;
        }

        private T Setting<T>(string name) where T : FrameworkElement
        {
            return (T)settingsWindow.FindName(name);
        }

        private void UpdateStatusLabels()
        {
            if (settingsWindow == null) return;
            Setting<TextBlock>("FocusDetail").Text = focus.FocusDetail ?? "Start focus to watch the app or tab you’re using.";
            Setting<TextBlock>("BrowserConnection").Text = focus.BrowserDetail;
            Setting<TextBlock>("BrowserSetupNote").Text = browserSetup;
            Setting<TextBlock>("PetState").Text = "Shinx is " + focus.PetState.ToLowerInvariant();
            Setting<TextBlock>("CodexState").Text = focus.CodexStatus ??
                (focus.CodexConnected || focus.ChatGptConnected ? "Connected · Idle" : "Waiting for activity");
            Setting<TextBlock>("ChatGptConnection").Text = ChatGptConnectionStatus();
            var weekly = Setting<TextBlock>("WeeklyState");
            weekly.Text = focus.WeeklyStatus;
            weekly.Visibility = focus.WeeklyStatus == null ? Visibility.Collapsed : Visibility.Visible;
            var weeklyDetail = Setting<TextBlock>("WeeklyDetail");
            weeklyDetail.Text = focus.WeeklyDetail ?? "Start a local Codex turn to check weekly usage.";
            weeklyDetail.Visibility = focus.Settings.ShowCodex && focus.Settings.WeeklyUsage ? Visibility.Visible : Visibility.Collapsed;
            var progress = Setting<TextBlock>("ProgressState");
            progress.Text = focus.ProgressStatus;
            progress.Visibility = focus.ProgressStatus == null ? Visibility.Collapsed : Visibility.Visible;
            Setting<TextBlock>("CareStats").Text = focus.CareSummary;
            Setting<TextBlock>("CareNotice").Text = focus.CareFeedback ?? "Hover over Shinx to feed, play, or nap.";
        }

        private string ChatGptConnectionStatus()
        {
            if (!focus.Settings.ShowCodex || !focus.Settings.ShowChatGpt)
                return "Enable Show activity above Shinx and Show ChatGPT.com replies below.";
            if (!focus.ChatGptConnected)
                return browserSetup ?? "Load the Shinx extension in Chrome or Edge, then select Connect browser.";
            int? pages = focus.ChatGptPages;
            if (!pages.HasValue) return "Browser connected. Reload the Shinx extension to check ChatGPT.com tab access.";
            if (pages == 0) return "Browser connected. Open or refresh ChatGPT.com and check the Shinx extension’s site access.";
            string tabs = "Watching " + pages + (pages == 1 ? " ChatGPT.com tab." : " ChatGPT.com tabs.");
            int working = focus.ChatGptWorking;
            if (working > 0) return tabs + " " + working + (working == 1 ? " reply in progress." : " replies in progress.");
            return tabs + (focus.ChatGptSeen ? " Waiting for the next reply." : " No reply detected yet.");
        }

        internal void ShowSettings()
        {
            if (settingsWindow != null)
            {
                if (settingsWindow.WindowState == WindowState.Minimized) settingsWindow.WindowState = WindowState.Normal;
                settingsWindow.Activate();
                return;
            }

            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("ShinxWidget.Settings.xaml"))
                settingsWindow = (Window)XamlReader.Load(source);
            Setting<Image>("Portrait").Source = SpriteClip.LoadImage("Settings-Portrait.png");
            settingsFocus = Setting<Button>("FocusToggle");
            settingsState = Setting<TextBlock>("FocusState");
            SetUpFocusPage();
            SetUpPetPage();
            SetUpCodexPage();
            Setting<Button>("ExitWidget").Click += delegate { Application.Current.Shutdown(); };
            foreach (string page in new[] { "Focus", "Pet", "Codex" })
            {
                string selected = page;
                Setting<RadioButton>(page + "Tab").Checked += delegate
                {
                    foreach (string name in new[] { "Focus", "Pet", "Codex" })
                        Setting<Panel>(name + "Page").Visibility = name == selected ? Visibility.Visible : Visibility.Collapsed;
                };
            }
            settingsWindow.Closed += delegate { settingsWindow = null; settingsFocus = null; settingsState = null; };
            UpdateFocusLabels();
            UpdateStatusLabels();
            settingsWindow.Show();
        }

        private void SetUpFocusPage()
        {
            var apps = Setting<TextBox>("Apps");
            var sites = Setting<TextBox>("Sites");
            var delay = Setting<TextBox>("Delay");
            var sound = Setting<CheckBox>("Sound");
            var chase = Setting<CheckBox>("TabChase");
            var feedback = Setting<TextBlock>("FocusFeedback");

            apps.Text = String.Join(Environment.NewLine, focus.Settings.Apps.Select(name => name + ".exe"));
            sites.Text = String.Join(Environment.NewLine, focus.Settings.Sites);
            delay.Text = focus.Settings.DelaySeconds.ToString();
            sound.IsChecked = focus.Settings.Sound;
            chase.IsChecked = focus.Settings.TabChase;
            Setting<Button>("DemoButton").Click += delegate { OpenDemo(); };
            Setting<Button>("ChaseDemo").Click += delegate { OpenDemo(true); };
            Setting<Button>("ConnectBrowser").Click += delegate { RegisterBrowser(); };
            Setting<Button>("ChooseApp").Click += delegate
            {
                var picker = new OpenFileDialog { Filter = "Windows apps (*.exe)|*.exe", Title = "Choose an app" };
                if (picker.ShowDialog(settingsWindow) == true)
                {
                    string selected = Path.GetFileName(picker.FileName);
                    if (!FocusSettings.Lines(apps.Text).Contains(selected, StringComparer.OrdinalIgnoreCase))
                        apps.Text = (apps.Text.TrimEnd() + Environment.NewLine + selected).TrimStart();
                }
            };
            Func<bool> save = () => TrySave(apps.Text, sites.Text, delay.Text, sound.IsChecked == true,
                chase.IsChecked == true, feedback);
            Setting<Button>("SaveFocus").Click += delegate { save(); };
            settingsFocus.Click += delegate
            {
                if (focus.Active || save()) ToggleFocus();
            };
        }

        private void RegisterBrowser()
        {
            try
            {
                BrowserRegistration.Install();
                browserSetup = "Windows connection ready. Click the Shinx icon in Chrome or Edge to reconnect.";
            }
            catch (IOException) { browserSetup = "Windows couldn’t write the browser connection file."; }
            catch (UnauthorizedAccessException) { browserSetup = "Windows denied access to the browser connection."; }
            catch (System.Security.SecurityException) { browserSetup = "Windows denied access to the browser connection."; }
            UpdateStatusLabels();
        }

        private void SetUpPetPage()
        {
            Setting<RadioButton>(focus.Settings.Mode.ToString()).IsChecked = true;
            var keepStatsFull = Setting<CheckBox>("KeepCareStatsFull");
            keepStatsFull.IsChecked = focus.KeepCareStatsFull;
            keepStatsFull.Click += delegate
            {
                focus.SetCareStats(keepStatsFull.IsChecked == true);
                keepStatsFull.IsChecked = focus.KeepCareStatsFull;
                UpdateStatusLabels();
            };
            Setting<Button>("RefillCareStats").Click += delegate
            {
                focus.SetCareStats(focus.KeepCareStatsFull, refill: true);
                UpdateStatusLabels();
            };
            var pixel = Setting<CheckBox>("PixelArt");
            var feedback = Setting<TextBlock>("PetFeedback");
            pixel.IsChecked = focus.Settings.ClassicArt;
            var shiny = Setting<CheckBox>("ShinyEncounters");
            var rate = Setting<ComboBox>("ShinyRate");
            foreach (int value in FocusSettings.ShinyRates)
                rate.Items.Add(new ComboBoxItem { Content = "1 in " + value, Tag = value });
            rate.SelectedIndex = Array.IndexOf(FocusSettings.ShinyRates, focus.Settings.ShinyDenominator);
            shiny.IsChecked = focus.Settings.ShinyEncounters;
            rate.IsEnabled = focus.Settings.ShinyEncounters;
            shiny.Click += delegate
            {
                var preferences = focus.Settings.Copy();
                preferences.ShinyEncounters = shiny.IsChecked == true;
                if (!SaveSettings(preferences, feedback, focus.UpdatePetSettings)) shiny.IsChecked = focus.Settings.ShinyEncounters;
                rate.IsEnabled = focus.Settings.ShinyEncounters;
            };
            rate.SelectionChanged += delegate
            {
                var item = rate.SelectedItem as ComboBoxItem;
                if (item == null || (int)item.Tag == focus.Settings.ShinyDenominator) return;
                var preferences = focus.Settings.Copy();
                preferences.ShinyDenominator = (int)item.Tag;
                if (!SaveSettings(preferences, feedback, focus.UpdatePetSettings))
                    rate.SelectedIndex = Array.IndexOf(FocusSettings.ShinyRates, focus.Settings.ShinyDenominator);
            };
            foreach (PetMode mode in Enum.GetValues(typeof(PetMode)))
            {
                var selected = mode;
                Setting<RadioButton>(mode.ToString()).Checked += delegate { SetPetMode(selected); };
            }
            pixel.Click += delegate
            {
                var preferences = focus.Settings.Copy();
                preferences.ClassicArt = pixel.IsChecked == true;
                SaveSettings(preferences, feedback, focus.UpdatePetSettings);
            };
            Setting<Button>("WalkNow").Click += delegate { focus.WalkNow(); };
            Setting<Button>("BringBack").Click += delegate { BringBack(); };
            Setting<Button>("OpenWorld").Click += delegate { ShowWorld(); };
            Setting<Button>("OpenAdminDex").Click += delegate { OpenWorld(adminDex: true); };
            SetUpRoaming(feedback);
        }

        private void SetUpRoaming(TextBlock feedback)
        {
            var width = Setting<TextBox>("RoamWidth");
            var height = Setting<TextBox>("RoamHeight");
            var diagonal = Setting<CheckBox>("RoamDiagonally");
            var label = Setting<TextBlock>("RoamStatus");
            Action refresh = delegate
            {
                width.Text = focus.Settings.RoamWidth.ToString();
                height.Text = focus.Settings.RoamHeight.ToString();
                diagonal.IsChecked = focus.Settings.RoamDiagonally;
                label.Text = RoamArea.Center(focus.Settings).HasValue ? "Fixed area on screen" : "Area follows where you place Shinx";
            };
            refresh();
            Setting<Button>("SaveRoam").Click += delegate
            {
                int pixelsWide, pixelsHigh;
                if (!Int32.TryParse(width.Text, out pixelsWide) || pixelsWide < 24 || pixelsWide > 4000 ||
                    !Int32.TryParse(height.Text, out pixelsHigh) || pixelsHigh < 24 || pixelsHigh > 2400)
                {
                    feedback.Text = "Use 24–4000 for width and 24–2400 for height.";
                    return;
                }
                var preferences = focus.Settings.Copy();
                preferences.RoamWidth = pixelsWide;
                preferences.RoamHeight = pixelsHigh;
                preferences.RoamDiagonally = diagonal.IsChecked == true;
                if (SaveSettings(preferences, feedback, focus.UpdatePetSettings)) refresh();
            };
            Setting<Button>("PickRoam").Click += delegate
            {
                var preferences = focus.Settings.Copy();
                preferences.RoamDiagonally = diagonal.IsChecked == true;
                if (RoamArea.Pick(settingsWindow, preferences) && SaveSettings(preferences, feedback, focus.UpdatePetSettings))
                    refresh();
            };
            Setting<Button>("FollowRoam").Click += delegate
            {
                var preferences = focus.Settings.Copy();
                preferences.RoamCenterX = preferences.RoamCenterY = null;
                if (SaveSettings(preferences, feedback, focus.UpdatePetSettings)) refresh();
            };
        }

        private void ShowWorld()
        {
            OpenWorld(adminDex: false);
        }

        private void OpenWorld(bool adminDex)
        {
            if (meadow == null)
            {
                meadow = new WorldWindow(world, focus);
                meadow.Closed += delegate { meadow = null; };
            }
            meadow.Show(adminDex);
        }

        private void SetUpCodexPage()
        {
            var show = Setting<CheckBox>("ShowCodex");
            var chatGpt = Setting<CheckBox>("ShowChatGpt");
            var celebrate = Setting<CheckBox>("Celebrate");
            var weekly = Setting<CheckBox>("WeeklyUsage");
            var progress = Setting<CheckBox>("CodexProgress");
            var feedback = Setting<TextBlock>("CodexFeedback");
            show.IsChecked = focus.Settings.ShowCodex;
            chatGpt.IsChecked = focus.Settings.ShowChatGpt;
            celebrate.IsChecked = focus.Settings.Celebrate;
            weekly.IsChecked = focus.Settings.WeeklyUsage;
            progress.IsChecked = focus.Settings.CodexProgress;
            RoutedEventHandler change = delegate
            {
                var preferences = focus.Settings.Copy();
                preferences.ShowCodex = show.IsChecked == true;
                preferences.ShowChatGpt = chatGpt.IsChecked == true;
                preferences.Celebrate = celebrate.IsChecked == true;
                preferences.WeeklyUsage = weekly.IsChecked == true;
                preferences.CodexProgress = progress.IsChecked == true;
                SaveSettings(preferences, feedback, focus.UpdatePetSettings);
                UpdateStatusLabels();
            };
            show.Click += change;
            chatGpt.Click += change;
            celebrate.Click += change;
            weekly.Click += change;
            progress.Click += change;
            Setting<Button>("PreviewCodex").Click += delegate { focus.PreviewCodex(); };
            Setting<Button>("ConnectCodex").Click += delegate { ConfigureCodex(true, feedback); };
            Setting<Button>("ConnectChatGpt").Click += delegate { RegisterBrowser(); };
            Setting<Button>("DisconnectCodex").Click += delegate { ConfigureCodex(false, feedback); };
        }

        private void ConfigureCodex(bool install, TextBlock feedback)
        {
            try
            {
                CodexHooks.Configure(CodexHooks.ConfigPath, install);
                if (!install) focus.ClearCodex();
                feedback.Text = install ? "Shinx hooks installed. Reload VS Code and trust them in Codex." :
                    "Shinx hooks removed. Reload VS Code to apply the change.";
            }
            catch (Exception error)
            {
                feedback.Text = "Couldn’t update Codex hooks. " + error.Message;
            }
        }

        private bool TrySave(string apps, string sites, string delay, bool sound, bool tabChase, TextBlock feedback)
        {
            int seconds;
            var executables = FocusSettings.Lines(apps).Select(FocusSettings.NormalizeApp).ToArray();
            var domains = FocusSettings.Lines(sites).Select(FocusSettings.NormalizeHost).ToArray();
            if (executables.Any(name => !FocusSettings.IsEligibleApp(name)))
                feedback.Text = "Use executable names for desktop apps. Put browser distractions under Websites.";
            else if (domains.Any(domain => domain == null))
                feedback.Text = "Enter a valid domain such as example.com on each website line.";
            else if (!Int32.TryParse(delay, out seconds) || seconds < 2 || seconds > 60)
                feedback.Text = "Choose a wait between 2 and 60 seconds.";
            else
            {
                var rules = focus.Settings.Copy();
                rules.Apps = executables.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                rules.Sites = domains.Distinct().ToArray();
                rules.DelaySeconds = seconds;
                rules.Sound = sound;
                rules.TabChase = tabChase;
                return SaveSettings(rules, feedback, focus.UpdateSettings);
            }
            return false;
        }

        private static bool SaveSettings(FocusSettings settings, TextBlock feedback, Action<FocusSettings> apply)
        {
            try
            {
                settings.Save();
                apply(settings);
                if (feedback != null) feedback.Text = "Settings saved.";
                return true;
            }
            catch (IOException) { if (feedback != null) feedback.Text = "Windows couldn’t save the settings."; }
            catch (UnauthorizedAccessException) { if (feedback != null) feedback.Text = "Windows couldn’t save the settings."; }
            return false;
        }

        private void OpenDemo()
        {
            OpenDemo(false);
        }

        private void OpenDemo(bool practice)
        {
            if (demo == null)
            {
                demo = new Window
                {
                    Title = "Shinx test window",
                    Width = 360,
                    Height = 145,
                    ResizeMode = ResizeMode.NoResize,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    Content = new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(24),
                        FontSize = 15
                    }
                };
                demo.Closed += delegate { demo = null; };
                demo.Show();
            }
            ((TextBlock)demo.Content).Text = practice ?
                "Keep this window active. Use the chase controls to stall Shinx until the timer runs out." :
                "Keep this window active and watch Shinx close it. Click Shinx or switch windows to interrupt.";
            demo.Activate();
            focus.ArmDemo(new WindowInteropHelper(demo).Handle, practice);
        }

        public void Dispose()
        {
            tray.Visible = false;
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
            focus.StatusChanged -= UpdateStatusLabels;
            focus.Dispose();
            bridge.Dispose();
            icon.Dispose();
        }
    }
}
