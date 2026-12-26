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
        internal sealed class ActiveTurn
        {
            internal string Session, Id, Project, Transcript;
            internal long StartedAt, WrittenAt;

            internal ActiveTurn WithWriteTime(long writtenAt)
            {
                var updated = (ActiveTurn)MemberwiseClone();
                updated.WrittenAt = writtenAt;
                return updated;
            }
        }

        private sealed class Rollout
        {
            internal bool ReadHeader;
            internal string Session, Project;
            internal long Length = -1;
            internal DateTime WriteTime;
            internal ActiveTurn Active;
        }

        private readonly Dictionary<string, Rollout> rollouts = new Dictionary<string, Rollout>(StringComparer.OrdinalIgnoreCase);

        internal ActiveTurn[] ReadActiveTurns()
        {
            var active = new List<ActiveTurn>();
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
                    if (rollout.Active != null) active.Add(rollout.Active);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            return active.ToArray();
        }

        private static void Refresh(FileInfo file, Rollout rollout)
        {
            try
            {
                var json = new JavaScriptSerializer();
                using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.Length < rollout.Length)
                    {
                        rollout.ReadHeader = false;
                        rollout.Session = null;
                        rollout.Active = null;
                        rollout.Length = -1;
                    }
                    if (!rollout.ReadHeader)
                    {
                        using (var reader = new StreamReader(stream, Encoding.UTF8, true, 1024, true))
                        {
                            var header = ReadRow(reader.ReadLine(), json, "session_meta");
                            if (header == null) return;
                            rollout.ReadHeader = true;
                            if (CodexUpdate.Read(header, "source") == "vscode")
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
                    {
                        ActiveTurn latest;
                        if (ReadLatest(stream, json, file, rollout, 512 * 1024, out latest) ||
                            (rollout.Length < 0 && stream.Length > 512 * 1024 &&
                             ReadLatest(stream, json, file, rollout, 2 * 1024 * 1024, out latest)))
                            rollout.Active = latest;
                        else if (rollout.Active != null)
                            rollout.Active = rollout.Active.WithWriteTime(new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds());
                    }
                }
                rollout.Length = file.Length;
                rollout.WriteTime = file.LastWriteTimeUtc;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static bool ReadLatest(FileStream stream, JavaScriptSerializer json, FileInfo file, Rollout rollout,
            int limit, out ActiveTurn active)
        {
            active = null;
            long start = Math.Max(0, stream.Length - limit);
            stream.Position = start;
            var buffer = new byte[limit];
            int count = 0, read;
            while (count < buffer.Length && (read = stream.Read(buffer, count, buffer.Length - count)) > 0) count += read;
            var lines = Encoding.UTF8.GetString(buffer, 0, count).Split('\n');
            for (int i = lines.Length - 1; i >= (start == 0 ? 0 : 1); i--)
            {
                string line = lines[i];
                if (!line.Contains("\"event_msg\"") || (!line.Contains("\"task_started\"") &&
                    !line.Contains("\"task_complete\"") && !line.Contains("\"turn_aborted\""))) continue;
                string stamp;
                var payload = ReadRow(line, json, "event_msg", out stamp);
                string id = CodexUpdate.Read(payload, "turn_id"), root = CodexUpdate.Read(payload, "root_turn_id");
                if (String.IsNullOrEmpty(id) || (root != null && root != id)) continue;
                switch (CodexUpdate.Read(payload, "type"))
                {
                    case "task_complete":
                    case "turn_aborted":
                        return true;
                    case "task_started":
                        DateTimeOffset started;
                        if (!DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out started))
                            continue;
                        active = new ActiveTurn { Session = rollout.Session, Id = id, Project = rollout.Project,
                            Transcript = file.FullName, StartedAt = started.ToUnixTimeMilliseconds(),
                            WrittenAt = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds() };
                        return true;
                }
            }
            return false;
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
