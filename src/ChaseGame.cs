using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ShinxWidget
{
    internal enum ChaseTool { Box, Berry }

    internal sealed class ChaseGame : IDisposable
    {
        internal const double RoundSeconds = 7;
        private const double Cooldown = 0.65;
        private static readonly ControlTemplate ToolTemplate = MakeToolTemplate();

        private sealed class Marker
        {
            internal Window Window;
            internal IntPtr Handle;
            internal Point From, Target;
            internal double Started, Flight;
        }

        private readonly Action<ChaseTool> choose;
        private readonly Dictionary<int, Marker> markers = new Dictionary<int, Marker>();
        private Window panel;
        private TextBlock title, timer;
        private Button box, berry;
        private double end, dismiss, boxReady, berryReady;
        private int used;

        internal ChaseGame(Action<ChaseTool> choose)
        {
            this.choose = choose;
        }

        internal bool Active { get; private set; }
        internal double Remaining(double now) { return Math.Max(0, end - now); }

        internal void Start(Point pet, double scale, double now, string target)
        {
            if (panel == null) MakePanel();
            Active = true;
            end = now + RoundSeconds;
            title.Text = "Save " + target;
            used = 0;
            boxReady = berryReady = now;
            box.IsEnabled = berry.IsEnabled = true;
            timer.Text = "Hold out for " + RoundSeconds.ToString("0.0") + " s";
            var area = WindowsApi.WorkArea(pet);
            panel.Show();
            IntPtr handle = new WindowInteropHelper(panel).Handle;
            WindowsApi.Rectangle bounds;
            WindowsApi.GetWindowRect(handle, out bounds);
            WindowsApi.MoveOverlay(handle, area.Left + (int)(24 * scale), area.Bottom - bounds.Height - (int)(24 * scale));
        }

        internal int? Use(ChaseTool tool, Point from, Point position, double now)
        {
            bool isBox = tool == ChaseTool.Box;
            if (!Active || now >= end || now < (isBox ? boxReady : berryReady)) return null;
            if (isBox) boxReady = now + Cooldown;
            else berryReady = now + Cooldown;
            (isBox ? box : berry).IsEnabled = false;
            var window = MakeMarker(tool);
            window.Show();
            var marker = new Marker { Window = window, Handle = new WindowInteropHelper(window).Handle,
                From = from, Target = position, Started = now, Flight = isBox ? 0.20 : 0.32 };
            markers.Add(++used, marker);
            MoveMarker(marker, from);
            return used;
        }

        internal void RemoveMarker(int id)
        {
            Marker marker;
            if (!markers.TryGetValue(id, out marker)) return;
            marker.Window.Close();
            markers.Remove(id);
        }

        private static void MoveMarker(Marker marker, Point position)
        {
            WindowsApi.Rectangle bounds;
            if (WindowsApi.GetWindowRect(marker.Handle, out bounds))
                WindowsApi.MoveOverlay(marker.Handle, (int)(position.X - bounds.Width / 2.0),
                    (int)(position.Y - bounds.Height / 2.0));
        }

        internal void Update(double now)
        {
            if (Active)
            {
                timer.Text = "Hold out for " + Remaining(now).ToString("0.0") + " s" + (used == 0 ? "" : "  ·  " + used + " used");
                box.IsEnabled = now < end && now >= boxReady;
                berry.IsEnabled = now < end && now >= berryReady;
                foreach (var marker in markers.Values)
                {
                    if (marker.Flight == 0) continue;
                    double progress = Math.Min(1, (now - marker.Started) / marker.Flight);
                    var position = marker.From + (marker.Target - marker.From) * progress;
                    position.Y -= 27 * Math.Sin(progress * Math.PI);
                    MoveMarker(marker, position);
                    if (progress == 1) marker.Flight = 0;
                }
            }
            else if (panel != null && panel.IsVisible && now >= dismiss) panel.Hide();
        }

        internal void Finish(string message, double now)
        {
            if (!Active) return;
            Active = false;
            dismiss = now + 2.8;
            title.Text = message;
            timer.Text = "";
            box.IsEnabled = berry.IsEnabled = false;
            ClearMarkers();
        }

        private void ClearMarkers()
        {
            foreach (var marker in markers.Values)
                if (!marker.Window.Dispatcher.HasShutdownStarted) marker.Window.Close();
            markers.Clear();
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
            berry = ToolButton("Toss a berry", ChaseTool.Berry);
            berry.Margin = new Thickness(7, 0, 0, 0);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(box);
            buttons.Children.Add(berry);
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
                Content = label, Padding = new Thickness(9, 5, 9, 5), Focusable = false, Template = ToolTemplate,
                Background = new SolidColorBrush(Color.FromRgb(42, 60, 85)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(102, 133, 175)),
                Foreground = Brushes.White, Cursor = System.Windows.Input.Cursors.Hand
            };
            control.Click += delegate { choose(tool); };
            return control;
        }

        private static ControlTemplate MakeToolTemplate()
        {
            var surface = new FrameworkElementFactory(typeof(Border));
            surface.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            surface.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            surface.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            surface.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            surface.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var caption = new FrameworkElementFactory(typeof(ContentPresenter));
            caption.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            caption.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            surface.AppendChild(caption);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = surface };
            var coolingDown = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            coolingDown.Setters.Add(new Setter(UIElement.OpacityProperty, 0.6));
            template.Triggers.Add(coolingDown);
            return template;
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
            ClearMarkers();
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
