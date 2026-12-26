using System;
using System.Linq;

namespace ShinxWidget
{
    internal sealed class ActivityBubble
    {
        internal const double ReadyNoticeSeconds = 10;
        internal string Key, Source, Context, Status, Progress, Usage;
        internal double Started;
        internal double? Finished;
        internal bool AwaitingApproval, CanOpenChat, ReplyReady;

        internal string Title { get { return Context == null ? Source : Source + " · " + Context; } }

        internal bool NoticeExpired(double now)
        {
            return Finished.HasValue && now - Finished.Value >= (ReplyReady ? ReadyNoticeSeconds : 6);
        }

        internal static string ContextLabel(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            string label = new string(value.Take(140).Select(ch => Char.IsWhiteSpace(ch) || Char.IsControl(ch) ? ' ' : ch).ToArray()).Trim();
            return label.Length == 0 ? null : label;
        }
    }
}
