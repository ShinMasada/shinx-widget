using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace ShinxWidget
{
    internal sealed class PhoneMirror : IDisposable
    {
        private const int Port = 49313;
        private const int MaxClients = 12;
        private const int RequestTimeout = 3000;
        private static readonly Regex ProgressText = new Regex(
            @"\A(?:[0-9]+/[0-9]+ steps · )?[0-9]+(?::[0-9]{2}){1,2}(?: elapsed| since detected| total| tracked)?\z");
        private static readonly HashSet<string> StatusLabels = new HashSet<string>(StringComparer.Ordinal)
        {
            "Thinking…", "Editing files…", "Running tests…", "Running a command…", "Using a tool…", "Turn ended", "Interrupted"
        };

        private readonly TcpListener listener;
        private readonly string authHeader, revisionPrefix = Guid.NewGuid().ToString("N");
        private readonly HashSet<string> hosts;
        private readonly byte[] page, icon;
        private readonly ConcurrentDictionary<BitmapSource, string> sprites = new ConcurrentDictionary<BitmapSource, string>();
        private volatile Snapshot snapshot;
        private volatile bool stopping;
        private int clients, revision;
        private double nextSample;

        internal string[] Links { get; private set; }

        private PhoneMirror(IPAddress[] addresses, string token, int port)
        {
            page = ReadAsset("Phone.html");
            icon = ReadAsset("Settings-Portrait.png");
            authHeader = "Bearer " + token;
            listener = new TcpListener(IPAddress.Any, port);
            listener.Start(MaxClients);
            var listenPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            hosts = new HashSet<string>(addresses.Select(address => address + ":" + listenPort), StringComparer.OrdinalIgnoreCase);
            Links = addresses.Select(address => "http://" + address + ":" + listenPort + "/#" + token).ToArray();
            ThreadPool.QueueUserWorkItem(AcceptClients);
        }

        internal static PhoneMirror Start()
        {
            var addresses = NetworkInterface.GetAllNetworkInterfaces()
                .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
                .Select(adapter => new { Kind = adapter.NetworkInterfaceType, Network = adapter.GetIPProperties() })
                .OrderByDescending(adapter => adapter.Kind == NetworkInterfaceType.Wireless80211)
                .ThenByDescending(adapter => adapter.Network.GatewayAddresses.Any(gateway => IsPrivateAddress(gateway.Address)))
                .SelectMany(adapter => adapter.Network.UnicastAddresses.Select(address => address.Address))
                .Where(IsPrivateAddress).Distinct().ToArray();
            if (addresses.Length == 0)
                throw new InvalidOperationException("Connect the laptop to a private Wi-Fi or Ethernet network first.");
            return new PhoneMirror(addresses, LoadPairingToken(), Port);
        }

        private static bool IsPrivateAddress(IPAddress address)
        {
            if (address.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] bytes = address.GetAddressBytes();
            return bytes[0] == 10 || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                (bytes[0] == 192 && bytes[1] == 168);
        }

        private static string LoadPairingToken()
        {
            Directory.CreateDirectory(FocusSettings.Folder);
            string path = Path.Combine(FocusSettings.Folder, "iphone-pairing.txt");
            if (File.Exists(path))
            {
                string saved = File.ReadAllText(path).Trim();
                if (Regex.IsMatch(saved, @"\A[a-f0-9]{32}\z")) return saved;
            }

            var bytes = new byte[16];
            using (var generator = RandomNumberGenerator.Create()) generator.GetBytes(bytes);
            string token = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            File.WriteAllText(path, token);
            return token;
        }

        internal void Publish(SpriteFrame frame, bool pixelArt, double lift, double breath, PetPose pose,
            ActivityBubble[] bubbles, bool showProgress, double now)
        {
            if (now < nextSample) return;
            nextSample = now + 0.07;
            var bubble = bubbles.LastOrDefault(item => item.Source == "Codex" && item.AwaitingApproval) ??
                bubbles.LastOrDefault(item => item.Source == "Codex" && !item.Finished.HasValue) ??
                bubbles.LastOrDefault(item => item.Source == "Codex");
            string status = null, tone = "idle", progress = null;
            if (bubble != null)
            {
                if (bubble.ReplyReady) { status = "Reply ready!"; tone = "ready"; }
                else if (bubble.AwaitingApproval) { status = "Waiting for approval…"; tone = "waiting"; }
                else
                {
                    status = StatusLabels.Contains(bubble.Status) ? bubble.Status : "Working…";
                    tone = bubble.Finished.HasValue ? "idle" : "working";
                }
                if (showProgress && bubble.Progress != null && ProgressText.IsMatch(bubble.Progress))
                    progress = bubble.Progress;
            }

            var sprite = pixelArt ? frame.Original : frame.Smooth;
            double height = frame.Height + breath;
            double offset = Math.Round((frame.OffsetY - lift - breath) * 4) / 4;
            var current = snapshot;
            if (current != null && current.Sprite == sprite && current.Width == frame.Width && current.Height == height &&
                current.Offset == offset && current.PixelArt == pixelArt && current.Pose == pose &&
                current.Status == status && current.Tone == tone && current.Progress == progress)
                return;

            var next = new Snapshot
            {
                Sprite = sprite, Width = frame.Width, Height = height, Offset = offset, PixelArt = pixelArt,
                Pose = pose, Status = status, Tone = tone, Progress = progress,
                Tag = "\"" + revisionPrefix + "-" + (++revision).ToString(CultureInfo.InvariantCulture) + "\""
            };
            next.Payload = new Lazy<byte[]>(() => Encode(next));
            snapshot = next;
        }

        private byte[] Encode(Snapshot state)
        {
            string sprite = sprites.GetOrAdd(state.Sprite, image =>
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using (var buffer = new MemoryStream())
                {
                    encoder.Save(buffer);
                    return Convert.ToBase64String(buffer.ToArray());
                }
            });
            return Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new
            {
                sprite, width = state.Width, height = state.Height, offsetY = state.Offset,
                pixelArt = state.PixelArt, pose = state.Pose.ToString().ToLowerInvariant(),
                status = state.Status, tone = state.Tone, progress = state.Progress
            }));
        }

        private sealed class Snapshot
        {
            internal BitmapSource Sprite;
            internal double Width, Height, Offset;
            internal bool PixelArt;
            internal PetPose Pose;
            internal string Status, Tone, Progress, Tag;
            internal Lazy<byte[]> Payload;
        }

        private void AcceptClients(object state)
        {
            while (!stopping)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (SocketException) { return; }
                catch (InvalidOperationException) { return; }

                if (Interlocked.Increment(ref clients) <= MaxClients)
                    ThreadPool.QueueUserWorkItem(Serve, client);
                else
                {
                    client.Close();
                    Interlocked.Decrement(ref clients);
                }
            }
        }

        private void Serve(object state)
        {
            try
            {
                using (var client = (TcpClient)state)
                {
                    var remote = ((IPEndPoint)client.Client.RemoteEndPoint).Address;
                    var local = (IPEndPoint)client.Client.LocalEndPoint;
                    if ((!IsPrivateAddress(remote) && !IPAddress.IsLoopback(remote)) ||
                        !hosts.Contains(local.Address + ":" + local.Port)) return;

                    using (var stream = client.GetStream())
                    {
                        stream.WriteTimeout = RequestTimeout;
                        string request = ReadRequest(stream);
                        if (request == null || stopping) return;
                        var lines = request.Split(new[] { "\r\n" }, StringSplitOptions.None);
                        var target = lines[0].Split(' ');
                        if (target.Length != 3 || !hosts.Contains(Header(lines, "Host"))) return;

                        if (target[0] != "GET")
                            Respond(stream, "405 Method Not Allowed");
                        else if (target[1] == "/")
                            Respond(stream, "200 OK", "text/html; charset=utf-8", page);
                        else if (target[1] == "/icon.png")
                            Respond(stream, "200 OK", "image/png", icon);
                        else if (target[1] != "/state")
                            Respond(stream, "404 Not Found");
                        else if (!String.Equals(Header(lines, "Authorization"), authHeader, StringComparison.Ordinal))
                            Respond(stream, "401 Unauthorized");
                        else
                        {
                            var current = snapshot;
                            if (current == null)
                                Respond(stream, "503 Service Unavailable");
                            else if (Header(lines, "If-None-Match") == current.Tag)
                                Respond(stream, "304 Not Modified", tag: current.Tag);
                            else
                                Respond(stream, "200 OK", "application/json; charset=utf-8", current.Payload.Value, current.Tag);
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            catch (Exception error) { Trace.WriteLine("Shinx iPhone request failed: " + error.Message); }
            finally { Interlocked.Decrement(ref clients); }
        }

        private static string ReadRequest(NetworkStream stream)
        {
            var timeout = Stopwatch.StartNew();
            var buffer = new byte[8192];
            int size = 0;
            while (size < buffer.Length && timeout.ElapsedMilliseconds < RequestTimeout)
            {
                stream.ReadTimeout = Math.Max(1, RequestTimeout - (int)timeout.ElapsedMilliseconds);
                int count = stream.Read(buffer, size, buffer.Length - size);
                if (count == 0) return null;
                for (int index = Math.Max(3, size); index < size + count; index++)
                {
                    if (buffer[index - 3] == 13 && buffer[index - 2] == 10 &&
                        buffer[index - 1] == 13 && buffer[index] == 10)
                        return Encoding.ASCII.GetString(buffer, 0, index - 3);
                }
                size += count;
            }
            return null;
        }

        private static string Header(string[] lines, string name)
        {
            for (int index = 1; index < lines.Length; index++)
                if (lines[index].StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))
                    return lines[index].Substring(name.Length + 1).Trim();
            return null;
        }

        private static void Respond(NetworkStream stream, string status, string contentType = null, byte[] body = null, string tag = null)
        {
            var headers = new StringBuilder("HTTP/1.1 ").Append(status).Append("\r\n")
                .Append("Connection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n")
                .Append("Referrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; img-src 'self' data:; ")
                .Append("style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'\r\n");
            if (contentType != null) headers.Append("Content-Type: ").Append(contentType).Append("\r\n");
            if (tag != null) headers.Append("ETag: ").Append(tag).Append("\r\n");
            if (!status.StartsWith("304 ", StringComparison.Ordinal))
                headers.Append("Content-Length: ").Append(body == null ? 0 : body.Length).Append("\r\n");
            var bytes = Encoding.ASCII.GetBytes(headers.Append("\r\n").ToString());
            stream.Write(bytes, 0, bytes.Length);
            if (body != null) stream.Write(body, 0, body.Length);
        }

        private static byte[] ReadAsset(string name)
        {
            using (var asset = SpriteClip.OpenAsset(name))
            using (var buffer = new MemoryStream())
            {
                asset.CopyTo(buffer);
                return buffer.ToArray();
            }
        }

        public void Dispose()
        {
            stopping = true;
            listener.Stop();
        }
    }
}
