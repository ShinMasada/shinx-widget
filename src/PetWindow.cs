using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace ShinxWidget
{
    internal enum PetPose { Idle, Walk, Tap }

    internal sealed class SpriteClip
    {
        private readonly BitmapSource[,] frames;
        private readonly double[] durations;
        private readonly double total;
        internal readonly double Impact;

        internal SpriteClip(string folder, XElement animations, string name)
        {
            var data = animations.Elements("Anim").Single(item => (string)item.Element("Name") == name);
            int width = (int)data.Element("FrameWidth");
            int height = (int)data.Element("FrameHeight");
            durations = data.Element("Durations").Elements("Duration").Select(value => (double)value / 60.0).ToArray();
            total = durations.Sum();
            var source = LoadImage(Path.Combine(folder, name + "-Anim.png"));
            frames = new BitmapSource[8, durations.Length];
            for (int row = 0; row < frames.GetLength(0); row++)
            {
                for (int column = 0; column < frames.GetLength(1); column++)
                {
                    var frame = new CroppedBitmap(source, new Int32Rect(column * width, row * height, width, height));
                    frame.Freeze();
                    frames[row, column] = frame;
                }
            }
            int hit = (int?)data.Element("HitFrame") ?? 0;
            Impact = durations.Take(hit).Sum();
        }

        internal static BitmapImage LoadImage(string path)
        {
            var image = new BitmapImage();
            using (var file = File.OpenRead(path))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = file;
                image.EndInit();
                image.Freeze();
            }
            return image;
        }

        internal BitmapSource At(int direction, double age, bool repeat)
        {
            double remaining = repeat ? age % total : age;
            for (int i = 0; i < durations.Length - 1; i++)
            {
                if (remaining < durations[i]) return frames[direction, i];
                remaining -= durations[i];
            }
            return frames[direction, durations.Length - 1];
        }
    }

    internal sealed class PetWindow : Window
    {
        internal const double SpriteScale = 2.6;
        internal static readonly string AssetFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets");
        private readonly PetDrawing drawing;
        private readonly SpriteClip idle, walk, tap;
        private readonly MediaPlayer cry = new MediaPlayer();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private IntPtr handle;
        private Point dragOrigin, dragCenter;
        private bool pressed, dragged;
        private int direction;
        private double poseSince, petSince = -10, rippleSince = -10;
        private PetPose pose;
        private Point? tapPoint;
        private bool tabTarget;

        internal event Action Interaction;
        internal bool Busy { get { return pressed || (ContextMenu != null && ContextMenu.IsOpen); } }
        internal double TapImpact { get { return tap.Impact; } }

        internal PetWindow()
        {
            var animations = XDocument.Load(Path.Combine(AssetFolder, "AnimData.xml")).Root.Element("Anims");
            idle = new SpriteClip(AssetFolder, animations, "Idle");
            walk = new SpriteClip(AssetFolder, animations, "Walk");
            tap = new SpriteClip(AssetFolder, animations, "Attack");
            string audio = Path.Combine(AssetFolder, "shinx.mp3");
            cry.Open(new Uri(audio));
            cry.Volume = 0.38;

            Title = "Shinx";
            Width = 176;
            Height = 218;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            Background = Brushes.Transparent;
            AllowsTransparency = true;
            Topmost = true;
            ShowActivated = false;
            ShowInTaskbar = false;
            Focusable = false;
            drawing = new PetDrawing();
            drawing.Cursor = Cursors.Hand;
            drawing.Focusable = false;
            Content = drawing;

            SourceInitialized += delegate
            {
                var source = (HwndSource)PresentationSource.FromVisual(this);
                handle = source.Handle;
                WindowsApi.ConfigureOverlay(handle);
                source.AddHook(KeepFocus);
            };
            drawing.MouseLeftButtonDown += BeginDrag;
            drawing.MouseMove += Drag;
            drawing.MouseLeftButtonUp += EndDrag;
            drawing.LostMouseCapture += delegate { pressed = false; };
            Closed += delegate { cry.Close(); };
        }

        private static IntPtr KeepFocus(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != WindowsApi.WmMouseActivate) return IntPtr.Zero;
            handled = true;
            return new IntPtr(WindowsApi.MaNoActivate);
        }

        internal void Settle()
        {
            var work = WindowsApi.WorkArea(WindowsApi.Cursor());
            var scale = WindowsApi.DpiScale(handle);
            MoveCenter(new Point(work.Right - 105 * scale, work.Bottom - 55 * scale));
        }

        internal Point Center
        {
            get
            {
                WindowsApi.Rectangle rectangle;
                WindowsApi.GetWindowRect(handle, out rectangle);
                return rectangle.Center;
            }
        }

        internal double Scale { get { return WindowsApi.DpiScale(handle); } }

        internal void MoveCenter(Point center)
        {
            WindowsApi.Rectangle rectangle;
            if (WindowsApi.GetWindowRect(handle, out rectangle))
                WindowsApi.MoveOverlay(handle, (int)Math.Round(center.X - rectangle.Width / 2.0),
                    (int)Math.Round(center.Y - rectangle.Height / 2.0));
        }

        internal void Face(Vector travel)
        {
            if (travel.LengthSquared < 4) return;
            int sector = (int)Math.Round(Math.Atan2(travel.X, travel.Y) * 4 / Math.PI);
            direction = (sector + 8) % 8;
        }

        internal void SetPose(PetPose next)
        {
            if (pose == next) return;
            pose = next;
            poseSince = clock.Elapsed.TotalSeconds;
        }

        internal void PlayCry(bool sound)
        {
            if (!sound) return;
            cry.Position = TimeSpan.Zero;
            cry.Play();
        }

        internal void Aim(Point? point, bool browser)
        {
            tapPoint = point;
            tabTarget = browser;
        }

        internal void Impact()
        {
            rippleSince = clock.Elapsed.TotalSeconds;
        }

        internal void UpdateDrawing()
        {
            double now = clock.Elapsed.TotalSeconds;
            SpriteClip animation = pose == PetPose.Walk ? walk : (pose == PetPose.Tap ? tap : idle);
            var frame = animation.At(direction, now - poseSince, pose != PetPose.Tap);
            Point? local = tapPoint.HasValue ? (Point?)drawing.PointFromScreen(tapPoint.Value) : null;
            drawing.Update(frame, now - petSince, now - rippleSince, local, tabTarget);
        }

        private void BeginDrag(object sender, MouseButtonEventArgs e)
        {
            var interaction = Interaction;
            if (interaction != null) interaction();
            dragOrigin = WindowsApi.Cursor();
            dragCenter = Center;
            dragged = false;
            pressed = drawing.CaptureMouse();
            e.Handled = true;
        }

        private void Drag(object sender, MouseEventArgs e)
        {
            if (!pressed) return;
            var delta = WindowsApi.Cursor() - dragOrigin;
            if (delta.LengthSquared > 16) dragged = true;
            if (!dragged) return;
            var center = dragCenter + delta;
            var work = WindowsApi.WorkArea(WindowsApi.Cursor());
            double margin = 27 * Scale;
            center.X = Math.Max(work.Left + margin, Math.Min(work.Right - margin, center.X));
            center.Y = Math.Max(work.Top + margin, Math.Min(work.Bottom - margin, center.Y));
            MoveCenter(center);
        }

        private void EndDrag(object sender, MouseButtonEventArgs e)
        {
            if (!pressed) return;
            pressed = false;
            drawing.ReleaseMouseCapture();
            if (!dragged) petSince = clock.Elapsed.TotalSeconds;
            e.Handled = true;
        }

        private sealed class PetDrawing : FrameworkElement
        {
            private static readonly Brush Pink = new SolidColorBrush(Color.FromRgb(255, 114, 146));
            private static readonly Brush Gold = new SolidColorBrush(Color.FromRgb(255, 218, 104));
            private static readonly Brush Dark = new SolidColorBrush(Color.FromRgb(26, 37, 65));
            private static readonly Geometry Heart = Geometry.Parse("M0,3 C0,0 4,-1 6,2 C8,-1 12,0 12,3 C12,6 8,9 6,11 C4,9 0,6 0,3 Z");
            private BitmapSource frame;
            private double petAge, rippleAge;
            private Point? point;
            private bool browser;

            internal PetDrawing()
            {
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            }

            internal void Update(BitmapSource nextFrame, double pet, double ripple, Point? target, bool tab)
            {
                bool animating = pet < 0.8 || petAge < 0.8 || ripple < 0.35 || rippleAge < 0.35;
                if (frame == nextFrame && point == target && browser == tab && !animating) return;
                frame = nextFrame;
                petAge = pet;
                rippleAge = ripple;
                point = target;
                browser = tab;
                InvalidateVisual();
            }

            protected override void OnRender(DrawingContext context)
            {
                if (frame == null) return;
                double x = ActualWidth / 2, y = ActualHeight / 2;
                double bounce = petAge < 0.38 ? Math.Sin(Math.PI * petAge / 0.38) * 10 : 0;
                double width = frame.PixelWidth * SpriteScale, height = frame.PixelHeight * SpriteScale;
                if (browser && point.HasValue)
                {
                    Point center = point.Value;
                    context.DrawEllipse(Dark, new Pen(Gold, 1.5), center, 10, 10);
                    var edge = new Vector(3.3, 3.3);
                    var other = new Vector(3.3, -3.3);
                    var pen = new Pen(Brushes.White, 1.5);
                    context.DrawLine(pen, center - edge, center + edge);
                    context.DrawLine(pen, center - other, center + other);
                }
                context.DrawImage(frame, new Rect(x - width / 2, y - height / 2 - bounce, width, height));
                if (petAge < 0.8)
                {
                    context.PushOpacity(1 - petAge / 0.8);
                    context.PushTransform(new TranslateTransform(x + 7 + petAge * 13, y - 43 - petAge * 27));
                    context.DrawGeometry(Pink, null, Heart);
                    context.Pop();
                    context.Pop();
                }
                if (point.HasValue && rippleAge < 0.35)
                {
                    context.PushOpacity(1 - rippleAge / 0.35);
                    double radius = 5 + rippleAge * 38;
                    context.DrawEllipse(null, new Pen(Gold, 2.5), point.Value, radius, radius);
                    context.Pop();
                }
            }
        }
    }
}
