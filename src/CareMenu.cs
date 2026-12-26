using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ShinxWidget
{
    internal sealed class CareMenu : Canvas
    {
        private const double ButtonSize = 42;
        private const double Radius = 72;
        private const string NapAccent = "#C9B5FF";
        private static readonly Brush WakeAccent = new SolidColorBrush(Color.FromRgb(255, 214, 129));
        private static readonly Geometry SunIcon = Geometry.Parse(
            "M8,4.4 A3.6,3.6 0 1 1 8,11.6 A3.6,3.6 0 1 1 8,4.4 Z " +
            "M8,1.4 V2.6 M8,13.4 V14.6 M1.4,8 H2.6 M13.4,8 H14.6 " +
            "M3.3,3.3 L4.2,4.2 M11.8,11.8 L12.7,12.7 M3.3,12.7 L4.2,11.8 M11.8,4.2 L12.7,3.3");
        private readonly Button[] actions;
        private double lastHover = -10, lastFrame, openness, reopenAt;
        private bool sleeping, wakeOnly;

        internal event Action<CareAction> Selected;
        internal event Action WorldRequested;
        internal bool IsOpen { get { return openness > 0.15; } }

        internal CareMenu()
        {
            actions = new[] { MakeButton("Feed", "◆", "#FFD681"), MakeButton("Play", "✦", "#95DFFF"),
                MakeButton("Nap", "☾", NapAccent), MakeButton("World", "❋", "#A4E1AB") };
            for (int i = 0; i < actions.Length; i++)
            {
                var action = (CareAction)i;
                var button = actions[i];
                if (i == actions.Length - 1)
                    button.Click += delegate { if (WorldRequested != null) WorldRequested(); };
                else
                    button.Click += delegate
                    {
                        if (Selected != null) Selected(action == CareAction.Nap && sleeping ? CareAction.Wake : action);
                    };
                Children.Add(button);
            }
            Visibility = Visibility.Hidden;
        }

        internal void SetAvailability(bool isSleeping, bool following)
        {
            if (sleeping != isSleeping)
            {
                sleeping = isSleeping;
                var nap = actions[(int)CareAction.Nap];
                if (sleeping)
                {
                    var sun = new Path
                    {
                        Data = SunIcon, Width = 16, Height = 16, Stroke = WakeAccent, StrokeThickness = 1.1,
                        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
                    };
                    SetButtonFace(nap, "Wake", sun, WakeAccent);
                }
                else SetGlyphFace(nap, "Nap", "☾", NapAccent);
            }

            bool showOnlyWake = following && sleeping;
            if (showOnlyWake != wakeOnly)
            {
                wakeOnly = showOnlyWake;
                for (int i = 0; i < actions.Length; i++)
                    actions[i].Visibility = wakeOnly && i != (int)CareAction.Nap ? Visibility.Collapsed : Visibility.Visible;
            }
            if (following && !sleeping) HideImmediately();
        }

        internal void Open(double now)
        {
            lastHover = now;
        }

        internal void Dismiss(double now)
        {
            lastHover = -10;
            reopenAt = now + 0.55;
        }

        internal void HideImmediately()
        {
            lastHover = -10;
            openness = 0;
            Visibility = Visibility.Hidden;
            IsHitTestVisible = false;
        }

        internal void Update(Point pointer, Rect sprite, bool enabled, double now)
        {
            enabled = enabled && now >= reopenAt;
            if (enabled && (sprite.Contains(pointer) || IsOverAction(pointer)))
                lastHover = now;
            bool open = enabled && now - lastHover < 0.46;
            double motion = Math.Max(0, Math.Min(0.05, now - lastFrame));
            lastFrame = now;
            openness = Math.Max(0, Math.Min(1, openness + motion * (open ? 6.0 : -7.0)));
            Visibility = openness > 0 ? Visibility.Visible : Visibility.Hidden;
            IsHitTestVisible = open && openness >= 0.63;
            if (openness == 0) return;
            double eased = 1 - Math.Pow(1 - openness, 3);
            for (int i = 0; i < actions.Length; i++)
            {
                if (actions[i].Visibility != Visibility.Visible) continue;
                double angle = wakeOnly ? 0 : (i - 1.5) * 0.73 * (0.42 + eased * 0.58);
                double distance = 7 + Radius * eased;
                double x = sprite.X + sprite.Width / 2 + Math.Sin(angle) * distance;
                double y = sprite.Y + sprite.Height / 2 + Math.Cos(angle) * distance;
                x = Math.Max(ButtonSize / 2, Math.Min(ActualWidth - ButtonSize / 2, x));
                y = Math.Max(ButtonSize / 2, Math.Min(ActualHeight - ButtonSize / 2, y));
                SetLeft(actions[i], x - ButtonSize / 2);
                SetTop(actions[i], y - ButtonSize / 2);
                actions[i].Opacity = eased;
            }
        }

        private bool IsOverAction(Point pointer)
        {
            if (!IsOpen) return false;
            foreach (var button in actions)
            {
                if (button.Visibility != Visibility.Visible) continue;
                var center = new Point(GetLeft(button) + ButtonSize / 2, GetTop(button) + ButtonSize / 2);
                if ((pointer - center).LengthSquared <= (ButtonSize / 2 + 3) * (ButtonSize / 2 + 3))
                    return true;
            }
            return false;
        }

        private static Button MakeButton(string name, string symbol, string accent)
        {
            var button = new Button
            {
                Width = ButtonSize, Height = ButtonSize, Cursor = System.Windows.Input.Cursors.Hand, Focusable = false,
                Background = new SolidColorBrush(Color.FromRgb(21, 31, 49)),
                BorderThickness = new Thickness(1.25), Foreground = Brushes.White
            };
            SetGlyphFace(button, name, symbol, accent);
            var border = new FrameworkElementFactory(typeof(Border), "Circle");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(ButtonSize / 2));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            var placement = new FrameworkElementFactory(typeof(ContentPresenter));
            placement.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            placement.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(placement);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(45, 66, 96)), "Circle"));
            template.Triggers.Add(hover);
            button.Template = template;
            return button;
        }

        private static void SetGlyphFace(Button button, string name, string symbol, string accent)
        {
            var color = (Brush)new BrushConverter().ConvertFromString(accent);
            var glyph = new TextBlock { Text = symbol, Foreground = color,
                FontSize = 15, LineHeight = 16, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
            SetButtonFace(button, name, glyph, color);
        }

        private static void SetButtonFace(Button button, string name, FrameworkElement icon, Brush accent)
        {
            button.BorderBrush = accent;
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            body.Children.Add(icon);
            body.Children.Add(new TextBlock { Text = name, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center });
            button.Content = body;
        }
    }
}
