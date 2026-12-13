using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace ShinxWidget
{
    internal sealed class FocusController : IDisposable
    {
        private sealed class Target
        {
            internal NativeWindow Window;
            internal BrowserTab Tab;
            internal bool Demo;

            internal bool IsSame(Target other)
            {
                return other != null && Window.IsSame(other.Window) && Demo == other.Demo &&
                    (Tab == null ? other.Tab == null : Tab.IsSame(other.Tab));
            }
        }

        private enum Stage { Resting, Approaching, Tapping, Returning }

        private readonly PetWindow pet;
        private readonly BrowserBridge bridge;
        private readonly DispatcherTimer timer;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private IntPtr demoHandle;
        private IntPtr lastClose;
        private double demoExpires;
        private Target candidate, job;
        private double nextSample, candidateSince, stageSince, travelTime;
        private bool handled, impactSent;
        private Point home, from, destination, button;
        private WindowsApi.Rectangle jobBounds;
        private Stage stage;
        private NativeWindow previousForeground;
        private string processName = String.Empty;

        internal FocusSettings Settings { get; private set; }
        internal bool Active { get; private set; }

        internal FocusController(PetWindow pet, BrowserBridge bridge, FocusSettings settings)
        {
            this.pet = pet;
            this.bridge = bridge;
            Settings = settings;
            pet.Interaction += Interrupt;
            timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(24) };
            timer.Tick += Tick;
            timer.Start();
        }

        internal void UpdateSettings(FocusSettings settings)
        {
            Settings = settings;
            RestartTracking();
        }

        internal void Toggle()
        {
            Active = !Active;
            demoHandle = IntPtr.Zero;
            lastClose = IntPtr.Zero;
            RestartTracking();
        }

        internal void ArmDemo(IntPtr window)
        {
            demoHandle = window;
            demoExpires = clock.Elapsed.TotalSeconds + 30;
            RestartTracking();
        }

        private void RestartTracking()
        {
            candidate = null;
            nextSample = 0;
            if (job != null) Return(clock.Elapsed.TotalSeconds);
        }

        internal void Interrupt()
        {
            handled = true;
            job = null;
            stage = Stage.Resting;
            pet.SetPose(PetPose.Idle);
            pet.Aim(null, false);
        }

        private Target FindTarget()
        {
            if (pet.Busy) return null;
            var window = WindowsApi.Foreground();
            if (window.Handle == IntPtr.Zero) return null;
            if (window.Handle == demoHandle && clock.Elapsed.TotalSeconds < demoExpires)
                return new Target { Window = window, Demo = true };
            if (!Active) return null;
            IntPtr owner = WindowsApi.RootOwner(window.Handle);
            if (lastClose != IntPtr.Zero)
            {
                if (lastClose == owner) return null;
                lastClose = IntPtr.Zero;
            }
            if (!window.IsSame(previousForeground))
            {
                processName = WindowsApi.ProcessName(window.ProcessId);
                previousForeground = window;
            }
            if (processName == "chrome" || processName == "msedge")
            {
                if (Settings.Sites.Length == 0) return null;
                BrowserTab tab = bridge.ActiveTab(processName, window);
                return tab != null && Settings.MatchesHost(tab.Host) ? new Target { Window = window, Tab = tab } : null;
            }
            return owner == window.Handle && FocusSettings.IsEligibleApp(processName) &&
                Settings.Apps.Contains(processName, StringComparer.OrdinalIgnoreCase)
                ? new Target { Window = window } : null;
        }

        private void Tick(object sender, EventArgs e)
        {
            double now = clock.Elapsed.TotalSeconds;
            if (now >= nextSample && !pet.Busy)
            {
                nextSample = now + 0.1;
                var observed = FindTarget();
                if (candidate == null ? observed != null : !candidate.IsSame(observed))
                {
                    candidate = observed;
                    candidateSince = now;
                    handled = false;
                }
                if (job != null && !impactSent && (!job.IsSame(candidate) || TargetMoved(job)))
                    Return(now);
                if (stage == Stage.Resting && candidate != null && !handled &&
                    now - candidateSince >= (candidate.Demo ? 1.0 : Settings.DelaySeconds))
                {
                    handled = true;
                    Approach(candidate, now);
                }
            }

            if (stage == Stage.Approaching || stage == Stage.Returning)
            {
                double progress = Math.Min(1, (now - stageSince) / travelTime);
                pet.MoveCenter(from + (destination - from) * progress);
                if (progress >= 1)
                {
                    if (stage == Stage.Returning)
                    {
                        stage = Stage.Resting;
                        pet.Face(new Vector(0, 1));
                        pet.SetPose(PetPose.Idle);
                    }
                    else
                    {
                        stage = Stage.Tapping;
                        stageSince = now;
                        pet.Face(button - destination);
                        pet.Aim(button, job.Tab != null);
                        pet.SetPose(PetPose.Tap);
                    }
                }
            }
            else if (stage == Stage.Tapping && !impactSent && now - stageSince >= pet.TapImpact)
            {
                if (!job.IsSame(FindTarget()) || TargetMoved(job))
                {
                    Return(now);
                }
                else
                {
                    impactSent = true;
                    pet.Impact();
                    if (job.Tab != null)
                        bridge.RequestClose(job.Tab);
                    else if (WindowsApi.TryClose(job.Window) && !job.Demo)
                        lastClose = job.Window.Handle;
                    if (job.Demo) demoHandle = IntPtr.Zero;
                }
            }
            else if (stage == Stage.Tapping && now - stageSince >= 0.53)
            {
                Return(now);
            }
            pet.UpdateDrawing();
        }

        private bool TargetMoved(Target target)
        {
            WindowsApi.Rectangle current;
            return !WindowsApi.TryBounds(target.Window.Handle, out current) ||
                current.Left != jobBounds.Left || current.Top != jobBounds.Top ||
                current.Right != jobBounds.Right || current.Bottom != jobBounds.Bottom;
        }

        private void Approach(Target target, double now)
        {
            if (!WindowsApi.TryBounds(target.Window.Handle, out jobBounds)) return;
            double scale = WindowsApi.DpiScale(target.Window.Handle);
            button = target.Tab == null ? WindowsApi.ClosePoint(target.Window.Handle, jobBounds) :
                new Point(jobBounds.Left + Math.Min(78 * scale, jobBounds.Width / 2.0),
                    jobBounds.Top + Math.Min(25 * scale, jobBounds.Height / 2.0));
            home = pet.Center;
            job = target;
            impactSent = false;
            pet.PlayCry(Settings.Sound);
            double side = target.Tab != null && home.X > button.X ? 1 : -1;
            WalkTo(Stage.Approaching, button + new Vector(side * 34 * scale, 3 * scale), now);
        }

        private void Return(double now)
        {
            job = null;
            pet.Aim(null, false);
            WalkTo(Stage.Returning, home, now);
        }

        private void WalkTo(Stage next, Point end, double now)
        {
            stage = next;
            from = pet.Center;
            destination = end;
            stageSince = now;
            var travel = destination - from;
            travelTime = Math.Max(0.14, Math.Min(3.2, travel.Length / (460 * pet.Scale)));
            pet.Face(travel);
            pet.SetPose(PetPose.Walk);
        }

        public void Dispose()
        {
            timer.Stop();
            pet.Interaction -= Interrupt;
        }
    }
}
