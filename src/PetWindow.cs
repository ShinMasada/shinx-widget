using System;
using System.Diagnostics;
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
    internal enum PetPose { Idle, Walk, Rest, Sleep, Eat, Play, Tap, Run }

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
        private static BitmapFrame windowIcon;
        private readonly SpriteFrame[,] frames;
        private readonly double[] durations;
        internal readonly double Duration;
        internal readonly double Impact;

        internal SpriteClip(XElement animations, string name)
        {
            var data = animations.Elements("Anim").Single(item => (string)item.Element("Name") == name);
            int width = (int)data.Element("FrameWidth");
            int height = (int)data.Element("FrameHeight");
            durations = data.Element("Durations").Elements("Duration").Select(value => (double)value / 60.0).ToArray();
            Duration = durations.Sum();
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

        internal static BitmapFrame WindowIcon
        {
            get
            {
                if (windowIcon == null)
                {
                    using (var file = OpenAsset("Shinx.ico"))
                        windowIcon = BitmapFrame.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                }
                return windowIcon;
            }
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
            double remaining = repeat ? age % Duration : age;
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
        internal const double HopDuration = 0.72;
        private const double ReplyCelebrationCycle = 2.4;
        internal const double ReplyCelebrationDuration = 2 * ReplyCelebrationCycle;
        private const double IdleCycle = 4.6;
        private readonly PetDrawing drawing;
        private readonly CareMenu careMenu;
        private readonly SpriteClip idle, walk, rest, sleep, eat, play, tap;
        private readonly SpriteFrame awakeArt, restArt, sleepArt;
        private readonly Stream cryAudio;
        private readonly SoundPlayer cry;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private IntPtr handle;
        private Point dragOrigin, dragCenter;
        private bool pressed, dragged;
        private int direction;
        private double poseSince, petSince = -10, rippleSince = -10, celebrationSince = -10;
        private double replyCelebrationSince = -10;
        private double berrySince = -10;
        private BitmapSource snack;
        private PetPose pose;
        private PetMode mode;
        private Point? tapPoint;
        private ActivityOverlay activityOverlay;
        private ActivityBubble[] activity = new ActivityBubble[0];
        private bool showActivityProgress;

        internal event Action Interaction;
        internal event Action Repositioned;
        internal event Action SettingsRequested;
        internal event Action StayInPlaceRequested;
        internal event Action FollowMouseRequested;
        internal event Action StrollRequested;
        internal event Action<CareAction> CareRequested;
        internal event Action WorldRequested;
        internal event Func<string, string, bool> ChatRequested;
        internal bool Busy { get { return pressed || (ContextMenu != null && ContextMenu.IsOpen); } }
        internal double TapImpact { get { return tap.Impact; } }
        internal PetPose Pose { get { return pose; } }
        internal bool PixelArt { get; set; }
        internal PhoneMirror PhoneMirror { get; set; }
        internal PetMode Mode
        {
            get { return mode; }
            set
            {
                if (mode == value) return;
                mode = value;
                careMenu.SetAvailability(pose == PetPose.Sleep, mode == PetMode.FollowMouse);
            }
        }
        internal bool CareMenuOpen { get { return careMenu.IsOpen; } }
        internal bool CanBounce
        {
            get
            {
                double phase = (clock.Elapsed.TotalSeconds - poseSince) % IdleCycle;
                return !PixelArt || (phase >= idle.Duration && phase + HopDuration <= IdleCycle);
            }
        }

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
            MoveCenter(new Point(work.Right - 112 * scale, work.Top + 132 * scale));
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

        internal bool RunToward(Point target, double elapsed, double stopDistance)
        {
            Point current = Center;
            double scale = Scale;
            Vector travel = target - current;
            double distance = travel.Length;
            double remaining = distance - stopDistance * scale;
            if (remaining <= 2 * scale)
            {
                SetPose(PetPose.Idle);
                return true;
            }
            if (elapsed <= 0) return false;
            double speed = Math.Max(85 * scale, Math.Min(360 * scale, remaining * 6));
            double step = Math.Min(remaining, elapsed * speed);
            Face(travel);
            SetPose(PetPose.Run);
            MoveCenter(current + travel * (step / distance));
            return false;
        }

        internal void SetPose(PetPose next)
        {
            if (pose == next) return;
            pose = next;
            poseSince = clock.Elapsed.TotalSeconds;
            careMenu.SetAvailability(pose == PetPose.Sleep, mode == PetMode.FollowMouse);
        }

        internal void PlayCry(bool sound)
        {
            if (sound) cry.Play();
        }

        internal void Aim(Point? point)
        {
            tapPoint = point;
        }

        internal void Impact()
        {
            rippleSince = clock.Elapsed.TotalSeconds;
        }

        internal void ShowActivity(ActivityBubble[] bubbles, bool showProgress)
        {
            activity = bubbles;
            showActivityProgress = showProgress;
        }

        internal void Celebrate()
        {
            celebrationSince = clock.Elapsed.TotalSeconds;
        }

        internal void CelebrateReply()
        {
            replyCelebrationSince = clock.Elapsed.TotalSeconds;
        }

        internal void OfferBerry(BitmapSource image)
        {
            snack = image;
            berrySince = clock.Elapsed.TotalSeconds;
        }

        internal void CancelCelebration()
        {
            celebrationSince = replyCelebrationSince = -10;
        }

        private static double ReplyCelebrationPhase(double elapsed)
        {
            return elapsed < ReplyCelebrationDuration ? elapsed % ReplyCelebrationCycle : -1;
        }

        internal void UpdateDrawing()
        {
            double now = clock.Elapsed.TotalSeconds;
            SpriteClip animation = idle;
            switch (pose)
            {
                case PetPose.Walk: animation = walk; break;
                case PetPose.Run: animation = walk; break;
                case PetPose.Rest: animation = rest; break;
                case PetPose.Sleep: animation = sleep; break;
                case PetPose.Eat: animation = eat; break;
                case PetPose.Play: animation = play; break;
                case PetPose.Tap: animation = tap; break;
            }
            double age = now - poseSince;
            if (pose == PetPose.Idle || (pose == PetPose.Rest && PixelArt))
            {
                animation = idle;
                age %= IdleCycle;
                if (age >= idle.Duration) age = 0;
            }
            if (pose == PetPose.Eat) age *= 0.73;
            if (pose == PetPose.Play) age *= 0.36;
            if (pose == PetPose.Walk) age *= 0.70;
            if (pose == PetPose.Run) age *= 1.35;
            SpriteFrame frame;
            double breath = 0;
            double replyPhase = ReplyCelebrationPhase(now - replyCelebrationSince);
            if (PixelArt && replyPhase >= 0 && replyPhase < 1.95 && (pose == PetPose.Idle || pose == PetPose.Rest))
                frame = play.At(0, replyPhase * play.Duration / 1.62, false);
            else if (!PixelArt && (pose == PetPose.Idle || pose == PetPose.Rest || pose == PetPose.Sleep))
            {
                frame = pose == PetPose.Sleep ? sleepArt : (pose == PetPose.Rest ? restArt : awakeArt);
                if (pose == PetPose.Sleep) breath = Math.Round(Math.Sin(age * 2 * Math.PI / 4) * 4) / 4;
            }
            else
            {
                int facing = pose == PetPose.Idle || pose == PetPose.Rest ? 0 : direction;
                frame = animation.At(facing, age, pose == PetPose.Walk || pose == PetPose.Sleep ||
                    pose == PetPose.Eat || pose == PetPose.Play || pose == PetPose.Run);
            }
            Point? local = tapPoint.HasValue ? (Point?)drawing.PointFromScreen(tapPoint.Value) : null;
            var bubbles = pose == PetPose.Tap || tapPoint.HasValue ? Array.Empty<ActivityBubble>() : activity;
            Point center = Center;
            var work = WindowsApi.WorkArea(center);
            double scale = Scale;
            if (mode != PetMode.FollowMouse || pose == PetPose.Sleep)
            {
                var bounds = new Rect((drawing.ActualWidth - frame.Width) / 2, (drawing.ActualHeight - frame.Height) / 2 + frame.OffsetY,
                    frame.Width, frame.Height);
                bounds.Inflate(6, 5);
                careMenu.Update(drawing.PointFromScreen(WindowsApi.Cursor()), bounds,
                    !Busy && !tapPoint.HasValue && center.Y + 100 * scale <= work.Bottom, now);
            }
            if (activityOverlay == null && bubbles.Length > 0)
                activityOverlay = new ActivityOverlay(this, (source, key) => ChatRequested != null && ChatRequested(source, key));
            if (activityOverlay != null) activityOverlay.Update(bubbles, showActivityProgress, center, work, scale, careMenu.IsOpen);
            drawing.Update(frame, PixelArt, now - petSince, now - rippleSince,
                now - celebrationSince, replyPhase, local, breath, mode == PetMode.Rest,
                snack, now - berrySince, pose == PetPose.Play ? now - poseSince : -1);
            if (PhoneMirror != null)
                PhoneMirror.Publish(frame, PixelArt, drawing.SpriteLift, breath, pose, bubbles, showActivityProgress, now);
        }

        private bool TryModeShortcut(ModifierKeys modifiers, int clickCount)
        {
            Action changeMode = null;
            if ((modifiers & ModifierKeys.Shift) != 0) changeMode = StayInPlaceRequested;
            else if (modifiers == ModifierKeys.Control) changeMode = FollowMouseRequested;
            else if (modifiers == ModifierKeys.Alt) changeMode = StrollRequested;
            if (changeMode == null) return false;
            if (clickCount == 1) changeMode();
            return true;
        }

        private void BeginDrag(object sender, MouseButtonEventArgs e)
        {
            if (TryModeShortcut(Keyboard.Modifiers, e.ClickCount))
            {
                e.Handled = true;
                return;
            }
            var interaction = Interaction;
            if (interaction != null) interaction();
            if (e.ClickCount == 3 && Keyboard.Modifiers == ModifierKeys.None && SettingsRequested != null)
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
            if (dragged)
            {
                if (Repositioned != null) Repositioned();
            }
            else if (mode != PetMode.FollowMouse)
            {
                petSince = clock.Elapsed.TotalSeconds;
                careMenu.Open(petSince);
            }
            e.Handled = true;
        }

        private sealed class PetDrawing : FrameworkElement
        {
            private static readonly Brush Pink = new SolidColorBrush(Color.FromRgb(255, 114, 146));
            private static readonly Brush Gold = new SolidColorBrush(Color.FromRgb(255, 218, 104));
            private static readonly Brush Sky = new SolidColorBrush(Color.FromRgb(144, 229, 255));
            private static readonly Brush Dark = new SolidColorBrush(Color.FromRgb(26, 37, 65));
            private static readonly Geometry Heart = Geometry.Parse("M0,3 C0,0 4,-1 6,2 C8,-1 12,0 12,3 C12,6 8,9 6,11 C4,9 0,6 0,3 Z");
            private static readonly Geometry Star = Geometry.Parse("M0,-5 L1.3,-1.3 5,0 1.3,1.3 0,5 -1.3,1.3 -5,0 -1.3,-1.3 Z");
            private static readonly Geometry Shackle = Geometry.Parse("M6,8 V6 A2.5,2.5 0 0 1 11,6 V8");
            private static readonly Brush LockBadge = new SolidColorBrush(Color.FromArgb(226, 21, 31, 49));
            private static readonly Pen LockOutline = new Pen(Brushes.White, 1);
            private SpriteFrame frame;
            private double petAge, rippleAge, celebrationAge, breath, berryAge, playAge;
            private double replyPhase = -1;
            private BitmapSource berry;
            private Point? point;
            private bool pixelArt, stayInPlace;

            internal PetDrawing()
            {
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            }

            internal void Update(SpriteFrame nextFrame, bool pixelated, double pet, double ripple, double celebration, double reply,
                Point? target, double breathe, bool locked,
                BitmapSource treat, double tossed, double playing)
            {
                bool animating = pet < 0.8 || petAge < 0.8 || ripple < 0.35 || rippleAge < 0.35 ||
                    celebration < HopDuration || celebrationAge < HopDuration ||
                    reply >= 0 || replyPhase >= 0 || tossed < 0.94 || berryAge < 0.94 ||
                    playing >= 0 || playAge >= 0;
                if (frame == nextFrame && point == target && pixelArt == pixelated &&
                    breath == breathe && stayInPlace == locked && !animating) return;
                if (pixelArt != pixelated)
                    RenderOptions.SetBitmapScalingMode(this, pixelated ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
                frame = nextFrame;
                pixelArt = pixelated;
                petAge = pet;
                rippleAge = ripple;
                celebrationAge = celebration;
                replyPhase = reply;
                point = target;
                breath = breathe;
                berry = treat;
                berryAge = tossed;
                playAge = playing;
                stayInPlace = locked;
                InvalidateVisual();
            }

            internal double SpriteLift
            {
                get
                {
                    double bounce = celebrationAge < HopDuration ? Math.Abs(Math.Sin(2 * Math.PI * celebrationAge / HopDuration)) * 7 : 0;
                    if (playAge >= 0) bounce += Math.Pow(Math.Max(0, Math.Sin(playAge * 5.7)), 2) * 8;
                    if (replyPhase >= 0)
                        bounce += ReplyHop(replyPhase, 0.10, 0.43, 12) + ReplyHop(replyPhase, 0.63, 0.45, 16) +
                            ReplyHop(replyPhase, 1.20, 0.66, 22);
                    return bounce;
                }
            }

            protected override void OnRender(DrawingContext context)
            {
                if (frame == null) return;
                double x = ActualWidth / 2, y = ActualHeight / 2;
                double bounce = SpriteLift;
                double width = frame.Width, height = frame.Height;
                context.DrawImage(pixelArt ? frame.Original : frame.Smooth,
                    new Rect(x - width / 2, y - height / 2 + frame.OffsetY - bounce - breath, width, height + breath));
                if (replyPhase >= 0) DrawReplySparkles(context, x, y);
                if (stayInPlace)
                {
                    context.PushTransform(new TranslateTransform(x + 25, y + 6 - bounce));
                    context.DrawRoundedRectangle(LockBadge, LockOutline, new Rect(0.5, 0.5, 16, 16), 4, 4);
                    context.DrawGeometry(null, LockOutline, Shackle);
                    context.DrawRoundedRectangle(Brushes.White, null, new Rect(4.5, 7.5, 8, 5.5), 1.2, 1.2);
                    context.DrawEllipse(Dark, null, new Point(8.5, 10), 0.8, 0.8);
                    context.Pop();
                }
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
                if (point.HasValue && rippleAge < 0.35)
                {
                    context.PushOpacity(1 - rippleAge / 0.35);
                    double radius = 5 + rippleAge * 38;
                    context.DrawEllipse(null, new Pen(Gold, 2.5), point.Value, radius, radius);
                    context.Pop();
                }
            }

            private static double ReplyHop(double time, double start, double duration, double height)
            {
                double progress = (time - start) / duration;
                return progress > 0 && progress < 1 ? 4 * height * progress * (1 - progress) : 0;
            }

            private void DrawReplySparkles(DrawingContext context, double x, double y)
            {
                const double floatTime = 1.05;
                for (int burst = 0; burst < 3; burst++)
                {
                    double age = replyPhase - (0.16 + burst * 0.55);
                    if (age <= 0 || age >= floatTime) continue;
                    double progress = age / floatTime;
                    double opacity = Math.Min(1, progress * 10) * (1 - progress);
                    context.PushOpacity(opacity);
                    for (int i = 0; i < 4; i++)
                    {
                        int side = i % 2 == 0 ? -1 : 1;
                        double distance = 27 + (i / 2) * 12 + progress * 22;
                        context.PushTransform(new TranslateTransform(x + side * distance, y - 7 - (i / 2) * 14 - progress * 24));
                        context.PushTransform(new ScaleTransform(i < 2 ? 1 : 0.65, i < 2 ? 1 : 0.65));
                        context.DrawGeometry((i + burst) % 2 == 0 ? Gold : Sky, null, Star);
                        context.Pop();
                        context.Pop();
                    }
                    context.Pop();
                }
            }

        }
    }
}
