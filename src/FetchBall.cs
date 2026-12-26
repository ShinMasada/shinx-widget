using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Keys = System.Windows.Forms.Keys;

namespace ShinxWidget
{
    internal sealed class FetchBall : IDisposable
    {
        private enum Phase { Ready, Chasing, Returning, Dropping }

        private const int LowLevelMouse = 14;
        private const int LeftDown = 0x0201, LeftUp = 0x0202;
        private const double DropTime = 0.24, DropDisplayTime = 0.75;
        private delegate IntPtr MouseCallback(int code, IntPtr message, IntPtr data);

        private readonly PetWindow pet;
        private readonly MouseCallback mouseCallback;
        private Window ball;
        private IntPtr ballHandle, mouseHook;
        private Phase phase;
        private bool aiming, pressed, discardPress;
        private Point aimOrigin, launch, destination;
        private Point? throwAt;
        private double started, flightTime;

        internal FetchBall(PetWindow pet)
        {
            this.pet = pet;
            mouseCallback = OnMouse;
        }

        internal bool InProgress { get { return phase != Phase.Ready || (pressed && !discardPress) || throwAt.HasValue; } }

        internal bool Update(Point cursor, double now, double elapsed)
        {
            double scale = pet.Scale;
            switch (phase)
            {
                case Phase.Ready:
                    if (!throwAt.HasValue)
                        return HoldBall(cursor, scale);
                    BeginThrow(throwAt.Value, now, scale);
                    goto case Phase.Chasing;
                case Phase.Chasing:
                    bool arrived = pet.RunToward(destination, elapsed, 10);
                    double flight = Math.Min(1, (now - started) / flightTime);
                    if (flight == 1 && arrived) phase = Phase.Returning;
                    ShowBall(phase == Phase.Returning ? CarryPosition(cursor, scale) : Arc(launch, destination, flight, 31 * scale));
                    return true;
                case Phase.Returning:
                    bool returned = pet.RunToward(OnScreen(cursor, 34 * scale), elapsed, 44);
                    Point carried = CarryPosition(cursor, scale);
                    if (returned) BeginDrop(carried, cursor, now, scale);
                    ShowBall(carried);
                    return true;
                case Phase.Dropping:
                    double age = now - started;
                    if (age >= DropDisplayTime)
                    {
                        phase = Phase.Ready;
                        return HoldBall(cursor, scale);
                    }
                    ShowBall(Arc(launch, destination, Math.Min(1, age / DropTime), 6 * scale));
                    return true;
                default:
                    return false;
            }
        }

        private bool HoldBall(Point cursor, double scale)
        {
            if (pressed && !discardPress)
            {
                pet.SetPose(PetPose.Idle);
                ShowBall(launch);
                return true;
            }
            aiming = ThrowModifierDown();
            if (aiming)
            {
                if (mouseHook == IntPtr.Zero)
                    mouseHook = SetWindowsHookEx(LowLevelMouse, mouseCallback, GetModuleHandle(null), 0);
                if (mouseHook != IntPtr.Zero) ShowBall(HeldPosition(cursor, scale));
            }
            else if (!pressed)
            {
                StopMouseHook();
                HideBall();
            }
            return false;
        }

        private void BeginThrow(Point target, double now, double scale)
        {
            aiming = false;
            throwAt = null;
            StopMouseHook();
            destination = OnScreen(target, 32 * scale);
            WindowsApi.MoveCursor(aimOrigin);
            flightTime = Math.Min(0.8, 0.28 + (destination - launch).Length / (1450 * scale));
            started = now;
            phase = Phase.Chasing;
        }

        private void BeginDrop(Point carried, Point cursor, double now, double scale)
        {
            launch = carried;
            destination = HeldPosition(cursor, scale);
            started = now;
            phase = Phase.Dropping;
        }

        private Point CarryPosition(Point cursor, double scale)
        {
            Point center = pet.Center;
            Vector toward = cursor - center;
            if (toward.LengthSquared > 1) toward.Normalize();
            return center + toward * (16 * scale) + new Vector(0, 8 * scale);
        }

        private static Point HeldPosition(Point cursor, double scale)
        {
            return OnScreen(cursor + new Vector(15 * scale, 16 * scale), 12 * scale);
        }

        private static Point OnScreen(Point point, double margin)
        {
            return WindowsApi.ClampToWorkArea(point, WindowsApi.WorkArea(point), margin);
        }

        private static Point Arc(Point from, Point to, double progress, double height)
        {
            Point point = from + (to - from) * progress;
            point.Y -= Math.Sin(Math.PI * progress) * height;
            return point;
        }

        private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0)
            {
                int mouseMessage = message.ToInt32();
                if ((mouseMessage == LeftDown || mouseMessage == LeftUp) &&
                    TryThrowClick(mouseMessage, MousePosition(data), mouseMessage == LeftDown && ThrowModifierDown()))
                    return new IntPtr(1);
            }
            return CallNextHookEx(mouseHook, code, message, data);
        }

        private bool TryThrowClick(int message, Point position, bool modifierDown)
        {
            if (message == LeftUp && pressed)
            {
                pressed = false;
                if (!discardPress) throwAt = position;
                else StopMouseHook();
                return true;
            }
            if (message != LeftDown || !aiming || pressed || throwAt.HasValue || !modifierDown) return false;
            pressed = true;
            discardPress = false;
            aimOrigin = position;
            launch = HeldPosition(position, pet.Scale);
            return true;
        }

        private static Point MousePosition(IntPtr data)
        {
            return new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, sizeof(int)));
        }

        private static bool KeyDown(Keys key)
        {
            return (GetAsyncKeyState((int)key) & 0x8000) != 0;
        }

        private static bool ThrowModifierDown()
        {
            return KeyDown(Keys.ControlKey) && !KeyDown(Keys.ShiftKey) && !KeyDown(Keys.Menu) &&
                !KeyDown(Keys.LWin) && !KeyDown(Keys.RWin);
        }

        internal void Cancel()
        {
            aiming = false;
            discardPress = true;
            throwAt = null;
            phase = Phase.Ready;
            if (!pressed) StopMouseHook();
            HideBall();
        }

        private void StopMouseHook()
        {
            if (mouseHook == IntPtr.Zero) return;
            UnhookWindowsHookEx(mouseHook);
            mouseHook = IntPtr.Zero;
        }

        private void HideBall()
        {
            if (ball != null && ball.IsVisible) ball.Hide();
        }

        private void ShowBall(Point position)
        {
            if (ball == null)
            {
                ball = new Window
                {
                    Width = 34, Height = 34, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                    AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
                    ShowActivated = false, ShowInTaskbar = false, Focusable = false, Content = new BallArtwork()
                };
                ball.SourceInitialized += delegate
                {
                    var source = (HwndSource)PresentationSource.FromVisual(ball);
                    ballHandle = source.Handle;
                    WindowsApi.ConfigureOverlay(ballHandle, true);
                    source.AddHook(PetWindow.KeepFocus);
                };
            }
            if (!ball.IsVisible) ball.Show();
            WindowsApi.Rectangle bounds;
            if (WindowsApi.GetWindowRect(ballHandle, out bounds))
            {
                int x = (int)Math.Round(position.X - bounds.Width / 2.0);
                int y = (int)Math.Round(position.Y - bounds.Height / 2.0);
                if (bounds.Left != x || bounds.Top != y) WindowsApi.MoveOverlay(ballHandle, x, y);
            }
        }

        public void Dispose()
        {
            StopMouseHook();
            if (ball != null && !ball.Dispatcher.HasShutdownStarted) ball.Close();
        }

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int hook, MouseCallback callback, IntPtr module, uint thread);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);

        private sealed class BallArtwork : FrameworkElement
        {
            private static readonly Brush Fill = new RadialGradientBrush(Color.FromRgb(255, 208, 123), Color.FromRgb(231, 107, 48))
            {
                GradientOrigin = new Point(0.31, 0.27)
            };
            private static readonly Pen Outline = new Pen(new SolidColorBrush(Color.FromRgb(80, 44, 30)), 1.5);
            private static readonly Pen Seam = new Pen(new SolidColorBrush(Color.FromRgb(255, 230, 177)), 1.4);
            private static readonly Geometry Stitch = Geometry.Parse("M9.5,20 C13,14 21,13 25,17");

            protected override void OnRender(DrawingContext context)
            {
                context.DrawEllipse(Fill, Outline, new Point(17, 17), 9, 9);
                context.DrawGeometry(null, Seam, Stitch);
                context.DrawEllipse(Brushes.White, null, new Point(14, 12.5), 1.8, 1.1);
            }
        }
    }
}
