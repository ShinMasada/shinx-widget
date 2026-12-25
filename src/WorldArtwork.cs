using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace ShinxWidget
{
    internal sealed class WorldClip
    {
        private readonly BitmapSource[,] frames;
        private readonly double[] ends;
        internal int Width { get { return frames[0, 0].PixelWidth; } }
        internal int Height { get { return frames[0, 0].PixelHeight; } }

        internal WorldClip(string prefix, XElement data, string name, bool firstFrameOnly = false)
        {
            var animation = data.Elements("Anim").First(item => (string)item.Element("Name") == name);
            int width = (int)animation.Element("FrameWidth"), height = (int)animation.Element("FrameHeight");
            var durations = animation.Element("Durations").Elements("Duration").Select(value => (int)value).ToArray();
            var sheet = SpriteClip.LoadImage(prefix + name + "-Anim.png");
            var bitmap = new FormatConvertedBitmap(sheet, PixelFormats.Bgra32, null, 0);
            int columns = durations.Length, rows = sheet.PixelHeight / height;
            frames = new BitmapSource[firstFrameOnly ? 1 : rows, firstFrameOnly ? 1 : columns];
            ends = new double[frames.GetLength(1)];
            double elapsed = 0;
            for (int i = 0; i < ends.Length; i++) ends[i] = elapsed += Math.Max(1, durations[i]) / 60.0;

            var pixels = new int[sheet.PixelWidth * sheet.PixelHeight];
            bitmap.CopyPixels(pixels, sheet.PixelWidth * 4, 0);
            int left = width - 1, right = 0, top = height - 1, bottom = 0;
            for (int y = 0; y < sheet.PixelHeight; y++)
            {
                for (int x = 0; x < width * columns; x++)
                {
                    if ((uint)pixels[y * sheet.PixelWidth + x] >> 24 < 120) continue;
                    left = Math.Min(left, x % width);
                    right = Math.Max(right, x % width);
                    top = Math.Min(top, y % height);
                    bottom = Math.Max(bottom, y % height);
                }
            }
            left = Math.Max(0, left - 1);
            top = Math.Max(0, top - 1);
            right = Math.Min(width - 1, right + 1);
            bottom = Math.Min(height - 1, bottom + 1);
            for (int row = 0; row < frames.GetLength(0); row++)
            {
                for (int column = 0; column < frames.GetLength(1); column++)
                {
                    var crop = new CroppedBitmap(sheet, new Int32Rect(column * width + left, row * height + top,
                        right - left + 1, bottom - top + 1));
                    crop.Freeze();
                    frames[row, column] = crop;
                }
            }
        }

        internal BitmapSource At(int direction, double elapsed)
        {
            double phase = Math.Max(0, elapsed) % ends[ends.Length - 1];
            int frame = 0;
            while (frame < ends.Length - 1 && phase >= ends[frame]) frame++;
            return frames[direction % frames.GetLength(0), frame];
        }
    }

    internal static class WorldArtwork
    {
        private static readonly Dictionary<string, BitmapSource> berries = new Dictionary<string, BitmapSource>();
        private static readonly Dictionary<string, BitmapSource> portraits = new Dictionary<string, BitmapSource>();
        private static readonly Dictionary<string, WorldClip[]> visitors = new Dictionary<string, WorldClip[]>();

        internal static BitmapSource Berry(string id)
        {
            BitmapSource picture;
            if (!berries.TryGetValue(id, out picture))
            {
                picture = SpriteClip.LoadImage("World.Berries." + id + ".png");
                berries.Add(id, picture);
            }
            return picture;
        }

        internal static BitmapSource Portrait(Visitor visitor)
        {
            WorldClip[] clips;
            if (visitors.TryGetValue(visitor.Key, out clips)) return clips[0].At(0, 0);
            BitmapSource picture;
            if (!portraits.TryGetValue(visitor.Key, out picture))
            {
                string prefix = AssetPrefix(visitor);
                picture = new WorldClip(prefix, AnimationData(prefix), "Idle", firstFrameOnly: true).At(0, 0);
                portraits.Add(visitor.Key, picture);
            }
            return picture;
        }

        internal static WorldClip[] Clips(Visitor visitor)
        {
            WorldClip[] clips;
            if (visitors.TryGetValue(visitor.Key, out clips)) return clips;
            string prefix = AssetPrefix(visitor);
            var data = AnimationData(prefix);
            clips = new[] { new WorldClip(prefix, data, "Idle"), new WorldClip(prefix, data, "Walk"),
                new WorldClip(prefix, data, "Sleep") };
            visitors.Add(visitor.Key, clips);
            portraits.Remove(visitor.Key);
            return clips;
        }

        private static string AssetPrefix(Visitor visitor)
        {
            return visitor == WorldCatalog.Lead ? "" : "World." + visitor.Id + (visitor.IsShiny ? ".shiny." : ".");
        }

        private static XElement AnimationData(string prefix)
        {
            using (var file = SpriteClip.OpenAsset(prefix + "AnimData.xml"))
                return XDocument.Load(file).Root.Element("Anims");
        }

    }

    internal static class MeadowArtwork
    {
        internal const int Width = 960, Height = 384;
        internal static readonly Point Playground = new Point(748, 163);
        private static readonly Point SeesawPivot = Playground - new Vector(0, 35);
        internal static readonly Point TentSite = new Point(418, 174);
        internal static readonly Point CampfireSite = new Point(488, 310);
        private static readonly Dictionary<string, Brush> brushes = new Dictionary<string, Brush>();
        private static readonly BitmapSource[] maps = new BitmapSource[WorldCatalog.Clearings.Length];
        private static readonly string[,] palette = {
            { "#5A975D", "#669F61", "#4D8451", "#8ABC70", "#438385", "#80C9C2", "#CBBB82", "#AFA16C", "#2A6045", "#407754", "#79AD64" },
            { "#54857A", "#609486", "#45776A", "#7BA899", "#366F8C", "#86BBCA", "#AFB189", "#929870", "#2B5655", "#3E6C62", "#649283" },
            { "#827653", "#958358", "#756949", "#AEA06B", "#83654F", "#D09A74", "#D0B586", "#AB955F", "#5F4F3D", "#776647", "#AC9560" },
            { "#C8AA72", "#DDC58C", "#A18F58", "#EBD99B", "#317B96", "#86D9C9", "#F1DC9C", "#AD895C", "#245851", "#417C50", "#86A662" }
        };

        internal static BitmapSource Map(int clearing)
        {
            if (maps[clearing] != null) return maps[clearing];
            var visual = new DrawingVisual();
            RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
            var random = new Random(5302 + clearing * 142);
            using (var scene = visual.RenderOpen())
            {
                if (clearing == WorldCatalog.IslandClearing) IslandArtwork.Draw(scene, random);
                else DrawMeadow(scene, clearing, random);
                Tent(scene, (int)TentSite.X / 2, (int)TentSite.Y / 2, clearing);
                Camp(scene, (int)CampfireSite.X / 2, (int)CampfireSite.Y / 2, clearing);
                DrawSeesawBase(scene, clearing);
            }
            var image = new RenderTargetBitmap(Width / 2, Height / 2, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            image.Freeze();
            maps[clearing] = image;
            return image;
        }

        private static void DrawMeadow(DrawingContext scene, int clearing, Random random)
        {
            int width = Width / 2, height = Height / 2;
            scene.DrawRectangle(Ink(palette[clearing, 0]), null, new Rect(0, 0, width, height));
            for (int i = 0; i < 880; i++)
            {
                int x = random.Next(width), y = random.Next(height);
                Box(scene, palette[clearing, random.Next(1, 4)], x, y, random.Next(1, 5), random.Next(1, 3));
            }
            Water(scene, clearing);
            var path = "M 203,209 C 231,190 224,161 196,148 C 161,130 173,107 213,107 C 262,105 301,126 355,104 C 398,87 403,62 445,43";
            var track = Geometry.Parse(path);
            scene.DrawGeometry(null, new Pen(Ink(palette[clearing, 7]), 22), track);
            scene.DrawGeometry(null, new Pen(Ink(palette[clearing, 6]), 17), track);
            for (int i = 0; i < 100; i++)
            {
                int y = random.Next(47, height);
                int x = random.Next(170, 450);
                if (track.StrokeContains(new Pen(Ink(palette[clearing, 7]), 15), new Point(x, y)))
                    Box(scene, palette[clearing, 7], x, y, random.Next(1, 4), 1);
            }
            for (int i = 0; i < 230; i++)
            {
                int x = random.Next(31, width - 11), y = random.Next(23, height - 6);
                if (track.StrokeContains(new Pen(Brushes.White, 24), new Point(x, y))) continue;
                Box(scene, palette[clearing, 2], x, y - 1, 1, 4);
                Box(scene, palette[clearing, 3], x + 2, y, 1, 2);
                if (i % 14 == 0) Flower(scene, x, y - 1, clearing);
            }
            for (int x = -8; x < width + 16; x += 17)
                Tree(scene, x + random.Next(-4, 6), random.Next(11, 23), clearing);
            for (int y = 49; y < height + 13; y += 23)
                Tree(scene, width - 12 + random.Next(0, 11), y + random.Next(-7, 8), clearing);
            Tree(scene, 28, 79, clearing); Tree(scene, 37, height - 9, clearing);
            Tree(scene, width - 44, 50, clearing); Tree(scene, width - 22, 159, clearing);
            for (int i = 0; i < 11; i++)
                Stone(scene, 45 + random.Next(18), 43 + 14 * i, clearing);
            Tree(scene, 293, 58, clearing);
            Tree(scene, 412, 131, clearing);
            for (int i = 0; i < 12; i++)
            {
                int x = random.Next(25, width - 14), y = random.Next(32, height - 5);
                if (i % 3 == 0) Box(scene, "#EBCC8C", x, y, 1, 1);
            }
        }

        private static void Water(DrawingContext scene, int clearing)
        {
            var water = Geometry.Parse("M 0,26 C 23,31 43,52 34,78 C 22,102 25,126 45,141 C 65,159 59,189 40,208 L 18,232 L 0,232 Z");
            scene.DrawGeometry(Ink(palette[clearing, 4]), new Pen(Ink(palette[clearing, 2]), 3), water);
            for (int y = 40; y < 230; y += 9)
            {
                int x = (y * 17) % 40;
                if (water.FillContains(new Point(x + 8, y)))
                    Box(scene, palette[clearing, 5], x, y, 7 + y % 5, 1);
            }
            for (int x = 4; x < 48; x += 7)
            {
                int y = 166 + x / 6;
                if (water.FillContains(new Point(x, y)))
                {
                    Box(scene, "#BDCAA9", x, y, 4, 1);
                    Box(scene, palette[clearing, 5], x - 1, y + 1, 6, 3);
                }
            }
        }

        private static void Tree(DrawingContext scene, int x, int y, int clearing)
        {
            Box(scene, palette[clearing, 2], x + 1, y + 11, 19, 5);
            Box(scene, palette[clearing, 7], x + 7, y + 5, 4, 13);
            Box(scene, palette[clearing, 8], x, y + 3, 17, 9);
            Box(scene, palette[clearing, 8], x + 3, y - 5, 11, 17);
            Box(scene, palette[clearing, 9], x + 2, y + 1, 12, 8);
            Box(scene, palette[clearing, 9], x + 5, y - 8, 8, 13);
            Box(scene, palette[clearing, 10], x + 5, y - 6, 5, 3);
            Box(scene, palette[clearing, 10], x + 2, y + 2, 5, 2);
            Box(scene, palette[clearing, 2], x + 11, y + 9, 6, 2);
        }

        private static void Stone(DrawingContext scene, int x, int y, int clearing)
        {
            Box(scene, palette[clearing, 2], x + 1, y + 2, 8, 3);
            Box(scene, palette[clearing, 7], x, y, 7, 3);
            Box(scene, palette[clearing, 6], x + 2, y - 1, 4, 1);
        }

        private static void Flower(DrawingContext scene, int x, int y, int clearing)
        {
            string petal = clearing == 1 ? "#C8B7EB" : "#E7AFB4";
            Box(scene, petal, x - 1, y, 3, 1);
            Box(scene, petal, x, y - 1, 1, 3);
            Box(scene, "#F5D797", x, y, 1, 1);
        }

        private static void Camp(DrawingContext scene, int x, int y, int clearing)
        {
            scene.DrawEllipse(Ink(palette[clearing, 2]), null, new Point(x, y), 14, 5);
            for (int i = 0; i < 9; i++)
            {
                double angle = i * Math.PI * 2 / 9;
                Stone(scene, x + (int)(12 * Math.Cos(angle)) - 3, y + (int)(4 * Math.Sin(angle)), clearing);
            }
            Box(scene, "#5A4136", x - 6, y - 2, 13, 3);
            Box(scene, "#C77645", x - 4, y - 8, 9, 7);
            Box(scene, "#FFB66B", x - 3, y - 10, 6, 8);
            Box(scene, "#F8DD99", x - 1, y - 6, 4, 5);
            Box(scene, "#FADB9F", x + 4, y - 12, 1, 2);
            Box(scene, "#FADB9F", x - 3, y - 14, 1, 1);
        }

        private static void Tent(DrawingContext scene, int x, int y, int clearing)
        {
            scene.DrawEllipse(Ink(palette[clearing, 2]), null, new Point(x + 1, y), 29, 6);
            for (int row = 0; row < 28; row++)
            {
                int span = 2 + row * 3 / 4;
                Box(scene, "#624639", x - span - 1, y - 28 + row, span * 2 + 5, 1);
                Box(scene, "#D89456", x - span, y - 28 + row, span + 1, 1);
                Box(scene, "#F2B96D", x + 1, y - 28 + row, span + 2, 1);
                if (row > 7) Box(scene, "#745144", x - (row - 7) / 4, y - 28 + row, (row - 7) / 2 + 2, 1);
            }
            Box(scene, "#F2D8A2", x - 11, y - 5, 23, 2);
            Box(scene, "#614C3B", x - 24, y - 1, 3, 3);
            Box(scene, "#614C3B", x + 25, y - 1, 3, 3);
        }

        private static void DrawSeesawBase(DrawingContext scene, int clearing)
        {
            bool island = clearing == WorldCatalog.IslandClearing;
            int x = (int)SeesawPivot.X / 2, pivot = (int)SeesawPivot.Y / 2;
            int ground = pivot + 10;
            scene.PushOpacity(0.53);
            scene.DrawEllipse(Ink(palette[clearing, 2]), null, new Point(x + 2, ground), 24, 5);
            scene.Pop();
            for (int row = 1; row < 10; row++)
            {
                int span = 2 + row / 2;
                Box(scene, island ? "#806950" : "#604A38", x - span - 1, pivot + row, span * 2 + 2, 1);
                Box(scene, island ? "#B69B77" : "#9A714B", x - span + 1, pivot + row, span * 2 - 1, 1);
            }
            Box(scene, island ? "#9F8666" : "#7D5940", x - 8, ground - 1, 17, 3);
            Box(scene, palette[clearing, 3], x - 19, ground + 1, 4, 1);
            Box(scene, palette[clearing, 3], x + 16, ground + 2, 3, 1);
        }

        internal static void DrawSeesawPlank(DrawingContext drawing, double tilt, bool island)
        {
            double x = SeesawPivot.X, y = SeesawPivot.Y;
            var edge = Ink(island ? "#76614C" : "#604534");
            var plank = Ink(island ? "#BCA17A" : "#AC7850");
            var highlight = Ink(island ? "#E0C59A" : "#D6A770");
            var seats = Ink(island ? "#638A7B" : "#6E8861");
            drawing.PushTransform(new RotateTransform(tilt, x, y));
            drawing.DrawRectangle(edge, null, new Rect(x - 40, y - 2, 80, 7));
            drawing.DrawRectangle(plank, null, new Rect(x - 38, y - 2, 76, 4));
            drawing.DrawRectangle(highlight, null, new Rect(x - 38, y - 2, 76, 1));
            drawing.DrawRectangle(seats, null, new Rect(x - 38, y - 6, 17, 4));
            drawing.DrawRectangle(seats, null, new Rect(x + 21, y - 6, 17, 4));
            drawing.DrawRectangle(edge, null, new Rect(x - 20, y - 10, 3, 8));
            drawing.DrawRectangle(edge, null, new Rect(x + 17, y - 10, 3, 8));
            drawing.DrawRectangle(highlight, null, new Rect(x - 22, y - 11, 7, 2));
            drawing.DrawRectangle(highlight, null, new Rect(x + 15, y - 11, 7, 2));
            drawing.Pop();
            drawing.DrawEllipse(edge, null, SeesawPivot, 3.5, 3.5);
            drawing.DrawEllipse(highlight, null, SeesawPivot, 1.3, 1.3);
        }

        private static void Box(DrawingContext scene, string color, int x, int y, int width, int height)
        {
            scene.DrawRectangle(Ink(color), null, new Rect(x, y, width, height));
        }

        private static Brush Ink(string color)
        {
            Brush ink;
            if (brushes.TryGetValue(color, out ink)) return ink;
            ink = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            ink.Freeze();
            brushes.Add(color, ink);
            return ink;
        }
    }

    internal sealed class WorldAtmosphere : FrameworkElement
    {
        private static readonly Brush Glint = new SolidColorBrush(Color.FromRgb(255, 236, 165));
        private static readonly Brush Waterline = new SolidColorBrush(Color.FromRgb(188, 241, 216));
        private static readonly Brush Leaf = new SolidColorBrush(Color.FromRgb(191, 224, 127));
        private static readonly Brush Grass = new SolidColorBrush(Color.FromRgb(53, 108, 65));
        private static readonly Brush Smoke = new SolidColorBrush(Color.FromRgb(241, 223, 198));
        private double time;
        private bool playgroundActive, island;

        internal WorldAtmosphere()
        {
            Width = MeadowArtwork.Width;
            Height = MeadowArtwork.Height;
            IsHitTestVisible = false;
        }

        internal void Update(double now, bool playing, bool byOcean)
        {
            time = now;
            playgroundActive = playing;
            island = byOcean;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawing)
        {
            for (int i = 0; i < 45; i++)
            {
                double x = 111 + (i * 71 % 794), y = 83 + (i * 53 % 260);
                if (island && !IslandArtwork.OnLand(new Point(x, y))) continue;
                double bend = Math.Round(Math.Sin(time * 1.55 + x * 0.024 + y * 0.04) * 2);
                drawing.PushOpacity(0.52);
                drawing.DrawRectangle(Grass, null, new Rect(x, y, 2, 4));
                drawing.DrawRectangle(Grass, null, new Rect(x + bend, y - 3, 2, 3));
                drawing.DrawRectangle(Leaf, null, new Rect(x + bend, y - 5, 2, 2));
                drawing.Pop();
            }
            for (int i = 0; i < 5; i++)
            {
                double rise = (time / 3.9 + i / 5.0) % 1.0;
                double x = 488 + Math.Sin(time * 1.25 + i) * (1.4 + rise * 5) + rise * 17;
                double y = 288 - rise * 54;
                double size = Math.Round(3 + rise * 7);
                drawing.PushOpacity(0.55 * Math.Sin(rise * Math.PI));
                drawing.DrawRectangle(Smoke, null, new Rect(Math.Round(x), Math.Round(y), size, size * 0.6));
                drawing.Pop();
            }
            double flame = Math.Sin(time * 9) + Math.Sin(time * 5.5) * 0.7;
            drawing.DrawRectangle(Glint, null, new Rect(486 + Math.Round(flame), 291 - Math.Round(flame * 2), 4, 7));
            double tilt = playgroundActive ? Math.Sin(time * 4.1) * 11 : 6;
            MeadowArtwork.DrawSeesawPlank(drawing, tilt, island);
            for (int i = 0; i < 13; i++)
            {
                double x = 96 + (i * 91 + time * (8 + (i % 3) * 7)) % (MeadowArtwork.Width - 135);
                double y = 57 + (i * 53 % (MeadowArtwork.Height - 92)) + Math.Sin(time * 1.5 + i * 3.4) * 15;
                double glow = 0.25 + 0.42 * (Math.Sin(time * 2.6 + i * 1.33) + 1) / 2;
                drawing.PushOpacity(glow);
                drawing.DrawRectangle(i % 4 == 0 ? Leaf : Glint, null, new Rect(Math.Round(x), Math.Round(y), 2, 2));
                drawing.Pop();
            }
            for (int i = 0; i < (island ? 26 : 5); i++)
            {
                double shift = (time * 0.24 + i * 0.29) % 1;
                double x = island ? 16 + (i * 83 % 907) + Math.Sin(time + i) * 5 : 8 + i * 5 + Math.Sin(time + i) * 5;
                double y = island ? 28 + i * 57 % 330 : 86 + i * 61;
                if (island && (IslandArtwork.OnLand(new Point(x, y)) || IslandArtwork.OnLand(new Point(x + 19, y)))) continue;
                drawing.PushOpacity(Math.Sin(Math.PI * shift) * 0.49);
                drawing.DrawRectangle(Waterline, null, new Rect(Math.Round(x), y, 5 + shift * 13, 1));
                drawing.Pop();
            }
        }
    }
}
