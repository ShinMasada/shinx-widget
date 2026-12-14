using System;
using System.Windows;
using System.Windows.Media;

namespace ShinxWidget
{
    internal sealed class ShinySparkles : FrameworkElement
    {
        private static readonly Geometry Diamond = MakeDiamond();
        private static readonly Brush Aqua = Ink(163, 242, 255);
        private static readonly Brush Gold = Ink(255, 229, 126);
        private static readonly Brush Core = Ink(255, 255, 238);
        private static readonly Brush Halo = MakeHalo();
        private Point center;
        private double width, height, age;
        private bool showing;

        internal void Update(double frameWidth, double frameHeight, double lift, double age)
        {
            var nextCenter = new Point(ActualWidth / 2, ActualHeight - 3 - frameHeight / 2 + lift);
            bool active = InBurst(age);
            if (!active && !showing) return;
            center = nextCenter;
            width = frameWidth;
            height = frameHeight;
            this.age = age;
            showing = active;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext context)
        {
            Draw(context, center, width, height, age);
        }

        internal static bool InBurst(double age)
        {
            return age >= 0 && (age < 1.65 || age >= 3.9 && (age - 3.9) % 5.4 < 1.08);
        }

        internal static void Draw(DrawingContext context, Point center, double width, double height, double age)
        {
            if (!InBurst(age)) return;
            bool arrival = age < 1.65;
            double elapsed = arrival ? age : (age - 3.9) % 5.4;
            int count = arrival ? 11 : 4;
            for (int i = 0; i < count; i++)
            {
                double phase = (elapsed - i * (arrival ? 0.045 : 0.11)) / (arrival ? 1.07 : 0.66);
                if (phase <= 0 || phase >= 1) continue;
                double angle = i * 2.399 + (arrival ? 0 : 2.4);
                double radius = 0.68 + phase * 0.44;
                var at = new Point(center.X + Math.Cos(angle) * (width * 0.46 + 14) * radius,
                    center.Y + Math.Sin(angle) * (height * 0.51 + 10) * radius - 7 * phase);
                double opacity = Math.Sin(Math.PI * phase);
                double size = (i % 3 == 0 ? 10 : 6) * Math.Sqrt(opacity) * (arrival ? 1.15 : 0.7);
                context.PushOpacity(opacity * (arrival ? 0.95 : 0.76));
                context.DrawEllipse(Halo, null, at, size * 1.8, size * 1.8);
                context.PushTransform(new MatrixTransform(size, 0, 0, size, at.X, at.Y));
                context.DrawGeometry(i % 3 == 0 ? Gold : Aqua, null, Diamond);
                context.DrawEllipse(Core, null, new Point(), 0.18, 0.18);
                context.Pop();
                context.Pop();
            }
        }

        private static Geometry MakeDiamond()
        {
            var geometry = Geometry.Parse("M 0,-1 L .23,-.23 1,0 .23,.23 0,1 -.23,.23 -1,0 -.23,-.23 Z");
            geometry.Freeze();
            return geometry;
        }

        private static Brush MakeHalo()
        {
            var halo = new RadialGradientBrush(Color.FromArgb(162, 150, 232, 248), Color.FromArgb(0, 150, 232, 248));
            halo.Freeze();
            return halo;
        }

        private static Brush Ink(byte red, byte green, byte blue)
        {
            var ink = new SolidColorBrush(Color.FromRgb(red, green, blue));
            ink.Freeze();
            return ink;
        }
    }
}
