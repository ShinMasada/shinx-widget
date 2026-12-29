using System;
using System.Collections.Generic;
using System.Linq;

namespace ShinxWidget
{
    internal sealed class ChatGptUpdate
    {
        internal object Connection;
        internal Guid Id;
        internal long StartedAt;
        internal bool StartedLate, CanOpenChat;
        internal string Phase, Title;

        internal static ChatGptUpdate FromPipe(Dictionary<string, object> data, object connection)
        {
            object idValue, startedValue, lateValue;
            Guid id;
            if (!data.TryGetValue("id", out idValue) || !Guid.TryParseExact(idValue as string, "D", out id) ||
                !data.TryGetValue("startedAt", out startedValue) || !(startedValue is long)) return null;
            long started = (long)startedValue, now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (started < now - 24 * 3600 * 1000L || started > now + 5000) return null;
            string phase = CodexUpdate.Read(data, "phase");
            switch (phase)
            {
                case "thinking": case "searching": case "researching": case "writing": case "approval":
                case "ready": case "stopped": case "cleared":
                    return new ChatGptUpdate { Connection = connection, Id = id, StartedAt = started, Phase = phase,
                        StartedLate = data.TryGetValue("startedLate", out lateValue) && Equals(lateValue, true),
                        Title = ActivityBubble.ContextLabel(CodexUpdate.Read(data, "title")) };
                default: return null;
            }
        }
    }

    internal sealed class ChatGptActivity
    {
        private sealed class Reply
        {
            internal object Connection;
            internal double Started, Seen;
            internal bool StartedLate, CanOpenChat;
            internal string Phase, Title;
        }

        private sealed class Notice
        {
            internal ActivityBubble Bubble;
            internal object Connection;
        }

        private readonly Dictionary<Guid, Reply> replies = new Dictionary<Guid, Reply>();
        private readonly HashSet<Guid> finished = new HashSet<Guid>();
        private readonly Queue<Guid> finishOrder = new Queue<Guid>();
        private readonly List<Notice> notices = new List<Notice>();
        internal int WorkingCount { get { return replies.Count; } }
        internal bool HasSeenReply { get; private set; }

        internal bool Receive(ChatGptUpdate update, double now)
        {
            if (update.Phase == null)
            {
                foreach (var id in replies.Where(entry => entry.Value.Connection == update.Connection).Select(entry => entry.Key).ToArray())
                    replies.Remove(id);
                foreach (var notice in notices)
                    if (notice.Connection == update.Connection) notice.Bubble.CanOpenChat = false;
                return false;
            }

            string key = update.Id.ToString("D");
            if (finished.Contains(update.Id))
            {
                if (update.Phase == "cleared")
                {
                    var notice = notices.FirstOrDefault(item => item.Bubble.Key == key && item.Connection == update.Connection);
                    if (notice != null) notice.Bubble.CanOpenChat = false;
                }
                return false;
            }
            Reply reply;
            replies.TryGetValue(update.Id, out reply);
            if (update.Phase == "ready" || update.Phase == "stopped" || update.Phase == "cleared")
            {
                if (reply == null || reply.Connection != update.Connection) return false;
                replies.Remove(update.Id);
                if (update.Phase == "cleared") return false;
                finished.Add(update.Id);
                finishOrder.Enqueue(update.Id);
                if (finishOrder.Count > 64) finished.Remove(finishOrder.Dequeue());
                var bubble = new ActivityBubble { Key = key, Source = "ChatGPT", Context = update.Title ?? reply.Title,
                    Started = reply.Started, Finished = now, ReplyReady = update.Phase == "ready",
                    CanOpenChat = update.CanOpenChat,
                    Status = update.Phase == "ready" ? "Reply ready!" : "Stopped",
                    Progress = CodexActivity.ElapsedTime(now - reply.Started) + (reply.StartedLate ? " tracked" : " total") };
                notices.Add(new Notice { Bubble = bubble, Connection = reply.Connection });
                return update.Phase == "ready";
            }

            if (reply == null)
            {
                var age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - update.StartedAt;
                reply = new Reply { Started = now - Math.Max(0, age) / 1000.0, StartedLate = update.StartedLate };
                replies.Add(update.Id, reply);
            }
            reply.Connection = update.Connection;
            reply.Seen = now;
            reply.Phase = update.Phase;
            reply.Title = update.Title ?? reply.Title;
            reply.CanOpenChat = update.CanOpenChat;
            HasSeenReply = true;
            return false;
        }

        internal bool ToggleChat(string key, BrowserBridge bridge)
        {
            Guid id;
            Reply reply;
            if (!Guid.TryParseExact(key, "D", out id)) return false;
            if (replies.TryGetValue(id, out reply)) return reply.CanOpenChat && bridge.ToggleChatGpt(reply.Connection, id);
            var notice = notices.FirstOrDefault(item => item.Bubble.Key == key);
            return notice != null && notice.Bubble.CanOpenChat && bridge.ToggleChatGpt(notice.Connection, id);
        }

        internal void Expire(double now)
        {
            notices.RemoveAll(entry => entry.Bubble.NoticeExpired(now));
            if (replies.Count == 0) return;
            foreach (var id in replies.Where(entry => now - entry.Value.Seen > 150).Select(entry => entry.Key).ToArray())
                replies.Remove(id);
        }

        private static string Status(Reply reply)
        {
            switch (reply.Phase)
            {
                case "approval": return "Waiting for approval…";
                case "searching": return "Searching the web…";
                case "researching": return "Researching…";
                case "writing": return "Writing a reply…";
                default: return "Thinking…";
            }
        }

        internal void AddBubbles(List<ActivityBubble> bubbles, double now)
        {
            bubbles.AddRange(notices.Select(notice => notice.Bubble));
            foreach (var entry in replies)
            {
                var reply = entry.Value;
                bubbles.Add(new ActivityBubble { Key = entry.Key.ToString(), Source = "ChatGPT", Context = reply.Title,
                    Started = reply.Started, Status = Status(reply), AwaitingApproval = reply.Phase == "approval",
                    CanOpenChat = reply.CanOpenChat,
                    Progress = CodexActivity.ElapsedTime(now - reply.Started) + (reply.StartedLate ? " since detected" : " elapsed") });
            }
        }
    }
}
