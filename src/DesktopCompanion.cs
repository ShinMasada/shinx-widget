using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ShinxWidget
{
    internal sealed class DesktopCompanion : Window
    {
        private const double WalkSpeed = 107;
        private const double CatchUpSpeed = 360;
        private readonly Picture picture = new Picture();
        private readonly WorldClip[] clips;
        private IntPtr handle;
        private Point position;
        private double lastUpdate, shownAt, walkAge;
        private int facing, side;
        internal Visitor Visitor { get; private set; }
        internal bool Ended { get; private set; }

        internal DesktopCompanion(Visitor visitor, Action play, Action sendHome)
        {
            Visitor = visitor;
            clips = WorldArtwork.Clips(visitor);
            Title = visitor.DisplayName + " · Shinx’s friend";
            Width = 94;
            Height = 104;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            Background = Brushes.Transparent;
            AllowsTransparency = true;
            Topmost = true;
            ShowActivated = false;
            ShowInTaskbar = false;
            Focusable = false;
            picture.ToolTip = visitor.DisplayName + " · click to play";
            AutomationProperties.SetName(picture, visitor.DisplayName);
            picture.Cursor = Cursors.Hand;
            picture.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                play();
                e.Handled = true;
            };
            var menu = new ContextMenu();
            var together = new MenuItem { Header = "Play with Shinx" };
            together.Click += delegate { play(); };
            var home = new MenuItem { Header = "Return to World" };
            home.Click += delegate { sendHome(); };
            menu.Items.Add(together);
            menu.Items.Add(home);
            picture.ContextMenu = menu;
            Content = picture;
            SourceInitialized += delegate
            {
                var source = (HwndSource)PresentationSource.FromVisual(this);
                handle = source.Handle;
                WindowsApi.ConfigureOverlay(handle);
                source.AddHook(PetWindow.KeepFocus);
            };
            Closed += delegate { Ended = true; };
        }

        internal void Update(Point shinx, double scale, double now, double playAge, bool sleeping, bool hidden)
        {
            if (Ended) return;
            if (hidden)
            {
                if (IsVisible) Hide();
                return;
            }

            bool playing = playAge >= 0;
            var work = WindowsApi.WorkArea(shinx);
            double spacing = (playing ? 77 : 91) * scale;
            double margin = 36 * scale;
            double leftSpace = shinx.X - work.Left - margin, rightSpace = work.Right - shinx.X - margin;
            if (side == 0) side = rightSpace >= spacing || rightSpace >= leftSpace ? 1 : -1;
            if (side > 0 && rightSpace < spacing && leftSpace >= spacing) side = -1;
            if (side < 0 && leftSpace < spacing && rightSpace >= spacing) side = 1;
            var target = new Point(shinx.X + side * spacing, shinx.Y + 10 * scale);
            target.X = Math.Max(work.Left + margin, Math.Min(work.Right - margin, target.X));
            target.Y = Math.Max(work.Top + margin, Math.Min(work.Bottom - margin, target.Y));
            if (!IsVisible)
            {
                if (handle == IntPtr.Zero) position = target;
                lastUpdate = now;
                shownAt = now;
                Show();
            }

            var travel = target - position;
            double distance = travel.Length;
            bool walking = distance > 6 * scale;
            if (walking)
            {
                double elapsed = Math.Max(0, Math.Min(0.06, now - lastUpdate));
                double speed = Math.Min(CatchUpSpeed, WalkSpeed + Math.Max(0, distance / scale - 96) * 0.9);
                double step = Math.Min(distance, elapsed * speed * scale);
                position += travel * (step / distance);
                walkAge += elapsed * Math.Min(1.8, 0.9 * speed / WalkSpeed);
                facing = Direction(travel);
            }
            if (playing) facing = Direction(shinx - position);
            else if (!walking) facing = 0;
            lastUpdate = now;

            WindowsApi.Rectangle bounds;
            if (WindowsApi.GetWindowRect(handle, out bounds))
            {
                int x = (int)Math.Round(position.X - bounds.Width / 2.0);
                int y = (int)Math.Round(position.Y - bounds.Height / 2.0);
                if (bounds.Left != x || bounds.Top != y) WindowsApi.MoveOverlay(handle, x, y);
            }
            int pose = walking && !playing ? 1 : (sleeping ? 2 : 0);
            picture.Update(clips[pose].At(facing, pose == 1 ? walkAge : now), playAge, Visitor.IsShiny, now - shownAt);
        }

        private static int Direction(Vector heading)
        {
            return ((int)Math.Round(Math.Atan2(heading.X, heading.Y) * 4 / Math.PI) + 8) % 8;
        }

        private sealed class Picture : FrameworkElement
        {
            private static readonly Brush Gold = new SolidColorBrush(Color.FromRgb(255, 219, 120));
            private static readonly Brush Rose = new SolidColorBrush(Color.FromRgb(255, 145, 164));
            private static readonly Geometry Heart = Geometry.Parse("M0,3 C0,0 4,-1 6,2 C8,-1 12,0 12,3 C12,6 8,9 6,11 C4,9 0,6 0,3 Z");
            private BitmapSource sprite;
            private double age = -1, shineAge = -1;
            private bool shiny;
            private Rect hit = Rect.Empty;

            internal Picture()
            {
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            }

            internal void Update(BitmapSource frame, double playAge, bool isShiny, double elapsed)
            {
                double nextShine = isShiny && ShinySparkles.InBurst(elapsed) ? elapsed : -1;
                if (sprite == frame && age == playAge && shiny == isShiny && shineAge == nextShine) return;
                sprite = frame;
                age = playAge;
                shiny = isShiny;
                shineAge = nextShine;
                InvalidateVisual();
            }

            protected override HitTestResult HitTestCore(PointHitTestParameters parameters)
            {
                return hit.Contains(parameters.HitPoint) ? new PointHitTestResult(this, parameters.HitPoint) : null;
            }

            protected override void OnRender(DrawingContext context)
            {
                if (sprite == null) return;
                double size = Math.Min(2.4, Math.Min(69.0 / sprite.PixelWidth, 64.0 / sprite.PixelHeight));
                double width = sprite.PixelWidth * size, height = sprite.PixelHeight * size;
                double hop = age < 0 ? 0 : Math.Pow(Math.Max(0, Math.Sin(age * 5.7 + 1.7)), 2) * 9;
                double x = ActualWidth / 2, feet = ActualHeight / 2 + 13;
                var image = new Rect(Math.Round(x - width / 2), Math.Round(feet - height - hop), width, height);
                hit = image;
                hit.Inflate(3, 3);
                context.DrawImage(sprite, image);
                if (shiny)
                {
                    context.DrawRectangle(Gold, null, new Rect(Math.Min(ActualWidth - 10, image.Right + 2), image.Top + 4, 7, 2));
                    context.DrawRectangle(Gold, null, new Rect(Math.Min(ActualWidth - 7, image.Right + 5), image.Top + 1, 2, 8));
                    ShinySparkles.Draw(context, new Point(x, image.Top + height / 2), width, height, shineAge);
                }
                if (age < 0) return;
                double phase = age % 1.35;
                context.PushOpacity(Math.Sin(phase / 1.35 * Math.PI));
                context.PushTransform(new TranslateTransform(x - 23 - phase * 5, feet - height - 3 - phase * 15));
                context.DrawGeometry(Rose, null, Heart);
                context.Pop();
                context.Pop();
            }
        }
    }
}
