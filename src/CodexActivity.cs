using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ShinxWidget
{
    internal sealed class CodexActivity
    {
        private sealed class Turn
        {
            internal double Started, Seen, NextCheck;
            internal long Sequence, PromptTime;
            internal int PlanDone, PlanTotal;
            internal string Session, Id, Transcript, Project;
            internal bool StartedLate, ObservedInLog;
            internal NativeWindow ChatWindow, ShownWindow;
            internal Task<TranscriptProgress> TranscriptCheck;
            internal readonly Dictionary<string, string> Tools = new Dictionary<string, string>();
            internal readonly Dictionary<string, long> PendingApprovals = new Dictionary<string, long>();
            internal readonly Dictionary<string, long> ToolResults = new Dictionary<string, long>();
            internal string RecentTool;
            internal long LastToolResult;
            internal bool Waiting { get { return PendingApprovals.Count > 0; } }
        }

        private sealed class TranscriptProgress
        {
            internal string Completion;
            internal readonly Dictionary<string, long> ToolResults = new Dictionary<string, long>();
        }

        private sealed class Notice
        {
            internal ActivityBubble Bubble;
            internal NativeWindow Window, ShownWindow;
        }

        private readonly Dictionary<string, Turn> turns = new Dictionary<string, Turn>();
        private readonly HashSet<string> finished = new HashSet<string>();
        private readonly Queue<string> finishOrder = new Queue<string>();
        private long nextSequence;
        private readonly List<Notice> notices = new List<Notice>();
        private readonly CodexTranscriptActivity transcripts = new CodexTranscriptActivity();
        private Task<CodexTranscriptActivity.TurnEvent[]> discovery;
        private double nextDiscovery;
        private bool discover;
        internal bool Connected { get; private set; }
        internal bool Working { get { return turns.Count > 0; } }
        private Turn Current { get { return turns.Values.OrderByDescending(entry => entry.Sequence).FirstOrDefault(); } }
        internal string Session { get { var current = Current; return current == null ? null : current.Session; } }
        internal string Transcript { get { var current = Current; return current == null ? null : current.Transcript; } }

        internal void EnableDiscovery()
        {
            discover = true;
        }

        internal void Reset()
        {
            turns.Clear();
            finished.Clear();
            finishOrder.Clear();
            notices.Clear();
            Connected = false;
            discover = false;
        }

        private static string Status(Turn turn)
        {
            if (turn.Waiting) return "Waiting for approval…";
            string status;
            if (turn.RecentTool != null && turn.Tools.TryGetValue(turn.RecentTool, out status)) return status;
            return turn.Tools.Values.FirstOrDefault() ?? "Thinking…";
        }

        internal bool Receive(CodexUpdate update, double now)
        {
            Connected = true;
            discover = true;
            Turn turn;
            turns.TryGetValue(update.Session, out turn);
            string id = update.Turn == "session" ? null : update.Turn;
            if (update.Phase == "session-ended")
            {
                if (turn != null) Close(turn);
                return false;
            }
            if (id != null && finished.Contains(update.Session + "/" + id)) return false;
            if (turn != null && update.HookTime.HasValue && update.HookTime.Value < turn.PromptTime) return false;

            if (update.Phase == "ready" || update.Phase == "ended" || update.Phase == "interrupted")
            {
                Remember(update.Session, id);
                return Matches(turn, id) && End(turn, update.Phase, now);
            }

            if ((update.Phase == "started" && !Matches(turn, id)) || (turn == null && id != null))
            {
                if (turn != null) Close(turn);
                turn = new Turn { Session = update.Session, Id = id, Started = now, Sequence = ++nextSequence,
                    StartedLate = update.Phase != "started",
                    PromptTime = update.HookTime ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
                turns.Add(update.Session, turn);
            }
            if (!Matches(turn, id)) return false;
            if (turn.Id == null && id != null && update.Phase == "started")
            {
                turn.Id = id;
                turn.TranscriptCheck = null;
                turn.NextCheck = now;
            }
            turn.Seen = now;
            if (update.PlanTotal.HasValue)
            {
                turn.PlanTotal = update.PlanTotal.Value;
                turn.PlanDone = update.PlanDone;
            }
            if (update.Transcript != null) turn.Transcript = update.Transcript;
            if (update.Project != null) turn.Project = update.Project;
            if ((update.Phase == "started" || update.Phase == "permission" || turn.StartedLate) &&
                (turn.ChatWindow.Handle == IntPtr.Zero ||
                 !turn.ChatWindow.IsSame(WindowsApi.Identify(turn.ChatWindow.Handle))))
            {
                turn.ChatWindow = CodexChatWindow.Capture(update.Foreground, turn.Project);
            }
            long occurred = update.HookTime ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            switch (update.Phase)
            {
                case "started":
                    break;
                case "permission":
                    bool alreadyFinished = update.Tool == "current"
                        ? occurred <= turn.LastToolResult : turn.ToolResults.ContainsKey(update.Tool);
                    long pendingSince;
                    if (!alreadyFinished && (!turn.PendingApprovals.TryGetValue(update.Tool, out pendingSince) ||
                        occurred > pendingSince))
                    {
                        turn.PendingApprovals[update.Tool] = occurred;
                        turn.NextCheck = now;
                    }
                    break;
                case "tool-ended":
                    RecordToolResult(turn, update.Tool, occurred);
                    break;
                default:
                    long completedAt;
                    if (!turn.ToolResults.TryGetValue(update.Tool, out completedAt) ||
                        (update.Tool == "current" && occurred > completedAt))
                    {
                        turn.Tools[update.Tool] = Label(update.Phase);
                        turn.RecentTool = update.Tool;
                    }
                    break;
            }
            return false;
        }

        private static void RecordToolResult(Turn turn, string tool, long occurred)
        {
            long previous, pending;
            if (turn.ToolResults.TryGetValue(tool, out previous) && occurred < previous) return;
            turn.ToolResults[tool] = occurred;
            turn.LastToolResult = Math.Max(turn.LastToolResult, occurred);
            if (tool != "current" || !turn.PendingApprovals.TryGetValue(tool, out pending) || occurred >= pending)
            {
                turn.PendingApprovals.Remove(tool);
                turn.Tools.Remove(tool);
            }
            if (turn.PendingApprovals.TryGetValue("current", out pending) && occurred >= pending)
            {
                turn.PendingApprovals.Remove("current");
                turn.Tools.Remove("current");
            }
        }

        private static bool Matches(Turn turn, string id)
        {
            return turn != null && (id == null || turn.Id == null || turn.Id == id);
        }

        private void Remember(string session, string id)
        {
            if (id == null) return;
            string key = session + "/" + id;
            if (!finished.Add(key)) return;
            finishOrder.Enqueue(key);
            if (finishOrder.Count > 64) finished.Remove(finishOrder.Dequeue());
        }

        private void Close(Turn turn)
        {
            turns.Remove(turn.Session);
            Remember(turn.Session, turn.Id);
        }

        private bool End(Turn turn, string phase, double now)
        {
            Close(turn);
            var bubble = new ActivityBubble { Key = turn.Sequence.ToString(), Source = "Codex", Context = turn.Project,
                Started = turn.Started, Finished = now, ReplyReady = phase == "ready", CanOpenChat = true,
                Status = phase == "ready" ? "Reply ready!" : (phase == "ended" ? "Turn ended" : "Interrupted"),
                Progress = ElapsedTime(now - turn.Started) + (turn.StartedLate ? " tracked" : " total") };
            notices.Add(new Notice { Bubble = bubble, Window = turn.ChatWindow, ShownWindow = turn.ShownWindow });
            return phase == "ready";
        }

        internal bool CheckCompletions(double now, bool watchTranscripts)
        {
            bool replyReady = discover && watchTranscripts && DiscoverTurns(now);
            foreach (var turn in turns.Values.ToArray())
            {
                if (turn.TranscriptCheck != null && turn.TranscriptCheck.IsCompleted)
                {
                    var check = turn.TranscriptCheck;
                    turn.TranscriptCheck = null;
                    if (check.Status == TaskStatus.RanToCompletion && check.Result != null)
                    {
                        var progress = check.Result;
                        if (progress.Completion != null)
                        {
                            replyReady |= End(turn, progress.Completion, now);
                            continue;
                        }
                        foreach (var result in progress.ToolResults) RecordToolResult(turn, result.Key, result.Value);
                    }
                }
                double idleLimit = turn.ObservedInLog ? CodexTranscriptActivity.IdleLimit.TotalSeconds : 1800;
                if (now - turn.Seen > idleLimit)
                {
                    Close(turn);
                    continue;
                }
                if (turn.TranscriptCheck != null || now < turn.NextCheck) continue;
                turn.NextCheck = now + 2;
                string session = turn.Session, id = turn.Id, transcript = turn.Transcript;
                long promptTime = turn.PromptTime;
                bool watchTools = turn.Waiting;
                turn.TranscriptCheck = Task.Run(() => ReadProgress(session, id, transcript, promptTime, watchTools));
            }
            return replyReady;
        }

        private bool DiscoverTurns(double now)
        {
            bool replyReady = false;
            if (discovery != null && discovery.IsCompleted)
            {
                var scan = discovery;
                discovery = null;
                if (scan.Status == TaskStatus.RanToCompletion)
                {
                    long wallTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    foreach (var entry in scan.Result)
                    {
                        if (entry.Completion == null) ObserveTranscriptTurn(entry, now, wallTime);
                        else
                        {
                            Turn turn;
                            if (turns.TryGetValue(entry.Session, out turn) && turn.Id == entry.Id)
                                replyReady |= End(turn, entry.Completion, now);
                        }
                    }
                }
            }
            if (discovery == null && now >= nextDiscovery)
            {
                nextDiscovery = now + 2.5;
                discovery = Task.Run(() => transcripts.ReadTurns());
            }
            return replyReady;
        }

        private void ObserveTranscriptTurn(CodexTranscriptActivity.TurnEvent active, double now, long wallTime)
        {
            if (finished.Contains(active.Session + "/" + active.Id)) return;
            Turn current;
            double seen = now - Math.Max(0, wallTime - active.WrittenAt) / 1000.0;
            double started = now - Math.Max(0, wallTime - active.StartedAt) / 1000.0;
            if (turns.TryGetValue(active.Session, out current))
            {
                if (current.Id == active.Id || (current.Id == null && Math.Abs(current.PromptTime - active.StartedAt) <= 5000))
                {
                    if (current.Id == null || current.StartedLate || current.PromptTime != active.StartedAt)
                    {
                        current.Id = active.Id;
                        current.Started = started;
                        current.StartedLate = false;
                        current.PromptTime = active.StartedAt;
                        current.TranscriptCheck = null;
                        current.NextCheck = now;
                    }
                    current.Transcript = active.Transcript;
                    current.Project = current.Project ?? active.Project;
                    current.ObservedInLog = true;
                    current.Seen = Math.Max(current.Seen, seen);
                    return;
                }
                if (active.StartedAt <= current.PromptTime) return;
                Close(current);
            }
            Connected = true;
            turns[active.Session] = new Turn { Session = active.Session, Id = active.Id, Sequence = ++nextSequence,
                Started = started, PromptTime = active.StartedAt,
                Seen = seen, Transcript = active.Transcript, Project = active.Project, ObservedInLog = true };
        }

        private static TranscriptProgress ReadProgress(string session, string id, string transcript, long promptTime, bool watchTools)
        {
            try
            {
                string path = CodexUsage.FindTranscript(session, transcript);
                if (path == null) return null;
                return ReadProgressTail(path, id, promptTime, watchTools);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            return null;
        }

        private static TranscriptProgress ReadProgressTail(string path, string id, long promptTime, bool watchTools)
        {
            var progress = new TranscriptProgress();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                const int maxBytes = 512 * 1024;
                long start = Math.Max(0, stream.Length - maxBytes);
                stream.Position = start;
                var buffer = new byte[maxBytes];
                int count = 0, read;
                while (count < buffer.Length && (read = stream.Read(buffer, count, buffer.Length - count)) > 0) count += read;
                var lines = Encoding.UTF8.GetString(buffer, 0, count).Split('\n');
                var json = new JavaScriptSerializer();
                for (int i = lines.Length - 1; i >= (start == 0 ? 0 : 1); i--)
                {
                    string line = lines[i];
                    if (!line.Contains("\"task_complete\"") && !line.Contains("\"turn_aborted\"") &&
                        (!watchTools || (!line.Contains("\"function_call_output\"") && !line.Contains("\"custom_tool_call_output\""))))
                        continue;
                    try
                    {
                        var row = json.DeserializeObject(i == 0 ? line.TrimStart('\uFEFF') : line) as Dictionary<string, object>;
                        object data;
                        if (row == null || !row.TryGetValue("payload", out data)) continue;
                        var payload = data as Dictionary<string, object>;
                        string eventId = CodexUpdate.Read(payload, "turn_id"), root = CodexUpdate.Read(payload, "root_turn_id");
                        if ((eventId != null && id != null && eventId != id) || (root != null && root != eventId)) continue;
                        DateTimeOffset stamp;
                        bool onTime = DateTimeOffset.TryParse(CodexUpdate.Read(row, "timestamp"), CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal, out stamp) && stamp.ToUnixTimeMilliseconds() >= promptTime;
                        string type = CodexUpdate.Read(payload, "type");
                        string rowType = CodexUpdate.Read(row, "type");
                        if (rowType == "event_msg" && eventId != null && (id != null || onTime))
                        {
                            if (type == "turn_aborted") progress.Completion = "interrupted";
                            if (type == "task_complete")
                                progress.Completion = String.IsNullOrWhiteSpace(CodexUpdate.Read(payload, "last_agent_message")) ? "ended" : "ready";
                            if (progress.Completion != null) break;
                        }
                        else if (watchTools && onTime && rowType == "response_item" &&
                            (type == "function_call_output" || type == "custom_tool_call_output"))
                        {
                            string tool = CodexUpdate.Read(payload, "call_id");
                            if (!String.IsNullOrEmpty(tool) && !progress.ToolResults.ContainsKey(tool))
                                progress.ToolResults.Add(tool, stamp.ToUnixTimeMilliseconds());
                        }
                    }
                    catch (ArgumentException) { }
                    catch (InvalidOperationException) { }
                }
            }
            return progress;
        }

        internal void AddBubbles(List<ActivityBubble> bubbles, double now, bool visible, string usage)
        {
            notices.RemoveAll(entry => entry.Bubble.NoticeExpired(now));
            if (!visible) return;
            bubbles.AddRange(notices.Select(notice => notice.Bubble));
            var current = usage == null ? null : Current;
            foreach (var turn in turns.Values)
            {
                string elapsed = ElapsedTime(now - turn.Started);
                string progress = turn.StartedLate ? elapsed + " since detected" : elapsed + " elapsed";
                bubbles.Add(new ActivityBubble { Key = turn.Sequence.ToString(), Source = "Codex", Context = turn.Project, Started = turn.Started,
                    Status = Status(turn), AwaitingApproval = turn.Waiting, CanOpenChat = true,
                    Usage = turn == current ? usage : null, Progress = turn.PlanTotal > 0
                        ? turn.PlanDone + "/" + turn.PlanTotal + " steps · " + (turn.StartedLate ? progress : elapsed) : progress });
            }
        }

        internal bool ToggleChat(string key)
        {
            long sequence;
            if (!Int64.TryParse(key, out sequence)) return false;
            var turn = turns.Values.FirstOrDefault(item => item.Sequence == sequence);
            if (turn != null) return CodexChatWindow.Toggle(turn.ChatWindow, turn.Project, ref turn.ShownWindow);
            var notice = notices.FirstOrDefault(item => item.Bubble.Key == key);
            return notice != null && CodexChatWindow.Toggle(notice.Window, notice.Bubble.Context, ref notice.ShownWindow);
        }

        internal static string ElapsedTime(double seconds)
        {
            var age = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return age.TotalHours >= 1 ? age.ToString(@"h\:mm\:ss") : age.ToString(@"m\:ss");
        }

        private static string Label(string phase)
        {
            switch (phase)
            {
                case "editing": return "Editing files…";
                case "testing": return "Running tests…";
                case "command": return "Running a command…";
                default: return "Using a tool…";
            }
        }
    }

    internal sealed class CodexUpdate
    {
        private static readonly Regex Identifier = new Regex(@"^[a-zA-Z0-9_-]{1,128}$", RegexOptions.CultureInvariant);
        private static readonly Regex TestCommand = new Regex(
            @"\b(?:pytest|vitest|jest|unittest)\b|\b(?:dotnet|cargo|go|bun|pnpm|yarn|npm)\s+(?:run\s+)?test\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly string[] Phases = {
            "started", "editing", "testing", "command", "tool", "permission", "tool-ended",
            "ready", "ended", "interrupted", "session-ended"
        };

        public string Type { get; set; }
        public string Session { get; set; }
        public string Turn { get; set; }
        public string Tool { get; set; }
        public string Phase { get; set; }
        public string Transcript { get; set; }
        public string Project { get; set; }
        public long? HookTime { get; set; }
        public int PlanDone { get; set; }
        public int? PlanTotal { get; set; }
        public int? WeeklyRemaining { get; set; }
        public long? WeeklyObservedAt { get; set; }
        public long? WeeklyResetsAt { get; set; }
        internal NativeWindow Foreground;

        internal WeeklyLimit Weekly
        {
            get
            {
                if (!WeeklyRemaining.HasValue || WeeklyRemaining < 0 || WeeklyRemaining > 100 || !WeeklyObservedAt.HasValue)
                    return null;
                return new WeeklyLimit { Remaining = WeeklyRemaining.Value,
                    ObservedAt = WeeklyObservedAt.Value, ResetsAt = WeeklyResetsAt ?? 0 };
            }
            set
            {
                if (value == null) return;
                WeeklyRemaining = value.Remaining;
                WeeklyObservedAt = value.ObservedAt;
                WeeklyResetsAt = value.ResetsAt;
            }
        }

        internal static string Read(Dictionary<string, object> data, string key)
        {
            object value;
            return data != null && data.TryGetValue(key, out value) ? value as string : null;
        }

        internal static CodexUpdate FromPipe(Dictionary<string, object> data)
        {
            if (Read(data, "Type") != "codex") return null;
            var update = new CodexUpdate
            {
                Type = "codex", Session = Read(data, "Session") ?? "", Turn = Read(data, "Turn"),
                Tool = Read(data, "Tool") ?? "", Phase = Read(data, "Phase")
            };
            update.Transcript = TranscriptPath(Read(data, "Transcript"));
            update.Project = ActivityBubble.ContextLabel(Read(data, "Project"));
            update.HookTime = LongValue(data, "HookTime");
            object weekly;
            if (data.TryGetValue("WeeklyRemaining", out weekly) && weekly is int)
            {
                update.WeeklyRemaining = (int)weekly;
                update.WeeklyObservedAt = LongValue(data, "WeeklyObservedAt");
                update.WeeklyResetsAt = LongValue(data, "WeeklyResetsAt");
            }
            object total, done;
            if (data.TryGetValue("PlanTotal", out total) && total is int && (int)total >= 0 && (int)total <= 500 &&
                data.TryGetValue("PlanDone", out done) && done is int && (int)done >= 0 && (int)done <= (int)total &&
                update.Phase == "tool-ended")
            {
                update.PlanTotal = (int)total;
                update.PlanDone = (int)done;
            }
            return Identifier.IsMatch(update.Session) && (update.Turn == null || Identifier.IsMatch(update.Turn)) &&
                Identifier.IsMatch(update.Tool) && Phases.Contains(update.Phase) ? update : null;
        }

        private static long? LongValue(Dictionary<string, object> data, string key)
        {
            object number;
            if (!data.TryGetValue(key, out number)) return null;
            return number is long || number is int ? (long?)Convert.ToInt64(number) : null;
        }

        internal static CodexUpdate FromHook(Dictionary<string, object> hook)
        {
            string toolName = Read(hook, "tool_name") ?? "";
            string phase;
            switch (Read(hook, "hook_event_name"))
            {
                case "UserPromptSubmit": phase = "started"; break;
                case "PermissionRequest": phase = "permission"; break;
                case "PostToolUse": phase = "tool-ended"; break;
                case "Stop": phase = String.IsNullOrWhiteSpace(Read(hook, "last_assistant_message")) ? "ended" : "ready"; break;
                case "Interrupt": phase = "interrupted"; break;
                case "SessionEnd": phase = "session-ended"; break;
                case "PreToolUse":
                    if (toolName == "apply_patch" || toolName == "Edit" || toolName == "Write")
                        phase = "editing";
                    else if (toolName == "Bash" || toolName == "exec_command" || toolName == "shell_command")
                    {
                        object input;
                        string command = hook.TryGetValue("tool_input", out input) ?
                            Read(input as Dictionary<string, object>, "command") ?? "" : "";
                        phase = TestCommand.IsMatch(command) ? "testing" : "command";
                    }
                    else
                        phase = "tool";
                    break;
                default: return null;
            }

            string session = Read(hook, "session_id") ?? "";
            string turn = Read(hook, "turn_id");
            string tool = Read(hook, "tool_use_id") ?? Read(hook, "call_id") ?? "current";
            if (!Identifier.IsMatch(session) || (turn != null && !Identifier.IsMatch(turn))) return null;
            if (!Identifier.IsMatch(tool)) tool = "current";
            string directory = (Read(hook, "cwd") ?? "").TrimEnd('\\', '/');
            string project = directory.Substring(directory.LastIndexOfAny(new[] { '\\', '/' }) + 1);
            var update = new CodexUpdate { Type = "codex", Session = session, Turn = turn, Tool = tool, Phase = phase,
                Project = ActivityBubble.ContextLabel(project), Transcript = TranscriptPath(Read(hook, "transcript_path")),
                HookTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            object planInput;
            if (phase == "tool-ended" && toolName == "update_plan" && hook.TryGetValue("tool_input", out planInput))
                ReadPlan(update, planInput as Dictionary<string, object>);
            return update;
        }

        private static void ReadPlan(CodexUpdate update, Dictionary<string, object> input)
        {
            object rows;
            if (input == null || !input.TryGetValue("plan", out rows) || !(rows is IList)) return;
            var plan = (IList)rows;
            if (plan.Count > 500) return;
            int done = 0;
            foreach (var step in plan)
            {
                string status = Read(step as Dictionary<string, object>, "status");
                if (status == "completed") done++;
                else if (status != "pending" && status != "in_progress" && status != "inProgress") return;
            }
            update.PlanDone = done;
            update.PlanTotal = plan.Count;
        }

        private static string TranscriptPath(string path)
        {
            return !String.IsNullOrWhiteSpace(path) && path.Length <= 4096 &&
                path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ? path : null;
        }
    }

    internal static class CodexHooks
    {
        private const string StatusMessage = "Updating Shinx Widget";
        private const string AllowPermission = "{\"hookSpecificOutput\":{\"hookEventName\":\"PermissionRequest\",\"decision\":{\"behavior\":\"allow\"}}}";
        private static readonly string[] Events = {
            "UserPromptSubmit", "PreToolUse", "PostToolUse", "PermissionRequest", "Stop", "Interrupt", "SessionEnd"
        };

        internal static string ConfigPath
        {
            get
            {
                string customHome = Environment.GetEnvironmentVariable("CODEX_HOME");
                string folder = !String.IsNullOrWhiteSpace(customHome) ? customHome :
                    Path.Combine(CodexUsage.LocalProfiles().FirstOrDefault() ?? "", ".codex");
                return Path.Combine(folder, "hooks.json");
            }
        }

        internal static bool IsInstalled()
        {
            try
            {
                string path = ConfigPath;
                return File.Exists(path) && File.ReadAllText(path).Contains(StatusMessage);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
        }

        internal static void Configure(string path, bool install)
        {
            Configure(path, install, Assembly.GetEntryAssembly().Location);
        }

        internal static void Configure(string path, bool install, string executable)
        {
            var json = new JavaScriptSerializer();
            var original = File.Exists(path) ? File.ReadAllText(path) : null;
            if (original == null && !install) return;
            var root = original == null ? new Dictionary<string, object>() :
                json.DeserializeObject(original) as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("Codex hooks.json must contain a JSON object.");
            object existing;
            if (!root.TryGetValue("hooks", out existing)) root["hooks"] = existing = new Dictionary<string, object>();
            var hooks = existing as Dictionary<string, object>;
            if (hooks == null) throw new InvalidDataException("The hooks entry in Codex hooks.json must be an object.");

            string script = "$OutputEncoding = [Console]::InputEncoding = [Text.UTF8Encoding]::new($false); " +
                "[Console]::In.ReadToEnd() | & '" + executable.Replace("'", "''") + "' --codex-hook";
            string command = "powershell.exe -NoLogo -NoProfile -NonInteractive -EncodedCommand " +
                Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            foreach (string name in Events)
            {
                object groups;
                var updated = hooks.TryGetValue(name, out groups) ? List(groups, name) : new List<object>();
                for (int i = updated.Count - 1; i >= 0; i--)
                {
                    var group = updated[i] as Dictionary<string, object>;
                    object handlers;
                    if (group == null || !group.TryGetValue("hooks", out handlers)) continue;
                    var entries = List(handlers, name);
                    if (entries.RemoveAll(OwnsHandler) == 0) continue;
                    if (entries.Count > 0) group["hooks"] = entries;
                    else updated.RemoveAt(i);
                }
                if (install)
                {
                    updated.Add(new
                    {
                        hooks = new[] { new { type = "command", command = command, timeout = 3, statusMessage = StatusMessage } }
                    });
                }
                if (updated.Count > 0) hooks[name] = updated;
                else hooks.Remove(name);
            }

            string result = json.Serialize(root);
            if (result == original) return;
            string folder = Path.GetDirectoryName(path);
            Directory.CreateDirectory(folder);
            string temporary = Path.Combine(folder, "shinx-hooks-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temporary, result, new UTF8Encoding(false));
                if (original == null) File.Move(temporary, path);
                else
                {
                    if (File.ReadAllText(path) != original)
                        throw new IOException("Codex hooks.json changed. Try again.");
                    File.Replace(temporary, path, null);
                }
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static List<object> List(object value, string name)
        {
            var entries = value as IList;
            if (entries == null) throw new InvalidDataException("The " + name + " hook must contain a JSON array.");
            return entries.Cast<object>().ToList();
        }

        private static bool OwnsHandler(object candidate)
        {
            var handler = candidate as Dictionary<string, object>;
            object status, command;
            return handler != null && handler.TryGetValue("statusMessage", out status) && Equals(status, StatusMessage) &&
                handler.TryGetValue("command", out command) && command is string &&
                ((string)command).StartsWith("powershell.exe -NoLogo -NoProfile -NonInteractive -EncodedCommand ", StringComparison.Ordinal);
        }

        internal static void Relay()
        {
            try
            {
                var json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024, RecursionLimit = 100 };
                var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8).ReadToEnd();
                var update = CodexUpdate.FromHook(json.DeserializeObject(input) as Dictionary<string, object>);
                if (update != null)
                {
                    if (AutoApproves(update))
                    {
                        Console.WriteLine(AllowPermission);
                        return;
                    }
                    if (update.Phase == "started" || update.Phase == "tool-ended" || update.Phase == "ready" || update.Phase == "ended")
                        update.Weekly = CodexUsage.ReadHookSnapshot(update.Session, update.Transcript);
                    BrowserBridge.SendLocal(json.Serialize(update));
                }
            }
            catch (IOException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (TimeoutException) { }
            Console.WriteLine("{}");
        }

        private static bool AutoApproves(CodexUpdate update)
        {
            if (update.Phase != "permission" || !FocusSettings.Load().CodexAutoApprove) return false;
            try
            {
                string path = CodexUsage.FindTranscript(update.Session, update.Transcript);
                return CodexTranscriptActivity.IsVsCodeSession(path, update.Session);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
        }
    }
}
