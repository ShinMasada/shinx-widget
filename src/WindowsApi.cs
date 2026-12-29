using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace ShinxWidget
{
    internal struct NativeWindow
    {
        internal IntPtr Handle;
        internal uint ProcessId;
        internal uint ThreadId;

        internal bool IsSame(NativeWindow other)
        {
            return Handle != IntPtr.Zero && Handle == other.Handle &&
                ProcessId == other.ProcessId && ThreadId == other.ThreadId;
        }
    }

    internal static class WindowsApi
    {
        private const uint WmClose = 0x0010;
        private const uint WmGetTitleBarInfoEx = 0x033F;
        private const int MonitorDefaultToNearest = 2;
        private const int GwlExStyle = -20;
        private const int SwMinimize = 6;
        private const int SwRestore = 9;
        private const int WsExNoActivate = 0x08000000;
        private const int WsExToolWindow = 0x00000080;
        internal const int WmMouseActivate = 0x0021;
        internal const int MaNoActivate = 3;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rectangle
        {
            internal int Left, Top, Right, Bottom;
            internal int Width { get { return Right - Left; } }
            internal int Height { get { return Bottom - Top; } }
            internal Point Center { get { return new Point(Left + Width / 2.0, Top + Height / 2.0); } }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TitleBarInfo
        {
            internal uint Size;
            internal Rectangle Title;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
            internal uint[] States;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
            internal Rectangle[] Rectangles;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            internal int Size;
            internal Rectangle Monitor, Work;
            internal uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CursorPoint
        {
            internal int X, Y;
        }

        private delegate bool WindowCallback(IntPtr window, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(WindowCallback callback, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder title, int capacity);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr window, int command);
        [DllImport("user32.dll")]
        internal static extern bool AllowSetForegroundWindow(uint processId);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")]
        internal static extern bool GetWindowRect(IntPtr window, out Rectangle rectangle);
        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out CursorPoint point);
        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(CursorPoint point, int flags);
        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam,
            ref TitleBarInfo data, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out Rectangle rectangle, int size);

        internal static NativeWindow Foreground()
        {
            return Identify(GetForegroundWindow());
        }

        internal static List<NativeWindow> TopLevelWindows()
        {
            const uint owner = 4;
            var windows = new List<NativeWindow>();
            EnumWindows(delegate(IntPtr handle, IntPtr data)
            {
                if (IsWindowVisible(handle) && GetWindow(handle, owner) == IntPtr.Zero)
                {
                    var window = Identify(handle);
                    if (window.Handle != IntPtr.Zero) windows.Add(window);
                }
                return true;
            }, IntPtr.Zero);
            return windows;
        }

        internal static string WindowTitle(NativeWindow window)
        {
            var title = new StringBuilder(512);
            GetWindowText(window.Handle, title, title.Capacity);
            return title.ToString();
        }

        internal static bool ToggleWindow(NativeWindow window, bool canMinimize)
        {
            if (!window.IsSame(Identify(window.Handle)) || !IsWindowVisible(window.Handle)) return false;
            if (IsIconic(window.Handle)) ShowWindowAsync(window.Handle, SwRestore);
            else if (canMinimize) return ShowWindowAsync(window.Handle, SwMinimize);
            return SetForegroundWindow(window.Handle);
        }

        internal static NativeWindow Identify(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return new NativeWindow();
            uint pid;
            uint thread = GetWindowThreadProcessId(handle, out pid);
            return thread == 0 ? new NativeWindow() : new NativeWindow { Handle = handle, ProcessId = pid, ThreadId = thread };
        }

        internal static string ProcessName(uint id)
        {
            try
            {
                using (var process = Process.GetProcessById((int)id))
                    return process.ProcessName;
            }
            catch (ArgumentException) { return String.Empty; }
            catch (InvalidOperationException) { return String.Empty; }
            catch (System.ComponentModel.Win32Exception) { return String.Empty; }
        }

        internal static bool TryClose(NativeWindow window, NativeWindow foreground, out int error)
        {
            error = 0;
            if (!foreground.IsSame(Foreground()) || !window.IsSame(Identify(window.Handle)) ||
                !IsWindowVisible(window.Handle) || IsIconic(window.Handle)) return false;
            if (!window.IsSame(CloseTarget(foreground))) return false;
            if (PostMessage(window.Handle, WmClose, IntPtr.Zero, IntPtr.Zero)) return true;
            error = Marshal.GetLastWin32Error();
            return false;
        }

        internal static NativeWindow CloseTarget(NativeWindow foreground)
        {
            const uint owner = 4;
            var target = foreground;
            IntPtr handle = GetWindow(foreground.Handle, owner);
            while (handle != IntPtr.Zero)
            {
                var parent = Identify(handle);
                if (parent.ProcessId != foreground.ProcessId) break;
                Rectangle bounds;
                if (TryBounds(handle, out bounds)) target = parent;
                handle = GetWindow(handle, owner);
            }
            return target;
        }

        internal static bool TryBounds(IntPtr window, out Rectangle rect)
        {
            if (!IsWindowVisible(window) || IsIconic(window))
            {
                rect = new Rectangle();
                return false;
            }
            return (DwmGetWindowAttribute(window, 9, out rect, Marshal.SizeOf(typeof(Rectangle))) == 0 ||
                GetWindowRect(window, out rect)) && rect.Width > 0 && rect.Height > 0;
        }

        internal static Point ClosePoint(IntPtr window, Rectangle bounds)
        {
            var info = new TitleBarInfo { Size = (uint)Marshal.SizeOf(typeof(TitleBarInfo)), States = new uint[6], Rectangles = new Rectangle[6] };
            IntPtr result;
            // Limit the time spent waiting for a title bar in another application's UI thread.
            if (SendMessageTimeout(window, WmGetTitleBarInfoEx, IntPtr.Zero, ref info, 2, 45, out result) != IntPtr.Zero)
            {
                var close = info.Rectangles[5];
                if ((info.States[5] & 0x18001) == 0 && close.Width > 0 && close.Height > 0)
                    return close.Center;
            }
            double scale = DpiScale(window);
            return new Point(bounds.Right - Math.Min(23 * scale, bounds.Width / 2.0),
                bounds.Top + Math.Min(17 * scale, bounds.Height / 2.0));
        }

        internal static double DpiScale(IntPtr window)
        {
            uint dpi = GetDpiForWindow(window);
            return dpi == 0 ? 1 : dpi / 96.0;
        }

        internal static Point Cursor()
        {
            CursorPoint point;
            GetCursorPos(out point);
            return new Point(point.X, point.Y);
        }

        internal static void MoveCursor(Point point)
        {
            SetCursorPos((int)point.X, (int)point.Y);
        }

        internal static Rectangle WorkArea(Point point)
        {
            var monitor = MonitorFromPoint(new CursorPoint { X = (int)point.X, Y = (int)point.Y }, MonitorDefaultToNearest);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            GetMonitorInfo(monitor, ref info);
            return info.Work;
        }

        internal static Point ClampToWorkArea(Point point, Rectangle work, double margin)
        {
            double horizontal = Math.Min(margin, work.Width / 2.0);
            double vertical = Math.Min(margin, work.Height / 2.0);
            return new Point(Math.Max(work.Left + horizontal, Math.Min(work.Right - horizontal, point.X)),
                Math.Max(work.Top + vertical, Math.Min(work.Bottom - vertical, point.Y)));
        }

        internal static void ConfigureOverlay(IntPtr window, bool clickThrough = false, bool activateOnClick = false)
        {
            long oldStyle = GetWindowLongPtr(window, GwlExStyle).ToInt64();
            const int wsExTransparent = 0x20;
            long style = oldStyle | WsExToolWindow;
            style = activateOnClick ? style & ~WsExNoActivate : style | WsExNoActivate;
            if (clickThrough) style |= wsExTransparent;
            SetWindowLongPtr(window, GwlExStyle, new IntPtr(style));
        }

        internal static void MoveOverlay(IntPtr window, int x, int y)
        {
            const uint noSizeNoZOrderNoActivate = 0x0001 | 0x0004 | 0x0010 | 0x0200;
            SetWindowPos(window, IntPtr.Zero, x, y, 0, 0, noSizeNoZOrderNoActivate);
        }

        internal static void SizeOverlay(IntPtr window, Rectangle bounds, bool noActivate = false)
        {
            const uint noZOrder = 0x0004, skipActivation = 0x0010;
            SetWindowPos(window, IntPtr.Zero, bounds.Left, bounds.Top, bounds.Width, bounds.Height, noZOrder | (noActivate ? skipActivation : 0));
        }
    }
}
