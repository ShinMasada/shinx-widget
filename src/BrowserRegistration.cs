using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ShinxWidget
{
    internal static class BrowserRegistration
    {
        private const string Host = "com.shinxwidget.focus";
        private static readonly string[] Keys = {
            @"Software\Google\Chrome\NativeMessagingHosts\" + Host,
            @"Software\Microsoft\Edge\NativeMessagingHosts\" + Host
        };
        private static readonly string Manifest = Path.Combine(FocusSettings.Folder, Host + ".json");

        internal static void Install()
        {
            var executable = Assembly.GetEntryAssembly().Location;
            var json = new JavaScriptSerializer().Serialize(new
            {
                name = Host,
                description = "Shinx Widget focus connection",
                path = executable,
                type = "stdio",
                allowed_origins = new[] { BrowserBridge.Origin }
            });
            Directory.CreateDirectory(FocusSettings.Folder);
            if (!File.Exists(Manifest) || File.ReadAllText(Manifest) != json)
            {
                string temporary = Manifest + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temporary, json, new UTF8Encoding(false));
                    if (File.Exists(Manifest)) File.Replace(temporary, Manifest, null);
                    else File.Move(temporary, Manifest);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            foreach (string name in Keys)
                using (var key = Registry.CurrentUser.CreateSubKey(name))
                    key.SetValue("", Manifest, RegistryValueKind.String);
        }

        internal static void Uninstall()
        {
            string legacy = Path.Combine(Path.GetDirectoryName(Assembly.GetEntryAssembly().Location), Host + ".json");
            foreach (string name in Keys)
            {
                string registered;
                using (var key = Registry.CurrentUser.OpenSubKey(name))
                    registered = key == null ? null : key.GetValue("") as string;
                if (String.Equals(registered, Manifest, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(registered, legacy, StringComparison.OrdinalIgnoreCase))
                    Registry.CurrentUser.DeleteSubKey(name, false);
            }
            if (File.Exists(Manifest)) File.Delete(Manifest);
        }
    }
}
