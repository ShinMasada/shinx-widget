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
            return ObservedAt <= now + 60 && now - ObservedAt < 4 * 3600 && (ResetsAt == 0 || ResetsAt > now);
        }
    }

    internal sealed class CodexUsage
    {
        private Task<WeeklyLimit> serverRead, sessionRead;
        private double nextServerRead, nextSessionRead;
        private string activeSession, readingSession;
        private WeeklyLimit serverLimit, sessionLimit;
        private bool queriedServer, queriedSession;

        internal string Update(double now, bool visible, string session, string transcript)
        {
            if (activeSession != session)
            {
                activeSession = session;
                sessionLimit = null;
                queriedSession = false;
                nextSessionRead = now;
            }
            if (sessionRead != null && sessionRead.IsCompleted)
            {
                var limit = Result(sessionRead);
                if (readingSession == session)
                {
                    queriedSession = true;
                    if (limit != null) sessionLimit = limit;
                }
                sessionRead = null;
            }
            if (serverRead != null && serverRead.IsCompleted)
            {
                serverLimit = Result(serverRead);
                serverRead = null;
                queriedServer = true;
            }
            if (!visible) return null;
            if (session != null && sessionRead == null && now >= nextSessionRead)
            {
                readingSession = session;
                nextSessionRead = now + 2.5;
                sessionRead = Task.Run(() => ReadSession(session, transcript));
            }
            long wall = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (sessionLimit != null && sessionLimit.IsCurrent(wall))
                return Label(sessionLimit);
            if (serverRead == null && now >= nextServerRead && (session == null || queriedSession))
            {
                nextServerRead = now + 90;
                serverRead = Task.Run(() => Read(FindExecutable()));
            }
            if (serverLimit != null && serverLimit.IsCurrent(wall) && wall - serverLimit.ObservedAt < 300)
                return Label(serverLimit);
            return serverRead != null || !queriedServer ? "Checking weekly usage…" : "Waiting for weekly usage…";
        }

        private static string Label(WeeklyLimit limit)
        {
            return String.Format("Weekly · {0}% left", limit.Remaining);
        }

        private static WeeklyLimit Result(Task<WeeklyLimit> task)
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

        internal static WeeklyLimit Read(string executable)
        {
            if (String.IsNullOrEmpty(executable)) return null;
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
                        if (initialized == null) return null;
                        process.StandardInput.WriteLine("{\"method\":\"initialized\"}");
                        process.StandardInput.WriteLine("{\"id\":2,\"method\":\"account/rateLimits/read\"}");
                        process.StandardInput.Flush();
                        return ParseWeekly(Response(process, 2, clock), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                    }
                    finally
                    {
                        process.StandardInput.Close();
                        if (!process.WaitForExit(300)) process.Kill();
                    }
                }
            }
            catch (IOException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (System.ComponentModel.Win32Exception) { return null; }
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
                    if (Equals(Value(message, "id"), id)) return Dict(message, "result");
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        internal static WeeklyLimit ParseWeekly(Dictionary<string, object> result, long observedAt)
        {
            var perBucket = Dict(result, "rateLimitsByLimitId");
            var bucket = Dict(perBucket, "codex") ?? Dict(result, "rateLimits");
            return ParseBucket(bucket, observedAt);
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

        internal static WeeklyLimit ReadSession(string session, string transcript)
        {
            try
            {
                string path = FindTranscript(session, transcript);
                return path == null ? null : ReadTranscriptTail(path);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
        }

        private static string FindTranscript(string session, string transcript)
        {
            if (String.IsNullOrEmpty(session) || session.Length > 128 ||
                session.Any(c => !Char.IsLetterOrDigit(c) && c != '-' && c != '_')) return null;
            var roots = new[] { Environment.GetEnvironmentVariable("CODEX_HOME") }
                .Concat(LocalProfiles().Select(profile => Path.Combine(profile, ".codex")))
                .Where(path => !String.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path)).Distinct(StringComparer.OrdinalIgnoreCase);
            string suffix = session + ".jsonl";
            string hinted = !String.IsNullOrWhiteSpace(transcript) && Path.IsPathRooted(transcript) &&
                Path.GetFileName(transcript).EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? Path.GetFullPath(transcript) : null;
            foreach (string root in roots)
            {
                string sessions = Path.GetFullPath(Path.Combine(root, "sessions"));
                if (hinted != null && hinted.StartsWith(sessions + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(hinted)) return hinted;
                for (int i = 0; i < 7; i++)
                {
                    var day = DateTime.Today.AddDays(-i);
                    string folder = Path.Combine(sessions, day.ToString("yyyy", CultureInfo.InvariantCulture),
                        day.ToString("MM", CultureInfo.InvariantCulture), day.ToString("dd", CultureInfo.InvariantCulture));
                    if (!Directory.Exists(folder)) continue;
                    string candidate = Directory.EnumerateFiles(folder, "rollout-*-" + suffix).FirstOrDefault();
                    if (candidate != null) return candidate;
                }
            }
            return null;
        }

        internal static WeeklyLimit ReadTranscriptTail(string path)
        {
            const int limit = 768 * 1024;
            string[] lines;
            bool partial;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long start = Math.Max(0, stream.Length - limit);
                partial = start > 0;
                stream.Seek(start, SeekOrigin.Begin);
                byte[] bytes = new byte[(int)Math.Min(limit, Math.Max(0, stream.Length - start))];
                int total = 0, count;
                while (total < bytes.Length && (count = stream.Read(bytes, total, bytes.Length - total)) > 0) total += count;
                lines = Encoding.UTF8.GetString(bytes, 0, total).Split('\n');
            }
            var json = new JavaScriptSerializer();
            for (int i = lines.Length - 1; i >= (partial ? 1 : 0); i--)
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
                    if (weekly != null) return weekly;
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
