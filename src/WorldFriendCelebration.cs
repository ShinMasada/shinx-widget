using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ShinxWidget
{
    internal sealed class WorldFriendCelebration : Canvas
    {
        internal const double Duration = 3.65;
        private static readonly Brush Cream = Ink(255, 237, 182);
        private static readonly Brush Gold = Ink(241, 192, 99);
        private static readonly Brush Rose = Ink(246, 144, 151);
        private static readonly Brush Wood = Ink(60, 50, 41);
        private static readonly Pen Ring = new Pen(Gold, 2);
        private static readonly Geometry Heart = Geometry.Parse("M0,3 C0,0 4,-1 6,2 C8,-1 12,0 12,3 C12,6 8,9 6,11 C4,9 0,6 0,3 Z");
        private readonly Border banner;
        private Point feet;
        private double elapsed;

        internal WorldFriendCelebration(string name)
        {
            Width = MeadowArtwork.Width;
            Height = MeadowArtwork.Height;
            IsHitTestVisible = false;
            var lines = new StackPanel();
            lines.Children.Add(Caption("Congratulations!", Gold, 12));
            lines.Children.Add(Caption("You friended " + name + "!", Cream, 16));
            banner = new Border { Width = 228, Padding = new Thickness(9, 6, 9, 7),
                CornerRadius = new CornerRadius(10), Background = Wood, BorderBrush = Gold,
                BorderThickness = new Thickness(1.5), Child = lines, Opacity = 0 };
            AutomationProperties.SetName(banner, "Congratulations! You friended " + name + "!");
            Children.Add(banner);
        }

        private static TextBlock Caption(string text, Brush color, double size)
        {
            return new TextBlock { Text = text, Foreground = color, FontSize = size,
                FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
        }

        internal void Update(Point position, double age, double spriteHeight)
        {
            feet = position;
            elapsed = age;
            double enter = Math.Min(1, age / 0.26);
            double exit = Math.Min(1, (Duration - age) / 0.40);
            banner.Opacity = enter * exit;
            SetLeft(banner, Math.Max(10, Math.Min(Width - banner.Width - 10, feet.X - banner.Width / 2)));
            SetTop(banner, Math.Max(7, feet.Y - Math.Max(120, spriteHeight + 63)) + (1 - enter) * 10 - (1 - exit) * 6);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext context)
        {
            double burst = Math.Min(1, elapsed / 1.7);
            if (burst >= 1) return;
            double spread = 1 - (1 - burst) * (1 - burst);
            context.PushOpacity(Math.Sin(Math.PI * burst) * 0.8);
            context.DrawEllipse(null, Ring, new Point(feet.X, feet.Y - 24), 14 + 35 * spread, 3 + 10 * spread);
            context.Pop();
            for (int i = 0; i < 12; i++)
            {
                double phase = (elapsed - i * 0.029) / 1.36;
                if (phase <= 0 || phase >= 1) continue;
                double width = (i % 2 == 0 ? -1 : 1) * (19 + 13 * (i % 4));
                double x = feet.X + width * (0.3 + phase);
                double y = feet.Y - 19 - (30 + 14 * (i % 4)) * Math.Sin(phase * Math.PI * 0.77);
                context.PushOpacity(Math.Sin(Math.PI * phase));
                context.PushTransform(new TranslateTransform(Math.Round(x), Math.Round(y)));
                if (i % 3 == 0) context.DrawGeometry(Rose, null, Heart);
                else
                {
                    context.DrawRectangle(Gold, null, new Rect(-4, -1, 9, 3));
                    context.DrawRectangle(Cream, null, new Rect(-1, -4, 3, 9));
                }
                context.Pop();
                context.Pop();
            }
        }

        private static Brush Ink(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
            brush.Freeze();
            return brush;
        }
    }
}
