using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ShinxWidget
{
    internal enum PetMode { Automatic, Rest, Sleep, FollowMouse }

    internal sealed class FocusSettings
    {
        internal static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShinxWidget");
        private static readonly string SettingsFile = Path.Combine(Folder, "settings.json");
        private static readonly string[] Browsers = {
            "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "chromium", "arc", "waterfox"
        };
        private static readonly string[] SystemApps = {
            "shinxwidget", "explorer", "dwm", "winlogon", "taskmgr", "shellexperiencehost",
            "startmenuexperiencehost", "applicationframehost", "searchhost", "searchapp", "systemsettings"
        };
        private static readonly Regex HostPattern = new Regex(
            @"^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        internal static readonly int[] ShinyRates = { 10, 20, 150, 256, 512 };

        public string[] Apps { get; set; }
        public string[] Sites { get; set; }
        public int DelaySeconds { get; set; }
        public bool Sound { get; set; }
        public string Behavior { get; set; }
        public bool ResumeMouseFollowing { get; set; }
        public bool ShowCodex { get; set; }
        public bool ShowChatGpt { get; set; }
        public bool Celebrate { get; set; }
        public bool ClassicArt { get; set; }
        public bool WeeklyUsage { get; set; }
        public bool TabChase { get; set; }
        public int RoamWidth { get; set; }
        public int RoamHeight { get; set; }
        public bool RoamDiagonally { get; set; }
        public int? RoamCenterX { get; set; }
        public int? RoamCenterY { get; set; }
        public bool CodexProgress { get; set; }
        public bool ShinyEncounters { get; set; }
        public int ShinyDenominator { get; set; }

        internal PetMode Mode
        {
            get
            {
                PetMode mode;
                return Enum.TryParse(Behavior, out mode) && Enum.IsDefined(typeof(PetMode), mode)
                    ? mode : PetMode.Automatic;
            }
        }

        public FocusSettings()
        {
            Apps = new string[0];
            Sites = new string[0];
            DelaySeconds = 5;
            Sound = true;
            Behavior = PetMode.Automatic.ToString();
            ShowCodex = true;
            ShowChatGpt = true;
            Celebrate = true;
            ClassicArt = true;
            WeeklyUsage = true;
            RoamWidth = 150;
            RoamHeight = 90;
            CodexProgress = true;
            ShinyEncounters = true;
            ShinyDenominator = 150;
        }

        internal static FocusSettings Load()
        {
            try
            {
                if (File.Exists(SettingsFile))
                {
                    var saved = new JavaScriptSerializer().Deserialize<FocusSettings>(File.ReadAllText(SettingsFile));
                    if (saved != null)
                    {
                        saved.Apps = (saved.Apps ?? new string[0]).Where(IsEligibleApp).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                        saved.Sites = (saved.Sites ?? new string[0]).Select(NormalizeHost).Where(site => site != null).Distinct().ToArray();
                        saved.DelaySeconds = Math.Max(2, Math.Min(60, saved.DelaySeconds));
                        saved.RoamWidth = Math.Max(24, Math.Min(4000, saved.RoamWidth));
                        saved.RoamHeight = Math.Max(24, Math.Min(2400, saved.RoamHeight));
                        if (!ShinyRates.Contains(saved.ShinyDenominator)) saved.ShinyDenominator = 150;
                        return saved;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new FocusSettings();
        }

        internal void Save()
        {
            Directory.CreateDirectory(Folder);
            var temporary = Path.Combine(Folder, "settings.tmp");
            File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(this));
            if (File.Exists(SettingsFile))
                File.Replace(temporary, SettingsFile, null);
            else
                File.Move(temporary, SettingsFile);
        }

        internal FocusSettings Copy()
        {
            return (FocusSettings)MemberwiseClone();
        }

        internal static bool IsEligibleApp(string name)
        {
            return !String.IsNullOrWhiteSpace(name) &&
                !Browsers.Contains(name, StringComparer.OrdinalIgnoreCase) &&
                !SystemApps.Contains(name, StringComparer.OrdinalIgnoreCase);
        }

        internal static bool IsSupportedBrowser(string name)
        {
            return String.Equals(name, "chrome", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(name, "msedge", StringComparison.OrdinalIgnoreCase);
        }

        internal static string NormalizeApp(string text)
        {
            text = text.Trim();
            if (text.Length >= 2 && text[0] == '"' && text[text.Length - 1] == '"') text = text.Substring(1, text.Length - 2);
            if (text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                try { if (Path.IsPathRooted(text)) text = Path.GetFileName(text); }
                catch (ArgumentException) { return null; }
            }
            if (text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                text = text.Substring(0, text.Length - 4);
            return text.Length > 0 && text.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? text : null;
        }

        internal static string NormalizeHost(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return null;
            text = text.Trim();
            if (!text.Contains("://")) text = "https://" + text;
            Uri uri;
            if (!Uri.TryCreate(text, UriKind.Absolute, out uri) ||
                (uri.Scheme != "http" && uri.Scheme != "https") || uri.UserInfo.Length != 0)
                return null;
            string host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
            return host.Length <= 253 && HostPattern.IsMatch(host) ? host : null;
        }

        internal bool MatchesHost(string host)
        {
            return Sites.Any(site => host.Equals(site, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase));
        }

        internal static IEnumerable<string> Lines(string value)
        {
            return value.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim()).Where(line => line.Length > 0);
        }
    }
}
