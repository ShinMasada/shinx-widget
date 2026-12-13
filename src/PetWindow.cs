using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace ShinxWidget
{
    internal enum PetPose { Idle, Walk, Rest, Sleep, Eat, Play, Tap }

    internal sealed class SpriteFrame
    {
        internal readonly BitmapSource Original, Smooth;
        internal readonly double Width, Height, OffsetY;

        internal SpriteFrame(BitmapSource original, bool steadyFeet)
        {
            Original = original;
            var bitmap = new FormatConvertedBitmap(original, PixelFormats.Bgra32, null, 0);
            int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
            Width = width * PetWindow.SpriteScale;
            Height = height * PetWindow.SpriteScale;
            var pixels = new int[width * height];
            bitmap.CopyPixels(pixels, width * 4, 0);
            if (steadyFeet)
            {
                int bottom = Array.FindLastIndex(pixels, color => (uint)color >> 24 >= 128);
                if (bottom >= 0) OffsetY = (height / 2 + 6 - bottom / width) * PetWindow.SpriteScale;
            }
            Smooth = SmoothEdges(pixels, width, height);
        }

        internal SpriteFrame(BitmapSource artwork, double displayWidth)
        {
            Original = Smooth = artwork;
            Width = displayWidth;
            Height = displayWidth * artwork.PixelHeight / artwork.PixelWidth;
            OffsetY = 19 - Height / 2;
        }

        private static BitmapSource SmoothEdges(int[] pixels, int width, int height)
        {
            // Round the stair steps once, then let WPF filter the resulting image at screen scale.
            int stride = width * 2, rows = height * 2;
            var result = new int[stride * rows];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int center = pixels[y * width + x];
                    int up = pixels[Math.Max(0, y - 1) * width + x];
                    int down = pixels[Math.Min(height - 1, y + 1) * width + x];
                    int left = pixels[y * width + Math.Max(0, x - 1)];
                    int right = pixels[y * width + Math.Min(width - 1, x + 1)];
                    int index = 2 * (y * stride + x);
                    bool corner = up != down && left != right;
                    result[index] = corner && up == left ? up : center;
                    result[index + 1] = corner && up == right ? up : center;
                    result[index + stride] = corner && down == left ? down : center;
                    result[index + stride + 1] = corner && down == right ? down : center;
                }
            }
            var scaled = BitmapSource.Create(stride, rows, 96, 96, PixelFormats.Bgra32, null, result, stride * 4);
            scaled.Freeze();
            return scaled;
        }
    }

    internal sealed class SpriteClip
    {
        private readonly SpriteFrame[,] frames;
        private readonly double[] durations;
        private readonly double total;
        internal readonly double Impact;

        internal SpriteClip(XElement animations, string name)
        {
            var data = animations.Elements("Anim").Single(item => (string)item.Element("Name") == name);
            int width = (int)data.Element("FrameWidth");
            int height = (int)data.Element("FrameHeight");
            durations = data.Element("Durations").Elements("Duration").Select(value => (double)value / 60.0).ToArray();
            total = durations.Sum();
            var source = LoadImage(name + "-Anim.png");
            frames = new SpriteFrame[source.PixelHeight / height, durations.Length];
            for (int row = 0; row < frames.GetLength(0); row++)
            {
                for (int column = 0; column < frames.GetLength(1); column++)
                {
                    var cropped = new CroppedBitmap(source, new Int32Rect(column * width, row * height, width, height));
                    cropped.Freeze();
                    frames[row, column] = new SpriteFrame(cropped, name == "Walk");
                }
            }
            int hit = (int?)data.Element("HitFrame") ?? 0;
            Impact = durations.Take(hit).Sum();
        }

        internal static Stream OpenAsset(string name)
        {
            var stream = typeof(SpriteClip).Assembly.GetManifestResourceStream("ShinxWidget.Assets." + name);
            if (stream == null) throw new InvalidDataException("The widget build is missing " + name + ".");
            return stream;
        }

        internal static BitmapImage LoadImage(string name)
        {
            var image = new BitmapImage();
            using (var file = OpenAsset(name))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = file;
                image.EndInit();
                image.Freeze();
            }
            return image;
        }

        internal static BitmapSource LoadArtwork(string name, Int32Rect visibleArea)
        {
            var picture = new CroppedBitmap(LoadImage(name + "-Art.png"), visibleArea);
            picture.Freeze();
            return picture;
        }

        internal SpriteFrame At(int direction, double age, bool repeat)
        {
            direction %= frames.GetLength(0);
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
        private readonly PetDrawing drawing;
        private readonly CareMenu careMenu;
        private readonly SpriteClip idle, walk, rest, sleep, eat, play, tap;
        private readonly SpriteFrame awakeArt, restArt, sleepArt, frontalPixel;
        private readonly Stream cryAudio;
        private readonly SoundPlayer cry;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private IntPtr handle;
        private Point dragOrigin, dragCenter;
        private bool pressed, dragged;
        private int direction;
        private double poseSince, petSince = -10, rippleSince = -10, celebrationSince = -10;
        private double berrySince = -10;
        private BitmapSource snack;
        private PetPose pose;
        private Point? tapPoint;
        private bool tabTarget;
        private string codexStatus, weeklyUsage, codexProgress;

        internal event Action Interaction;
        internal event Action Repositioned;
        internal event Action SettingsRequested;
        internal event Action<CareAction> CareRequested;
        internal event Action WorldRequested;
        internal bool Busy { get { return pressed || (ContextMenu != null && ContextMenu.IsOpen); } }
        internal double TapImpact { get { return tap.Impact; } }
        internal PetPose Pose { get { return pose; } }
        internal bool PixelArt { get; set; }
        internal BitmapSource Portrait { get { return awakeArt.Smooth; } }
        internal bool CareMenuOpen { get { return careMenu.IsOpen; } }

        internal PetWindow()
        {
            XElement animations;
            using (var metadata = SpriteClip.OpenAsset("AnimData.xml"))
                animations = XDocument.Load(metadata).Root.Element("Anims");
            idle = new SpriteClip(animations, "Idle");
            walk = new SpriteClip(animations, "Walk");
            rest = new SpriteClip(animations, "Sit");
            sleep = new SpriteClip(animations, "Sleep");
            eat = new SpriteClip(animations, "Eat");
            play = new SpriteClip(animations, "Pose");
            tap = new SpriteClip(animations, "Attack");
            awakeArt = new SpriteFrame(SpriteClip.LoadArtwork("Awake", new Int32Rect(100, 103, 346, 296)), 77);
            frontalPixel = new SpriteFrame(PixelPortrait(awakeArt.Original), 72);
            restArt = new SpriteFrame(SpriteClip.LoadArtwork("Rest", new Int32Rect(67, 76, 191, 132)), 77);
            sleepArt = new SpriteFrame(SpriteClip.LoadArtwork("Sleep", new Int32Rect(52, 72, 196, 148)), 81);
            cryAudio = SpriteClip.OpenAsset("shinx.wav");
            cry = new SoundPlayer(cryAudio);
            cry.Load();

            Title = "Shinx";
            Width = 208;
            Height = 260;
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
            careMenu = new CareMenu();
            careMenu.Selected += action => { if (CareRequested != null) CareRequested(action); };
            careMenu.WorldRequested += delegate
            {
                careMenu.Dismiss(clock.Elapsed.TotalSeconds);
                if (WorldRequested != null) WorldRequested();
            };
            var layers = new Grid();
            layers.Children.Add(drawing);
            layers.Children.Add(careMenu);
            Content = layers;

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
            Closed += delegate { cry.Dispose(); cryAudio.Dispose(); };
        }

        internal static IntPtr KeepFocus(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != WindowsApi.WmMouseActivate) return IntPtr.Zero;
            handled = true;
            return new IntPtr(WindowsApi.MaNoActivate);
        }

        internal void Settle()
        {
            var work = WindowsApi.WorkArea(WindowsApi.Cursor());
            var scale = WindowsApi.DpiScale(handle);
            MoveCenter(new Point(work.Right - 112 * scale, work.Bottom - 133 * scale));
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
            if (sound) cry.Play();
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

        private static BitmapSource PixelPortrait(BitmapSource artwork)
        {
            const int width = 35, height = 30;
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var drawing = visual.RenderOpen())
                drawing.DrawImage(artwork, new Rect(0, 0, width, height));
            var sampled = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            sampled.Render(visual);
            var converted = new FormatConvertedBitmap(sampled, PixelFormats.Bgra32, null, 0);
            var pixels = new int[width * height];
            converted.CopyPixels(pixels, width * 4, 0);
            // Drop the translucent source shadow before making the sprite's pixels opaque.
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = (uint)pixels[i] >> 24 < 185 ? 0 : (pixels[i] & 0x00FFFFFF) | unchecked((int)0xFF000000);
            var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            result.Freeze();
            return result;
        }

        internal void ShowCodex(string status, string usage, string progress)
        {
            codexStatus = status;
            weeklyUsage = usage;
            codexProgress = progress;
        }

        internal void Celebrate()
        {
            celebrationSince = clock.Elapsed.TotalSeconds;
        }

        internal void OfferBerry(BitmapSource image)
        {
            snack = image;
            berrySince = clock.Elapsed.TotalSeconds;
        }

        internal void CancelCelebration()
        {
            celebrationSince = -10;
        }

        internal void UpdateDrawing()
        {
            double now = clock.Elapsed.TotalSeconds;
            SpriteClip animation = idle;
            switch (pose)
            {
                case PetPose.Walk: animation = walk; break;
                case PetPose.Rest: animation = rest; break;
                case PetPose.Sleep: animation = sleep; break;
                case PetPose.Eat: animation = eat; break;
                case PetPose.Play: animation = play; break;
                case PetPose.Tap: animation = tap; break;
            }
            double age = now - poseSince;
            if (pose == PetPose.Idle) age %= 4.6;
            if (pose == PetPose.Rest) age = age % 6.5 < 0.33 ? age % 6.5 : 1;
            if (pose == PetPose.Eat) age *= 0.73;
            if (pose == PetPose.Play) age *= 0.36;
            if (pose == PetPose.Walk) age *= 0.70;
            SpriteFrame frame;
            double breath = 0;
            if (!PixelArt && (pose == PetPose.Idle || pose == PetPose.Rest || pose == PetPose.Sleep))
            {
                frame = pose == PetPose.Sleep ? sleepArt : (pose == PetPose.Rest ? restArt : awakeArt);
                if (pose == PetPose.Sleep) breath = Math.Round(Math.Sin(age * 2 * Math.PI / 4) * 4) / 4;
            }
            else if (direction == 0 && (pose == PetPose.Idle || pose == PetPose.Rest))
            {
                frame = frontalPixel;
                breath = Math.Sin(age * 2.4) > 0.82 ? 1 : 0;
            }
            else
            {
                frame = animation.At(direction, age, pose == PetPose.Walk || pose == PetPose.Sleep ||
                    pose == PetPose.Eat || pose == PetPose.Play);
            }
            Point? local = tapPoint.HasValue ? (Point?)drawing.PointFromScreen(tapPoint.Value) : null;
            string status = pose == PetPose.Tap || tapPoint.HasValue ? null : codexStatus;
            Point cursor = WindowsApi.Cursor();
            Point center = Center;
            var work = WindowsApi.WorkArea(center);
            double scale = Scale;
            var bounds = new Rect((drawing.ActualWidth - frame.Width) / 2, (drawing.ActualHeight - frame.Height) / 2 + frame.OffsetY,
                frame.Width, frame.Height);
            bounds.Inflate(6, 5);
            careMenu.Update(drawing.PointFromScreen(cursor), bounds,
                !Busy && !tapPoint.HasValue && center.Y + 100 * scale <= work.Bottom, now);
            bool below = center.Y - 112 * scale < work.Top;
            drawing.Update(frame, PixelArt, now - petSince, now - rippleSince,
                now - celebrationSince, local, tabTarget, status, status == null ? null : weeklyUsage,
                status == null ? null : codexProgress, below, breath,
                snack, now - berrySince, pose == PetPose.Play ? now - poseSince : -1);
        }

        private void BeginDrag(object sender, MouseButtonEventArgs e)
        {
            var interaction = Interaction;
            if (interaction != null) interaction();
            if (e.ClickCount == 2 && SettingsRequested != null)
            {
                SettingsRequested();
                e.Handled = true;
                return;
            }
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
            center.Y = Math.Max(work.Top + margin, Math.Min(work.Bottom - 110 * Scale, center.Y));
            MoveCenter(center);
        }

        private void EndDrag(object sender, MouseButtonEventArgs e)
        {
            if (!pressed) return;
            pressed = false;
            drawing.ReleaseMouseCapture();
            if (!dragged)
            {
                petSince = clock.Elapsed.TotalSeconds;
                careMenu.Open(petSince);
            }
            else if (Repositioned != null) Repositioned();
            e.Handled = true;
        }

        private sealed class PetDrawing : FrameworkElement
        {
            private static readonly Brush Pink = new SolidColorBrush(Color.FromRgb(255, 114, 146));
            private static readonly Brush Gold = new SolidColorBrush(Color.FromRgb(255, 218, 104));
            private static readonly Brush Dark = new SolidColorBrush(Color.FromRgb(26, 37, 65));
            private static readonly Geometry Heart = Geometry.Parse("M0,3 C0,0 4,-1 6,2 C8,-1 12,0 12,3 C12,6 8,9 6,11 C4,9 0,6 0,3 Z");
            private SpriteFrame frame;
            private double petAge, rippleAge, celebrationAge, breath, berryAge, playAge;
            private BitmapSource berry;
            private Point? point;
            private bool browser, pixelArt, bubbleBelow;
            private string status, usage, progress;

            internal PetDrawing()
            {
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            }

            internal void Update(SpriteFrame nextFrame, bool pixelated, double pet, double ripple, double celebration,
                Point? target, bool tab, string text, string quota, string steps, bool below, double breathe,
                BitmapSource treat, double tossed, double playing)
            {
                bool animating = pet < 0.8 || petAge < 0.8 || ripple < 0.35 || rippleAge < 0.35 ||
                    celebration < 0.72 || celebrationAge < 0.72 || tossed < 0.94 || berryAge < 0.94 ||
                    playing >= 0 || playAge >= 0;
                if (frame == nextFrame && point == target && browser == tab && pixelArt == pixelated &&
                    status == text && usage == quota && progress == steps && bubbleBelow == below && breath == breathe && !animating) return;
                if (pixelArt != pixelated)
                    RenderOptions.SetBitmapScalingMode(this, pixelated ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
                frame = nextFrame;
                pixelArt = pixelated;
                petAge = pet;
                rippleAge = ripple;
                celebrationAge = celebration;
                point = target;
                browser = tab;
                status = text;
                usage = quota;
                progress = steps;
                bubbleBelow = below;
                breath = breathe;
                berry = treat;
                berryAge = tossed;
                playAge = playing;
                InvalidateVisual();
            }

            protected override void OnRender(DrawingContext context)
            {
                if (frame == null) return;
                double x = ActualWidth / 2, y = ActualHeight / 2;
                double bounce = celebrationAge < 0.72 ? Math.Abs(Math.Sin(2 * Math.PI * celebrationAge / 0.72)) * 7 : 0;
                if (playAge >= 0) bounce += Math.Pow(Math.Max(0, Math.Sin(playAge * 5.7)), 2) * 8;
                double width = frame.Width, height = frame.Height;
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
                context.DrawImage(pixelArt ? frame.Original : frame.Smooth,
                    new Rect(x - width / 2, y - height / 2 + frame.OffsetY - bounce - breath, width, height + breath));
                if (berry != null && berryAge < 0.94)
                {
                    double progress = Math.Min(1, berryAge / 0.38);
                    double berryX = x + 62 - progress * 52;
                    double berryY = y + 29 - 23 * progress - 42 * Math.Sin(progress * Math.PI);
                    if (berryAge < 0.66)
                    {
                        double size = berryAge < 0.50 ? 25 : 25 * (0.66 - berryAge) / 0.16;
                        context.DrawImage(berry, new Rect(berryX - size / 2, berryY - size / 2, size, size));
                    }
                    else
                    {
                        double spread = 32 * (berryAge - 0.66);
                        context.PushOpacity(Math.Max(0, 1 - (berryAge - 0.66) / 0.28));
                        context.DrawRectangle(Gold, null, new Rect(x + 11 + spread, y - spread, 3, 3));
                        context.DrawRectangle(Pink, null, new Rect(x + 3 - spread, y - 4 - spread, 3, 3));
                        context.Pop();
                    }
                }
                if (playAge >= 0)
                {
                    double pulse = playAge % 1.35;
                    context.PushOpacity(Math.Sin(pulse / 1.35 * Math.PI));
                    context.PushTransform(new TranslateTransform(x + 28 + pulse * 6, y - 33 - pulse * 15));
                    context.DrawGeometry(Pink, null, Heart);
                    context.Pop();
                    context.PushTransform(new TranslateTransform(x - 34 - pulse * 5, y - 19 - pulse * 13));
                    context.DrawRectangle(Gold, null, new Rect(0, 3, 9, 3));
                    context.DrawRectangle(Gold, null, new Rect(3, 0, 3, 9));
                    context.Pop();
                    context.Pop();
                }
                if (petAge < 0.8)
                {
                    context.PushOpacity(1 - petAge / 0.8);
                    context.PushTransform(new TranslateTransform(x + 7 + petAge * 13, y - 43 - petAge * 27));
                    context.DrawGeometry(Pink, null, Heart);
                    context.Pop();
                    context.Pop();
                }
                if (status != null)
                {
                    double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                    var lines = new[] {
                        new FormattedText(status, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                            new Typeface("Segoe UI Semibold"), 12, Brushes.White, dpi),
                        Detail(progress, Brushes.White, dpi), Detail(usage, Gold, dpi)
                    }.Where(line => line != null).ToArray();
                    double bubbleWidth = lines.Max(line => line.Width);
                    double bubbleHeight = lines.Sum(line => line.Height + 2) - 2;
                    double top = y + (bubbleBelow ? 36 : -60 - bubbleHeight);
                    context.DrawRoundedRectangle(Dark, new Pen(Gold, 0.9),
                        new Rect(x - bubbleWidth / 2 - 10, top - 5, bubbleWidth + 20, bubbleHeight + 10), 8, 8);
                    foreach (var line in lines)
                    {
                        context.DrawText(line, new Point(x - line.Width / 2, top));
                        top += line.Height + 2;
                    }
                }
                if (point.HasValue && rippleAge < 0.35)
                {
                    context.PushOpacity(1 - rippleAge / 0.35);
                    double radius = 5 + rippleAge * 38;
                    context.DrawEllipse(null, new Pen(Gold, 2.5), point.Value, radius, radius);
                    context.Pop();
                }
            }

            private static FormattedText Detail(string line, Brush color, double dpi)
            {
                return line == null ? null : new FormattedText(line, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 10.5, color, dpi);
            }
        }
    }
}
