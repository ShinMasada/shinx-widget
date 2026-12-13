using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ShinxWidget
{
    internal enum ChaseTool { Box, Snack }

    internal sealed class ChaseGame : IDisposable
    {
        internal const double RoundSeconds = 7;
        private readonly Action<ChaseTool> choose;
        private Window panel, boxMarker, snackMarker;
        private TextBlock title, timer;
        private Button box, snack;
        private double end, dismiss;

        internal ChaseGame(Action<ChaseTool> choose)
        {
            this.choose = choose;
        }

        internal bool Active { get; private set; }
        internal double Remaining(double now) { return Math.Max(0, end - now); }

        internal void Start(Point pet, double scale, double now, bool practice)
        {
            if (panel == null) MakePanel();
            Active = true;
            end = now + RoundSeconds;
            title.Text = practice ? "Save the test window" : "Save this tab";
            box.IsEnabled = snack.IsEnabled = true;
            timer.Text = "Hold out for " + RoundSeconds.ToString("0.0") + " s";
            var area = WindowsApi.WorkArea(pet);
            panel.Show();
            IntPtr handle = new WindowInteropHelper(panel).Handle;
            WindowsApi.Rectangle bounds;
            WindowsApi.GetWindowRect(handle, out bounds);
            WindowsApi.MoveOverlay(handle, area.Left + (int)(24 * scale), area.Bottom - bounds.Height - (int)(24 * scale));
        }

        internal bool Use(ChaseTool tool, Point position)
        {
            var control = tool == ChaseTool.Box ? box : snack;
            if (!Active || !control.IsEnabled) return false;
            control.IsEnabled = false;
            Window marker;
            if (tool == ChaseTool.Box)
                marker = boxMarker ?? (boxMarker = MakeMarker(tool));
            else
                marker = snackMarker ?? (snackMarker = MakeMarker(tool));
            marker.Show();
            IntPtr handle = new WindowInteropHelper(marker).Handle;
            WindowsApi.Rectangle bounds;
            WindowsApi.GetWindowRect(handle, out bounds);
            WindowsApi.MoveOverlay(handle, (int)(position.X - bounds.Width / 2.0), (int)(position.Y - bounds.Height / 2.0));
            return true;
        }

        internal void SnackReached()
        {
            if (snackMarker != null) snackMarker.Hide();
        }

        internal void Update(double now)
        {
            if (Active) timer.Text = "Hold out for " + Remaining(now).ToString("0.0") + " s";
            else if (panel != null && panel.IsVisible && now >= dismiss) panel.Hide();
        }

        internal void Finish(string message, double now)
        {
            if (!Active) return;
            Active = false;
            dismiss = now + 2.8;
            title.Text = message;
            timer.Text = "";
            box.IsEnabled = snack.IsEnabled = false;
            if (boxMarker != null) boxMarker.Hide();
            if (snackMarker != null) snackMarker.Hide();
        }

        private void MakePanel()
        {
            panel = Overlay(250, 116, false);
            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(19, 29, 46)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(83, 110, 147)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9, 12, 9)
            };
            var content = new StackPanel();
            title = new TextBlock { Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.SemiBold };
            timer = new TextBlock { Foreground = Brushes.Gold, FontSize = 12, Height = 19, Margin = new Thickness(0, 3, 0, 7) };
            box = ToolButton("Drop a box", ChaseTool.Box);
            snack = ToolButton("Toss a snack", ChaseTool.Snack);
            snack.Margin = new Thickness(7, 0, 0, 0);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(box);
            buttons.Children.Add(snack);
            content.Children.Add(title);
            content.Children.Add(timer);
            content.Children.Add(buttons);
            card.Child = content;
            panel.Content = card;
        }

        private Button ToolButton(string label, ChaseTool tool)
        {
            var control = new Button
            {
                Content = label, Padding = new Thickness(9, 5, 9, 5), Focusable = false,
                Background = new SolidColorBrush(Color.FromRgb(42, 60, 85)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(102, 133, 175)),
                Foreground = Brushes.White, Cursor = System.Windows.Input.Cursors.Hand
            };
            control.Click += delegate { choose(tool); };
            return control;
        }

        private static Window MakeMarker(ChaseTool tool)
        {
            var marker = Overlay(40, 40, true);
            marker.Content = new MarkerArtwork(tool);
            return marker;
        }

        private static Window Overlay(double width, double height, bool clickThrough)
        {
            var window = new Window
            {
                Width = width, Height = height, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
                ShowActivated = false, Topmost = true, Focusable = false
            };
            window.SourceInitialized += delegate
            {
                var source = (HwndSource)PresentationSource.FromVisual(window);
                WindowsApi.ConfigureOverlay(source.Handle, clickThrough);
                source.AddHook(PetWindow.KeepFocus);
            };
            return window;
        }

        public void Dispose()
        {
            if (panel != null && !panel.Dispatcher.HasShutdownStarted) panel.Close();
            if (boxMarker != null && !boxMarker.Dispatcher.HasShutdownStarted) boxMarker.Close();
            if (snackMarker != null && !snackMarker.Dispatcher.HasShutdownStarted) snackMarker.Close();
        }

        private sealed class MarkerArtwork : FrameworkElement
        {
            private readonly ChaseTool tool;
            private static readonly Brush Outline = new SolidColorBrush(Color.FromRgb(74, 47, 37));
            private static readonly Brush Cardboard = new SolidColorBrush(Color.FromRgb(206, 156, 102));
            private static readonly Brush Tape = new SolidColorBrush(Color.FromRgb(254, 218, 150));
            private static readonly Brush Berry = new SolidColorBrush(Color.FromRgb(244, 113, 141));
            private static readonly Brush Leaf = new SolidColorBrush(Color.FromRgb(135, 216, 139));

            internal MarkerArtwork(ChaseTool tool) { this.tool = tool; }

            protected override void OnRender(DrawingContext context)
            {
                var pen = new Pen(Outline, 1.5);
                if (tool == ChaseTool.Box)
                {
                    context.DrawRoundedRectangle(Cardboard, pen, new Rect(5, 10, 30, 24), 2, 2);
                    context.DrawRectangle(Tape, null, new Rect(17, 11, 6, 15));
                    context.DrawLine(pen, new Point(6, 17), new Point(33, 17));
                }
                else
                {
                    context.DrawEllipse(Berry, pen, new Point(20, 22), 10, 9);
                    context.DrawEllipse(Leaf, null, new Point(22, 12), 5, 3);
                    context.DrawEllipse(Brushes.White, null, new Point(17, 20), 2, 2);
                }
            }
        }
    }
}
