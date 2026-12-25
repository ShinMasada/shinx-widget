using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace ShinxWidget
{
    internal static class IslandArtwork
    {
        // The coastline is drawn at half resolution for the same pixel grid as the other biomes.
        private static readonly Geometry Coast = Shape(
            "M 62,130 C 60,106 96,87 121,79 C 145,70 149,56 179,53 " +
            "C 214,43 246,55 276,59 C 321,62 333,43 369,53 C 401,60 409,83 430,102 " +
            "C 453,123 449,143 430,160 C 410,179 379,176 352,180 C 306,188 275,174 233,179 " +
            "C 205,183 182,190 149,182 C 121,174 113,153 99,148 C 80,141 70,149 62,130 Z");
        private static readonly Dictionary<string, Brush> Palette = new Dictionary<string, Brush>();
        private static readonly Geometry Fronds = Shape("M 0,0 L -4,-8 -14,-12 -21,-8 -23,-4 -16,-7 -9,-5 -5,0 " +
            "-14,-2 -24,0 -27,6 -17,3 -8,4 -3,7 0,2 5,7 13,8 21,13 19,6 13,2 5,0 12,-6 " +
            "21,-5 25,-2 23,-9 15,-12 7,-10 2,-5 1,-12 -4,-16 -6,-13 -3,-6 Z");

        internal static bool OnLand(Point world)
        {
            return Coast.FillContains(new Point(world.X / 2, world.Y / 2));
        }

        internal static void Draw(DrawingContext scene, Random random)
        {
            int width = MeadowArtwork.Width / 2, height = MeadowArtwork.Height / 2;
            scene.DrawRectangle(Ink("#275B84"), null, new Rect(0, 0, width, height));
            scene.DrawGeometry(null, new Pen(Ink("#2D85A0"), 72), Coast);
            scene.DrawGeometry(null, new Pen(Ink("#389EAA"), 45), Coast);
            scene.DrawGeometry(null, new Pen(Ink("#5DBDB9"), 26), Coast);
            scene.DrawGeometry(null, new Pen(Ink("#A1D6BD"), 13), Coast);
            scene.DrawGeometry(Ink("#E9CD8B"), new Pen(Ink("#F4E4AC"), 3), Coast);
            var grass = Shape("M 91,119 C 102,99 130,100 155,80 C 181,60 219,66 243,73 " +
                "C 278,82 324,66 350,67 C 388,68 405,93 417,114 C 429,143 394,156 362,158 " +
                "C 319,171 285,147 267,151 C 229,141 193,174 154,160 C 132,153 127,136 105,137 Z");
            scene.DrawGeometry(Ink("#96AD68"), new Pen(Ink("#B9BA78"), 7), grass);
            var path = Shape("M 105,130 C 157,121 153,99 204,104 C 241,108 253,134 290,124 C 332,112 355,109 390,117");
            scene.DrawGeometry(null, new Pen(Ink("#C8BA77"), 19), path);
            scene.DrawGeometry(null, new Pen(Ink("#EBCC89"), 14), path);
            var pathArea = new Pen(Brushes.Black, 16);
            for (int i = 0; i < 520; i++)
            {
                int x = random.Next(3, width - 3), y = random.Next(2, height - 2);
                var point = new Point(x, y);
                if (grass.FillContains(point) && !path.StrokeContains(pathArea, point))
                {
                    Box(scene, i % 2 == 0 ? "#7C9957" : "#B2BC73", x, y, 1 + i % 4, 1);
                    if (i % 11 == 0) Box(scene, "#F8DD91", x + 1, y - 2, 2, 2);
                }
                else if (Coast.FillContains(point))
                {
                    Box(scene, i % 2 == 0 ? "#D9B975" : "#F2DCA0", x, y, 2 + i % 4, 1);
                    if (i % 16 == 0) Shell(scene, x, y);
                }
                else if (i % 4 == 0)
                    Box(scene, i % 3 == 0 ? "#3F93AA" : "#569FAB", x, y, 6 + i % 10, 1);
            }
            Palm(scene, 89, 119); Palm(scene, 145, 92); Palm(scene, 172, 83);
            Palm(scene, 283, 87); Palm(scene, 344, 82); Palm(scene, 391, 99);
            Palm(scene, 399, 151); Palm(scene, 167, 169); Palm(scene, 318, 171);
            for (int i = 0; i < 11; i++)
            {
                int x = 31 + i * 11 % 33, y = 116 + i * 13 % 50;
                Box(scene, "#497A83", x, y, 5, 2);
                Box(scene, i % 2 == 0 ? "#D68C93" : "#7EC5AF", x + 2, y - 3, 2, 4);
                Box(scene, "#E4ADB1", x, y - 1, 2, 1);
            }
        }

        private static void Palm(DrawingContext scene, int x, int y)
        {
            Box(scene, "#788D5E", x - 1, y, 21, 4);
            for (int i = 0; i < 21; i++)
            {
                int bend = (20 - i) / 5;
                Box(scene, i % 5 == 0 ? "#745841" : "#996C49", x - bend - 1, y - 20 + i, 5, 1);
                Box(scene, "#C49A67", x - bend, y - 20 + i, 1, 1);
            }
            scene.PushTransform(new TranslateTransform(x - 2, y - 21));
            scene.DrawGeometry(Ink("#39785C"), new Pen(Ink("#346752"), 1), Fronds);
            Box(scene, "#77A862", -15, -6, 8, 1);
            Box(scene, "#8ABB67", 6, -6, 10, 1);
            Box(scene, "#9B704B", -1, 1, 3, 3);
            scene.Pop();
        }

        private static void Shell(DrawingContext scene, int x, int y)
        {
            Box(scene, "#BD8E76", x - 2, y + 1, 5, 1);
            Box(scene, "#F5E2BE", x - 1, y - 1, 4, 2);
            Box(scene, "#FFEDCE", x, y - 2, 2, 1);
        }

        private static void Box(DrawingContext scene, string color, int x, int y, int width, int height)
        {
            scene.DrawRectangle(Ink(color), null, new Rect(x, y, width, height));
        }

        private static Geometry Shape(string path)
        {
            var geometry = Geometry.Parse(path);
            geometry.Freeze();
            return geometry;
        }

        private static Brush Ink(string color)
        {
            Brush ink;
            if (Palette.TryGetValue(color, out ink)) return ink;
            ink = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            ink.Freeze();
            Palette.Add(color, ink);
            return ink;
        }
    }
}
