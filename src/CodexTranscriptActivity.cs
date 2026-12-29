using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ShinxWidget
{
    internal sealed class CodexTranscriptActivity
    {
        internal static readonly TimeSpan IdleLimit = TimeSpan.FromHours(6);

        internal sealed class TurnEvent
        {
            internal string Session, Id, Project, Transcript, Completion;
            internal long StartedAt, WrittenAt;
        }

        private sealed class Rollout
        {
            internal bool ReadHeader;
            internal string Session, Project;
            internal long Length = -1;
            internal long CheckedThrough;
            internal DateTime WriteTime;
            internal TurnEvent Latest;
        }

        private readonly Dictionary<string, Rollout> rollouts = new Dictionary<string, Rollout>(StringComparer.OrdinalIgnoreCase);

        internal TurnEvent[] ReadTurns()
        {
            var events = new List<TurnEvent>();
            try
            {
                var files = CodexUsage.RecentActivityTranscripts().ToArray();
                var paths = new HashSet<string>(files.Select(file => file.FullName), StringComparer.OrdinalIgnoreCase);
                foreach (string old in rollouts.Keys.Where(path => !paths.Contains(path)).ToArray()) rollouts.Remove(old);
                foreach (var file in files)
                {
                    Rollout rollout;
                    if (!rollouts.TryGetValue(file.FullName, out rollout))
                    {
                        rollout = new Rollout();
                        rollouts.Add(file.FullName, rollout);
                    }
                    if (rollout.Length != file.Length || rollout.WriteTime != file.LastWriteTimeUtc) Refresh(file, rollout);
                    if (rollout.Latest != null) events.Add(rollout.Latest);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            return events.ToArray();
        }

        private static void Refresh(FileInfo file, Rollout rollout)
        {
            try
            {
                var json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.Length < rollout.Length)
                    {
                        rollout.ReadHeader = false;
                        rollout.Session = null;
                        rollout.Latest = null;
                        rollout.Length = -1;
                        rollout.CheckedThrough = 0;
                    }
                    if (!rollout.ReadHeader)
                    {
                        using (var reader = new StreamReader(stream, Encoding.UTF8, true, 1024, true))
                        {
                            var header = ReadRow(reader.ReadLine(), json, "session_meta");
                            if (header == null) return;
                            rollout.ReadHeader = true;
                            if (IsVsCodeHeader(header))
                            {
                                string session = CodexUpdate.Read(header, "id");
                                if (!String.IsNullOrEmpty(session) && file.Name.EndsWith("-" + session + ".jsonl",
                                    StringComparison.OrdinalIgnoreCase))
                                {
                                    rollout.Session = session;
                                    string folder = (CodexUpdate.Read(header, "cwd") ?? "").TrimEnd('\\', '/');
                                    rollout.Project = ActivityBubble.ContextLabel(folder.Substring(folder.LastIndexOfAny(new[] { '\\', '/' }) + 1));
                                }
                            }
                        }
                    }
                    if (rollout.Session != null)
                        rollout.Latest = ReadLatest(stream, json, rollout) ?? rollout.Latest;
                }
                rollout.Length = file.Length;
                rollout.WriteTime = file.LastWriteTimeUtc;
                if (rollout.Latest != null)
                    rollout.Latest.WrittenAt = new DateTimeOffset(rollout.WriteTime).ToUnixTimeMilliseconds();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal static bool IsVsCodeSession(string path, string session)
        {
            if (path == null || String.IsNullOrEmpty(session)) return false;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                var header = ReadRow(reader.ReadLine(), new JavaScriptSerializer(), "session_meta");
                return CodexUpdate.Read(header, "id") == session && IsVsCodeHeader(header);
            }
        }

        private static bool IsVsCodeHeader(Dictionary<string, object> header)
        {
            object source;
            header.TryGetValue("source", out source);
            return Equals(source, "vscode") || ((source == null || source is string) &&
                CodexUpdate.Read(header, "originator") == "codex_vscode");
        }

        private static TurnEvent ReadLatest(FileStream stream, JavaScriptSerializer json, Rollout rollout)
        {
            // Scan backward to the newest lifecycle event. A tool result can be larger than any fixed tail.
            var block = new byte[64 * 1024];
            long lower = rollout.CheckedThrough, lineEnd = stream.Length;
            long checkedThrough = lower;
            for (long end = lineEnd; end > lower;)
            {
                long start = Math.Max(lower, end - block.Length);
                int count = ReadAt(stream, start, block, (int)(end - start));
                if (count != end - start) return null;
                for (int i = count - 1; i >= 0; i--)
                {
                    if (block[i] != (byte)'\n') continue;
                    long lineStart = start + i + 1;
                    if (checkedThrough == lower) checkedThrough = lineStart;
                    var entry = ReadLifecycle(stream, json, rollout, block, start, count, lineStart, lineEnd);
                    if (entry != null)
                    {
                        rollout.CheckedThrough = checkedThrough;
                        return entry;
                    }
                    lineEnd = lineStart - 1;
                }
                if (start == lower)
                {
                    var entry = ReadLifecycle(stream, json, rollout, block, start, count, lower, lineEnd);
                    rollout.CheckedThrough = checkedThrough;
                    return entry;
                }
                end = start;
            }
            return null;
        }

        private static TurnEvent ReadLifecycle(FileStream stream, JavaScriptSerializer json, Rollout rollout,
            byte[] block, long blockStart, int blockCount, long start, long end)
        {
            long length = end - start;
            if (length <= 0 || length > json.MaxJsonLength) return null;
            int offset = (int)(start - blockStart), prefixLength = (int)Math.Min(length, 1024);
            string prefix = offset + prefixLength <= blockCount
                ? Encoding.UTF8.GetString(block, offset, prefixLength) : ReadTextAt(stream, start, prefixLength);
            if (!prefix.Contains("\"event_msg\"") || (!prefix.Contains("\"task_started\"") &&
                !prefix.Contains("\"task_complete\"") && !prefix.Contains("\"turn_aborted\""))) return null;
            string line = length <= prefixLength ? prefix : (offset + length <= blockCount
                ? Encoding.UTF8.GetString(block, offset, (int)length) : ReadTextAt(stream, start, (int)length));
            string stamp;
            var payload = ReadRow(line, json, "event_msg", out stamp);
            string id = CodexUpdate.Read(payload, "turn_id"), root = CodexUpdate.Read(payload, "root_turn_id");
            if (String.IsNullOrEmpty(id) || (root != null && root != id)) return null;
            var entry = new TurnEvent { Session = rollout.Session, Id = id, Project = rollout.Project,
                Transcript = stream.Name };
            switch (CodexUpdate.Read(payload, "type"))
            {
                case "task_complete":
                    entry.Completion = String.IsNullOrWhiteSpace(CodexUpdate.Read(payload, "last_agent_message")) ? "ended" : "ready";
                    break;
                case "turn_aborted":
                    entry.Completion = "interrupted";
                    break;
                case "task_started":
                    DateTimeOffset started;
                    if (!DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out started))
                        return null;
                    entry.StartedAt = started.ToUnixTimeMilliseconds();
                    break;
                default:
                    return null;
            }
            return entry;
        }

        private static int ReadAt(FileStream stream, long offset, byte[] buffer, int size)
        {
            stream.Position = offset;
            int count = 0, read;
            while (count < size && (read = stream.Read(buffer, count, size - count)) > 0) count += read;
            return count;
        }

        private static string ReadTextAt(FileStream stream, long offset, int size)
        {
            var buffer = new byte[size];
            int count = ReadAt(stream, offset, buffer, size);
            return count == size ? Encoding.UTF8.GetString(buffer, 0, count) : "";
        }

        private static Dictionary<string, object> ReadRow(string line, JavaScriptSerializer json, string type)
        {
            string unused;
            return ReadRow(line, json, type, out unused);
        }

        private static Dictionary<string, object> ReadRow(string line, JavaScriptSerializer json, string type, out string stamp)
        {
            stamp = null;
            if (String.IsNullOrEmpty(line)) return null;
            try
            {
                var row = json.DeserializeObject(line) as Dictionary<string, object>;
                object payload;
                if (CodexUpdate.Read(row, "type") != type || !row.TryGetValue("payload", out payload)) return null;
                stamp = CodexUpdate.Read(row, "timestamp");
                return payload as Dictionary<string, object>;
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }
    }
}
