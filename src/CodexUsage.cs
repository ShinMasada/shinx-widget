using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ShinxWidget
{
    internal sealed class WeeklyLimit
    {
        internal int Remaining;
        internal long ObservedAt, ResetsAt;

        internal bool IsCurrent(long now)
        {
            return ObservedAt > 0 && ObservedAt <= now + 60 && now - ObservedAt < (ResetsAt == 0 ? 4 : 24) * 3600 &&
                (ResetsAt == 0 || ResetsAt > now);
        }
    }

    internal sealed class CodexUsage
    {
        private sealed class ServerReply
        {
            internal WeeklyLimit Limit;
            internal string Error;
        }

        private Task<ServerReply> serverRead;
        private Task<WeeklyLimit> sessionRead;
        private double nextServerRead, nextSessionRead;
        private string activeSession, activeTranscript, readingSession, readingTranscript;
        private WeeklyLimit serverLimit, sessionLimit, hookLimit;
        private string hookSession, serverError;
        private bool queriedSession;
        internal string Detail { get; private set; }

        internal void RecordHook(CodexUpdate update)
        {
            var limit = update.Weekly;
            if (limit == null || !limit.IsCurrent(DateTimeOffset.UtcNow.ToUnixTimeSeconds())) return;
            if (hookSession == update.Session && hookLimit != null && hookLimit.ObservedAt > limit.ObservedAt) return;
            hookSession = update.Session;
            hookLimit = limit;
        }

        internal string Update(double now, bool visible, string session, string transcript)
        {
            if (activeSession != session)
            {
                activeSession = session;
                sessionLimit = null;
                queriedSession = false;
                nextSessionRead = now;
            }
            if (activeTranscript != transcript)
            {
                activeTranscript = transcript;
                nextSessionRead = now;
            }
            if (sessionRead != null && sessionRead.IsCompleted)
            {
                var limit = Result(sessionRead);
                if (readingSession == session && readingTranscript == transcript)
                {
                    queriedSession = true;
                    if (limit != null && (sessionLimit == null || limit.ObservedAt >= sessionLimit.ObservedAt))
                        sessionLimit = limit;
                }
                sessionRead = null;
            }
            if (serverRead != null && serverRead.IsCompleted)
            {
                var reply = Result(serverRead);
                if (reply != null && reply.Limit != null) serverLimit = reply.Limit;
                serverError = reply == null ? "The local Codex app server could not be reached." : reply.Error;
                nextServerRead = now + (reply != null && reply.Limit != null ? 90 : 30);
                serverRead = null;
            }
            if (!visible) return null;
            if (sessionRead == null && now >= nextSessionRead)
            {
                readingSession = session;
                readingTranscript = transcript;
                nextSessionRead = now + 4;
                sessionRead = Task.Run(() => ReadLocal(session, transcript));
            }
            long wall = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var fromHook = hookSession == session ? hookLimit : null;
            var best = new[] { fromHook, sessionLimit, serverLimit }.Where(limit => limit != null && limit.IsCurrent(wall))
                .OrderByDescending(limit => limit.ObservedAt).FirstOrDefault();
            if (serverRead == null && now >= nextServerRead && queriedSession &&
                (best == null || wall - best.ObservedAt >= 120))
                serverRead = Task.Run(() => ReadServer(FindExecutable()));
            if (best != null)
            {
                string source = best == fromHook ? "Codex activity hook" : best == serverLimit ? "Codex app server" : "local Codex session";
                Detail = "Weekly usage from " + source + ".";
                return Label(best, wall);
            }
            bool checking = serverRead != null || !queriedSession;
            Detail = checking ? "Looking for a seven-day rate limit." :
                ("No current weekly limit in the Codex logs. " + serverError).Trim();
            return checking ? "Checking weekly usage…" : "Weekly usage unavailable";
        }

        private static string Label(WeeklyLimit limit, long now)
        {
            return String.Format("Weekly · {0}% left{1}", limit.Remaining,
                now - limit.ObservedAt >= 300 ? " (last seen)" : "");
        }

        private static T Result<T>(Task<T> task) where T : class
        {
            if (task.Status == TaskStatus.RanToCompletion) return task.Result;
            if (task.IsFaulted) Debug.WriteLine(task.Exception.GetBaseException().GetType().Name);
            return null;
        }

        private static string FindExecutable()
        {
            foreach (string profile in LocalProfiles())
            {
                foreach (string folder in new[] { ".vscode", ".vscode-insiders" })
                {
                    var extensions = Path.Combine(profile, folder, "extensions");
                    if (!Directory.Exists(extensions)) continue;
                    var candidates = Directory.GetDirectories(extensions, "openai.chatgpt-*")
                        .Select(path => Path.Combine(path, "bin", "windows-x86_64", "codex.exe"))
                        .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc);
                    string executable = candidates.FirstOrDefault();
                    if (executable != null) return executable;
                }
            }
            return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Select(path => path.Trim(' ', '"'))
                .Where(path => path.Length != 0 && path.IndexOfAny(Path.GetInvalidPathChars()) < 0 && Path.IsPathRooted(path))
                .Select(path => Path.Combine(path, "codex.exe")).FirstOrDefault(File.Exists);
        }

        internal static IEnumerable<string> LocalProfiles()
        {
            return new[] { Environment.GetEnvironmentVariable("USERPROFILE"),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }
                .Where(path => !String.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path))
                .Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private static ServerReply ReadServer(string executable)
        {
            if (String.IsNullOrEmpty(executable)) return new ServerReply { Error = "No local Codex executable was found." };
            var start = new ProcessStartInfo(executable, "app-server --listen stdio://")
            {
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            try
            {
                using (var process = Process.Start(start))
                {
                    try
                    {
                        process.BeginErrorReadLine();
                        var clock = Stopwatch.StartNew();
                        process.StandardInput.WriteLine("{\"id\":1,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"shinx_widget\",\"title\":\"Shinx Widget\",\"version\":\"1.0\"}}}");
                        process.StandardInput.Flush();
                        var initialized = Response(process, 1, clock);
                        if (Dict(initialized, "result") == null)
                            return new ServerReply { Error = "The local Codex app server did not start." };
                        process.StandardInput.WriteLine("{\"method\":\"initialized\"}");
                        process.StandardInput.WriteLine("{\"id\":2,\"method\":\"account/rateLimits/read\"}");
                        process.StandardInput.Flush();
                        var response = Response(process, 2, clock);
                        var limit = ParseWeekly(Dict(response, "result"), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                        if (limit != null) return new ServerReply { Limit = limit };
                        string error = Value(Dict(response, "error"), "message") as string ?? "";
                        if (error.IndexOf("auth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            error.IndexOf("sign in", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            error.IndexOf("token", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            error.IndexOf("login", StringComparison.OrdinalIgnoreCase) >= 0)
                            return new ServerReply { Error = "The separate Codex process has no usable ChatGPT login." };
                        return new ServerReply { Error = Dict(response, "result") == null
                            ? "The Codex app server could not read the account limits."
                            : "The Codex account response did not include a seven-day limit." };
                    }
                    finally
                    {
                        process.StandardInput.Close();
                        if (!process.WaitForExit(300)) process.Kill();
                    }
                }
            }
            catch (IOException) { return new ServerReply { Error = "The local Codex app server connection closed." }; }
            catch (InvalidOperationException) { return new ServerReply { Error = "The local Codex app server did not respond." }; }
            catch (System.ComponentModel.Win32Exception) { return new ServerReply { Error = "Windows could not start the local Codex app server." }; }
        }

        private static Dictionary<string, object> Response(Process process, int id, Stopwatch clock)
        {
            var json = new JavaScriptSerializer();
            int remaining;
            while ((remaining = 9000 - (int)clock.ElapsedMilliseconds) > 0)
            {
                var line = process.StandardOutput.ReadLineAsync();
                if (!line.Wait(remaining) || line.Result == null) return null;
                try
                {
                    var message = json.DeserializeObject(line.Result) as Dictionary<string, object>;
                    if (Equals(Value(message, "id"), id)) return message;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        internal static WeeklyLimit ParseWeekly(Dictionary<string, object> result, long observedAt)
        {
            var perBucket = Dict(result, "rateLimitsByLimitId");
            return ParseBucket(Dict(perBucket, "codex"), observedAt) ?? ParseBucket(Dict(result, "rateLimits"), observedAt);
        }

        private static WeeklyLimit ParseBucket(Dictionary<string, object> bucket, long observedAt)
        {
            string id = (Value(bucket, "limitId") ?? Value(bucket, "limit_id")) as string;
            if (id != null && !String.Equals(id, "codex", StringComparison.OrdinalIgnoreCase)) return null;
            foreach (string name in new[] { "primary", "secondary" })
            {
                var window = Dict(bucket, name);
                object minutes = Value(window, "windowDurationMins") ?? Value(window, "window_minutes");
                if (!Equals(minutes, 10080) && !Equals(minutes, 10080L)) continue;
                object used = Value(window, "usedPercent") ?? Value(window, "used_percent");
                if (used is int || used is long || used is double || used is decimal)
                {
                    double remaining = 100 - Convert.ToDouble(used);
                    if (Double.IsNaN(remaining) || Double.IsInfinity(remaining)) continue;
                    object reset = Value(window, "resetsAt") ?? Value(window, "resets_at");
                    return new WeeklyLimit
                    {
                        Remaining = (int)Math.Floor(Math.Max(0, Math.Min(100, remaining))),
                        ObservedAt = observedAt,
                        ResetsAt = reset is int || reset is long ? Convert.ToInt64(reset) : 0
                    };
                }
            }
            return null;
        }

        internal static WeeklyLimit ReadLocal(string session, string transcript)
        {
            WeeklyLimit active = null;
            try
            {
                string path = FindTranscript(session, transcript);
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                active = TryReadTranscript(path);
                if (active != null && !active.IsCurrent(now)) active = null;
                if (active != null && now - active.ObservedAt < 90) return active;

                // An unrelated turn can arrive before its own transcript has recorded the account's rate limits.
                // Use the latest weekly snapshot from the same Codex profile while the active file catches up.
                var recent = RecentTranscripts(path).Select(file => TryReadTranscript(file.FullName))
                    .Where(limit => limit != null && limit.IsCurrent(now))
                    .OrderByDescending(limit => limit.ObservedAt).FirstOrDefault();
                return recent != null && (active == null || recent.ObservedAt > active.ObservedAt) ? recent : active;
            }
            catch (IOException) { return active; }
            catch (UnauthorizedAccessException) { return active; }
            catch (ArgumentException) { return active; }
        }

        internal static WeeklyLimit ReadHookSnapshot(string session, string transcript)
        {
            try
            {
                // Use the file supplied by this hook, in Codex's own profile and permissions.
                // A matching rollout name also covers clients using a non-default session folder.
                if (!String.IsNullOrWhiteSpace(transcript) && Path.IsPathRooted(transcript) &&
                    Path.GetFileName(transcript).EndsWith("-" + session + ".jsonl", StringComparison.OrdinalIgnoreCase))
                    return TryReadTranscript(transcript, false);
                return TryReadTranscript(FindTranscript(session, transcript), false);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
        }

        private static WeeklyLimit TryReadTranscript(string path, bool scanDeeper = true)
        {
            if (path == null) return null;
            try { return ReadTranscriptTail(path, scanDeeper); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static IEnumerable<string> CodexRoots()
        {
            string custom = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (!String.IsNullOrWhiteSpace(custom) && Path.IsPathRooted(custom))
                return new[] { Path.GetFullPath(custom) };
            return LocalProfiles().Select(profile => Path.Combine(profile, ".codex"));
        }

        private static IEnumerable<string> DatedFolders(string root, int days)
        {
            for (int i = 0; i < days; i++)
            {
                var day = DateTime.Today.AddDays(-i);
                yield return Path.Combine(root, "sessions", day.ToString("yyyy", CultureInfo.InvariantCulture),
                    day.ToString("MM", CultureInfo.InvariantCulture), day.ToString("dd", CultureInfo.InvariantCulture));
            }
        }

        private static IEnumerable<FileInfo> RecentTranscripts(string excluded)
        {
            var root = CodexRoots().FirstOrDefault(candidate => Directory.Exists(Path.Combine(candidate, "sessions")) &&
                (excluded == null || excluded.StartsWith(candidate.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase)));
            if (root == null) return Enumerable.Empty<FileInfo>();
            DateTime cutoff = DateTime.UtcNow.AddHours(-24);
            return DatedFolders(root, 3).Where(Directory.Exists)
                .SelectMany(folder => new DirectoryInfo(folder).EnumerateFiles("rollout-*.jsonl"))
                .Where(file => file.LastWriteTimeUtc > cutoff && !String.Equals(file.FullName, excluded, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(file => file.LastWriteTimeUtc).Take(6);
        }

        internal static IEnumerable<FileInfo> RecentActivityTranscripts()
        {
            DateTime cutoff = DateTime.UtcNow - CodexTranscriptActivity.IdleLimit;
            return CodexRoots().Select(root => Path.Combine(root, "sessions")).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(Directory.Exists)
                .SelectMany(folder => new DirectoryInfo(folder).EnumerateFiles("rollout-*.jsonl", SearchOption.AllDirectories))
                .Where(file => file.LastWriteTimeUtc > cutoff).OrderByDescending(file => file.LastWriteTimeUtc);
        }

        internal static string FindTranscript(string session, string transcript)
        {
            if (String.IsNullOrEmpty(session) || session.Length > 128 ||
                session.Any(c => !Char.IsLetterOrDigit(c) && c != '-' && c != '_')) return null;
            string suffix = "-" + session + ".jsonl";
            string hinted = !String.IsNullOrWhiteSpace(transcript) && Path.IsPathRooted(transcript) &&
                transcript.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ? Path.GetFullPath(transcript) : null;
            foreach (string root in CodexRoots())
            {
                string sessions = Path.GetFullPath(Path.Combine(root, "sessions"));
                string archive = Path.GetFullPath(Path.Combine(root, "archived_sessions"));
                if (hinted != null && (hinted.StartsWith(sessions + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                    hinted.StartsWith(archive + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) && File.Exists(hinted))
                    return hinted;
                foreach (string folder in DatedFolders(root, 7).Concat(new[] { archive }))
                {
                    if (!Directory.Exists(folder)) continue;
                    string candidate = Directory.EnumerateFiles(folder, "rollout-*" + suffix).FirstOrDefault();
                    if (candidate != null) return candidate;
                }
            }
            return null;
        }

        internal static WeeklyLimit ReadTranscriptTail(string path, bool scanDeeper)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long end = stream.Length;
                var latest = ReadTail(stream, end, 768 * 1024);
                return latest ?? (scanDeeper && end > 768 * 1024 ? ReadTail(stream, end, 4 * 1024 * 1024) : null);
            }
        }

        private static WeeklyLimit ReadTail(Stream stream, long end, int limit)
        {
            long start = Math.Max(0, end - limit);
            stream.Seek(start, SeekOrigin.Begin);
            byte[] bytes = new byte[(int)(end - start)];
            int total = 0, count;
            while (total < bytes.Length && (count = stream.Read(bytes, total, bytes.Length - total)) > 0) total += count;
            string[] lines = Encoding.UTF8.GetString(bytes, 0, total).Split('\n');
            var json = new JavaScriptSerializer();
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            for (int i = lines.Length - 1; i >= (start > 0 ? 1 : 0); i--)
            {
                string line = lines[i].Trim();
                if (line.IndexOf("\"token_count\"", StringComparison.Ordinal) < 0 ||
                    line.IndexOf("\"rate_limits\"", StringComparison.Ordinal) < 0) continue;
                try
                {
                    var item = json.DeserializeObject(line) as Dictionary<string, object>;
                    if (!Equals(Value(item, "type"), "event_msg")) continue;
                    var payload = Dict(item, "payload");
                    if (!Equals(Value(payload, "type"), "token_count")) continue;
                    DateTimeOffset stamp;
                    if (!DateTimeOffset.TryParse(Value(item, "timestamp") as string, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out stamp)) continue;
                    var weekly = ParseBucket(Dict(payload, "rate_limits"), stamp.ToUnixTimeSeconds());
                    if (weekly != null && weekly.IsCurrent(now)) return weekly;
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            return null;
        }

        private static Dictionary<string, object> Dict(Dictionary<string, object> data, string key)
        {
            return Value(data, key) as Dictionary<string, object>;
        }

        private static object Value(Dictionary<string, object> data, string key)
        {
            object value;
            return data != null && data.TryGetValue(key, out value) ? value : null;
        }
    }
}
