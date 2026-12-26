using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ShinxWidget
{
    internal sealed class WorldWindow
    {
        private enum WorldPage { Explore, Dex, AdminDex }

        private sealed class Actor
        {
            internal Visitor Visitor;
            internal Button Button;
            internal Image Image;
            internal Border Label, FriendBadge, ActivityBubble;
            internal TextBlock ActivityText;
            internal Ellipse Selection;
            internal TranslateTransform Lift;
            internal WorldClip Idle, Walk, Sleep;
            internal Point Home, Position, From, Destination;
            internal Size Body;
            internal double AppearedAt;
            internal ShinySparkles Shine;
            internal double ReactUntil, Departure, Arrival, NextMove, NapUntil, SocialStart, SocialUntil;
            internal bool Playing;
            internal Actor Partner;
            internal int Facing;
        }

        private sealed class Bush
        {
            internal TextBlock Label;
            internal Image Fruit;
            internal RotateTransform Sway;
            internal TranslateTransform Bob;
            internal double GatheredAt = -10;
            internal bool Ready;
        }

        private sealed class BerryFlight
        {
            internal Image Image;
            internal Point Start;
            internal Vector Scatter;
            internal Actor Target;
            internal double StartedAt, Duration;
            internal bool NewFriend;
        }

        private sealed class Friendship
        {
            internal Actor Friend;
            internal WorldFriendCelebration Effect;
            internal double StartedAt;
        }

        internal sealed class PouchItem
        {
            internal string Id;
            public string Label { get; set; }
            public string Quantity { get; set; }
            public BitmapSource Picture { get; set; }
        }

        private const int VisitorSlots = 6;
        private static readonly Point[] Bushes = {
            new Point(135, 263), new Point(496, 141), new Point(816, 309)
        };
        private static readonly Point Playground = MeadowArtwork.Playground;
        private static readonly Point[] IslandBushes = {
            new Point(172, 255), new Point(496, 141), new Point(808, 303)
        };
        private static readonly Point[] Props = { Playground, MeadowArtwork.TentSite, MeadowArtwork.CampfireSite };

        private readonly Window window;
        private readonly WorldState state;
        private readonly FocusController focus;
        private readonly DispatcherTimer timer;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Canvas map;
        private readonly ListBox pouch;
        private readonly Button reroll;
        private readonly Random random = new Random();
        private readonly WorldAtmosphere breeze = new WorldAtmosphere();
        private readonly List<Actor> actors = new List<Actor>();
        private readonly List<Bush> bushes = new List<Bush>();
        private readonly List<BerryFlight> flights = new List<BerryFlight>();
        private readonly List<Friendship> friendships = new List<Friendship>();
        private readonly List<Button> clearingButtons = new List<Button>();
        private Visitor selected = WorldCatalog.Lead;
        private IReadOnlyList<Visitor> desktopFriends;
        private int clearing;
        private WorldPage page;
        private bool rebuildingPouch;
        private string berry = "oran";
        private Actor lead;
        private int pendingBush = -1;
        private bool playgroundPending;
        private long lastBushTick = -1;
        private double creditUntil;
        private bool ByOcean { get { return clearing == WorldCatalog.IslandClearing; } }
        private Point[] BushSpots { get { return ByOcean ? IslandBushes : Bushes; } }

        internal event Action Closed;

        internal WorldWindow(WorldState state, FocusController focus)
        {
            this.state = state;
            this.focus = focus;
            desktopFriends = state.DesktopFriends;
            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("ShinxWidget.World.xaml"))
                window = (Window)XamlReader.Load(source);
            window.Icon = SpriteClip.WindowIcon;
            map = Part<Canvas>("Meadow");
            map.Background = Brushes.Transparent;
            map.MouseLeftButtonDown += delegate(object sender, System.Windows.Input.MouseButtonEventArgs e)
            {
                if (e.OriginalSource != map || lead == null) return;
                Point target = e.GetPosition(map);
                if (!FitsHabitat(lead.Visitor, target)) return;
                pendingBush = -1;
                playgroundPending = false;
                MoveLead(target, clock.Elapsed.TotalSeconds);
                e.Handled = true;
            };
            pouch = Part<ListBox>("Pouch");
            pouch.SelectionChanged += delegate
            {
                if (rebuildingPouch) return;
                var choice = pouch.SelectedItem as PouchItem;
                berry = choice != null ? choice.Id : null;
                UpdateGiftButton();
            };
            Part<Image>("HeaderShinx").Source = WorldArtwork.Portrait(WorldCatalog.Lead);
            var names = Part<CheckBox>("ShowPokemonNames");
            names.IsChecked = state.ShowPokemonNames;
            names.Click += delegate { SetNames(names); };
            Part<Button>("Explore").Click += delegate { ShowPage(WorldPage.Explore); };
            Part<Button>("Dex").Click += delegate { ShowPage(WorldPage.Dex); };
            Part<Button>("Gift").Click += delegate { Gift(); };
            Part<Button>("BringFriend").Click += delegate { BringDesktopFriend(); };
            Part<Button>("ReturnFriend").Click += delegate { ChooseFriendToReturn(); };
            Part<Button>("ReturnAllFriends").Click += delegate
            {
                try { state.ReturnAllDesktopFriends(); }
                catch (IOException) { Status("Couldn’t send the friends back to World."); }
                catch (UnauthorizedAccessException) { Status("Couldn’t send the friends back to World."); }
            };
            Part<Button>("Greet").Click += delegate
            {
                var actor = actors.First(item => item.Visitor == selected);
                React(actor, clock.Elapsed.TotalSeconds, 1.5);
                Status(selected.Greeting);
            };
            var buttons = Part<WrapPanel>("ClearingButtons");
            for (int i = 0; i < WorldCatalog.Clearings.Length; i++)
            {
                int index = i;
                var button = new Button { Content = WorldCatalog.Clearings[i], Style = Style("GameButton"),
                    Margin = new Thickness(0, 0, 6, 3), Padding = new Thickness(11, 4, 11, 4) };
                button.Click += delegate { if (clearing != index) Enter(index); };
                clearingButtons.Add(button);
                buttons.Children.Add(button);
            }
            reroll = new Button { Content = "New visitors", Style = Style("GameButton"),
                Margin = new Thickness(6, 0, 0, 3), Padding = new Thickness(11, 4, 11, 4),
                ToolTip = "Look for a different group in this clearing" };
            reroll.Click += delegate { Reroll(false); };
            buttons.Children.Add(reroll);
            Part<Button>("KeepVisitors").Click += delegate { CloseRerollWarning(); };
            Part<Button>("ConfirmReroll").Click += delegate { Reroll(true); };
            window.PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key != System.Windows.Input.Key.Escape) return;
                if (Part<Grid>("RerollWarning").Visibility == Visibility.Visible) CloseRerollWarning();
                else if (page == WorldPage.AdminDex) ShowPage(WorldPage.Explore);
                else return;
                e.Handled = true;
            };

            state.Changed += Refresh;
            timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(32) };
            timer.Tick += Tick;
            window.Closed += delegate
            {
                timer.Stop();
                state.Changed -= Refresh;
                if (Closed != null) Closed();
            };
            Enter(0);
            ShowPage(WorldPage.Explore);
            Refresh();
            timer.Start();
        }

        internal void Show(bool adminDex)
        {
            if (adminDex)
            {
                if (Part<Grid>("RerollWarning").Visibility == Visibility.Visible) CloseRerollWarning();
                ShowPage(WorldPage.AdminDex);
            }
            else if (page == WorldPage.AdminDex) ShowPage(WorldPage.Explore);
            if (!window.IsVisible) window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        private T Part<T>(string name) where T : FrameworkElement { return (T)window.FindName(name); }
        private Brush Ink(string name) { return (Brush)window.Resources[name]; }
        private Style Style(string name) { return (Style)window.Resources[name]; }
        private static Brush Color(string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }

        private void Enter(int index, Visitor invited = null)
        {
            clearing = index;
            selected = WorldCatalog.Lead;
            actors.Clear();
            bushes.Clear();
            flights.Clear();
            friendships.Clear();
            map.Children.Clear();
            pendingBush = -1;
            playgroundPending = false;
            creditUntil = 0;
            Part<TextBlock>("GatherCredit").Text = "";
            lastBushTick = -1;
            var landscape = new Image { Source = MeadowArtwork.Map(clearing), Width = MeadowArtwork.Width,
                Height = MeadowArtwork.Height, Stretch = Stretch.Fill, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(landscape, BitmapScalingMode.NearestNeighbor);
            Panel.SetZIndex(landscape, -2);
            map.Children.Add(landscape);
            Panel.SetZIndex(breeze, -1);
            map.Children.Add(breeze);
            AddPlayground();
            for (int i = 0; i < clearingButtons.Count; i++) Highlight(clearingButtons[i], i == clearing);
            for (int i = 0; i < BushSpots.Length; i++) AddBush(i);
            lead = AddActor(WorldCatalog.Lead, new Point(473, 273));
            foreach (var visitor in WorldCatalog.Encounter(clearing, VisitorSlots, random, IsFriend, invited,
                focus.Settings.ShinyEncounters ? focus.Settings.ShinyDenominator : 0, desktopFriends))
                AddActor(visitor);
            Select(WorldCatalog.Lead);
            Status(ByOcean ? "Meet visitors on the beach and in the shallows. Click a berry bush to send Shinx over." :
                "Click a Pokémon to meet it. Click a berry bush to send Shinx over.");
            Tick(this, EventArgs.Empty);
        }

        private void Reroll(bool confirmed)
        {
            if (pendingBush >= 0 || flights.Count > 0)
            {
                Status("Wait for Shinx to finish with the berries.");
                return;
            }
            var shinies = actors.Where(actor => actor.Visitor.IsShiny).Select(actor => actor.Visitor.DisplayName).ToArray();
            if (!confirmed && shinies.Length > 0)
            {
                string present = String.Join(", ", shinies);
                Part<TextBlock>("RerollMessage").Text = present +
                    (shinies.Length == 1 ? " is in this clearing. " : " are in this clearing. ") +
                    "Refreshing may send them away.";
                Part<Grid>("RerollWarning").Visibility = Visibility.Visible;
                Part<Button>("KeepVisitors").Focus();
                return;
            }
            if (confirmed) CloseRerollWarning();
            Enter(clearing);
        }

        private void CloseRerollWarning()
        {
            Part<Grid>("RerollWarning").Visibility = Visibility.Collapsed;
            reroll.Focus();
        }

        private void AddPlayground()
        {
            var button = new Button { Width = 80, Height = 41, Style = Style("MapButton"),
                ToolTip = "Playground · send Shinx over" };
            button.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Playground");
            Canvas.SetLeft(button, Playground.X - 40);
            Canvas.SetTop(button, Playground.Y - 52);
            Panel.SetZIndex(button, (int)Playground.Y - 26);
            button.Click += delegate
            {
                pendingBush = -1;
                playgroundPending = true;
                Status("Shinx is heading to the playground.");
                double now = clock.Elapsed.TotalSeconds;
                MoveLead(Playground, now);
                if (lead.Arrival <= now) PlayAtPlayground(now);
            };
            map.Children.Add(button);
        }

        private bool IsFriend(Visitor visitor)
        {
            return visitor != WorldCatalog.Lead && state.Bond(visitor) == WorldState.FriendAt;
        }

        private Actor AddActor(Visitor visitor, Point? fixedPosition = null)
        {
            var clips = WorldArtwork.Clips(visitor);
            var body = SpriteSize(clips.Max(clip => clip.Width), clips.Max(clip => clip.Height));
            var position = fixedPosition ?? ChooseSpawn(visitor, body);
            var lift = new TranslateTransform();
            var sprite = clips[0].At(0, 0);
            var size = SpriteSize(sprite.PixelWidth, sprite.PixelHeight);
            var image = new Image { Source = sprite, Width = size.Width, Height = size.Height,
                Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Bottom, RenderTransform = lift,
                Margin = new Thickness(0, 0, 0, 3) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            var shape = new Grid { Width = 84, Height = 53 };
            shape.Children.Add(new Ellipse { Width = 31, Height = 8, Fill = Color("#62304A39"),
                VerticalAlignment = VerticalAlignment.Bottom });
            var selection = new Ellipse { Width = 37, Height = 12, Stroke = Color("#EAF4CE79"), StrokeThickness = 1.5,
                VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Hidden };
            shape.Children.Add(selection);
            shape.Children.Add(image);
            var shine = visitor.IsShiny ? new ShinySparkles { IsHitTestVisible = false } : null;
            if (shine != null) shape.Children.Add(shine);
            var heart = new Border { Width = 17, Height = 17, CornerRadius = new CornerRadius(8),
                Background = Color("#FFF1C4"), HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 9, 8, 0),
                Visibility = IsFriend(visitor) ? Visibility.Visible : Visibility.Hidden, IsHitTestVisible = false,
                Child = new TextBlock { Text = "♥", FontSize = 11, Foreground = Color("#865329"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var activityText = new TextBlock { FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Color("#283E37") };
            var activity = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(5, 0, 5, 1),
                Background = Color("#EBF9E6BD"), HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 0, 0, 0),
                Visibility = Visibility.Hidden, IsHitTestVisible = false, Child = activityText };
            shape.Children.Add(heart);
            shape.Children.Add(activity);
            if (visitor.IsShiny)
                shape.Children.Add(new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(4, 0, 4, 1),
                    Background = Color("#E8473C5B"), HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 1, 0), IsHitTestVisible = false,
                    Child = new TextBlock { Text = "✦", FontSize = 11, Foreground = Ink("Gold") } });
            var tile = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            tile.Children.Add(shape);
            var label = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 1),
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0),
                Child = new TextBlock { Text = visitor.Name, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ink("Paper") } };
            tile.Children.Add(label);
            var button = new Button { Width = shape.Width + 8, Height = shape.Height + 23, Style = Style("MapButton"), Content = tile,
                ToolTip = visitor.DisplayName };
            button.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, visitor.DisplayName);
            double now = clock.Elapsed.TotalSeconds;
            var actor = new Actor { Visitor = visitor, Button = button, Image = image, Label = label, Selection = selection,
                Lift = lift, Idle = clips[0], Walk = clips[1], Sleep = clips[2], FriendBadge = heart,
                ActivityBubble = activity, ActivityText = activityText, Home = position, Position = position, Destination = position,
                Body = body, Shine = shine, AppearedAt = now,
                NextMove = now + 1.1 + actors.Count * 0.9 };
            if (actors.Count > 0 && (actors.Count == 2 || actors.Count == 5))
            {
                actor.NapUntil = now + 5 + random.NextDouble() * 6;
                actor.NextMove = actor.NapUntil + 2;
            }
            button.Click += delegate { Select(visitor); React(actor, clock.Elapsed.TotalSeconds, 0.72); };
            StyleNameplate(actor);
            Place(actor, position);
            actors.Add(actor);
            map.Children.Add(button);
            return actor;
        }

        private static Size SpriteSize(int width, int height)
        {
            return new Size(Math.Min(71, width * 1.95), Math.Min(51, height * 1.95));
        }

        private bool FitsHabitat(Visitor visitor, Point point)
        {
            return !ByOcean || IslandArtwork.OnLand(point) != visitor.OnWater;
        }

        private Point ChooseSpawn(Visitor visitor, Size body)
        {
            var preferred = ByOcean ? (visitor.OnWater ? new Point(104, 195) : new Point(364, 232)) :
                new Point(168, MeadowArtwork.Height - 39);
            double best = Double.NegativeInfinity;
            double left = (ByOcean && visitor.OnWater ? 22 : 139) + body.Width / 2;
            double right = (ByOcean ? 943 : 913) - body.Width / 2;
            double top = ByOcean ? Math.Max(82, body.Height + 37) : Math.Max(100, body.Height + 46);
            double bottom = MeadowArtwork.Height - (ByOcean ? 20 : 29);
            var props = BushSpots.Concat(Props).ToArray();
            for (int attempt = 0; attempt < 105; attempt++)
            {
                var point = new Point(left + random.NextDouble() * (right - left), top + random.NextDouble() * (bottom - top));
                if (!FitsHabitat(visitor, point)) continue;
                var footprint = new Rect(point.X - body.Width / 2, point.Y - body.Height - 17, body.Width, body.Height + 18);
                double distance = props.Min(prop => footprint.IntersectsWith(new Rect(prop.X - 36, prop.Y - 36, 72, 45))
                    ? 0 : (point - prop).Length);
                foreach (var actor in actors)
                {
                    var offset = point - actor.Position;
                    double horizontal = Math.Max(0, Math.Abs(offset.X) - (body.Width + actor.Body.Width) * 0.3);
                    double vertical = Math.Max(0, Math.Abs(offset.Y) - Math.Max(body.Height, actor.Body.Height) * 0.45);
                    distance = Math.Min(distance, Math.Sqrt(horizontal * horizontal + vertical * vertical));
                }
                if (distance >= 47) return point;
                if (distance > best)
                {
                    best = distance;
                    preferred = point;
                }
            }
            return preferred;
        }

        private void AddBush(int index)
        {
            string fruit = state.BerryAt(clearing, index);
            var sway = new RotateTransform();
            var bob = new TranslateTransform();
            var plant = new Canvas { Width = 48, Height = 32 };
            plant.RenderTransformOrigin = new Point(0.52, 0.89);
            plant.RenderTransform = sway;
            BushPart(plant, 1, 22, 46, 9, "#2A5545");
            BushPart(plant, 5, 10, 38, 17, "#285D47");
            BushPart(plant, 11, 4, 26, 23, "#468052");
            BushPart(plant, 7, 15, 17, 9, "#608F50");
            BushPart(plant, 19, 7, 15, 6, "#78A15B");
            var icon = new Image { Source = WorldArtwork.Berry(fruit), Width = 23, Height = 23, RenderTransform = bob };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.NearestNeighbor);
            Canvas.SetLeft(icon, 20);
            Canvas.SetTop(icon, 6);
            plant.Children.Add(icon);
            var title = new TextBlock { Text = WorldCatalog.BerryName(fruit), Foreground = Ink("Paper"), FontSize = 10, FontWeight = FontWeights.SemiBold };
            var group = new StackPanel();
            group.Children.Add(plant);
            group.Children.Add(new Border { Background = Color("#CE263F32"), CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1), HorizontalAlignment = HorizontalAlignment.Center, Child = title });
            var button = new Button { Content = group, Width = 74, Height = 58, Style = Style("MapButton") };
            button.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Pick " + WorldCatalog.BerryName(fruit) + " berries");
            button.Click += delegate { Forage(index, fruit); };
            Point spot = BushSpots[index];
            Canvas.SetLeft(button, spot.X - button.Width / 2);
            Canvas.SetTop(button, spot.Y - button.Height);
            Panel.SetZIndex(button, (int)spot.Y);
            map.Children.Add(button);
            bushes.Add(new Bush { Label = title, Fruit = icon, Sway = sway, Bob = bob });
        }

        private static void BushPart(Canvas bush, int x, int y, int width, int height, string color)
        {
            var part = new Rectangle { Width = width, Height = height, Fill = Color(color) };
            Canvas.SetLeft(part, x);
            Canvas.SetTop(part, y);
            bush.Children.Add(part);
        }

        private void Select(Visitor visitor)
        {
            selected = visitor;
            foreach (var actor in actors) StyleNameplate(actor);
            ApplyNames();
            Part<Image>("Portrait").Source = WorldArtwork.Portrait(visitor);
            UpdateVisitor();
        }

        private void StyleNameplate(Actor actor)
        {
            bool active = actor.Visitor == selected;
            actor.Label.Background = active ? Color("#EC655333") : Color("#D8243D33");
            actor.Selection.Visibility = active ? Visibility.Visible : Visibility.Hidden;
        }

        private void SetNames(CheckBox names)
        {
            try { state.SetShowPokemonNames(names.IsChecked == true); }
            catch (IOException) { NamePreferenceError(names); }
            catch (UnauthorizedAccessException) { NamePreferenceError(names); }
        }

        private void NamePreferenceError(CheckBox names)
        {
            names.IsChecked = state.ShowPokemonNames;
            Status("Couldn’t save the name preference.");
        }

        private void ApplyNames()
        {
            bool visible = state.ShowPokemonNames;
            foreach (var actor in actors)
            {
                actor.Label.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
                actor.Button.ToolTip = visible ? actor.Visitor.DisplayName : null;
            }
        }

        private void UpdateVisitor()
        {
            int bond = state.Bond(selected);
            bool isLead = selected == WorldCatalog.Lead;
            Part<TextBlock>("VisitorName").Text = selected.Name;
            string rarity = selected.Rarity == EncounterRarity.Common ? "Meadow visitor" : selected.Rarity + " visitor";
            string form = selected.IsShiny ? "Shiny · " : "";
            Part<TextBlock>("VisitorStatus").Text = isLead ? "Your companion" : form + (IsFriend(selected) ? "Friend" : rarity);
            Part<TextBlock>("VisitorFact").Text = isLead ? focus.CareSummary : "Favorite berry · " + WorldCatalog.BerryName(selected.Favorite);
            var pips = Part<UniformGrid>("BondPips");
            var bondText = Part<TextBlock>("BondText");
            pips.Visibility = bondText.Visibility = isLead ? Visibility.Collapsed : Visibility.Visible;
            bondText.Text = "Friendship   " + bond + " / " + WorldState.FriendAt;
            pips.Children.Clear();
            if (!isLead)
                for (int i = 0; i < WorldState.FriendAt; i++)
                    pips.Children.Add(new Border { Margin = new Thickness(0, 0, 5, 0), CornerRadius = new CornerRadius(3),
                        Background = i < bond ? Ink("Gold") : Ink("Edge") });
            UpdateGiftButton();
            UpdateCompanionControls();
        }

        private void UpdateCompanionControls()
        {
            var bring = Part<Button>("BringFriend");
            bool canBring = IsFriend(selected) && !desktopFriends.Contains(selected);
            bring.Visibility = canBring ? Visibility.Visible : Visibility.Collapsed;
            bring.IsEnabled = canBring && !flights.Any(flight => flight.Target != null && flight.Target.Visitor == selected && flight.NewFriend) &&
                !friendships.Any(friendship => friendship.Friend.Visitor == selected);
            var returnFriend = Part<Button>("ReturnFriend");
            returnFriend.Visibility = desktopFriends.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            returnFriend.Content = desktopFriends.Count > 1 ? "Return a friend to World" : "Return friend to World";
            Part<Button>("ReturnAllFriends").Visibility = desktopFriends.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            var summary = Part<TextBlock>("DesktopFriendName");
            summary.Text = desktopFriends.Count == 0 ? "" : (desktopFriends.Count == 1
                ? desktopFriends[0].DisplayName + " on desktop" : desktopFriends.Count + " Pokémon on desktop");
            summary.ToolTip = desktopFriends.Count > 1 ? String.Join(", ", desktopFriends.Select(visitor => visitor.DisplayName)) : null;
        }

        private void BringDesktopFriend()
        {
            if (!Part<Button>("BringFriend").IsEnabled) return;
            try
            {
                state.InviteDesktopFriend(selected);
            }
            catch (IOException) { Status("Couldn’t save your desktop friend."); }
            catch (UnauthorizedAccessException) { Status("Couldn’t save your desktop friend."); }
        }

        private void ChooseFriendToReturn()
        {
            if (desktopFriends.Count == 0) return;
            if (desktopFriends.Count == 1)
            {
                ReturnDesktopFriend(desktopFriends[0]);
                return;
            }
            var menu = new ContextMenu { PlacementTarget = Part<Button>("ReturnFriend"), Placement = PlacementMode.Bottom };
            foreach (var visitor in desktopFriends)
            {
                var item = new MenuItem { Header = visitor.DisplayName };
                item.Click += delegate { ReturnDesktopFriend(visitor); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        private void ReturnDesktopFriend(Visitor visitor)
        {
            try { state.ReturnDesktopFriend(visitor); }
            catch (IOException) { Status("Couldn’t send the friend back to World."); }
            catch (UnauthorizedAccessException) { Status("Couldn’t send the friend back to World."); }
        }

        private void SyncDesktopFriends()
        {
            var current = state.DesktopFriends;
            if (current.SequenceEqual(desktopFriends)) return;
            var joined = current.Except(desktopFriends).ToArray();
            var returned = desktopFriends.Except(current).ToArray();
            desktopFriends = current;

            foreach (var leaving in actors.Where(actor => joined.Any(visitor => visitor.Id == actor.Visitor.Id)).ToArray())
            {
                Wake(leaving);
                foreach (var flight in flights.Where(item => item.Target == leaving).ToArray())
                {
                    map.Children.Remove(flight.Image);
                    flights.Remove(flight);
                }
                foreach (var friendship in friendships.Where(item => item.Friend == leaving).ToArray())
                {
                    map.Children.Remove(friendship.Effect);
                    friendships.Remove(friendship);
                }
                map.Children.Remove(leaving.Button);
                actors.Remove(leaving);
                if (selected == leaving.Visitor) Select(WorldCatalog.Lead);
            }
            foreach (var visitor in returned)
            {
                if (IsFriend(visitor) && visitor.Clearing == clearing && actors.Count <= VisitorSlots &&
                    !current.Any(entry => entry.Id == visitor.Id) && !actors.Any(actor => actor.Visitor.Id == visitor.Id))
                    AddActor(visitor);
            }
            if (joined.Length > 0) Status(joined[0].DisplayName + " joined Shinx on your desktop.");
            else if (returned.Length > 1) Status("All desktop friends went back to World.");
            else if (returned.Length == 1)
                Status(returned[0].DisplayName + " went back to " + WorldCatalog.Clearings[returned[0].Clearing] + ".");
        }

        private void UpdateGiftButton()
        {
            var button = Part<Button>("Gift");
            button.IsEnabled = state.Count(berry) > 0;
            button.Content = selected == WorldCatalog.Lead ? "Feed Shinx" :
                (state.Bond(selected) == WorldState.FriendAt ? "Share berry" : "Offer berry");
        }

        private void Gift()
        {
            string fruit = berry;
            if (state.Count(fruit) == 0) return;
            var visitor = selected;
            bool befriended = false;
            try
            {
                if (visitor == WorldCatalog.Lead)
                {
                    if (!focus.Feed(fruit))
                    {
                        Status(focus.CareFeedback);
                        return;
                    }
                    Status(focus.CareFeedback);
                }
                else
                {
                    befriended = state.Gift(visitor, fruit);
                    Status(befriended ? visitor.DisplayName + " is your friend and joined your Pokédex!" :
                        visitor.DisplayName + (fruit == visitor.Favorite ? " loved the " : " enjoyed the ") + WorldCatalog.BerryName(fruit) + " Berry.");
                }
                UpdateVisitor();
                StartFlight(fruit, new Point(MeadowArtwork.Width * 0.60, MeadowArtwork.Height - 6),
                    new Vector(), actors.First(actor => actor.Visitor == visitor), clock.Elapsed.TotalSeconds, 0.64, befriended);
                UpdateCompanionControls();
            }
            catch (IOException) { Status("Couldn’t save the berry gift."); }
            catch (UnauthorizedAccessException) { Status("Couldn’t save the berry gift."); }
        }

        private void Forage(int bush, string fruit)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            int wait = state.WaitForBush(clearing, bush, now);
            if (wait > 0)
            {
                Status("This bush has more berries in " + wait + " seconds.");
                return;
            }
            pendingBush = bush;
            playgroundPending = false;
            Status("Shinx is heading to the " + WorldCatalog.BerryName(fruit) + " bush.");
            MoveLead(BushSpots[bush] + new Vector(0, 12), clock.Elapsed.TotalSeconds);
        }

        private void Gather(int bush, double now)
        {
            string fruit = state.BerryAt(clearing, bush);
            try
            {
                int picked = state.Forage(clearing, bush, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                Status(picked > 0 ? "Picked " + picked + " " + WorldCatalog.BerryName(fruit) + " Berries." :
                    "The pouch is full for that berry.");
                lastBushTick = -1;
                if (picked == 0) return;
                var shrub = bushes[bush];
                shrub.GatheredAt = now;
                React(lead, now, 0.82);
                for (int i = 0; i < picked; i++)
                {
                    double angle = -1.05 + i * 0.90;
                    var scatter = new Vector(Math.Sin(angle) * 56, -20 - Math.Cos(angle) * 17);
                    StartFlight(fruit, BushSpots[bush] + new Vector(0, -29), scatter, null,
                        now + 0.085 * i, 0.86 + 0.08 * i);
                }
                Part<TextBlock>("GatherCredit").Text = "+" + picked + " " + WorldCatalog.BerryName(fruit);
                creditUntil = now + 2.2;
            }
            catch (IOException) { Status("Couldn’t save the berries you picked."); }
            catch (UnauthorizedAccessException) { Status("Couldn’t save the berries you picked."); }
        }

        private void Refresh()
        {
            SyncDesktopFriends();
            rebuildingPouch = true;
            var items = WorldCatalog.Berries.Select(item => new PouchItem { Id = item.Id,
                Label = item.Name, Quantity = "×" + state.Count(item.Id), Picture = WorldArtwork.Berry(item.Id) }).ToArray();
            pouch.ItemsSource = items;
            pouch.SelectedItem = items.FirstOrDefault(item => item.Id == berry) ?? items[0];
            rebuildingPouch = false;
            berry = ((PouchItem)pouch.SelectedItem).Id;
            Part<TextBlock>("FriendCount").Text = state.FriendCount + " / " + WorldCatalog.Visitors.Length + " friends";
            foreach (var actor in actors)
                actor.FriendBadge.Visibility = IsFriend(actor.Visitor) ? Visibility.Visible : Visibility.Hidden;
            ApplyNames();
            UpdateVisitor();
            if (page != WorldPage.Explore) FillDex();
        }

        private void ShowPage(WorldPage next)
        {
            page = next;
            bool open = page != WorldPage.Explore;
            Part<Grid>("Explorer").Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            Part<Border>("DexPage").Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Highlight(Part<Button>("Explore"), !open);
            Highlight(Part<Button>("Dex"), page == WorldPage.Dex);
            if (open)
            {
                bool admin = page == WorldPage.AdminDex;
                Part<TextBlock>("DexHeading").Text = admin ? "Admin Pokédex" : "Pokédex";
                Part<TextBlock>("DexHint").Text = admin ? "Choose a form to invite to your desktop." : "The friends you’ve made in the meadow.";
                FillDex();
                Status(admin ? "" : "Offer favorite berries to build friendship faster.");
            }
            else
                Status("Click a Pokémon to meet it. Click a berry bush to send Shinx over.");
        }

        private void FillDex()
        {
            var entries = Part<WrapPanel>("DexEntries");
            entries.Children.Clear();
            bool admin = page == WorldPage.AdminDex;
            foreach (var visitor in WorldCatalog.Visitors.Concat(new[] { WorldCatalog.Lead })
                .OrderBy(entry => entry.Id, StringComparer.Ordinal))
            {
                bool companion = visitor == WorldCatalog.Lead;
                bool standard = admin || companion || IsFriend(visitor);
                bool shiny = !companion && (admin || IsFriend(visitor.ShinyForm));
                bool known = standard || shiny;
                var card = new StackPanel { Width = 118, Height = 141 };
                if (!admin || companion) card.Children.Add(DexPicture(standard ? visitor : (shiny ? visitor.ShinyForm : null)));
                card.Children.Add(DexText(visitor.DexNumber, known ? Ink("Gold") : Ink("Muted"), 10));
                card.Children.Add(DexText(known ? visitor.Name : "???", Ink("Paper"), 13));
                card.Children.Add(DexText(companion ? "Companion" :
                    WorldCatalog.Clearings[visitor.Clearing], Ink("Muted"), 10));
                if (admin && !companion)
                {
                    var forms = new UniformGrid { Columns = 2, Margin = new Thickness(0, 5, 0, 0) };
                    forms.Children.Add(AdminDexForm(visitor, "Standard"));
                    forms.Children.Add(AdminDexForm(visitor.ShinyForm, "✦ Shiny"));
                    card.Children.Add(forms);
                }
                else
                {
                    if (standard) card.Children.Add(DexVisit(visitor, companion ? "Visit Shinx" : "Standard friend"));
                    if (shiny) card.Children.Add(DexVisit(visitor.ShinyForm, "✦ Shiny friend"));
                }
                entries.Children.Add(new Border { Background = known ? Color("#294439") : Color("#213330"), BorderBrush = Ink("Edge"),
                    BorderThickness = new Thickness(1), Padding = new Thickness(7, 7, 7, 3),
                    CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 8, 9), Child = card });
            }
        }

        private Border DexPicture(Visitor visitor)
        {
            var picture = new Border { Width = 54, Height = 49, CornerRadius = new CornerRadius(9),
                Background = visitor == null ? Color("#273937") : Color("#2E5044"), Margin = new Thickness(0, 0, 0, 5) };
            if (visitor == null)
                picture.Child = new TextBlock { Text = "?", FontSize = 24, Foreground = Ink("Muted"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            else
            {
                var sprite = new Image { Source = WorldArtwork.Portrait(visitor), Width = 39, Height = 35 };
                RenderOptions.SetBitmapScalingMode(sprite, BitmapScalingMode.NearestNeighbor);
                picture.Child = sprite;
            }
            return picture;
        }

        private StackPanel AdminDexForm(Visitor visitor, string caption)
        {
            bool onDesktop = desktopFriends.Contains(visitor);
            var form = new StackPanel { Margin = new Thickness(2, 0, 2, 0) };
            form.Children.Add(DexPicture(visitor));
            var invite = new Button
            {
                Content = onDesktop ? "On PC" : caption,
                Style = Style("GameButton"), FontSize = 10, Padding = new Thickness(3, 1, 3, 1), IsEnabled = !onDesktop,
                ToolTip = "Invite " + visitor.DisplayName + " to your desktop"
            };
            System.Windows.Automation.AutomationProperties.SetName(invite, (onDesktop ? "On desktop: " : "Invite ") + visitor.DisplayName);
            invite.Click += delegate
            {
                if (page != WorldPage.AdminDex) return;
                try { state.InviteDesktopFriend(visitor, inviteGuest: true); }
                catch (IOException) { Status("Couldn’t save your desktop guest."); }
                catch (UnauthorizedAccessException) { Status("Couldn’t save your desktop guest."); }
            };
            form.Children.Add(invite);
            return form;
        }

        private Button DexVisit(Visitor entry, string caption)
        {
            bool onDesktop = desktopFriends.Contains(entry);
            var button = new Button { Content = onDesktop ? caption + " · on PC" : caption,
                Style = Style("GameButton"), Padding = new Thickness(3, 1, 3, 1), FontSize = 10,
                Margin = new Thickness(0, 2, 0, 0), IsEnabled = !onDesktop,
                ToolTip = onDesktop ? "Return " + entry.DisplayName + " to World to visit this entry." : "Visit " + entry.DisplayName };
            button.Click += delegate
            {
                ShowPage(WorldPage.Explore);
                if (entry.Clearing >= 0 && (entry.Clearing != clearing || !actors.Any(actor => actor.Visitor == entry)))
                    Enter(entry.Clearing, entry);
                Select(entry);
            };
            return button;
        }

        private static TextBlock DexText(string text, Brush foreground, double size)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = foreground,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 2) };
        }

        private void Highlight(Button button, bool active)
        {
            button.Background = active ? Ink("Gold") : Color("#2D453D");
            button.Foreground = active ? Color("#252D23") : Ink("Paper");
        }

        private void StartFlight(string fruit, Point start, Vector scatter, Actor target, double startedAt, double duration,
            bool newFriend = false)
        {
            var image = new Image { Source = WorldArtwork.Berry(fruit), Width = 28, Height = 28, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            Panel.SetZIndex(image, 1000);
            Canvas.SetLeft(image, start.X - 14);
            Canvas.SetTop(image, start.Y - 14);
            map.Children.Add(image);
            flights.Add(new BerryFlight { Image = image, Start = start, Scatter = scatter, Target = target,
                StartedAt = startedAt, Duration = duration, NewFriend = newFriend });
        }

        private void UpdateFlights(double now)
        {
            for (int i = flights.Count - 1; i >= 0; i--)
            {
                var flight = flights[i];
                double p = (now - flight.StartedAt) / flight.Duration;
                flight.Image.Opacity = p < 0 ? 0 : Math.Min(1, Math.Max(0, (1 - p) / 0.14));
                if (p < 0) continue;
                if (p >= 1)
                {
                    map.Children.Remove(flight.Image);
                    flights.RemoveAt(i);
                    if (flight.Target != null) React(flight.Target, now, flight.NewFriend ? 2.3 : 1.55);
                    if (flight.NewFriend)
                    {
                        var effect = new WorldFriendCelebration(flight.Target.Visitor.DisplayName);
                        Panel.SetZIndex(effect, 1100);
                        map.Children.Add(effect);
                        friendships.Add(new Friendship { Effect = effect, Friend = flight.Target, StartedAt = now });
                    }
                    continue;
                }
                Point landing = flight.Target == null ? new Point(MeadowArtwork.Width * 0.59, MeadowArtwork.Height - 3) :
                    flight.Target.Position + new Vector(0, -35);
                Point at;
                if (flight.Target != null)
                    at = flight.Start + (landing - flight.Start) * p + new Vector(0, -65 * Math.Sin(Math.PI * p));
                else if (p < 0.38)
                    at = flight.Start + flight.Scatter * (p / 0.38) + new Vector(0, -25 * Math.Sin(Math.PI * p / 0.38));
                else
                {
                    var scattered = flight.Start + flight.Scatter;
                    double pickup = (p - 0.38) / 0.62;
                    at = scattered + (landing - scattered) * pickup + new Vector(0, -32 * Math.Sin(Math.PI * pickup));
                }
                Canvas.SetLeft(flight.Image, at.X - 14);
                Canvas.SetTop(flight.Image, at.Y - 14);
            }
        }

        private void UpdateFriendships(double now)
        {
            for (int i = friendships.Count - 1; i >= 0; i--)
            {
                var friendship = friendships[i];
                double age = now - friendship.StartedAt;
                if (age < WorldFriendCelebration.Duration)
                    friendship.Effect.Update(friendship.Friend.Position, age);
                else
                {
                    map.Children.Remove(friendship.Effect);
                    friendships.RemoveAt(i);
                    UpdateCompanionControls();
                }
            }
        }

        private void MoveLead(Point target, double now)
        {
            target.X = Math.Max(111, Math.Min(MeadowArtwork.Width - 41, target.X));
            target.Y = Math.Max(82, Math.Min(MeadowArtwork.Height - 22, target.Y));
            lead.Home = target;
            Wake(lead);
            lead.ReactUntil = 0;
            WalkTo(lead, target, now, 146);
            lead.NextMove = lead.Arrival + 4.5;
            if (lead.Arrival <= now && pendingBush >= 0)
            {
                int bush = pendingBush;
                pendingBush = -1;
                Gather(bush, now);
            }
        }

        private static void WalkTo(Actor actor, Point target, double now, double speed)
        {
            actor.From = actor.Position;
            actor.Destination = target;
            actor.Departure = now;
            var heading = target - actor.From;
            actor.Arrival = now + (heading.Length < 3 ? 0 : Math.Max(0.22, heading.Length / speed));
            Face(actor, heading);
        }

        private static void Face(Actor actor, Vector heading)
        {
            if (heading.LengthSquared >= 4)
                actor.Facing = ((int)Math.Round(Math.Atan2(heading.X, heading.Y) * 4 / Math.PI) + 8) % 8;
        }

        private static void Wake(Actor actor)
        {
            actor.NapUntil = actor.SocialUntil = 0;
            if (actor.Partner == null) return;
            actor.Partner.SocialUntil = 0;
            actor.Partner.Partner = null;
            actor.Partner = null;
        }

        private void React(Actor actor, double now, double duration)
        {
            actor.ReactUntil = now + duration;
            if (actor == lead && pendingBush >= 0) return;
            if (actor == lead) playgroundPending = false;
            Wake(actor);
            actor.Arrival = actor.Departure = now;
            actor.Destination = actor.Position;
            actor.NextMove = actor.ReactUntil + 2.5;
        }

        private void PlayAtPlayground(double now)
        {
            playgroundPending = false;
            if (!TrySocial(lead, now, true)) StartSocial(lead, null, now, true);
            Status("Shinx is playing at the playground.");
        }

        private bool TrySocial(Actor actor, double now, bool play)
        {
            var friend = actors.Where(other => other != actor && other != lead && now >= other.Arrival &&
                    now >= other.NapUntil && now >= other.SocialUntil && now >= other.ReactUntil)
                .Where(other => (other.Position - actor.Position).Length <= 128)
                .OrderBy(other => (other.Position - actor.Position).LengthSquared).FirstOrDefault();
            if (friend == null) return false;
            StartSocial(actor, friend, now, play);
            return true;
        }

        private void StartSocial(Actor actor, Actor partner, double now, bool play)
        {
            Wake(actor);
            actor.SocialStart = now;
            actor.SocialUntil = now + 3.1 + random.NextDouble() * 2.1;
            actor.NextMove = actor.SocialUntil + 2.0;
            actor.Playing = play;
            actor.Partner = partner;
            if (partner == null) return;
            Wake(partner);
            partner.SocialStart = now;
            partner.SocialUntil = actor.SocialUntil;
            partner.NextMove = actor.SocialUntil + 2.7;
            partner.Playing = play;
            partner.Partner = actor;
            var direction = partner.Position - actor.Position;
            Face(actor, direction);
            Face(partner, -direction);
        }

        private void Wander(Actor actor, double now)
        {
            Wake(actor);
            double choice = random.NextDouble();
            if (choice < 0.24)
            {
                actor.NapUntil = now + 6 + random.NextDouble() * 7;
                actor.NextMove = actor.NapUntil + 2 + random.NextDouble() * 3;
                return;
            }
            if (choice < 0.47 && TrySocial(actor, now, choice < 0.34)) return;
            bool nearPlayground = (actor.Position - Playground).Length < 108;
            if (nearPlayground && choice >= 0.47 && choice < 0.61 &&
                (actor.Position - Playground).Length < 58)
            {
                StartSocial(actor, null, now, true);
                return;
            }
            if (choice > 0.82)
            {
                actor.NextMove = now + 3.2 + random.NextDouble() * 4;
                return;
            }
            for (int attempt = 0; attempt < 10; attempt++)
            {
                double angle = random.NextDouble() * 2 * Math.PI;
                double distance = 21 + random.NextDouble() * 29;
                var point = actor.Position + new Vector(Math.Cos(angle) * distance, Math.Sin(angle) * distance * 0.68);
                if ((point - actor.Home).Length > 67) continue;
                double margin = Math.Max(52, actor.Body.Width / 2 + 7);
                double left = ByOcean && actor.Visitor.OnWater ? margin : Math.Max(114, margin + 49);
                if (point.X < left || point.X > MeadowArtwork.Width - margin ||
                    point.Y < Math.Max(84, actor.Body.Height + 24) ||
                    point.Y > MeadowArtwork.Height - 26) continue;
                if (!FitsHabitat(actor.Visitor, point) ||
                    !FitsHabitat(actor.Visitor, actor.Position + (point - actor.Position) * 0.5)) continue;
                if (actors.Any(other => other != actor && ((other.Position - point).LengthSquared < 33 * 33 ||
                    (other.Destination - point).LengthSquared < 34 * 34))) continue;
                if (BushSpots.Any(bush => (bush - point).LengthSquared < 29 * 29)) continue;
                WalkTo(actor, point, now, 20 + random.NextDouble() * 8);
                actor.NextMove = actor.Arrival + 3.8 + random.NextDouble() * 4.8;
                return;
            }
            actor.NextMove = now + 2 + random.NextDouble() * 2;
        }

        private void UpdateActor(Actor actor, int index, double now)
        {
            if (actor.Arrival > actor.Departure && now >= actor.Arrival)
            {
                actor.Position = actor.Destination;
                actor.Departure = actor.Arrival;
                if (actor == lead && pendingBush >= 0)
                {
                    int bush = pendingBush;
                    pendingBush = -1;
                    Gather(bush, now);
                }
                else if (actor == lead && playgroundPending) PlayAtPlayground(now);
            }
            bool moving = now < actor.Arrival;
            if (!moving && now >= actor.NextMove && now >= actor.ReactUntil && !(actor == lead && pendingBush >= 0))
            {
                Wander(actor, now);
                moving = now < actor.Arrival;
            }
            if (moving)
            {
                double t = (now - actor.Departure) / (actor.Arrival - actor.Departure);
                actor.Position = actor.From + (actor.Destination - actor.From) * (t * t * (3 - 2 * t));
            }
            bool napping = !moving && now < actor.NapUntil;
            bool social = !moving && now < actor.SocialUntil;
            var sheet = moving ? actor.Walk : (napping ? actor.Sleep : actor.Idle);
            double pace = moving && (actor.Destination - actor.From).Length > (actor.Arrival - actor.Departure) * 53 ? 0.94 : 0.62;
            double age = moving ? (now - actor.Departure) * pace : now + index * 0.79;
            var sprite = sheet.At(actor.Facing, age);
            if (actor.Image.Source != sprite)
            {
                actor.Image.Source = sprite;
                var size = SpriteSize(sprite.PixelWidth, sprite.PixelHeight);
                actor.Image.Width = size.Width;
                actor.Image.Height = size.Height;
            }
            double hop = !moving && now < actor.ReactUntil ? Math.Max(0, Math.Sin((actor.ReactUntil - now) * 14)) * 9 : 0;
            double playPhase = (now - actor.SocialStart + index * 0.21) % 1.45;
            if (social && actor.Playing && playPhase < 0.41)
                hop = Math.Sin(playPhase / 0.41 * Math.PI) * 5;
            actor.ActivityBubble.Visibility = napping || social ? Visibility.Visible : Visibility.Hidden;
            if (napping) actor.ActivityText.Text = Math.Sin(now * 1.7 + index) > 0 ? "z" : "zZ";
            if (social) actor.ActivityText.Text = actor.Playing ? "♪" :
                ((int)((now - actor.SocialStart) * 2 + index) % 2 == 0 ? "…" : "··");
            actor.Lift.Y = -Math.Round(hop);
            if (actor.Shine != null)
                actor.Shine.Update(actor.Image.Width, actor.Image.Height, actor.Lift.Y, now - actor.AppearedAt);
            Place(actor, actor.Position);
        }

        private void Tick(object sender, EventArgs e)
        {
            if (page != WorldPage.Explore || window.WindowState == WindowState.Minimized) return;
            double now = clock.Elapsed.TotalSeconds;
            long wall = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (wall != lastBushTick)
            {
                lastBushTick = wall;
                if (selected == WorldCatalog.Lead) Part<TextBlock>("VisitorFact").Text = focus.CareSummary;
                for (int i = 0; i < bushes.Count; i++)
                {
                    int wait = state.WaitForBush(clearing, i, wall);
                    var bush = bushes[i];
                    bush.Ready = wait == 0;
                    bush.Label.Text = bush.Ready ? WorldCatalog.BerryName(state.BerryAt(clearing, i)) : wait + "s";
                }
            }
            if (creditUntil > 0 && now >= creditUntil)
            {
                Part<TextBlock>("GatherCredit").Text = "";
                creditUntil = 0;
            }
            for (int i = 0; i < bushes.Count; i++)
            {
                var bush = bushes[i];
                double elapsed = now - bush.GatheredAt;
                double shake = elapsed < 0.6 ? Math.Cos(elapsed * 30) * (1 - elapsed / 0.6) * 14 : 0;
                bush.Sway.Angle = Math.Sin(now * 2.4 + i * 2.3) * 4 + shake;
                bush.Bob.Y = bush.Ready ? -2 - Math.Sin(now * 3.7 + i * 1.8) * 2.5 : 2;
                bush.Fruit.Opacity = bush.Ready ? 1 : Math.Max(0, 1 - elapsed * 5);
            }
            for (int i = 0; i < actors.Count; i++)
                UpdateActor(actors[i], i, now);
            breeze.Update(now, actors.Any(actor => actor.Playing && actor.SocialUntil > now &&
                (actor.Position - Playground).Length < 64), ByOcean);
            UpdateFlights(now);
            UpdateFriendships(now);
        }

        private static void Place(Actor actor, Point at)
        {
            actor.Position = at;
            Canvas.SetLeft(actor.Button, at.X - actor.Button.Width / 2);
            Canvas.SetTop(actor.Button, at.Y - actor.Button.Height);
            Panel.SetZIndex(actor.Button, (int)at.Y + 1);
        }

        private void Status(string message)
        {
            Part<TextBlock>("WorldStatus").Text = message;
        }
    }
}
