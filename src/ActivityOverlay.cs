using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ShinxWidget
{
    internal sealed class ActivityOverlay
    {
        private const double WidthPerBubble = 185, Gap = 6, ScreenMargin = 8;
        private readonly PetWindow owner;
        private readonly OverlayLayer passive;
        private readonly Func<string, string, bool> toggleChat;
        private OverlayLayer interactiveLayer;

        internal ActivityOverlay(PetWindow owner, Func<string, string, bool> toggleChat)
        {
            this.owner = owner;
            this.toggleChat = toggleChat;
            passive = new OverlayLayer(owner, null);
        }

        internal void Update(ActivityBubble[] bubbles, bool showProgress, Point pet, WindowsApi.Rectangle work, double scale, bool menuOpen)
        {
            if (bubbles.Length == 0)
            {
                if (passive.IsVisible) passive.Hide();
                if (interactiveLayer != null && interactiveLayer.IsVisible) interactiveLayer.Hide();
                return;
            }

            double cardWidth = Math.Min(WidthPerBubble, Math.Max(1, work.Width / scale - 2 * ScreenMargin));
            double tallestCard = bubbles.Max(bubble => CardHeight(showProgress ? bubble.Progress : null, bubble.Usage));
            double bottomAnchor = pet.Y + (menuOpen ? 106 : 46) * scale;
            double topAnchor = pet.Y - 51 * scale;
            int above = Fit((topAnchor - work.Top) / scale - ScreenMargin, tallestCard);
            int below = Fit((work.Bottom - bottomAnchor) / scale - ScreenMargin, tallestCard);
            bool abovePet = above >= bubbles.Length || above >= below;
            int rows = Math.Max(1, Math.Min(bubbles.Length, abovePet ? above : below));
            int maxColumns = Math.Max(1, Fit(work.Width / scale - 2 * ScreenMargin, cardWidth));
            int columns = Math.Min(maxColumns, (bubbles.Length + rows - 1) / rows);
            var cards = Describe(bubbles, showProgress, rows * columns);
            Size layoutSize;
            var cardBounds = ArrangeCards(cards, cardWidth, rows, abovePet, out layoutSize);
            double width = layoutSize.Width * scale, height = layoutSize.Height * scale;
            double left = Math.Max(work.Left + ScreenMargin * scale,
                Math.Min(work.Right - width - ScreenMargin * scale, pet.X - width / 2));
            double top = abovePet ? topAnchor - height : bottomAnchor;
            top = Math.Max(work.Top + ScreenMargin * scale, Math.Min(work.Bottom - height - ScreenMargin * scale, top));

            var next = new WindowsApi.Rectangle { Left = (int)Math.Round(left), Top = (int)Math.Round(top) };
            next.Right = next.Left + (int)Math.Ceiling(width);
            next.Bottom = next.Top + (int)Math.Ceiling(height);
            passive.Place(cards, cardBounds, next);
            if (interactiveLayer == null && cards.Any(card => card.CanOpenChat))
                interactiveLayer = new OverlayLayer(owner, toggleChat);
            if (interactiveLayer != null) interactiveLayer.Place(cards, cardBounds, next);
        }

        private static int Fit(double space, double size)
        {
            return Math.Max(0, (int)Math.Floor((space + Gap) / (size + Gap)));
        }

        private static double CardHeight(string progress, string usage)
        {
            bool hasProgress = !String.IsNullOrWhiteSpace(progress);
            bool hasUsage = !String.IsNullOrWhiteSpace(usage);
            return hasProgress && hasUsage ? 70 : (hasProgress || hasUsage ? 56 : 43);
        }

        private static Rect[] ArrangeCards(Display[] cards, double width, int rows, bool above, out Size size)
        {
            var bounds = new Rect[cards.Length];
            double offset = 0, height = 0;
            for (int i = 0; i < cards.Length; i++)
            {
                if (i % rows == 0) offset = 0;
                double cardHeight = CardHeight(cards[i].Progress, cards[i].Usage);
                double x = (i / rows) * (width + Gap);
                bounds[i] = new Rect(x, above ? -offset - cardHeight : offset, width, cardHeight);
                height = Math.Max(height, offset + cardHeight);
                offset += cardHeight + Gap;
            }
            if (above)
            {
                for (int i = 0; i < bounds.Length; i++) bounds[i].Offset(0, height);
            }
            size = new Size(bounds[bounds.Length - 1].Right, height);
            return bounds;
        }

        private struct Display
        {
            internal string Title, Status, Progress, Usage, Source, Key;
            internal bool AwaitingApproval, CanOpenChat, ReplyReady;
        }

        private static Display[] Describe(ActivityBubble[] bubbles, bool showProgress, int capacity)
        {
            var totals = bubbles.GroupBy(bubble => bubble.Title, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
            // A completion notice shouldn't take a slot from an active chat when space is tight.
            var visible = bubbles.Length <= capacity ? bubbles : bubbles.OrderBy(bubble => bubble.Finished.HasValue)
                .ThenByDescending(bubble => bubble.AwaitingApproval).ThenByDescending(bubble => bubble.Finished)
                .Take(capacity).OrderBy(bubble => bubble.Started).ToArray();
            var cards = new Display[visible.Length];
            var indexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < visible.Length; i++)
            {
                var bubble = visible[i];
                string title = bubble.Title;
                if (totals[title] > 1)
                {
                    int index;
                    indexes.TryGetValue(title, out index);
                    indexes[title] = ++index;
                    title = bubble.Source + " " + index + (bubble.Context == null ? "" : " · " + bubble.Context);
                }
                cards[i] = new Display { Title = title, Status = bubble.Status, Source = bubble.Source, Key = bubble.Key,
                    AwaitingApproval = bubble.AwaitingApproval, CanOpenChat = bubble.CanOpenChat,
                    ReplyReady = bubble.ReplyReady,
                    Progress = showProgress ? bubble.Progress : null, Usage = bubble.Usage };
            }
            return cards;
        }

        private sealed class OverlayLayer : Window
        {
            private const string ChatHint = "Show or minimize this chat window";
            private readonly BubbleDrawing drawing;
            private readonly bool interactive;
            private IntPtr handle;
            private WindowsApi.Rectangle bounds;
            private Display pressed;

            internal OverlayLayer(PetWindow owner, Func<string, string, bool> toggleChat)
            {
                interactive = toggleChat != null;
                drawing = new BubbleDrawing(interactive);
                Owner = owner;
                Width = Height = 1;
                ResizeMode = ResizeMode.NoResize;
                WindowStyle = WindowStyle.None;
                Background = Brushes.Transparent;
                AllowsTransparency = true;
                Topmost = true;
                ShowActivated = false;
                ShowInTaskbar = false;
                Focusable = false;
                Content = drawing;
                SourceInitialized += delegate
                {
                    var source = (HwndSource)PresentationSource.FromVisual(this);
                    handle = source.Handle;
                    WindowsApi.ConfigureOverlay(handle, clickThrough: !interactive, activateOnClick: interactive);
                    if (!interactive) source.AddHook(PetWindow.KeepFocus);
                };
                DpiChanged += delegate { bounds = default(WindowsApi.Rectangle); };
                if (!interactive) return;
                drawing.Cursor = Cursors.Hand;
                drawing.ToolTip = ChatHint;
                drawing.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    if (!drawing.TryGetChat(e.GetPosition(drawing), out pressed)) return;
                    drawing.ToolTip = ChatHint;
                    drawing.CaptureMouse();
                    e.Handled = true;
                };
                drawing.LostMouseCapture += delegate { pressed = default(Display); };
                drawing.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
                {
                    Display card, original = pressed;
                    pressed = default(Display);
                    if (drawing.IsMouseCaptured) drawing.ReleaseMouseCapture();
                    if (original.Key == null || !drawing.TryGetChat(e.GetPosition(drawing), out card) ||
                        original.Source != card.Source || original.Key != card.Key) return;
                    e.Handled = true;
                    if (!toggleChat(card.Source, card.Key)) drawing.ToolTip = "Shinx couldn’t locate this chat.";
                };
            }

            internal void Place(Display[] cards, Rect[] cardBounds, WindowsApi.Rectangle next)
            {
                if (!cards.Any(card => card.CanOpenChat == interactive))
                {
                    if (IsVisible) Hide();
                    return;
                }
                drawing.Update(cards, cardBounds);
                if (!IsVisible) Show();
                if (!bounds.Equals(next))
                {
                    bounds = next;
                    WindowsApi.SizeOverlay(handle, next, noActivate: true);
                }
            }
        }

        private sealed class BubbleDrawing : FrameworkElement
        {
            private static readonly Brush Dark = Ink(26, 37, 65);
            private static readonly Brush Gold = Ink(255, 218, 104);
            private static readonly Brush Blue = Ink(138, 225, 245);
            private static readonly Brush AlertFill = Ink(107, 23, 37);
            private static readonly Brush AlertEdge = Ink(255, 127, 143);
            private static readonly Brush ReadyFill = Ink(25, 61, 49);
            private static readonly Brush ReadyEdge = Ink(156, 230, 176);
            private static readonly Brush Soft = Ink(217, 230, 247);
            private static readonly Typeface Regular = new Typeface("Segoe UI");
            private static readonly Typeface Strong = new Typeface("Segoe UI Semibold");
            private readonly bool interactive;
            private Display[] cards = new Display[0];
            private Rect[] bounds = new Rect[0];

            internal BubbleDrawing(bool interactive)
            {
                this.interactive = interactive;
            }

            internal void Update(Display[] next, Rect[] nextBounds)
            {
                if (cards.SequenceEqual(next) && bounds.SequenceEqual(nextBounds)) return;
                cards = next;
                bounds = nextBounds;
                InvalidateVisual();
            }

            internal bool TryGetChat(Point point, out Display card)
            {
                for (int i = 0; i < cards.Length; i++)
                {
                    if (!cards[i].CanOpenChat || !bounds[i].Contains(point)) continue;
                    card = cards[i];
                    return true;
                }
                card = default(Display);
                return false;
            }

            protected override void OnRender(DrawingContext context)
            {
                double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                for (int i = 0; i < cards.Length; i++)
                {
                    var card = cards[i];
                    // The interactive layer has transparent pixels anywhere a click should pass through.
                    if (card.CanOpenChat != interactive) continue;
                    var rect = bounds[i];
                    double x = rect.X, y = rect.Y, textWidth = rect.Width - 20;
                    var accent = card.AwaitingApproval ? AlertEdge : (card.ReplyReady ? ReadyEdge : (card.Source == "ChatGPT" ? Blue : Gold));
                    var fill = card.AwaitingApproval ? AlertFill : (card.ReplyReady ? ReadyFill : Dark);
                    context.DrawRoundedRectangle(fill, new Pen(accent, 1),
                        new Rect(x + 0.5, y + 0.5, rect.Width - 1, rect.Height - 1), 8, 8);
                    DrawLine(context, card.Title, Strong, 10, accent, x + 10, y + 5, textWidth, dpi);
                    DrawLine(context, card.Status, Strong, 12, Brushes.White, x + 10, y + 19, textWidth, dpi);
                    DrawLine(context, card.Progress, Regular, 10.5, Soft, x + 10, y + 36, textWidth, dpi);
                    DrawLine(context, card.Usage, Regular, 10, Gold, x + 10,
                        y + (String.IsNullOrWhiteSpace(card.Progress) ? 36 : 51), textWidth, dpi);
                }
            }

            private static void DrawLine(DrawingContext context, string text, Typeface face, double size, Brush ink,
                double x, double y, double width, double dpi)
            {
                if (String.IsNullOrWhiteSpace(text) || width <= 0) return;
                var line = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, ink, dpi)
                {
                    MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis
                };
                context.DrawText(line, new Point(x, y));
            }

            private static Brush Ink(byte r, byte g, byte b)
            {
                var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
                brush.Freeze();
                return brush;
            }
        }
    }
}
