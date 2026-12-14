using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace ShinxWidget
{
    internal sealed class FocusController : IDisposable
    {
        private const double PlaySeconds = 6.2;
        private sealed class Target
        {
            internal NativeWindow Window;
            internal BrowserTab Tab;
            internal bool Demo, Practice;

            internal bool IsSame(Target other)
            {
                return other != null && Window.IsSame(other.Window) && Demo == other.Demo && Practice == other.Practice &&
                    (Tab == null ? other.Tab == null : Tab.IsSame(other.Tab));
            }
        }

        private enum Stage { Resting, Wandering, Approaching, Snacking, Tapping, Returning }
        private sealed class Leg
        {
            internal Point Destination;
            internal double Seconds;
        }

        private readonly PetWindow pet;
        private readonly BrowserBridge bridge;
        private readonly DispatcherTimer timer;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly CodexActivity codex = new CodexActivity();
        private readonly CodexUsage usage = new CodexUsage();
        private readonly PetCare care = PetCare.Load();
        private readonly WorldState world;
        private DesktopCompanion companion;
        private readonly ChaseGame chase;
        private readonly Queue<Leg> route = new Queue<Leg>();
        private readonly Random random = new Random();
        private IntPtr demoHandle;
        private bool demoPractice, snackFirst;
        private IntPtr lastClose;
        private double demoExpires;
        private Target candidate, job;
        private double nextSample, candidateSince, stageSince, travelTime;
        private bool handled, impactSent;
        private Point home, from, destination, button, closePosition;
        private double plannedArrival, careUntil, playUntil, ambientHop = Double.PositiveInfinity;
        private string careFeedback;
        private WindowsApi.Rectangle jobBounds;
        private Stage stage;
        private Point? strollAnchor;
        private double nextRoutine = 3.8, wakeUntil, celebrateUntil, previewSince = -20;
        private bool previewCelebrated, manualStroll;
        private string reportedPose, reportedCodex, reportedUsage, reportedUsageDetail, reportedProgress, reportedCare, reportedFeedback;
        private bool reportedConnection;
        private NativeWindow previousForeground;
        private string processName = String.Empty;

        internal FocusSettings Settings { get; private set; }
        internal bool Active { get; private set; }
        internal bool CodexConnected { get { return codex.Connected; } }
        internal bool Previewing { get { return clock.Elapsed.TotalSeconds - previewSince < 10; } }
        internal string CodexStatus { get; private set; }
        internal string ProgressStatus { get; private set; }
        internal string WeeklyStatus { get; private set; }
        internal string WeeklyDetail { get { return usage.Detail; } }
        internal string CareSummary { get { return care.Summary; } }
        internal string CareFeedback { get { return careFeedback; } }
        internal string PetState
        {
            get
            {
                if (stage == Stage.Approaching) return "Walking to a distraction";
                if (stage == Stage.Returning) return "Walking back";
                if (clock.Elapsed.TotalSeconds < celebrateUntil) return "Celebrating";
                switch (pet.Pose)
                {
                    case PetPose.Walk: return "Walking";
                    case PetPose.Sleep: return "Sleeping";
                    case PetPose.Eat: return "Eating";
                    case PetPose.Play: return "Playing";
                    case PetPose.Tap: return "Tapping";
                    case PetPose.Idle: return "Resting";
                    default: return "Resting";
                }
            }
        }
        internal event Action StatusChanged;

        internal FocusController(PetWindow pet, BrowserBridge bridge, FocusSettings settings, WorldState world)
        {
            this.pet = pet;
            this.bridge = bridge;
            this.world = world;
            Settings = settings;
            chase = new ChaseGame(UseChaseTool);
            pet.PixelArt = settings.ClassicArt;
            pet.Interaction += PetInteraction;
            pet.Repositioned += ResetRoamingAnchor;
            pet.CareRequested += CareForPet;
            world.Changed += SyncCompanion;
            SyncCompanion();
            timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(24) };
            timer.Tick += Tick;
            timer.Start();
        }

        internal void UpdateSettings(FocusSettings settings)
        {
            Settings = settings;
            pet.PixelArt = settings.ClassicArt;
            RestartTracking();
        }

        internal void UpdatePetSettings(FocusSettings settings)
        {
            bool changedMode = Settings.Mode != settings.Mode;
            bool changedArea = Settings.RoamWidth != settings.RoamWidth || Settings.RoamHeight != settings.RoamHeight ||
                Settings.RoamDiagonally != settings.RoamDiagonally || RoamArea.Center(Settings) != RoamArea.Center(settings);
            Settings = settings;
            pet.PixelArt = settings.ClassicArt;
            if (!Settings.Celebrate || Settings.Mode == PetMode.Sleep)
            {
                celebrateUntil = 0;
                pet.CancelCelebration();
            }
            if (!changedMode && !changedArea) return;
            wakeUntil = 0;
            if (stage == Stage.Wandering) stage = Stage.Resting;
            if (changedArea)
            {
                strollAnchor = null;
                if (stage == Stage.Resting) KeepInSelectedArea();
            }
            nextRoutine = clock.Elapsed.TotalSeconds + 4;
            ambientHop = Double.PositiveInfinity;
        }

        internal void KeepInSelectedArea()
        {
            var center = RoamArea.Center(Settings);
            if (!center.HasValue) return;
            var bounds = RoamArea.Bounds(WindowsApi.WorkArea(center.Value), center.Value, pet.Scale, Settings);
            if (!bounds.IsEmpty) pet.MoveCenter(RoamArea.Clamp(bounds, pet.Center));
        }

        internal void ResetRoamingAnchor()
        {
            strollAnchor = null;
            KeepInSelectedArea();
        }

        internal void WalkNow()
        {
            Interrupt();
            StartStroll(clock.Elapsed.TotalSeconds, true);
        }

        internal void PreviewCodex()
        {
            previewSince = clock.Elapsed.TotalSeconds;
            previewCelebrated = false;
        }

        internal void ClearCodex()
        {
            CodexUpdate discarded;
            while (bridge.CodexUpdates.TryDequeue(out discarded)) { }
            codex.Reset();
            previewSince = -20;
        }

        internal void Toggle()
        {
            Active = !Active;
            demoHandle = IntPtr.Zero;
            lastClose = IntPtr.Zero;
            RestartTracking();
        }

        internal void ArmDemo(IntPtr window, bool practice = false)
        {
            demoHandle = window;
            demoPractice = practice;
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
            double now = clock.Elapsed.TotalSeconds;
            nextRoutine = now + 5;
            chase.Finish("Chase cancelled", now);
            route.Clear();
            snackFirst = false;
            celebrateUntil = 0;
            playUntil = 0;
            careUntil = 0;
            ambientHop = Double.PositiveInfinity;
            pet.CancelCelebration();
            pet.SetPose(PetPose.Idle);
            pet.Aim(null, false);
        }

        private void PetInteraction()
        {
            Interrupt();
            wakeUntil = clock.Elapsed.TotalSeconds + 4;
        }

        internal void CareForPet(CareAction action)
        {
            if (action == CareAction.Feed)
            {
                string berry = WorldCatalog.Berries.Select(item => item.Id).FirstOrDefault(id => world.Count(id) > 0);
                if (berry != null) Feed(berry);
                else careFeedback = "Pick some berries in World first.";
                return;
            }
            double now = clock.Elapsed.TotalSeconds;
            if (action == CareAction.Play && now < playUntil) return;
            long wallTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            care.Advance(wallTime);
            bool play = action == CareAction.Play && care.Energy >= 15;
            careFeedback = care.Apply(action, wallTime);
            if (action != CareAction.Play || play)
            {
                Interrupt();
                wakeUntil = 0;
                if (play)
                {
                    playUntil = now + PlaySeconds;
                    pet.Face(new Vector(0, 1));
                    pet.SetPose(PetPose.Play);
                    if (world.DesktopFriend != null) careFeedback = "Shinx is playing with " + world.DesktopFriend.DisplayName + "!";
                }
                if (action == CareAction.Nap) pet.SetPose(PetPose.Sleep);
            }
            SaveCare();
        }

        private void SyncCompanion()
        {
            var visitor = world.DesktopFriend;
            if (companion != null && companion.Visitor == visitor) return;
            if (companion != null && !companion.Ended) companion.Close();
            companion = visitor == null ? null :
                new DesktopCompanion(visitor, () => CareForPet(CareAction.Play), ReturnCompanion);
        }

        private void ReturnCompanion()
        {
            try
            {
                var visitor = world.DesktopFriend;
                if (visitor == null) return;
                if (world.SetDesktopFriend(null)) careFeedback = visitor.DisplayName + " went back to World.";
            }
            catch (IOException) { careFeedback = "Couldn’t send the friend back to World."; }
            catch (UnauthorizedAccessException) { careFeedback = "Couldn’t send the friend back to World."; }
        }

        internal bool Feed(string berry)
        {
            try
            {
                if (!world.Take(berry))
                {
                    careFeedback = "Pick some berries in World first.";
                    return false;
                }
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                care.Advance(now);
                double fullness = care.Fullness;
                long nap = care.NapUntil;
                care.Apply(CareAction.Feed, now);
                if (!SaveCare())
                {
                    care.Fullness = fullness;
                    care.NapUntil = nap;
                    world.Restore(berry);
                    return false;
                }
                Interrupt();
                wakeUntil = 0;
                careUntil = clock.Elapsed.TotalSeconds + 1.9;
                string article = berry == "oran" || berry == "aspear" ? "an" : "a";
                careFeedback = "Shinx ate " + article + " " + WorldCatalog.BerryName(berry) + " Berry.";
                pet.Face(new Vector(0, 1));
                pet.OfferBerry(WorldArtwork.Berry(berry));
                pet.SetPose(PetPose.Eat);
                return true;
            }
            catch (IOException) { careFeedback = "Couldn’t update Shinx’s berry pouch."; }
            catch (UnauthorizedAccessException) { careFeedback = "Couldn’t update Shinx’s berry pouch."; }
            return false;
        }

        private bool SaveCare()
        {
            try { care.Save(); return true; }
            catch (IOException) { careFeedback = "Couldn’t save Shinx’s care progress."; }
            catch (UnauthorizedAccessException) { careFeedback = "Couldn’t save Shinx’s care progress."; }
            return false;
        }

        private Target FindTarget()
        {
            if (pet.Busy) return null;
            var window = WindowsApi.Foreground();
            if (window.Handle == IntPtr.Zero) return null;
            if (window.Handle == demoHandle && clock.Elapsed.TotalSeconds < demoExpires)
                return new Target { Window = window, Demo = true, Practice = demoPractice };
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
            bool wasNapping = care.IsNapping;
            care.Advance(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if (wasNapping && !care.IsNapping)
            {
                SaveCare();
                nextRoutine = now + 5;
            }
            UpdateCodex(now);
            chase.Update(now);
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
                if ((stage == Stage.Resting || stage == Stage.Wandering) && candidate != null && !handled &&
                    now - candidateSince >= (candidate.Demo ? 1.0 : Settings.DelaySeconds))
                {
                    handled = true;
                    Approach(candidate, now);
                }
            }

            if (chase.Active && chase.Remaining(now) == 0)
            {
                if (job.IsSame(FindTarget()) && !TargetMoved(job))
                {
                    chase.Finish(job.Demo ? "Test window saved!" : "Tab saved!", now);
                    if (job.Demo) demoHandle = IntPtr.Zero;
                }
                Return(now);
            }
            if (stage == Stage.Wandering && pet.CareMenuOpen && !manualStroll)
            {
                stage = Stage.Resting;
                nextRoutine = now + 4;
            }
            if (stage == Stage.Approaching || stage == Stage.Returning || stage == Stage.Wandering)
            {
                double progress = Math.Min(1, (now - stageSince) / travelTime);
                double eased = progress * progress * (3 - 2 * progress);
                pet.MoveCenter(from + (destination - from) * eased);
                if (progress >= 1)
                {
                    if (stage == Stage.Returning || stage == Stage.Wandering)
                    {
                        nextRoutine = now + random.Next(4, 8);
                        if (stage == Stage.Wandering)
                            ambientHop = random.Next(2) == 0 ? now + 2 : Double.PositiveInfinity;
                        else
                            KeepInSelectedArea();
                        stage = Stage.Resting;
                        pet.Face(new Vector(0, 1));
                        pet.SetPose(PetPose.Idle);
                    }
                    else if (snackFirst)
                    {
                        snackFirst = false;
                        chase.SnackReached();
                        stage = Stage.Snacking;
                        stageSince = now;
                        pet.SetPose(PetPose.Eat);
                    }
                    else if (!WalkNextLeg(now))
                    {
                        stage = Stage.Tapping;
                        stageSince = now;
                        pet.Face(button - destination);
                        pet.Aim(button, job.Tab != null);
                        pet.SetPose(PetPose.Tap);
                    }
                }
            }
            else if (stage == Stage.Snacking && now - stageSince >= 0.75)
            {
                WalkNextLeg(now);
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
                    chase.Finish("Shinx reached the X", now);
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
            if (stage == Stage.Resting && !pet.Busy) UpdateRest(now);
            pet.UpdateDrawing();
            if (companion != null && pet.IsVisible)
                companion.Update(pet.Center, pet.Scale, now, pet.Pose == PetPose.Play ? now - (playUntil - PlaySeconds) : -1,
                    pet.Pose == PetPose.Sleep, stage != Stage.Resting && stage != Stage.Wandering);
            string pose = PetState;
            string stats = CareSummary;
            if (reportedPose != pose || reportedCodex != CodexStatus || reportedConnection != CodexConnected ||
                reportedUsage != WeeklyStatus || reportedUsageDetail != WeeklyDetail || reportedProgress != ProgressStatus ||
                reportedCare != stats || reportedFeedback != careFeedback)
            {
                reportedPose = pose;
                reportedCodex = CodexStatus;
                reportedConnection = CodexConnected;
                reportedUsage = WeeklyStatus;
                reportedUsageDetail = WeeklyDetail;
                reportedProgress = ProgressStatus;
                reportedCare = stats;
                reportedFeedback = careFeedback;
                if (StatusChanged != null) StatusChanged();
            }
        }

        private void UpdateCodex(double now)
        {
            CodexUpdate update;
            bool replyReady = false;
            while (bridge.CodexUpdates.TryDequeue(out update))
            {
                usage.RecordHook(update);
                replyReady |= codex.Receive(update, now);
            }

            string live = codex.Status(now);
            CodexStatus = Settings.ShowCodex ? live : null;
            ProgressStatus = Settings.ShowCodex && Settings.CodexProgress ? codex.Progress(now) : null;
            WeeklyStatus = usage.Update(now, Settings.ShowCodex && Settings.WeeklyUsage && codex.Working,
                codex.Session, codex.Transcript);
            double previewAge = now - previewSince;
            if (CodexStatus == null && previewAge < 10)
            {
                CodexStatus = previewAge < 2.5 ? "Thinking…" :
                    (previewAge < 5 ? "Editing files…" : "Reply ready!");
                if (Settings.CodexProgress && previewAge < 5)
                    ProgressStatus = "Preview · 0:0" + (int)previewAge + " elapsed";
                if (previewAge >= 5 && !previewCelebrated)
                {
                    previewCelebrated = true;
                    Celebrate(now);
                }
            }
            if (Settings.ShowCodex && replyReady) Celebrate(now);
            if (Previewing && stage == Stage.Wandering && !manualStroll)
            {
                stage = Stage.Resting;
            }
            pet.ShowCodex(CodexStatus, WeeklyStatus, ProgressStatus);
        }

        private void Celebrate(double now)
        {
            if (!Settings.Celebrate || Settings.Mode == PetMode.Sleep || stage != Stage.Resting || pet.Busy ||
                now < playUntil || now < careUntil || care.IsNapping)
                return;
            celebrateUntil = now + 0.72;
            pet.Celebrate();
        }

        private void UpdateRest(double now)
        {
            if (now < playUntil)
            {
                pet.SetPose(PetPose.Play);
                return;
            }
            if (care.IsNapping || (Settings.Mode == PetMode.Sleep && now >= careUntil && now >= celebrateUntil && now >= wakeUntil))
            {
                pet.SetPose(PetPose.Sleep);
                return;
            }
            if (now < careUntil)
            {
                pet.SetPose(PetPose.Eat);
                return;
            }
            if (now < celebrateUntil || now < wakeUntil)
            {
                pet.SetPose(PetPose.Idle);
                return;
            }
            if (Settings.Mode == PetMode.Rest)
            {
                pet.SetPose(Settings.ClassicArt ? PetPose.Idle : PetPose.Rest);
                return;
            }
            if (Previewing)
            {
                nextRoutine = now + 4;
                pet.SetPose(PetPose.Idle);
                return;
            }
            if (pet.CareMenuOpen)
            {
                pet.SetPose(PetPose.Idle);
                return;
            }
            if (now >= ambientHop)
            {
                ambientHop = Double.PositiveInfinity;
                celebrateUntil = now + 0.72;
                pet.Celebrate();
                pet.SetPose(PetPose.Idle);
                return;
            }
            if (now >= nextRoutine)
            {
                StartStroll(now, false);
                return;
            }
            pet.SetPose(PetPose.Idle);
        }

        private void StartStroll(double now, bool manual)
        {
            Point center = pet.Center;
            var fixedCenter = RoamArea.Center(Settings);
            if (!strollAnchor.HasValue) strollAnchor = fixedCenter ?? center;
            var work = WindowsApi.WorkArea(strollAnchor.Value);
            var bounds = RoamArea.Bounds(work, strollAnchor.Value, pet.Scale, Settings);
            if (bounds.IsEmpty)
            {
                nextRoutine = now + 4;
                return;
            }
            var inside = RoamArea.Clamp(bounds, center);
            if (inside != center) pet.MoveCenter(inside);
            var destination = RoamArea.Destination(bounds, inside, pet.Scale, Settings.RoamDiagonally, random);
            if ((destination - inside).Length < 6)
            {
                nextRoutine = now + 2;
                return;
            }
            manualStroll = manual;
            WalkTo(Stage.Wandering, destination, now);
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
            playUntil = 0;
            careUntil = 0;
            snackFirst = false;
            celebrateUntil = 0;
            pet.CancelCelebration();
            pet.PlayCry(Settings.Sound);
            double side = target.Tab != null && home.X > button.X ? 1 : -1;
            closePosition = button + new Vector(side * 34 * scale, 3 * scale);
            WalkTo(Stage.Approaching, closePosition, now);
            if (target.Practice || (target.Tab != null && Settings.TabChase))
            {
                chase.Start(home, pet.Scale, now, target.Practice);
                travelTime = Math.Max(4.55, travelTime);
                plannedArrival = now + travelTime;
            }
        }

        private void Return(double now)
        {
            chase.Finish("Chase cancelled", now);
            route.Clear();
            snackFirst = false;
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
            int speed = next == Stage.Wandering ? 52 : 335;
            travelTime = Math.Max(0.24, travel.Length / (speed * pet.Scale));
            if (next != Stage.Wandering) travelTime = Math.Min(5, travelTime);
            pet.Face(travel);
            pet.SetPose(PetPose.Walk);
        }

        private void UseChaseTool(ChaseTool tool)
        {
            if (!chase.Active || job == null || impactSent) return;
            double now = clock.Elapsed.TotalSeconds;
            if (chase.Remaining(now) == 0 || !job.IsSame(FindTarget())) return;
            Point position = pet.Center;
            double scale = pet.Scale;
            var work = WindowsApi.WorkArea(position);
            var ahead = closePosition - position;
            if (ahead.LengthSquared < 4) ahead = new Vector(0, -1);
            ahead.Normalize();
            var points = new List<Point>();
            if (tool == ChaseTool.Box)
            {
                Point obstacle = KeepOnScreen(position + ahead * (54 * scale), work, scale);
                if (!chase.Use(tool, obstacle)) return;
                var side = new Vector(-ahead.Y, ahead.X);
                if ((work.Center - obstacle) * side < 0) side = -side;
                points.Add(KeepOnScreen(obstacle - ahead * (19 * scale) + side * (55 * scale), work, scale));
                points.Add(KeepOnScreen(obstacle + ahead * (36 * scale) + side * (55 * scale), work, scale));
                snackFirst = false;
            }
            else
            {
                double away = position.X < closePosition.X ? -1 : 1;
                double edge = away < 0 ? work.Left + 58 * scale : work.Right - 58 * scale;
                var snack = KeepOnScreen(new Point(position.X + (edge - position.X) * 0.66, position.Y + 44 * scale),
                    work, scale);
                if ((snack - position).Length < 75 * scale)
                    snack = KeepOnScreen(position + new Vector(-away * 160 * scale, 34 * scale), work, scale);
                if (!chase.Use(tool, snack)) return;
                points.Add(snack);
                snackFirst = true;
            }
            pet.Aim(null, false);
            points.Add(closePosition);
            double delay = tool == ChaseTool.Box ? 1.4 : 2.4;
            plannedArrival = Math.Max(plannedArrival, now + 0.9) + delay;
            double movement = plannedArrival - now - (snackFirst ? 0.75 : 0);
            var lengths = new List<double>();
            Point last = position;
            foreach (var point in points)
            {
                lengths.Add(Math.Max(25 * scale, (point - last).Length));
                last = point;
            }
            double total = lengths.Sum();
            route.Clear();
            for (int i = 0; i < points.Count; i++)
                route.Enqueue(new Leg { Destination = points[i], Seconds = movement * lengths[i] / total });
            WalkNextLeg(now);
        }

        private bool WalkNextLeg(double now)
        {
            if (route.Count == 0) return false;
            var leg = route.Dequeue();
            WalkTo(Stage.Approaching, leg.Destination, now);
            travelTime = Math.Max(0.24, leg.Seconds);
            return true;
        }

        private static Point KeepOnScreen(Point point, WindowsApi.Rectangle bounds, double scale)
        {
            double margin = 34 * scale;
            return new Point(Math.Max(bounds.Left + margin, Math.Min(bounds.Right - margin, point.X)),
                Math.Max(bounds.Top + margin, Math.Min(bounds.Bottom - margin, point.Y)));
        }

        public void Dispose()
        {
            timer.Stop();
            pet.Interaction -= PetInteraction;
            pet.Repositioned -= ResetRoamingAnchor;
            pet.CareRequested -= CareForPet;
            world.Changed -= SyncCompanion;
            if (companion != null && !companion.Ended) companion.Close();
            chase.Dispose();
        }
    }
}
