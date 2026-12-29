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
        private const double BerryPause = 0.68;
        private const double CodexPreviewSeconds = 5, ChatGptPreviewSeconds = 7;
        private sealed class Target
        {
            internal NativeWindow Window, Foreground;
            internal BrowserTab Tab;
            internal string Name;
            internal bool Demo, Practice;

            internal bool IsSame(Target other)
            {
                return other != null && Foreground.IsSame(other.Foreground) && Window.IsSame(other.Window) &&
                    Demo == other.Demo && Practice == other.Practice &&
                    (Tab == null ? other.Tab == null : Tab.IsSame(other.Tab));
            }
        }

        private enum Stage { Resting, Wandering, Approaching, Snacking, Tapping, Returning }
        private sealed class Leg
        {
            internal Point Destination;
            internal double Seconds;
            internal int? Marker;
            internal bool EatBerry;
        }

        private readonly PetWindow pet;
        private readonly BrowserBridge bridge;
        private readonly BrowserTabLocator tabLocator = new BrowserTabLocator();
        private readonly DispatcherTimer timer;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly CodexActivity codex = new CodexActivity();
        private readonly ChatGptActivity chatGpt = new ChatGptActivity();
        private readonly CodexUsage usage = new CodexUsage();
        private PetCare care = PetCare.Load();
        private readonly WorldState world;
        private readonly Dictionary<Visitor, DesktopCompanion> companions = new Dictionary<Visitor, DesktopCompanion>();
        private readonly ChaseGame chase;
        private readonly FetchBall fetch;
        private readonly Queue<Leg> route = new Queue<Leg>();
        private readonly Random random = new Random();
        private IntPtr demoHandle;
        private bool demoPractice;
        private Leg detour;
        private IntPtr lastClose;
        private double demoExpires;
        private Target candidate, job;
        private double nextSample, candidateSince, stageSince, travelTime, lastTick;
        private bool handled, impactSent;
        private Point home, from, destination, closePosition;
        private Point? button;
        private bool aimsAtTabClose;
        private double plannedArrival, careUntil, playUntil, ambientHop = Double.PositiveInfinity;
        private string careFeedback;
        private WindowsApi.Rectangle jobBounds;
        private Stage stage;
        private Point? strollAnchor;
        private double nextRoutine = 3.8, wakeUntil, celebrateUntil, previewSince = -20;
        private bool previewCelebrated, webPreviewCelebrated, manualStroll;
        private double replyCelebrationDeadline = Double.NegativeInfinity;
        private string reportedPose, reportedCodex, reportedUsage, reportedUsageDetail, reportedProgress, reportedCare, reportedFeedback;
        private bool reportedConnection;
        private bool reportedChatGptConnection;
        private int? reportedChatGptPages;
        private int reportedChatGptWorking;
        private bool reportedChatGptSeen;
        private NativeWindow previousForeground;
        private string processName = String.Empty;
        private string lastFocusResult, reportedFocusDetail, reportedBrowser;

        internal FocusSettings Settings { get; private set; }
        internal bool Active { get; private set; }
        internal bool CodexConnected { get { return codex.Connected; } }
        internal bool ChatGptConnected { get { return bridge.ChatGptConnected; } }
        internal int? ChatGptPages { get { return bridge.ChatGptPageCount; } }
        internal int ChatGptWorking { get { return chatGpt.WorkingCount; } }
        internal bool ChatGptSeen { get { return chatGpt.HasSeenReply; } }
        internal bool Previewing { get { return clock.Elapsed.TotalSeconds - previewSince < 10; } }
        internal string CodexStatus { get; private set; }
        internal string ProgressStatus { get; private set; }
        internal string WeeklyStatus { get; private set; }
        internal string WeeklyDetail { get { return usage.Detail; } }
        internal string FocusDetail { get; private set; }
        internal string BrowserDetail { get { return bridge.Status; } }
        internal string CareSummary { get { return care.Summary; } }
        internal bool KeepCareStatsFull { get { return care.KeepStatsFull; } }
        internal string CareFeedback { get { return careFeedback; } }
        internal string PetState
        {
            get
            {
                if (stage == Stage.Approaching) return "Walking to a distraction";
                if (stage == Stage.Returning) return "Walking back";
                if (fetch.InProgress) return "Playing fetch";
                if (clock.Elapsed.TotalSeconds < celebrateUntil) return "Celebrating";
                switch (pet.Pose)
                {
                    case PetPose.Walk: return "Walking";
                    case PetPose.Run: return "Following your mouse";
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
            if (CodexHooks.IsInstalled()) codex.EnableDiscovery();
            chase = new ChaseGame(UseChaseTool);
            fetch = new FetchBall(pet);
            pet.PixelArt = settings.ClassicArt;
            pet.Mode = settings.Mode;
            pet.Interaction += PetInteraction;
            pet.Repositioned += PetRepositioned;
            pet.CareRequested += CareForPet;
            pet.ChatRequested += ToggleChat;
            world.Changed += SyncCompanions;
            SyncCompanions();
            timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(24) };
            timer.Tick += Tick;
            timer.Start();
        }

        internal void UpdateSettings(FocusSettings settings)
        {
            Settings = settings;
            pet.PixelArt = settings.ClassicArt;
            pet.Mode = settings.Mode;
            if (settings.Mode != PetMode.FollowMouse) fetch.Cancel();
            RestartTracking();
        }

        internal void UpdatePetSettings(FocusSettings settings)
        {
            bool changedMode = Settings.Mode != settings.Mode;
            bool changedArea = Settings.RoamWidth != settings.RoamWidth || Settings.RoamHeight != settings.RoamHeight ||
                Settings.RoamDiagonally != settings.RoamDiagonally || RoamArea.Center(Settings) != RoamArea.Center(settings);
            Settings = settings;
            pet.PixelArt = settings.ClassicArt;
            pet.Mode = settings.Mode;
            if (settings.Mode != PetMode.FollowMouse) fetch.Cancel();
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
            if (Settings.Mode == PetMode.FollowMouse) return;
            var center = RoamArea.Center(Settings);
            if (!center.HasValue) return;
            var bounds = RoamArea.Bounds(WindowsApi.WorkArea(center.Value), center.Value, pet.Scale, Settings);
            if (!bounds.IsEmpty) pet.MoveCenter(RoamArea.Clamp(bounds, pet.Center));
        }

        private void PetRepositioned()
        {
            ResetRoamingAnchor(clampToArea: Settings.Mode != PetMode.Rest);
        }

        internal void ResetRoamingAnchor(bool clampToArea)
        {
            strollAnchor = null;
            if (clampToArea) KeepInSelectedArea();
        }

        internal void WalkNow()
        {
            Interrupt();
            StartStroll(clock.Elapsed.TotalSeconds, true);
        }

        internal void PreviewCodex()
        {
            previewSince = clock.Elapsed.TotalSeconds;
            previewCelebrated = webPreviewCelebrated = false;
        }

        internal void ClearCodex()
        {
            CodexUpdate discarded;
            while (bridge.CodexUpdates.TryDequeue(out discarded)) { }
            codex.Reset();
            previewSince = -20;
            replyCelebrationDeadline = Double.NegativeInfinity;
        }

        internal void EnableCodexDiscovery()
        {
            codex.EnableDiscovery();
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
            lastFocusResult = null;
            nextSample = 0;
            if (job != null) Return(clock.Elapsed.TotalSeconds);
        }

        internal void Interrupt()
        {
            fetch.Cancel();
            handled = true;
            job = null;
            stage = Stage.Resting;
            double now = clock.Elapsed.TotalSeconds;
            nextRoutine = now + 5;
            chase.Finish("Chase cancelled", now);
            route.Clear();
            detour = null;
            celebrateUntil = 0;
            playUntil = 0;
            careUntil = 0;
            ambientHop = Double.PositiveInfinity;
            pet.CancelCelebration();
            pet.SetPose(PetPose.Idle);
            pet.Aim(null);
        }

        private void PetInteraction()
        {
            Interrupt();
            wakeUntil = Settings.Mode == PetMode.FollowMouse ? 0 : clock.Elapsed.TotalSeconds + 4;
        }

        internal void CareForPet(CareAction action)
        {
            if (action == CareAction.Feed)
            {
                var available = WorldCatalog.Berries.Where(item => world.Count(item.Id) > 0).ToArray();
                if (available.Length > 0) Feed(available[random.Next(available.Length)].Id);
                else careFeedback = "Pick some berries in World first.";
                return;
            }
            double now = clock.Elapsed.TotalSeconds;
            if (action == CareAction.Play && now < playUntil) return;
            if (action == CareAction.Wake && pet.Pose != PetPose.Sleep && !care.IsNapping) return;
            long wallTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            care.Advance(wallTime);
            bool play = action == CareAction.Play && care.Energy >= 15;
            careFeedback = care.Apply(action, wallTime);
            if (action != CareAction.Play || play)
            {
                Interrupt();
                wakeUntil = action == CareAction.Wake && Settings.Mode == PetMode.Sleep ? now + 8 : 0;
                if (play)
                {
                    playUntil = now + PlaySeconds;
                    pet.Face(new Vector(0, 1));
                    pet.SetPose(PetPose.Play);
                    if (world.DesktopFriends.Count == 1)
                        careFeedback = "Shinx is playing with " + world.DesktopFriends[0].DisplayName + "!";
                    else if (world.DesktopFriends.Count > 1)
                        careFeedback = "Shinx is playing with its desktop friends!";
                }
                if (action == CareAction.Nap) pet.SetPose(PetPose.Sleep);
            }
            SaveCare();
        }

        private void SyncCompanions()
        {
            var invited = world.DesktopFriends;
            foreach (var visitor in companions.Keys.Except(invited).ToArray())
            {
                var leaving = companions[visitor];
                if (!leaving.Ended) leaving.Close();
                companions.Remove(visitor);
            }
            foreach (var visitor in invited)
            {
                if (companions.ContainsKey(visitor)) continue;
                companions.Add(visitor, new DesktopCompanion(visitor, () => CareForPet(CareAction.Play), () => ReturnCompanion(visitor)));
            }
        }

        private void ReturnCompanion(Visitor visitor)
        {
            try
            {
                if (world.ReturnDesktopFriend(visitor)) careFeedback = visitor.DisplayName + " went back to World.";
            }
            catch (IOException) { careFeedback = "Couldn’t send the friend back to World."; }
            catch (UnauthorizedAccessException) { careFeedback = "Couldn’t send the friend back to World."; }
        }

        internal void ReturnAllCompanions()
        {
            if (world.DesktopFriends.Count == 0) return;
            try
            {
                world.ReturnAllDesktopFriends();
                careFeedback = "All desktop friends went back to World.";
            }
            catch (IOException) { careFeedback = "Couldn’t send the friends back to World."; }
            catch (UnauthorizedAccessException) { careFeedback = "Couldn’t send the friends back to World."; }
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

        internal void SetCareStats(bool keepFull, bool refill = false)
        {
            var updated = care.WithStatSettings(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), keepFull, refill);
            if (!SaveCare(updated)) return;
            care = updated;
            careFeedback = keepFull || refill ? "Shinx’s stats are full." : "Normal stat changes resumed.";
        }

        private bool SaveCare(PetCare updated = null)
        {
            try { (updated ?? care).Save(); return true; }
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
                return new Target { Window = window, Foreground = window, Demo = true, Practice = demoPractice };
            if (!Active) return null;
            if (!window.IsSame(previousForeground))
            {
                processName = WindowsApi.ProcessName(window.ProcessId);
                previousForeground = window;
            }
            if (FocusSettings.IsSupportedBrowser(processName))
            {
                lastClose = IntPtr.Zero;
                if (Settings.Sites.Length == 0) return null;
                BrowserTab tab = bridge.ActiveTab(processName, window);
                return tab != null && Settings.MatchesHost(tab.Host)
                    ? new Target { Window = window, Foreground = window, Tab = tab, Name = tab.Host } : null;
            }
            if (!FocusSettings.IsEligibleApp(processName) || !Settings.Apps.Contains(processName, StringComparer.OrdinalIgnoreCase))
            {
                lastClose = IntPtr.Zero;
                return null;
            }
            var closeTarget = WindowsApi.CloseTarget(window);
            if (closeTarget.Handle == lastClose) return null;
            lastClose = IntPtr.Zero;
            return new Target { Window = closeTarget, Foreground = window, Name = processName };
        }

        private void Tick(object sender, EventArgs e)
        {
            double now = clock.Elapsed.TotalSeconds;
            double elapsed = Math.Min(0.08, now - lastTick);
            lastTick = now;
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
                if (job != null && !impactSent)
                {
                    if (!job.IsSame(candidate)) Return(now);
                    else if (TargetMoved(job, now))
                    {
                        handled = false;
                        Return(now);
                    }
                }
                if ((stage == Stage.Resting || stage == Stage.Wandering) && candidate != null && !handled && !fetch.InProgress &&
                    now - candidateSince >= (candidate.Demo ? 1.0 : Settings.DelaySeconds))
                {
                    BrowserTabLocation location = default(BrowserTabLocation);
                    if (candidate.Tab == null || tabLocator.TryLocate(candidate.Tab, now, out location))
                    {
                        handled = true;
                        Approach(candidate, now, location);
                    }
                }
            }

            if (chase.Active && chase.Remaining(now) == 0)
            {
                if (job.IsSame(FindTarget()) && !TargetMoved(job, now))
                {
                    chase.Finish(job.Demo ? "Test window saved!" : (job.Tab != null ? "Tab saved!" : "App saved!"), now);
                    if (!job.Demo) lastFocusResult = job.Name + " stayed open.";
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
                        else if (Settings.Mode != PetMode.Rest)
                            KeepInSelectedArea();
                        stage = Stage.Resting;
                        pet.Face(new Vector(0, 1));
                        pet.SetPose(PetPose.Idle);
                    }
                    else if (detour != null)
                    {
                        var reached = detour;
                        detour = null;
                        if (reached.Marker.HasValue) chase.RemoveMarker(reached.Marker.Value);
                        if (reached.EatBerry)
                        {
                            stage = Stage.Snacking;
                            stageSince = now;
                            pet.SetPose(PetPose.Eat);
                        }
                        else ContinueChase(now);
                    }
                    else
                    {
                        stage = Stage.Tapping;
                        stageSince = now;
                        if (button.HasValue) pet.Face(button.Value - destination);
                        pet.Aim(button);
                        pet.SetPose(PetPose.Tap);
                    }
                }
            }
            else if (stage == Stage.Snacking && now - stageSince >= BerryPause)
            {
                ContinueChase(now);
            }
            else if (stage == Stage.Tapping && !impactSent && now - stageSince >= pet.TapImpact)
            {
                if (!job.IsSame(FindTarget()))
                {
                    Return(now);
                }
                else if (TargetMoved(job, now))
                {
                    handled = false;
                    Return(now);
                }
                else
                {
                    impactSent = true;
                    chase.Finish(job.Tab == null || aimsAtTabClose ? "Shinx reached the X" :
                        button.HasValue ? "Shinx reached the tab" : "Shinx caught the tab", now);
                    pet.Impact();
                    if (job.Tab != null)
                    {
                        CloseTab(job);
                    }
                    else
                    {
                        int error;
                        bool sent = WindowsApi.TryClose(job.Window, job.Foreground, out error);
                        if (!job.Demo)
                        {
                            if (sent) lastClose = job.Window.Handle;
                            lastFocusResult = sent ? "Asked Windows to close " + job.Name + "." : error == 5
                                ? "Windows blocked the close request for " + job.Name + ". The app may be running as administrator."
                                : "Couldn’t close " + job.Name + ". Keep its window active until Shinx reaches it.";
                        }
                    }
                    if (job.Demo) demoHandle = IntPtr.Zero;
                }
            }
            else if (stage == Stage.Tapping && now - stageSince >= 0.53)
            {
                Return(now);
            }
            if (Settings.Mode != PetMode.FollowMouse || stage != Stage.Resting || pet.Busy || Previewing ||
                care.IsNapping || now < playUntil || now < careUntil || now < celebrateUntil || now < wakeUntil)
                fetch.Cancel();
            if (stage == Stage.Resting && !pet.Busy) UpdateRest(now, elapsed);
            pet.UpdateDrawing();
            if (companions.Count > 0 && pet.IsVisible) UpdateCompanions(now);
            string pose = PetState;
            string stats = CareSummary;
            FocusDetail = Active ? TargetStatus(now) : "Start focus to watch the app or tab you’re using.";
            string browserDetail = BrowserDetail;
            int? chatGptPages = ChatGptPages;
            if (reportedPose != pose || reportedCodex != CodexStatus || reportedConnection != CodexConnected ||
                reportedChatGptConnection != ChatGptConnected || reportedChatGptPages != chatGptPages ||
                reportedChatGptWorking != ChatGptWorking || reportedChatGptSeen != ChatGptSeen ||
                reportedUsage != WeeklyStatus || reportedUsageDetail != WeeklyDetail || reportedProgress != ProgressStatus ||
                reportedCare != stats || reportedFeedback != careFeedback || reportedFocusDetail != FocusDetail ||
                reportedBrowser != browserDetail)
            {
                reportedPose = pose;
                reportedCodex = CodexStatus;
                reportedConnection = CodexConnected;
                reportedChatGptConnection = ChatGptConnected;
                reportedChatGptPages = chatGptPages;
                reportedChatGptWorking = ChatGptWorking;
                reportedChatGptSeen = ChatGptSeen;
                reportedUsage = WeeklyStatus;
                reportedUsageDetail = WeeklyDetail;
                reportedProgress = ProgressStatus;
                reportedCare = stats;
                reportedFeedback = careFeedback;
                reportedFocusDetail = FocusDetail;
                reportedBrowser = browserDetail;
                if (StatusChanged != null) StatusChanged();
            }
        }

        private void UpdateCompanions(double now)
        {
            var invited = world.DesktopFriends;
            Point shinx = pet.Center;
            var work = WindowsApi.WorkArea(shinx);
            double scale = pet.Scale;
            double playAge = pet.Pose == PetPose.Play ? now - (playUntil - PlaySeconds) : -1;
            bool sleeping = pet.Pose == PetPose.Sleep;
            bool hidden = stage != Stage.Resting && stage != Stage.Wandering;
            bool locked = Settings.Mode == PetMode.Rest;
            for (int i = 0; i < invited.Count; i++)
                companions[invited[i]].Update(shinx, work, scale, now, playAge, sleeping, hidden, locked,
                    i, companions.Values, random);
        }

        private string TargetStatus(double now)
        {
            if (Settings.Apps.Length == 0 && Settings.Sites.Length == 0) return "Add an app or website rule.";
            if (job != null && !job.Demo && !impactSent) return "Shinx is heading to " + job.Name + ".";
            if (candidate == null || candidate.Demo || handled)
                return lastFocusResult ?? "Watching for a matching app or website.";
            int remaining = Math.Max(0, (int)Math.Ceiling(Settings.DelaySeconds - (now - candidateSince)));
            return candidate.Name + " matches a rule · " + remaining + "s before Shinx heads over.";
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
            replyReady |= codex.CheckCompletions(now, Settings.ShowCodex);

            ChatGptUpdate webUpdate;
            bool webReady = false;
            while (bridge.ChatGptUpdates.TryDequeue(out webUpdate))
                webReady |= chatGpt.Receive(webUpdate, now);
            chatGpt.Expire(now);

            var bubbles = new List<ActivityBubble>();
            WeeklyStatus = usage.Update(now, Settings.ShowCodex && Settings.WeeklyUsage && codex.Working,
                codex.Session, codex.Transcript);
            codex.AddBubbles(bubbles, now, Settings.ShowCodex, WeeklyStatus);
            if (Settings.ShowCodex && Settings.ShowChatGpt) chatGpt.AddBubbles(bubbles, now);
            double previewAge = now - previewSince;
            bool previewReady = false;
            double lastPreviewReply = Settings.ShowChatGpt ? ChatGptPreviewSeconds : CodexPreviewSeconds;
            if (bubbles.Count == 0 && previewAge < lastPreviewReply + ActivityBubble.ReadyNoticeSeconds)
            {
                bool previewApproval = previewAge >= 2 && previewAge < 4;
                if (previewAge < CodexPreviewSeconds + ActivityBubble.ReadyNoticeSeconds)
                    bubbles.Add(new ActivityBubble { Source = "Codex", Context = "Preview", Started = previewSince,
                        Status = previewAge < 2 ? "Thinking…" :
                            (previewApproval ? "Waiting for approval…" : (previewAge < CodexPreviewSeconds ? "Editing files…" : "Reply ready!")),
                        AwaitingApproval = previewApproval, ReplyReady = previewAge >= CodexPreviewSeconds,
                        Progress = previewAge < CodexPreviewSeconds ? CodexActivity.ElapsedTime(previewAge) + " elapsed" : "0:05 total",
                        Finished = previewAge < CodexPreviewSeconds ? (double?)null : previewSince + CodexPreviewSeconds });
                if (Settings.ShowChatGpt && previewAge >= 1)
                    bubbles.Add(new ActivityBubble { Source = "ChatGPT", Context = "Preview", Started = previewSince + 1,
                        Status = previewAge < 3.5 ? "Searching the web…" : (previewAge < ChatGptPreviewSeconds ? "Writing a reply…" : "Reply ready!"),
                        ReplyReady = previewAge >= ChatGptPreviewSeconds,
                        Progress = previewAge < ChatGptPreviewSeconds ? CodexActivity.ElapsedTime(previewAge - 1) + " elapsed" : "0:06 total",
                        Finished = previewAge < ChatGptPreviewSeconds ? (double?)null : previewSince + ChatGptPreviewSeconds });
                if (previewAge >= CodexPreviewSeconds && !previewCelebrated)
                {
                    previewCelebrated = true;
                    previewReady = true;
                }
                if (Settings.ShowChatGpt && previewAge >= ChatGptPreviewSeconds && !webPreviewCelebrated)
                {
                    webPreviewCelebrated = true;
                    previewReady = true;
                }
            }
            if (previewReady || (Settings.ShowCodex && (replyReady || (Settings.ShowChatGpt && webReady))))
                replyCelebrationDeadline = now + ActivityBubble.ReadyNoticeSeconds - PetWindow.ReplyCelebrationDuration;
            if (Previewing && stage == Stage.Wandering && !manualStroll)
            {
                stage = Stage.Resting;
            }
            TryCelebrateReply(now);
            var ordered = bubbles.OrderBy(bubble => bubble.Started).ThenBy(bubble => bubble.Source, StringComparer.Ordinal)
                .ThenBy(bubble => bubble.Key, StringComparer.Ordinal).ToArray();
            int working = ordered.Count(bubble => !bubble.Finished.HasValue);
            var latest = ordered.LastOrDefault(bubble => !bubble.Finished.HasValue) ??
                ordered.OrderBy(bubble => bubble.Finished).LastOrDefault();
            CodexStatus = working > 1 ? working + " active chats" : (latest == null ? null : latest.Source + " · " + latest.Status);
            ProgressStatus = working <= 1 && Settings.CodexProgress && latest != null ? latest.Progress : null;
            pet.ShowActivity(ordered, Settings.CodexProgress);
        }

        private bool ToggleChat(string source, string key)
        {
            if (source == "Codex") return codex.ToggleChat(key);
            return source == "ChatGPT" && chatGpt.ToggleChat(key, bridge);
        }

        private void TryCelebrateReply(double now)
        {
            if (now > replyCelebrationDeadline || !Settings.Celebrate || Settings.Mode == PetMode.Sleep ||
                now < celebrateUntil || pet.Busy ||
                now < playUntil || now < careUntil || care.IsNapping || fetch.InProgress)
                return;
            if (stage == Stage.Wandering && !manualStroll) stage = Stage.Resting;
            if (stage != Stage.Resting) return;
            replyCelebrationDeadline = Double.NegativeInfinity;
            celebrateUntil = now + PetWindow.ReplyCelebrationDuration;
            nextRoutine = Math.Max(nextRoutine, celebrateUntil + 2);
            ambientHop = Double.PositiveInfinity;
            pet.CelebrateReply();
        }

        private void StartHop(double now)
        {
            celebrateUntil = now + PetWindow.HopDuration;
            pet.Celebrate();
        }

        private void UpdateRest(double now, double elapsed)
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
                pet.SetPose(Settings.Mode == PetMode.Rest ? PetPose.Rest : PetPose.Idle);
                return;
            }
            if (Settings.Mode == PetMode.Rest)
            {
                pet.SetPose(PetPose.Rest);
                if (now >= nextRoutine && !Previewing && !pet.CareMenuOpen && pet.CanBounce)
                {
                    StartHop(now);
                    nextRoutine = celebrateUntil + random.Next(8, 13);
                }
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
            if (Settings.Mode == PetMode.FollowMouse)
            {
                Point cursor = WindowsApi.Cursor();
                if (!fetch.Update(cursor, now, elapsed))
                    pet.RunToward(KeepOnScreen(cursor, WindowsApi.WorkArea(cursor), pet.Scale), elapsed, 84);
                return;
            }
            if (now >= ambientHop)
            {
                pet.SetPose(PetPose.Idle);
                if (pet.CanBounce)
                {
                    ambientHop = Double.PositiveInfinity;
                    StartHop(now);
                }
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

        private bool TargetMoved(Target target, double now)
        {
            WindowsApi.Rectangle current;
            if (!WindowsApi.TryBounds(target.Window.Handle, out current) ||
                current.Left != jobBounds.Left || current.Top != jobBounds.Top ||
                current.Right != jobBounds.Right || current.Bottom != jobBounds.Bottom) return true;
            BrowserTabLocation location;
            if (target.Tab == null || !tabLocator.TryLocate(target.Tab, now, out location)) return false;
            return aimsAtTabClose != location.HasCloseButton || button.HasValue != location.Point.HasValue ||
                (button.HasValue && (button.Value - location.Point.Value).Length > 3 * WindowsApi.DpiScale(target.Window.Handle));
        }

        private void Approach(Target target, double now, BrowserTabLocation location)
        {
            if (!WindowsApi.TryBounds(target.Window.Handle, out jobBounds)) return;
            if (target.Tab != null && !location.Point.HasValue && !Settings.TabChase)
            {
                CloseTab(target);
                return;
            }
            double scale = WindowsApi.DpiScale(target.Window.Handle);
            button = target.Tab == null ? WindowsApi.ClosePoint(target.Window.Handle, jobBounds) : location.Point;
            aimsAtTabClose = target.Tab != null && location.HasCloseButton;
            home = pet.Center;
            job = target;
            impactSent = false;
            playUntil = 0;
            careUntil = 0;
            route.Clear();
            detour = null;
            celebrateUntil = 0;
            pet.CancelCelebration();
            pet.PlayCry(Settings.Sound);
            closePosition = home;
            if (button.HasValue)
            {
                Point point = button.Value;
                double side = target.Tab != null && home.X > point.X ? 1 : -1;
                closePosition = point + new Vector(side * 34 * scale, 3 * scale);
                if (target.Tab != null)
                {
                    var work = WindowsApi.WorkArea(point);
                    if (closePosition.X > work.Right - 34 * scale || closePosition.X < work.Left + 34 * scale)
                        closePosition.X = point.X - side * 34 * scale;
                    closePosition = KeepOnScreen(closePosition, work, scale);
                }
            }
            WalkTo(Stage.Approaching, closePosition, now);
            if (target.Practice || (!target.Demo && Settings.TabChase))
            {
                chase.Start(home, pet.Scale, now, target.Practice ? "the test window" : (target.Tab == null ? "this app" : "this tab"));
                travelTime = Math.Max(4.55, travelTime);
                plannedArrival = now + travelTime;
            }
        }

        private void CloseTab(Target target)
        {
            bridge.RequestClose(target.Tab);
            lastFocusResult = "Asked the browser to close " + target.Name + ".";
        }

        private void Return(double now)
        {
            chase.Finish("Chase cancelled", now);
            route.Clear();
            detour = null;
            job = null;
            pet.Aim(null);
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
            Point origin = route.Count > 0 ? route.Last().Destination : (detour != null ? detour.Destination : position);
            double scale = pet.Scale;
            var work = WindowsApi.WorkArea(origin);
            var ahead = closePosition - origin;
            if (ahead.LengthSquared < 4) ahead = new Vector(0, -1);
            ahead.Normalize();
            double delay;
            if (tool == ChaseTool.Box)
            {
                Point obstacle = KeepOnScreen(origin + ahead * (54 * scale), work, scale);
                int? marker = chase.Use(tool, obstacle + new Vector(0, -26 * scale), obstacle, now);
                if (!marker.HasValue) return;
                var side = new Vector(-ahead.Y, ahead.X);
                if ((work.Center - obstacle) * side < 0) side = -side;
                route.Enqueue(new Leg { Destination = KeepOnScreen(obstacle - ahead * (19 * scale) + side * (55 * scale), work, scale),
                    Seconds = 0.40 });
                route.Enqueue(new Leg { Destination = KeepOnScreen(obstacle + ahead * (32 * scale) + side * (50 * scale), work, scale),
                    Seconds = 0.42, Marker = marker });
                delay = 0.86;
            }
            else
            {
                double away = origin.X < closePosition.X ? -1 : 1;
                Point berry = KeepOnScreen(origin + new Vector(away * 134 * scale, 37 * scale), work, scale);
                if ((berry - origin).Length < 62 * scale)
                    berry = KeepOnScreen(origin + new Vector(-away * 112 * scale, -30 * scale), work, scale);
                int? marker = chase.Use(tool, position - new Vector(0, 12 * scale), berry, now);
                if (!marker.HasValue) return;
                route.Enqueue(new Leg { Destination = berry, Seconds = 0.64, Marker = marker, EatBerry = true });
                delay = 1.24;
            }
            plannedArrival = Math.Max(plannedArrival, now + 0.45) + delay;
            pet.Aim(null);
            if (detour == null && stage != Stage.Snacking) ContinueChase(now);
        }

        private void ContinueChase(double now)
        {
            detour = route.Count == 0 ? null : route.Dequeue();
            WalkTo(Stage.Approaching, detour == null ? closePosition : detour.Destination, now);
            travelTime = detour == null ? Math.Max(travelTime, plannedArrival - now) : detour.Seconds;
        }

        private static Point KeepOnScreen(Point point, WindowsApi.Rectangle bounds, double scale)
        {
            return WindowsApi.ClampToWorkArea(point, bounds, 34 * scale);
        }

        public void Dispose()
        {
            timer.Stop();
            pet.Interaction -= PetInteraction;
            pet.Repositioned -= PetRepositioned;
            pet.CareRequested -= CareForPet;
            pet.ChatRequested -= ToggleChat;
            world.Changed -= SyncCompanions;
            foreach (var companion in companions.Values)
                if (!companion.Ended) companion.Close();
            chase.Dispose();
            fetch.Dispose();
        }
    }
}
