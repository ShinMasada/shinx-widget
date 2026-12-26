using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ShinxWidget
{
    internal sealed class DesktopCompanion : Window
    {
        private const double StrollSpeed = 66;
        private const double WalkSpeed = 107;
        private const double CatchUpSpeed = 360;
        private const double ShinxClearance = 96;
        private const double FriendClearance = 78;
        private const double StrollRadius = 184;
        private const double ArrivalDistance = 6;
        private readonly Picture picture;
        private readonly WorldClip[] clips;
        private IntPtr handle;
        private Point position, goal, lastLeader;
        private Vector? strollOffset, passingOffset;
        private double lastUpdate, shownAt, walkAge, nextStroll;
        private int facing, side;
        internal Visitor Visitor { get; private set; }
        internal bool Ended { get; private set; }

        internal DesktopCompanion(Visitor visitor, Action play, Action sendHome)
        {
            Visitor = visitor;
            clips = WorldArtwork.Clips(visitor);
            var idle = clips[0];
            double spriteScale = Math.Min(2.4, Math.Min(69.0 / idle.Width, 64.0 / idle.Height));
            picture = new Picture(spriteScale);
            Title = visitor.DisplayName + " · Shinx’s friend";
            Width = Math.Max(94, Math.Ceiling(clips.Max(clip => clip.Width) * spriteScale + 22));
            Height = Math.Max(104, Math.Ceiling(2 * (clips.Max(clip => clip.Height) * spriteScale + 2)));
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            Background = Brushes.Transparent;
            AllowsTransparency = true;
            Topmost = true;
            ShowActivated = false;
            ShowInTaskbar = false;
            Focusable = false;
            picture.ToolTip = visitor.DisplayName + " · click to play";
            AutomationProperties.SetName(picture, visitor.DisplayName);
            picture.Cursor = Cursors.Hand;
            picture.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                play();
                e.Handled = true;
            };
            var menu = new ContextMenu();
            var together = new MenuItem { Header = "Play with Shinx" };
            together.Click += delegate { play(); };
            var home = new MenuItem { Header = "Return to World" };
            home.Click += delegate { sendHome(); };
            menu.Items.Add(together);
            menu.Items.Add(home);
            picture.ContextMenu = menu;
            Content = picture;
            SourceInitialized += delegate
            {
                var source = (HwndSource)PresentationSource.FromVisual(this);
                handle = source.Handle;
                WindowsApi.ConfigureOverlay(handle);
                source.AddHook(PetWindow.KeepFocus);
            };
            Closed += delegate { Ended = true; };
        }

        internal void Update(Point shinx, WindowsApi.Rectangle work, double scale, double now,
            double playAge, bool sleeping, bool hidden, bool locked, int slot, ICollection<DesktopCompanion> group,
            Random random)
        {
            if (Ended) return;
            if (hidden)
            {
                if (IsVisible) Hide();
                return;
            }

            bool playing = playAge >= 0;
            bool first = handle == IntPtr.Zero;
            if (first || !locked)
            {
                goal = RoamTarget(shinx, work, scale, now, first, playing || sleeping, slot, group, random);
            }
            else
            {
                goal = position;
                strollOffset = null;
                passingOffset = null;
            }
            if (!IsVisible)
            {
                if (first) position = goal;
                lastUpdate = now;
                shownAt = now;
                Show();
            }

            var travel = goal - position;
            double distance = travel.Length;
            bool walking = distance > ArrivalDistance * scale;
            if (walking)
            {
                double elapsed = Math.Max(0, Math.Min(0.06, now - lastUpdate));
                bool following = (shinx - lastLeader).Length > scale * 0.5 || (shinx - position).Length > (StrollRadius + 18) * scale;
                double speed = following ? Math.Min(CatchUpSpeed, WalkSpeed + Math.Max(0, distance / scale - 55) * 2) : StrollSpeed;
                double step = Math.Min(distance, elapsed * speed * scale);
                position += travel * (step / distance);
                walkAge += elapsed * Math.Min(1.8, 0.9 * speed / WalkSpeed);
                facing = Direction(travel);
            }
            if (playing) facing = Direction(shinx - position);
            else if (!walking) facing = 0;
            lastUpdate = now;
            lastLeader = shinx;

            WindowsApi.Rectangle bounds;
            if (WindowsApi.GetWindowRect(handle, out bounds))
            {
                int x = (int)Math.Round(position.X - bounds.Width / 2.0);
                int y = (int)Math.Round(position.Y - bounds.Height / 2.0);
                if (bounds.Left != x || bounds.Top != y) WindowsApi.MoveOverlay(handle, x, y);
            }
            int pose = walking && !playing ? 1 : (sleeping ? 2 : 0);
            picture.Update(clips[pose].At(facing, pose == 1 ? walkAge : now), playAge, Visitor.IsShiny, now - shownAt);
        }

        private Point RoamTarget(Point shinx, WindowsApi.Rectangle work, double scale, double now,
            bool first, bool resting, int slot, ICollection<DesktopCompanion> group, Random random)
        {
            double margin = Math.Max(44, Width / 2 - 7) * scale;
            if (!strollOffset.HasValue)
            {
                Point? spot = null;
                double distance = (position - shinx).Length;
                if (!first && distance >= ShinxClearance * scale && distance <= StrollRadius * scale &&
                    position == WindowsApi.ClampToWorkArea(position, work, margin))
                    spot = position;
                Point start = spot ?? FindNearbySpot(shinx, work, scale, margin, null, group, random) ??
                    ParkingSpot(shinx, work, scale, slot, group.Count);
                strollOffset = (start - shinx) / scale;
                nextStroll = now + 2 + random.NextDouble() * 4;
            }

            Point target = WindowsApi.ClampToWorkArea(shinx + strollOffset.Value * scale, work, margin);
            if (passingOffset.HasValue)
            {
                Point passing = WindowsApi.ClampToWorkArea(shinx + passingOffset.Value * scale, work, margin);
                if ((passing - position).Length > ArrivalDistance * scale && (passing - shinx).Length >= ShinxClearance * scale)
                    return passing;
                passingOffset = null;
            }

            bool needsSpace = (target - shinx).Length < ShinxClearance * scale;
            bool readyToStroll = !resting && (target - position).Length <= ArrivalDistance * scale;
            if (now >= nextStroll && (needsSpace || readyToStroll))
            {
                nextStroll = now + 3 + random.NextDouble() * 5;
                bool tryTrade = !needsSpace && group.Count > 1 && random.NextDouble() < 0.4;
                if (tryTrade && TryTradePlaces(shinx, work, scale, margin, group, now))
                    return shinx + passingOffset.Value * scale;
                Point? next = FindNearbySpot(shinx, work, scale, margin, needsSpace ? (Point?)null : position, group, random);
                if (!next.HasValue && !needsSpace && !tryTrade && TryTradePlaces(shinx, work, scale, margin, group, now))
                    return shinx + passingOffset.Value * scale;
                if (next.HasValue)
                {
                    target = next.Value;
                    strollOffset = (target - shinx) / scale;
                    needsSpace = false;
                }
            }
            return needsSpace ? ParkingSpot(shinx, work, scale, slot, group.Count) : target;
        }

        private Point? FindNearbySpot(Point shinx, WindowsApi.Rectangle work, double scale, double margin, Point? from,
            ICollection<DesktopCompanion> group, Random random)
        {
            for (int attempt = 0; attempt < 36; attempt++)
            {
                double angle = random.NextDouble() * 2 * Math.PI;
                double radius = (ShinxClearance + 10 + random.NextDouble() * (StrollRadius - ShinxClearance - 10)) * scale;
                var spot = shinx + new Vector(Math.Cos(angle), Math.Sin(angle)) * radius;
                if (spot != WindowsApi.ClampToWorkArea(spot, work, margin)) continue;
                if (from.HasValue && !CanStrollBetween(from.Value, spot, shinx, scale)) continue;
                double gap = FriendClearance * scale;
                if (group.Any(friend => friend != this && friend.handle != IntPtr.Zero &&
                    ((friend.goal - spot).Length < gap || (friend.position - spot).Length < gap ||
                    (friend.strollOffset.HasValue && (shinx + friend.strollOffset.Value * scale - spot).Length < gap)))) continue;
                return spot;
            }
            return null;
        }

        private static bool CanStrollBetween(Point from, Point to, Point shinx, double scale)
        {
            double distance = (to - from).Length;
            return distance >= 36 * scale && distance <= 124 * scale && KeepsClearOfShinx(from, to, shinx, scale);
        }

        private bool TryTradePlaces(Point shinx, WindowsApi.Rectangle work, double scale, double margin,
            ICollection<DesktopCompanion> group, double now)
        {
            foreach (var friend in group)
            {
                if (friend == this || friend.handle == IntPtr.Zero || friend.passingOffset.HasValue ||
                    (friend.position - friend.goal).Length > ArrivalDistance * scale) continue;
                Vector across = friend.position - position;
                double distance = across.Length;
                if (distance < FriendClearance * scale || distance > 146 * scale) continue;

                // Take opposite sides of the midpoint so the friends can walk past each other.
                Point middle = position + across / 2;
                var lane = new Vector(-across.Y, across.X) * (36 * scale / distance);
                Point pass = middle + lane, otherPass = middle - lane;
                if (!CanPassVia(pass, friend.position, shinx, work, scale, margin) ||
                    !friend.CanPassVia(otherPass, position, shinx, work, scale, Math.Max(44, friend.Width / 2 - 7) * scale)) continue;

                passingOffset = (pass - shinx) / scale;
                strollOffset = (friend.position - shinx) / scale;
                friend.passingOffset = (otherPass - shinx) / scale;
                friend.strollOffset = (position - shinx) / scale;
                friend.nextStroll = nextStroll = Math.Max(nextStroll, now + 5);
                return true;
            }
            return false;
        }

        private bool CanPassVia(Point pass, Point destination, Point shinx, WindowsApi.Rectangle work, double scale, double margin)
        {
            return pass == WindowsApi.ClampToWorkArea(pass, work, margin) && (pass - shinx).Length <= StrollRadius * scale &&
                KeepsClearOfShinx(position, pass, shinx, scale) && KeepsClearOfShinx(pass, destination, shinx, scale);
        }

        private static bool KeepsClearOfShinx(Point from, Point to, Point shinx, double scale)
        {
            Vector travel = to - from;
            double along = Math.Max(0, Math.Min(1, Vector.Multiply(shinx - from, travel) / travel.LengthSquared));
            return (from + travel * along - shinx).Length >= ShinxClearance * scale;
        }

        private Point ParkingSpot(Point shinx, WindowsApi.Rectangle work, double scale, int slot, int count)
        {
            if (count > 1) return GroupTarget(shinx, work, scale, slot, count);
            double spacing = 106 * scale;
            double margin = Math.Max(44, Width / 2 - 7) * scale;
            double leftSpace = shinx.X - work.Left - margin, rightSpace = work.Right - shinx.X - margin;
            if (side == 0) side = rightSpace >= spacing || rightSpace >= leftSpace ? 1 : -1;
            if (side > 0 && rightSpace < spacing && leftSpace >= spacing) side = -1;
            if (side < 0 && leftSpace < spacing && rightSpace >= spacing) side = 1;
            return WindowsApi.ClampToWorkArea(shinx + new Vector(side * spacing, 10 * scale), work, margin);
        }

        private static Point GroupTarget(Point shinx, WindowsApi.Rectangle work, double scale, int slot, int count)
        {
            double margin = Math.Min(44 * scale, Math.Min(work.Width, work.Height) / 2.0);
            Point anchor = WindowsApi.ClampToWorkArea(shinx, work, margin);
            double left = anchor.X - work.Left - margin, right = work.Right - margin - anchor.X;
            double above = anchor.Y - work.Top - margin, below = work.Bottom - margin - anchor.Y;
            double stepX = 108 * scale, stepY = 104 * scale;
            int slots = count + 1;
            int idealColumns = (int)Math.Ceiling(Math.Sqrt(slots));
            int fitColumns = (int)(left / stepX) + (int)(right / stepX) + 1;
            int fitRows = (int)(above / stepY) + (int)(below / stepY) + 1;
            if (fitColumns * fitRows < slots)
            {
                // Use tighter spacing only when the entire group cannot fit at the normal spacing.
                stepX = Math.Max(1, Math.Min(stepX, (left + right) / idealColumns));
                stepY = Math.Max(1, Math.Min(stepY, (above + below) / ((slots + idealColumns - 1) / idealColumns)));
                fitColumns = (int)(left / stepX) + (int)(right / stepX) + 1;
                fitRows = (int)(above / stepY) + (int)(below / stepY) + 1;
            }
            int columns = Math.Max((slots + fitRows - 1) / fitRows, Math.Min(fitColumns, idealColumns));
            int rows = (slots + columns - 1) / columns;
            // Put Shinx on a reserved grid cell, including when there are only two rows.
            int leadColumn = Math.Min((int)(left / stepX), Math.Max((columns - 1) / 2, columns - 1 - (int)(right / stepX)));
            int leadRow = Math.Min((int)(above / stepY), Math.Max((rows - 1) / 2, rows - 1 - (int)(below / stepY)));
            int leadSlot = Math.Min(count, leadRow * columns + leadColumn);
            int place = slot < leadSlot ? slot : slot + 1;
            return anchor + new Vector((place % columns - leadColumn) * stepX, (place / columns - leadRow) * stepY);
        }

        private static int Direction(Vector heading)
        {
            return ((int)Math.Round(Math.Atan2(heading.X, heading.Y) * 4 / Math.PI) + 8) % 8;
        }

        private sealed class Picture : FrameworkElement
        {
            private static readonly Brush Gold = new SolidColorBrush(Color.FromRgb(255, 219, 120));
            private static readonly Brush Rose = new SolidColorBrush(Color.FromRgb(255, 145, 164));
            private static readonly Geometry Heart = Geometry.Parse("M0,3 C0,0 4,-1 6,2 C8,-1 12,0 12,3 C12,6 8,9 6,11 C4,9 0,6 0,3 Z");
            private readonly double size;
            private BitmapSource sprite;
            private double age = -1, shineAge = -1;
            private bool shiny;
            private Rect hit = Rect.Empty;

            internal Picture(double size)
            {
                this.size = size;
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            }

            internal void Update(BitmapSource frame, double playAge, bool isShiny, double elapsed)
            {
                double nextShine = isShiny && ShinySparkles.InBurst(elapsed) ? elapsed : -1;
                if (sprite == frame && age == playAge && shiny == isShiny && shineAge == nextShine) return;
                sprite = frame;
                age = playAge;
                shiny = isShiny;
                shineAge = nextShine;
                InvalidateVisual();
            }

            protected override HitTestResult HitTestCore(PointHitTestParameters parameters)
            {
                return hit.Contains(parameters.HitPoint) ? new PointHitTestResult(this, parameters.HitPoint) : null;
            }

            protected override void OnRender(DrawingContext context)
            {
                if (sprite == null) return;
                double width = sprite.PixelWidth * size, height = sprite.PixelHeight * size;
                double hop = age < 0 ? 0 : Math.Pow(Math.Max(0, Math.Sin(age * 5.7 + 1.7)), 2) * 9;
                double x = ActualWidth / 2, feet = ActualHeight / 2 + 13;
                var image = new Rect(Math.Round(x - width / 2), Math.Round(feet - height - hop), width, height);
                hit = image;
                hit.Inflate(3, 3);
                context.DrawImage(sprite, image);
                if (shiny)
                {
                    context.DrawRectangle(Gold, null, new Rect(Math.Min(ActualWidth - 10, image.Right + 2), image.Top + 4, 7, 2));
                    context.DrawRectangle(Gold, null, new Rect(Math.Min(ActualWidth - 7, image.Right + 5), image.Top + 1, 2, 8));
                    ShinySparkles.Draw(context, new Point(x, image.Top + height / 2), width, height, shineAge);
                }
                if (age < 0) return;
                double phase = age % 1.35;
                context.PushOpacity(Math.Sin(phase / 1.35 * Math.PI));
                context.PushTransform(new TranslateTransform(x - 23 - phase * 5, feet - height - 3 - phase * 15));
                context.DrawGeometry(Rose, null, Heart);
                context.Pop();
                context.Pop();
            }
        }
    }
}
