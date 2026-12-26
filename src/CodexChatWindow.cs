using System;
using System.Linq;

namespace ShinxWidget
{
    internal static class CodexChatWindow
    {
        private static readonly string[] TitleSeparators = { " - ", " — ", " – ", " · ", " | " };

        internal static NativeWindow Capture(NativeWindow foreground, string project)
        {
            if (foreground.Handle == IntPtr.Zero) return default(NativeWindow);
            string process = WindowsApi.ProcessName(foreground.ProcessId);
            return IsEditor(process) && MatchesProject(WindowsApi.WindowTitle(foreground), project)
                ? foreground : default(NativeWindow);
        }

        internal static bool Open(NativeWindow captured, string project)
        {
            if (captured.IsSame(WindowsApi.Identify(captured.Handle)) && MatchesProject(WindowsApi.WindowTitle(captured), project))
                return WindowsApi.Activate(captured);

            var editors = WindowsApi.TopLevelWindows()
                .Where(window => IsEditor(WindowsApi.ProcessName(window.ProcessId))).ToArray();
            var matching = editors.Where(window => MatchesProject(WindowsApi.WindowTitle(window), project)).Take(2).ToArray();
            if (matching.Length == 1) return WindowsApi.Activate(matching[0]);
            return matching.Length == 0 && editors.Length == 1 && WindowsApi.Activate(editors[0]);
        }

        private static bool IsEditor(string name)
        {
            return String.Equals(name, "Code", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(name, "Code - Insiders", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(name, "Codex", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool MatchesProject(string title, string project)
        {
            if (String.IsNullOrEmpty(project)) return false;
            var parts = title.Split(TitleSeparators, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim().TrimStart('●', '•', '*', ' ')).ToArray();
            int editor = Array.FindLastIndex(parts,
                part => part.StartsWith("Visual Studio Code", StringComparison.OrdinalIgnoreCase));
            if (editor >= 0) return editor > 0 && IsProject(parts[editor - 1], project);
            return parts.Any(part => IsProject(part, project));
        }

        private static bool IsProject(string part, string project)
        {
            return String.Equals(part, project, StringComparison.OrdinalIgnoreCase) ||
                part.StartsWith(project + " [", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(part, project + " (Workspace)", StringComparison.OrdinalIgnoreCase);
        }
    }
}
