using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ShinxWidget
{
    internal sealed class BrowserTab
    {
        internal string Browser, Host, Token;
        internal int TabId, WindowId;
        internal NativeWindow Foreground;
        internal NamedPipeServerStream Pipe;

        internal bool IsSame(BrowserTab other)
        {
            return other != null && Pipe == other.Pipe && Token == other.Token &&
                TabId == other.TabId && WindowId == other.WindowId && Foreground.IsSame(other.Foreground) && Host == other.Host;
        }
    }

    internal sealed class BrowserBridge : IDisposable
    {
        private enum ChatOpening { Approval, AnyReply }

        internal const string Origin = "chrome-extension://hdpimkpaokigjenhepcnhacofoaphfab/";
        internal static readonly string PipeName = "ShinxWidget.Focus." +
            WindowsIdentity.GetCurrent().User.Value + "." + Process.GetCurrentProcess().SessionId;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly ConcurrentDictionary<NamedPipeServerStream, BrowserTab> tabs =
            new ConcurrentDictionary<NamedPipeServerStream, BrowserTab>();
        private readonly ConcurrentDictionary<NamedPipeServerStream, string> browsers =
            new ConcurrentDictionary<NamedPipeServerStream, string>();
        private readonly ConcurrentDictionary<NamedPipeServerStream, string> inactiveReasons =
            new ConcurrentDictionary<NamedPipeServerStream, string>();
        internal readonly ConcurrentQueue<CodexUpdate> CodexUpdates = new ConcurrentQueue<CodexUpdate>();
        internal readonly ConcurrentQueue<ChatGptUpdate> ChatGptUpdates = new ConcurrentQueue<ChatGptUpdate>();
        private readonly ConcurrentDictionary<NamedPipeServerStream, int> chatGptConnections =
            new ConcurrentDictionary<NamedPipeServerStream, int>();
        private readonly ConcurrentDictionary<NamedPipeServerStream, ChatOpening> chatOpenModes =
            new ConcurrentDictionary<NamedPipeServerStream, ChatOpening>();
        internal bool ChatGptConnected { get { return !chatGptConnections.IsEmpty; } }
        internal int? ChatGptPageCount
        {
            get
            {
                var counts = chatGptConnections.Values.Where(count => count >= 0).ToArray();
                return counts.Length == 0 ? (int?)null : counts.Sum();
            }
        }
        private readonly object listenerLock = new object();
        private NamedPipeServerStream listener;
        private volatile bool disposed;

        internal BrowserBridge()
        {
            Task.Run((Action)Listen);
        }

        internal BrowserTab ActiveTab(string browser, NativeWindow foreground)
        {
            var matches = tabs.Values.Where(tab => String.Equals(tab.Browser, browser, StringComparison.OrdinalIgnoreCase) &&
                tab.Foreground.IsSame(foreground)).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        internal string Status
        {
            get
            {
                var connected = browsers.Values.Distinct().OrderBy(name => name)
                    .Select(name => name == "chrome" ? "Chrome" : "Edge").ToArray();
                if (connected.Length == 0) return "Browser extension isn’t connected. Click its toolbar icon in Chrome or Edge.";
                string note = "Connected to " + String.Join(" and ", connected) + ".";
                return inactiveReasons.Values.Contains("pinned") ? note + " The active tab is pinned." : note;
            }
        }

        internal void RequestClose(BrowserTab tab)
        {
            var deadline = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1500;
            Task.Run(delegate
            {
                BrowserTab current;
                if (!tabs.TryGetValue(tab.Pipe, out current) || !tab.IsSame(current) ||
                    !tab.Foreground.IsSame(WindowsApi.Foreground())) return;
                var message = new JavaScriptSerializer().Serialize(new
                {
                    type = "close",
                    token = tab.Token,
                    tabId = tab.TabId,
                    windowId = tab.WindowId,
                    deadline = deadline
                });
                try { WriteFrame(tab.Pipe, Utf8.GetBytes(message)); }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            });
        }

        internal bool ToggleChatGpt(object connection, Guid reply)
        {
            var stream = connection as NamedPipeServerStream;
            string browser;
            ChatOpening mode;
            if (stream == null || !chatOpenModes.TryGetValue(stream, out mode) || !browsers.TryGetValue(stream, out browser))
                return false;
            var processes = WindowsApi.TopLevelWindows().Select(window => window.ProcessId).Distinct()
                .Where(id => String.Equals(browser, WindowsApi.ProcessName(id), StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (processes.Length == 1) WindowsApi.AllowSetForegroundWindow(processes[0]);
            Task.Run(delegate
            {
                var message = new JavaScriptSerializer().Serialize(new
                {
                    type = mode == ChatOpening.AnyReply ? "open-chat" : "open-approval",
                    toggle = true,
                    id = reply.ToString("D")
                });
                try { WriteFrame(stream, Utf8.GetBytes(message)); }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            });
            return true;
        }

        private void Listen()
        {
            var user = WindowsIdentity.GetCurrent().User;
            var security = new PipeSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
            while (!disposed)
            {
                NamedPipeServerStream next = null;
                try
                {
                    lock (listenerLock)
                    {
                        if (disposed) return;
                        next = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 16,
                            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, security);
                        listener = next;
                    }
                    next.WaitForConnection();
                    var connected = next;
                    next = null;
                    Task.Run(() => ReadBrowser(connected));
                }
                catch (IOException)
                {
                    if (!disposed) System.Threading.Thread.Sleep(250);
                }
                catch (ObjectDisposedException) { return; }
                finally { if (next != null) next.Dispose(); }
            }
        }

        private void ReadBrowser(NamedPipeServerStream stream)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = 16384, RecursionLimit = 12 };
            try
            {
                byte[] message;
                while (!disposed && (message = ReadFrame(stream)) != null)
                {
                    var data = json.DeserializeObject(Utf8.GetString(message)) as Dictionary<string, object>;
                    var codex = CodexUpdate.FromPipe(data);
                    if (codex != null)
                    {
                        if (codex.Phase == "started" || codex.Phase == "permission")
                            codex.Foreground = WindowsApi.Foreground();
                        CodexUpdates.Enqueue(codex);
                        return;
                    }
                    object role, browser, reason;
                    string type = CodexUpdate.Read(data, "type");
                    if (type == "chatgpt")
                    {
                        var update = ChatGptUpdate.FromPipe(data, stream);
                        if (update != null && chatGptConnections.ContainsKey(stream))
                        {
                            ChatOpening mode;
                            update.CanOpenChat = chatOpenModes.TryGetValue(stream, out mode) &&
                                (mode == ChatOpening.AnyReply || update.Phase == "approval");
                            ChatGptUpdates.Enqueue(update);
                        }
                        continue;
                    }
                    if (type == "chatgpt-pages")
                    {
                        object count;
                        if (chatGptConnections.ContainsKey(stream) && data.TryGetValue("count", out count) &&
                            count is int && (int)count >= 0 && (int)count <= 100000)
                            chatGptConnections[stream] = (int)count;
                        continue;
                    }
                    if (data != null && data.TryGetValue("type", out role) && data.TryGetValue("browser", out browser) &&
                        (Equals(browser, "chrome") || Equals(browser, "msedge")))
                    {
                        browsers[stream] = (string)browser;
                        if (Equals(role, "inactive") && data.TryGetValue("reason", out reason) && Equals(reason, "pinned"))
                            inactiveReasons[stream] = "pinned";
                        else
                        {
                            string removedReason;
                            inactiveReasons.TryRemove(stream, out removedReason);
                        }
                        if (Equals(role, "hello"))
                        {
                            object supportsChatGpt, supportsOpening, supportsApproval;
                            if (data.TryGetValue("chatgpt", out supportsChatGpt) && Equals(supportsChatGpt, true) &&
                                chatGptConnections.TryAdd(stream, -1))
                            {
                                if (data.TryGetValue("openChat", out supportsOpening) && Equals(supportsOpening, true))
                                    chatOpenModes.TryAdd(stream, ChatOpening.AnyReply);
                                else if (data.TryGetValue("openApproval", out supportsApproval) && Equals(supportsApproval, true))
                                    chatOpenModes.TryAdd(stream, ChatOpening.Approval);
                                WriteFrame(stream, Utf8.GetBytes("{\"type\":\"chatgpt-supported\",\"pageStatus\":true}"));
                            }
                            continue;
                        }
                    }
                    BrowserTab candidate = data != null ? ReadTab(data, stream) : null;
                    if (candidate != null)
                        tabs[stream] = candidate;
                    else
                    {
                        BrowserTab removed;
                        tabs.TryRemove(stream, out removed);
                    }
                }
            }
            catch (IOException) { }
            catch (InvalidDataException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            finally
            {
                BrowserTab removed;
                tabs.TryRemove(stream, out removed);
                string name;
                browsers.TryRemove(stream, out name);
                inactiveReasons.TryRemove(stream, out name);
                ChatOpening removedMode;
                chatOpenModes.TryRemove(stream, out removedMode);
                int removedConnection;
                if (chatGptConnections.TryRemove(stream, out removedConnection))
                    ChatGptUpdates.Enqueue(new ChatGptUpdate { Connection = stream });
                stream.Dispose();
            }
        }

        private static BrowserTab ReadTab(Dictionary<string, object> data, NamedPipeServerStream stream)
        {
            object type, browser, host, token, tabId, windowId;
            if (!data.TryGetValue("type", out type) || !Equals(type, "active") ||
                !data.TryGetValue("browser", out browser) || (!Equals(browser, "chrome") && !Equals(browser, "msedge")) ||
                !data.TryGetValue("host", out host) || !data.TryGetValue("token", out token) ||
                !(token is string) || ((string)token).Length > 64 ||
                !data.TryGetValue("tabId", out tabId) || !(tabId is int) || (int)tabId < 0 ||
                !data.TryGetValue("windowId", out windowId) || !(windowId is int) || (int)windowId < 0)
                return null;
            var domain = FocusSettings.NormalizeHost(host as string);
            var foreground = WindowsApi.Foreground();
            if (domain == null || !String.Equals(WindowsApi.ProcessName(foreground.ProcessId), (string)browser,
                StringComparison.OrdinalIgnoreCase)) return null;
            return new BrowserTab
            {
                Browser = (string)browser, Host = domain, Token = (string)token, TabId = (int)tabId,
                WindowId = (int)windowId, Foreground = foreground, Pipe = stream
            };
        }

        internal static void RunNativeHost()
        {
            try
            {
                using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
                {
                    pipe.Connect(650);
                    var input = Console.OpenStandardInput();
                    var output = Console.OpenStandardOutput();
                    var upload = Task.Run(() => CopyFrames(input, pipe));
                    var download = Task.Run(() => CopyFrames(pipe, output));
                    Task.WaitAny(upload, download);
                }
            }
            catch (TimeoutException) { }
            catch (IOException) { }
        }

        internal static void SendLocal(string message)
        {
            using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                pipe.Connect(160);
                WriteFrame(pipe, Utf8.GetBytes(message));
            }
        }

        private static void CopyFrames(Stream source, Stream destination)
        {
            byte[] message;
            while ((message = ReadFrame(source)) != null)
                WriteFrame(destination, message);
        }

        private static byte[] ReadFrame(Stream source)
        {
            var header = new byte[4];
            if (!ReadFull(source, header)) return null;
            int length = BitConverter.ToInt32(header, 0);
            if (length < 1 || length > 16384) throw new InvalidDataException("Invalid native message length.");
            var message = new byte[length];
            return ReadFull(source, message) ? message : null;
        }

        private static bool ReadFull(Stream source, byte[] buffer)
        {
            int offset = 0;
            while (offset < buffer.Length)
            {
                int bytes = source.Read(buffer, offset, buffer.Length - offset);
                if (bytes == 0) return false;
                offset += bytes;
            }
            return true;
        }

        private static void WriteFrame(Stream destination, byte[] message)
        {
            var bytes = new byte[message.Length + 4];
            Buffer.BlockCopy(BitConverter.GetBytes(message.Length), 0, bytes, 0, 4);
            Buffer.BlockCopy(message, 0, bytes, 4, message.Length);
            lock (destination)
            {
                destination.Write(bytes, 0, bytes.Length);
                destination.Flush();
            }
        }

        public void Dispose()
        {
            lock (listenerLock)
            {
                disposed = true;
                if (listener != null) listener.Dispose();
            }
            foreach (var stream in tabs.Keys) stream.Dispose();
            foreach (var stream in browsers.Keys) stream.Dispose();
        }
    }
}
