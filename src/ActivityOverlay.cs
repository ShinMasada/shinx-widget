using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ShinxWidget
{
    internal sealed class ActivityOverlay : Window
    {
        private const double WidthPerBubble = 185, Gap = 6, ScreenMargin = 8;
        private readonly BubbleDrawing drawing = new BubbleDrawing();
        private IntPtr handle;
        private WindowsApi.Rectangle bounds;

        internal ActivityOverlay(PetWindow owner)
        {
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
                WindowsApi.ConfigureOverlay(handle, true);
                source.AddHook(PetWindow.KeepFocus);
            };
            DpiChanged += delegate { bounds = default(WindowsApi.Rectangle); };
        }

        internal void Update(ActivityBubble[] bubbles, bool showProgress, Point pet, WindowsApi.Rectangle work, double scale, bool menuOpen)
        {
            if (bubbles.Length == 0)
            {
                if (IsVisible) Hide();
                return;
            }

            double cardWidth = Math.Min(WidthPerBubble, Math.Max(1, work.Width / scale - 2 * ScreenMargin));
            bool hasUsage = bubbles.Any(bubble => bubble.Usage != null);
            double cardHeight = showProgress && hasUsage ? 70 : (showProgress || hasUsage ? 56 : 43);
            double bottomAnchor = pet.Y + (menuOpen ? 106 : 46) * scale;
            double topAnchor = pet.Y - 51 * scale;
            int above = Fit((topAnchor - work.Top) / scale - ScreenMargin, cardHeight);
            int below = Fit((work.Bottom - bottomAnchor) / scale - ScreenMargin, cardHeight);
            bool abovePet = above >= bubbles.Length || above >= below;
            int rows = Math.Max(1, Math.Min(bubbles.Length, abovePet ? above : below));
            int maxColumns = Math.Max(1, Fit(work.Width / scale - 2 * ScreenMargin, cardWidth));
            int columns = Math.Min(maxColumns, (bubbles.Length + rows - 1) / rows);
            double width = (columns * (cardWidth + Gap) - Gap) * scale;
            double height = (rows * (cardHeight + Gap) - Gap) * scale;
            double left = Math.Max(work.Left + ScreenMargin * scale,
                Math.Min(work.Right - width - ScreenMargin * scale, pet.X - width / 2));
            double top = abovePet ? topAnchor - height : bottomAnchor;
            top = Math.Max(work.Top + ScreenMargin * scale, Math.Min(work.Bottom - height - ScreenMargin * scale, top));

            drawing.Update(bubbles, showProgress, cardWidth, cardHeight, rows, columns, abovePet);
            if (!IsVisible) Show();
            var next = new WindowsApi.Rectangle { Left = (int)Math.Round(left), Top = (int)Math.Round(top) };
            next.Right = next.Left + (int)Math.Ceiling(width);
            next.Bottom = next.Top + (int)Math.Ceiling(height);
            if (!bounds.Equals(next))
            {
                bounds = next;
                WindowsApi.SizeOverlay(handle, next, noActivate: true);
            }
        }

        private static int Fit(double space, double size)
        {
            return Math.Max(0, (int)Math.Floor((space + Gap) / (size + Gap)));
        }

        private sealed class BubbleDrawing : FrameworkElement
        {
            private static readonly Brush Dark = Ink(26, 37, 65);
            private static readonly Brush Gold = Ink(255, 218, 104);
            private static readonly Brush Blue = Ink(138, 225, 245);
            private static readonly Brush AlertFill = Ink(107, 23, 37);
            private static readonly Brush AlertEdge = Ink(255, 127, 143);
            private static readonly Brush Soft = Ink(217, 230, 247);
            private static readonly Typeface Regular = new Typeface("Segoe UI");
            private static readonly Typeface Strong = new Typeface("Segoe UI Semibold");
            private Display[] cards = new Display[0];
            private double width, height;
            private int rows;
            private bool above;

            private struct Display
            {
                internal string Title, Status, Progress, Usage;
                internal bool Web, AwaitingApproval;
            }

            internal void Update(ActivityBubble[] bubbles, bool showProgress, double cardWidth, double cardHeight,
                int rowsPerColumn, int columns, bool abovePet)
            {
                int capacity = rowsPerColumn * columns;
                int count = Math.Min(capacity, bubbles.Length);
                bool overflow = bubbles.Length > capacity;
                var next = new Display[count];
                var totals = bubbles.GroupBy(bubble => bubble.Title, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
                var indexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < count; i++)
                {
                    if (overflow && i == count - 1)
                    {
                        next[i] = new Display { Title = "AI activity", Status = (bubbles.Length - i) + " more activities" };
                        break;
                    }
                    var bubble = bubbles[i];
                    string title = bubble.Title;
                    if (totals[title] > 1)
                    {
                        int index;
                        indexes.TryGetValue(title, out index);
                        indexes[title] = ++index;
                        title = bubble.Source + " " + index + (bubble.Context == null ? "" : " · " + bubble.Context);
                    }
                    next[i] = new Display { Title = title, Status = bubble.Status, Web = bubble.Source == "ChatGPT",
                        AwaitingApproval = bubble.AwaitingApproval, Progress = showProgress ? bubble.Progress : null, Usage = bubble.Usage };
                }
                if (width == cardWidth && height == cardHeight && rows == rowsPerColumn && above == abovePet &&
                    cards.SequenceEqual(next)) return;
                cards = next;
                width = cardWidth;
                height = cardHeight;
                rows = rowsPerColumn;
                above = abovePet;
                InvalidateVisual();
            }

            protected override void OnRender(DrawingContext context)
            {
                double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                for (int i = 0; i < cards.Length; i++)
                {
                    var card = cards[i];
                    double x = (i / rows) * (width + Gap);
                    int row = i % rows;
                    double y = (above ? rows - row - 1 : row) * (height + Gap);
                    var accent = card.AwaitingApproval ? AlertEdge : (card.Web ? Blue : Gold);
                    context.DrawRoundedRectangle(card.AwaitingApproval ? AlertFill : Dark, new Pen(accent, 1),
                        new Rect(x + 0.5, y + 0.5, width - 1, height - 1), 8, 8);
                    DrawLine(context, card.Title, Strong, 10, accent, x + 10, y + 5, dpi);
                    DrawLine(context, card.Status, Strong, 12, Brushes.White, x + 10, y + 19, dpi);
                    DrawLine(context, card.Progress, Regular, 10.5, Soft, x + 10, y + 36, dpi);
                    DrawLine(context, card.Usage, Regular, 10, Gold, x + 10, y + (card.Progress == null ? 36 : 51), dpi);
                }
            }

            private void DrawLine(DrawingContext context, string text, Typeface face, double size, Brush ink,
                double x, double y, double dpi)
            {
                if (text == null || width <= 20) return;
                var line = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, ink, dpi)
                {
                    MaxTextWidth = width - 20, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis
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
