using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ShinxWidget
{
    internal static class RoamArea
    {
        internal static Point? Center(FocusSettings settings)
        {
            if (!settings.RoamCenterX.HasValue || !settings.RoamCenterY.HasValue) return null;
            return new Point(settings.RoamCenterX.Value, settings.RoamCenterY.Value);
        }

        internal static Rect Bounds(WindowsApi.Rectangle work, Point center, double scale, FocusSettings settings)
        {
            // Leave room for the sprite when an area touches the edge of a display.
            double left = work.Left + 28 * scale, right = work.Right - 28 * scale;
            double top = work.Top + 23 * scale, bottom = work.Bottom - (Center(settings).HasValue ? 28 : 104) * scale;
            if (right < left || bottom < top) return Rect.Empty;
            double width = Math.Min(right - left, settings.RoamWidth * scale);
            double height = Math.Min(bottom - top, settings.RoamHeight * scale);
            if (Center(settings).HasValue)
            {
                var fixedArea = new Rect(center.X - width / 2, center.Y - height / 2, width, height);
                fixedArea.Intersect(new Rect(left, top, right - left, bottom - top));
                if (!fixedArea.IsEmpty) return fixedArea;
            }
            return new Rect(Math.Max(left, Math.Min(right - width, center.X - width / 2)),
                Math.Max(top, Math.Min(bottom - height, center.Y - height / 2)), width, height);
        }

        internal static Point Clamp(Rect bounds, Point position)
        {
            return new Point(Math.Max(bounds.Left, Math.Min(bounds.Right, position.X)),
                Math.Max(bounds.Top, Math.Min(bounds.Bottom, position.Y)));
        }

        internal static Point Destination(Rect bounds, Point current, double scale, bool diagonal, Random random)
        {
            Point best = current;
            double bestLength = 0;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                double angle = diagonal && random.Next(10) >= 4 ? random.NextDouble() * 2 * Math.PI :
                    (random.Next(2) == 0 ? 0 : Math.PI);
                double distance = (14 + 30 * random.NextDouble()) * scale;
                var offset = new Vector(Math.Cos(angle) * distance, Math.Sin(angle) * distance);
                var point = Clamp(bounds, current + offset);
                double length = (point - current).Length;
                if (length >= 12 * scale) return point;
                if (length <= bestLength) continue;
                best = point;
                bestLength = length;
            }
            if (bestLength >= 3 * scale) return best;
            double farSide = current.X - bounds.Left > bounds.Right - current.X ? bounds.Left : bounds.Right;
            double step = Math.Min(12 * scale, Math.Abs(farSide - current.X));
            return new Point(current.X + Math.Sign(farSide - current.X) * step, current.Y);
        }

        internal static bool Pick(Window owner, FocusSettings settings)
        {
            var monitor = WindowsApi.WorkArea(WindowsApi.Cursor());
            if (monitor.Width < 60 || monitor.Height < 60) return false;
            var window = new Window
            {
                Owner = owner, Width = 640, Height = 420, WindowStyle = WindowStyle.None, AllowsTransparency = true,
                Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                Topmost = true, Title = "Choose Shinx’s roaming area", Cursor = Cursors.Cross
            };
            var surface = new Canvas { Background = new SolidColorBrush(Color.FromArgb(77, 14, 29, 49)) };
            var selection = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(46, 255, 221, 127)),
                Stroke = Brushes.Gold, StrokeThickness = 2, Visibility = Visibility.Hidden, IsHitTestVisible = false };
            var tip = new Border { Background = new SolidColorBrush(Color.FromRgb(25, 39, 58)), Padding = new Thickness(14, 8, 14, 8),
                CornerRadius = new CornerRadius(8), IsHitTestVisible = false,
                Child = new TextBlock { Text = "Drag a roaming area · Esc to cancel", FontSize = 16, Foreground = Brushes.White } };
            Canvas.SetLeft(tip, 18);
            Canvas.SetTop(tip, 18);
            surface.Children.Add(selection);
            surface.Children.Add(tip);
            window.Content = surface;
            window.SourceInitialized += delegate
            {
                var handle = new WindowInteropHelper(window).Handle;
                WindowsApi.SizeOverlay(handle, monitor);
            };
            Point? start = null;
            window.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { window.DialogResult = false; e.Handled = true; }
            };
            surface.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                start = e.GetPosition(surface);
                surface.CaptureMouse();
                e.Handled = true;
            };
            surface.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!start.HasValue) return;
                var area = new Rect(start.Value, Inside(surface, e.GetPosition(surface)));
                Canvas.SetLeft(selection, area.Left);
                Canvas.SetTop(selection, area.Top);
                selection.Width = area.Width;
                selection.Height = area.Height;
                selection.Visibility = Visibility.Visible;
            };
            surface.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                if (!start.HasValue) return;
                var area = new Rect(start.Value, Inside(surface, e.GetPosition(surface)));
                start = null;
                surface.ReleaseMouseCapture();
                if (area.Width < 24 || area.Height < 24)
                {
                    selection.Visibility = Visibility.Hidden;
                    return;
                }
                Point center = surface.PointToScreen(new Point(area.Left + area.Width / 2, area.Top + area.Height / 2));
                settings.RoamCenterX = (int)Math.Round(center.X);
                settings.RoamCenterY = (int)Math.Round(center.Y);
                settings.RoamWidth = Math.Min(4000, (int)Math.Round(area.Width));
                settings.RoamHeight = Math.Min(2400, (int)Math.Round(area.Height));
                window.DialogResult = true;
            };
            return window.ShowDialog() == true;
        }

        private static Point Inside(FrameworkElement surface, Point point)
        {
            return new Point(Math.Max(0, Math.Min(surface.ActualWidth, point.X)), Math.Max(0, Math.Min(surface.ActualHeight, point.Y)));
        }
    }
}
