using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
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

            bool firstInstance;
            using (var instance = new Mutex(true, @"Local\" + BrowserBridge.PipeName, out firstInstance))
            {
                if (!firstInstance) return;
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    using (var widget = new Widget())
                        app.Run();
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
        private readonly Forms.NotifyIcon tray;
        private readonly Forms.ToolStripMenuItem trayFocus;
        private readonly MenuItem petFocus;
        private readonly Drawing.Icon icon;
        private Window settingsWindow, demo;
        private Button settingsFocus;
        private TextBlock settingsState;

        internal Widget()
        {
            bool firstRun;
            var settings = FocusSettings.Load(out firstRun);
            pet = new PetWindow();
            bridge = new BrowserBridge();
            focus = new FocusController(pet, bridge, settings);

            icon = CreateIcon();
            tray = new Forms.NotifyIcon { Icon = icon, Visible = true, Text = "Shinx Widget" };
            tray.DoubleClick += delegate { ShowSettings(); };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Settings", null, delegate { ShowSettings(); });
            trayFocus = (Forms.ToolStripMenuItem)menu.Items.Add("Start focus", null, delegate { ToggleFocus(); });
            menu.Items.Add("Try a test window", null, delegate { OpenDemo(); });
            menu.Items.Add("Bring Shinx back", null, delegate { BringBack(); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit Shinx Widget", null, delegate { Application.Current.Shutdown(); });
            tray.ContextMenuStrip = menu;

            var petMenu = new ContextMenu();
            petMenu.Items.Add(MenuAction("Settings", ShowSettings));
            petFocus = MenuAction("Start focus", ToggleFocus);
            petMenu.Items.Add(petFocus);
            petMenu.Items.Add(MenuAction("Try a test window", OpenDemo));
            petMenu.Items.Add(new Separator());
            petMenu.Items.Add(MenuAction("Exit Shinx Widget", () => Application.Current.Shutdown()));
            petMenu.Opened += delegate { focus.Interrupt(); };
            pet.ContextMenu = petMenu;

            pet.Show();
            pet.Settle();
            if (firstRun) ShowSettings();
        }

        private static MenuItem MenuAction(string title, Action action)
        {
            var item = new MenuItem { Header = title };
            item.Click += delegate { action(); };
            return item;
        }

        private static Drawing.Icon CreateIcon()
        {
            using (var sheet = new Drawing.Bitmap(Path.Combine(PetWindow.AssetFolder, "Idle-Anim.png")))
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
        }

        private void ShowSettings()
        {
            if (settingsWindow != null)
            {
                if (settingsWindow.WindowState == WindowState.Minimized) settingsWindow.WindowState = WindowState.Normal;
                settingsWindow.Activate();
                return;
            }

            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("ShinxWidget.Settings.xaml"))
                settingsWindow = (Window)XamlReader.Load(source);
            var apps = (TextBox)settingsWindow.FindName("Apps");
            var sites = (TextBox)settingsWindow.FindName("Sites");
            var delay = (TextBox)settingsWindow.FindName("Delay");
            var sound = (CheckBox)settingsWindow.FindName("Sound");
            var feedback = (TextBlock)settingsWindow.FindName("Feedback");
            var portrait = (Image)settingsWindow.FindName("Portrait");
            var idle = SpriteClip.LoadImage(Path.Combine(PetWindow.AssetFolder, "Idle-Anim.png"));
            portrait.Source = new CroppedBitmap(idle, new Int32Rect(1, 6, 38, 36));
            settingsFocus = (Button)settingsWindow.FindName("FocusToggle");
            settingsState = (TextBlock)settingsWindow.FindName("FocusState");

            apps.Text = String.Join(Environment.NewLine, focus.Settings.Apps.Select(name => name + ".exe"));
            sites.Text = String.Join(Environment.NewLine, focus.Settings.Sites);
            delay.Text = focus.Settings.DelaySeconds.ToString();
            sound.IsChecked = focus.Settings.Sound;
            ((Button)settingsWindow.FindName("DemoButton")).Click += delegate { OpenDemo(); };
            ((Button)settingsWindow.FindName("ChooseApp")).Click += delegate
            {
                var picker = new OpenFileDialog { Filter = "Windows apps (*.exe)|*.exe", Title = "Choose an app" };
                if (picker.ShowDialog(settingsWindow) == true)
                {
                    string selected = Path.GetFileName(picker.FileName);
                    if (!FocusSettings.Lines(apps.Text).Contains(selected, StringComparer.OrdinalIgnoreCase))
                        apps.Text = (apps.Text.TrimEnd() + Environment.NewLine + selected).TrimStart();
                }
            };
            Func<bool> save = () => TrySave(apps.Text, sites.Text, delay.Text, sound.IsChecked == true, feedback);
            ((Button)settingsWindow.FindName("Save")).Click += delegate { save(); };
            settingsFocus.Click += delegate
            {
                if (focus.Active || save()) ToggleFocus();
            };
            settingsWindow.Closed += delegate { settingsWindow = null; settingsFocus = null; settingsState = null; };
            UpdateFocusLabels();
            settingsWindow.Show();
        }

        private bool TrySave(string apps, string sites, string delay, bool sound, TextBlock feedback)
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
                var rules = new FocusSettings
                {
                    Apps = executables.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    Sites = domains.Distinct().ToArray(),
                    DelaySeconds = seconds,
                    Sound = sound
                };
                try
                {
                    rules.Save();
                    focus.UpdateSettings(rules);
                    feedback.Text = "Settings saved.";
                    return true;
                }
                catch (IOException) { feedback.Text = "Windows couldn’t save the settings."; }
                catch (UnauthorizedAccessException) { feedback.Text = "Windows couldn’t save the settings."; }
            }
            return false;
        }

        private void OpenDemo()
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
                        Text = "Keep this window active and watch Shinx close it. Click Shinx or switch windows to interrupt.",
                        TextWrapping = TextWrapping.Wrap,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(24),
                        FontSize = 15
                    }
                };
                demo.Closed += delegate { demo = null; };
                demo.Show();
            }
            demo.Activate();
            focus.ArmDemo(new WindowInteropHelper(demo).Handle);
        }

        public void Dispose()
        {
            tray.Visible = false;
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
            focus.Dispose();
            bridge.Dispose();
            icon.Dispose();
        }
    }
}
