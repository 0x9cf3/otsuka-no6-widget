// Otsuka Lotec No.6 style desktop widget for Windows.
// Retrograde hours (inner fan, 0-12) and minutes (outer fan, 0-60): both hands sweep
// the fan, then snap back to zero together with the two brass cams behind the window.
// A slotted seconds disc turns in the round window at 8 beats per second
// (MIYOTA 9015: 28,800 vph), date in the funnel-shaped aperture. Synced to the PC clock.
//
// Everything is drawn by this file: the metal is shaded pixel by pixel at startup
// (class Steel), the engraving is stroked from centre-line paths (class Glyphs).
//
// Build:  build.cmd   (uses the C# compiler that ships with Windows)
// Usage:  drag to move, right-click for options, Ctrl+mouse wheel to resize.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.Windows.Shapes.Path;

namespace OtsukaNo6Widget
{
    // ------------------------------------------------------------------ geometry
    // All watch parts are laid out in "watch units" (the case is 1738.2 units in radius);
    // one transform maps them onto the 1070 x 1140 widget canvas.
    static class Geo
    {
        public const double W = 1070, H = 1140;            // canvas (design units)
        public const double CX = 1830.2, CY = 1851.4;      // case centre
        public const double CaseR = 1738.2;                // case outer radius
        public const double K = 490 / CaseR;               // watch units -> canvas
        public const double X0 = CX - W / 2 / K, Y0 = CY - H / 2 / K, X1 = X0 + W / K, Y1 = Y0 + H / K;

        public const double PX = 1824.7, PY = 2748.0;      // common axis of both hands (under the lower plate)
        public const double MinArcCY = 2750.3, MinArcR = 1701.3;
        public const double HourArcCY = 2746.2, HourArcR = 1339.2;
        public const double Min0 = -44.63, MinStep = 1.4957;    // degrees at 0, degrees per minute
        public const double Hour0 = -44.73, HourStep = 7.495;   // degrees at 0, degrees per hour

        public const double WinCX = 1827.4, WinCY = 2420.4, WinR = 327.9;   // seconds window
        public const double DiscCX = 1829, DiscCY = 1850, DiscR = 408;      // slotted seconds disc
        public const double DateX = 2589.3, DateY = 2184, DateR = 107, DateTilt = 23.6;

        // MIYOTA 9015: 28,800 vibrations per hour = 8 beats per second.
        public const double BeatsPerSecond = 28800.0 / 3600.0;

        public static double MinuteAngle(double m) { return Min0 + MinStep * m; }
        public static double HourAngle(double h) { return Hour0 + HourStep * h; }

        public static Point Polar(double cx, double cy, double r, double deg)
        {
            double a = deg * Math.PI / 180.0;
            return new Point(cx + r * Math.Sin(a), cy - r * Math.Cos(a));
        }
        public static double Clamp(double v, double a, double b) { return v < a ? a : v > b ? b : v; }
        public static double Smooth(double a, double b, double v)
        {
            double t = Clamp((v - a) / (b - a), 0, 1); return t * t * (3 - 2 * t);
        }
        public static double Mix(double a, double b, double t) { return a + (b - a) * t; }
    }

    // ------------------------------------------------------------------ value noise
    static class Noise
    {
        static readonly float[] T = Table();
        static float[] Table()
        {
            float[] t = new float[65536]; uint s = 2463534242;
            for (int i = 0; i < t.Length; i++)
            {
                s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                t[i] = (float)((s >> 8) / 8388608.0 - 1.0);
            }
            return t;
        }
        static float H(int x, int y, int seed)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + seed * 1274126177;
                h = (h ^ (int)((uint)h >> 13)) * 1274126177;
                return T[(h ^ (int)((uint)h >> 16)) & 65535];
            }
        }
        // smooth noise in -1..1; periodY > 0 wraps the second axis (used for angles)
        public static double At(double x, double y, int seed, int periodY)
        {
            double fx = Math.Floor(x), fy = Math.Floor(y);
            int xi = (int)fx, yi = (int)fy, yj = yi + 1;
            double u = x - fx, v = y - fy;
            u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v);
            if (periodY > 0) { yi = ((yi % periodY) + periodY) % periodY; yj = yj % periodY; if (yj < 0) yj += periodY; }
            double a = H(xi, yi, seed), b = H(xi + 1, yi, seed), c = H(xi, yj, seed), d = H(xi + 1, yj, seed);
            return a + (b - a) * u + (c - a + (a - b - c + d) * u) * v;
        }
        public static double At(double x, double y, int seed) { return At(x, y, seed, 0); }

        // Same, but swinging evenly around zero across x: fine scratches that vanish when seen from afar.
        public static double Line(double x, double y, int seed, int periodY)
        {
            double fx = Math.Floor(x), fy = Math.Floor(y);
            int xi = (int)fx, yi = (int)fy, yj = yi + 1;
            double t = x - fx, v = y - fy, u = t * t * t * (t * (t * 6 - 15) + 10);
            v = v * v * (3 - 2 * v);
            if (periodY > 0) { yi = ((yi % periodY) + periodY) % periodY; yj = yj % periodY; if (yj < 0) yj += periodY; }
            double a = H(xi, yi, seed) + (H(xi, yj, seed) - H(xi, yi, seed)) * v, b = H(xi + 1, yi, seed) + (H(xi + 1, yj, seed) - H(xi + 1, yi, seed)) * v;
            return 2.4 * (a * t + (b * (t - 1) - a * t) * u);
        }
    }

    // ------------------------------------------------------------------ drawing helpers
    static class Art
    {
        public static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        public static readonly Brush Ink = B(255, 22, 20, 21);

        public static string F(double v) { return v.ToString("0.###", IC); }
        public static string P(Point p) { return F(p.X) + "," + F(p.Y); }
        public static Geometry G(string s) { Geometry g = Geometry.Parse(s); g.Freeze(); return g; }

        public static SolidColorBrush B(byte a, byte r, byte g, byte bl)
        {
            SolidColorBrush b = new SolidColorBrush(Color.FromArgb(a, r, g, bl));
            b.Freeze(); return b;
        }
        public static SolidColorBrush Gray(double a, double l)
        {
            byte v = (byte)Geo.Clamp(l, 0, 255);
            return B((byte)Geo.Clamp(a * 255, 0, 255), v, v, v);
        }
        public static Pen Pn(Brush b, double w, bool round)
        {
            Pen p = new Pen(b, w);
            p.StartLineCap = p.EndLineCap = round ? PenLineCap.Round : PenLineCap.Flat;
            p.LineJoin = PenLineJoin.Round;
            p.Freeze(); return p;
        }
        // stops: "#AARRGGBB", offset, "#...", offset ...
        public static GradientStopCollection Stops(params object[] a)
        {
            GradientStopCollection c = new GradientStopCollection();
            for (int i = 0; i + 1 < a.Length; i += 2)
                c.Add(new GradientStop((Color)ColorConverter.ConvertFromString((string)a[i]), Convert.ToDouble(a[i + 1], IC)));
            return c;
        }
        public static LinearGradientBrush Lin(Point s, Point e, params object[] stops)
        {
            LinearGradientBrush b = new LinearGradientBrush(Stops(stops), s, e);
            b.MappingMode = BrushMappingMode.Absolute;
            b.Freeze(); return b;
        }
        public static RadialGradientBrush Rad(Point c, double r, params object[] stops)
        {
            RadialGradientBrush b = new RadialGradientBrush(Stops(stops));
            b.MappingMode = BrushMappingMode.Absolute;
            b.Center = c; b.GradientOrigin = c; b.RadiusX = r; b.RadiusY = r;
            b.Freeze(); return b;
        }
        // closed outline through the points, straight segments
        public static Geometry Poly(params double[] xy)
        {
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(new Point(xy[0], xy[1]), true, true);
                for (int i = 2; i + 1 < xy.Length; i += 2) c.LineTo(new Point(xy[i], xy[i + 1]), true, true);
            }
            g.Freeze(); return g;
        }
        // closed smooth outline (Catmull-Rom) through the points
        public static Geometry Smooth(params double[] xy)
        {
            int n = xy.Length / 2;
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(new Point(xy[0], xy[1]), true, true);
                for (int i = 0; i < n; i++)
                {
                    Point p0 = At(xy, i - 1, n), p1 = At(xy, i, n), p2 = At(xy, i + 1, n), p3 = At(xy, i + 2, n);
                    c.BezierTo(new Point(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6),
                               new Point(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6), p2, true, true);
                }
            }
            g.Freeze(); return g;
        }
        static Point At(double[] xy, int i, int n) { i = ((i % n) + n) % n; return new Point(xy[2 * i], xy[2 * i + 1]); }

        // One engraved, ink-filled stroke set: light burr around it, black ink, faint gloss inside.
        public static void Engrave(DrawingContext dc, Geometry g)
        {
            dc.DrawGeometry(null, Pn(B(70, 255, 255, 255), 21, true), g);
            dc.DrawGeometry(null, Pn(Ink, 13.4, true), g);
        }
        public static void Gloss(DrawingContext dc, Geometry g)
        {
            dc.PushTransform(new TranslateTransform(-1.2, 1.6));
            dc.DrawGeometry(null, Pn(B(26, 214, 210, 214), 2.2, true), g);
            dc.Pop();
        }
    }

    // A FrameworkElement that just paints a frozen Drawing.
    class DrawingHost : FrameworkElement
    {
        readonly Drawing drawing;
        public DrawingHost(Drawing d) { drawing = d; }
        protected override void OnRender(DrawingContext dc) { dc.DrawDrawing(drawing); }
    }
    // ------------------------------------------------------------------ engraving
    // Every character of the dial as a single-stroke centre line, the way a pantograph cuts it.
    static class Glyphs
    {
        public static readonly string[] Digit = {
            "M1,-63.5 C24,-63.5 33,-55 37,-32 C39.5,-18 41,-8 41,3 C41,14 39.5,25 37,39 C33,61 24,69.5 1,69.5 C-22,69.5 -31,61 -35,39 C-37.5,25 -39,14 -39,3 C-39,-8 -37.5,-18 -35,-32 C-31,-55 -22,-63.5 1,-63.5 Z",
            "M0,-60 L0,69",
            "M-40,-47 C-27,-55 -14,-60 1,-60 C24,-60 39,-48 39,-29 C39,-8 20,2 2,11 C-20,22 -35.5,34 -35,66 L42,66",
            "M-42,-60 L43,-60 L-8,-6 L6,-6 C30,-6 46.5,12 46.5,34 C46.5,58 28,71 2,71 C-14,71 -28,66 -43,59",
            "M8,-65 L-41,39 L46,39 M19,-2 L19,74",
            "M42,-62 L-23,-62 L-27,-14 L-10,-14 C18,-14 36.5,3 36.5,27 C36.5,55 5,69 -37,69",
            "M22,-65 C2,-45 -24,-14 -33,8 C-37,17 -39.5,25 -39.5,34 A41,39.5 0 1 0 42.5,34 A41,39.5 0 1 0 -39.5,34",
            "M-41,-57.5 L43,-57.5 C40,-30 18,-15 5,2 C-6,17 -11,35 -11,74",
            "M0,-1 C-20,-11 -37,-21 -37,-38 C-37,-56 -20,-64 -1,-64 C18,-64 34.5,-56 34.5,-38 C34.5,-21 20,-11 0,-1 C-22,9 -42,22 -42,43 C-42,64 -24,73 0,73 C24,73 41.5,64 41.5,43 C41.5,22 22,9 0,-1",
            "M39.5,-25 A40,39.5 0 1 0 -40.5,-25 A40,39.5 0 1 0 39.5,-25 C39.5,0 33,18 22,36 C14,49 5,62 -3,73.5",
        };
        // text plate: outline, x, y, rotation, x scale, y scale
        public static readonly object[] Text = {
            "M2,-57 C-12,-42 -25,-22 -32,-6 C-36,2 -37.5,9 -37.5,16 A29,28 0 1 0 20.5,16 A29,28 0 1 0 -37.5,16", 1058.58, 871.375, -38.939, 0.982, 0.973,   // 6
            "M-39.5,-43.5 L24.5,-43.5 L24.5,-16.5 L-39.5,-16.5 Z M-63,4 L50,3 M-26,5 L-33,26 L28,25 L20,57 L-3,57", 1142.33, 795.375, -33.083, 0.969, 0.989,   // 号
            "M-39.5,-60 L-41.5,54 M-58,-33 L-29,-33 M-43,-16 L-61,17 M-4,-55 L-17,-33 L1,-23 L-10,-6 M15.5,-57 L15,0 C17,30 27,45 53,54 M41,-53 L30.5,-32 L46.5,-22 L35,-4 M-26,3 L53,4 M-13,6 C-13,20 -18,32 -27,49 M-9,24 L4,31 M46,16 L5,54", 1322.19, 706.375, -23.739, 0.985, 1,   // 機
            "M-53,-61 L-51.5,54 M-73,-30 L-42,-30 M-56,-12 L-70,21 M-31,-35 L35,-37 M10,-58 C10,-10 15,38 50,48 M27,-59 L40,-49 M39,-3 L6,48 M-42,-5 L-4,-5 M-24,-20 L-24,18 C-25,32 -28,40 -35,45 M-6,-20 L-5,32", 1460.38, 658, -17.047, 0.992, 0.993,   // 械
            "M-63,-13 L41,-20 M5,-47 C6,5 18,50 51,62 M27,-45 L41,-36 M-56,15 L-7,12 M-30,14 L-28,50 M-57,61 L4,45", 1579, 611.75, -10.698, 0.985, 1.013,   // 式
            "M-34,-6 L-34,-52 L52,-50 L52,-4 M-4,-63 L-4,-6 M25,-62 L25,-4 M-34,-28 L52,-26 M-50,-7 L66,-3 M-27,-5 L-27,27 L43,28 L43,-3 M-12,30 L-9,52 M28,30 L24,53 M-56,51 L69,55", 2109.38, 630, 12.835, 0.981, 0.996,   // 豊
            "M-14,-65 L-38,-48 L-36,18 L53,16 L45,57 L27,58 M-37,-45 L31,-46 L32,-2 M-37,-22 L31,-22 M-37,1 L59,-1 M-49,37 L-49,51 L22,48 L22,36 M-14,20 L-13,48", 2260.19, 673.906, 19.796, 0.985, 0.985,   // 島
            "M-57,-48 L58,-47 M0,-64 L-1,58 M-38,-28 L39,-28 L38,22 L-38,22 Z M-38,-2 L38,-2 M-26,29 L-57,50 M24,29 L57,50", 2481.14, 781, 31.487, 0.975, 0.997,   // 東
            "M-60,-38 L58,-41 M-1,-59 L-1,-42 M-37,-18 L36,-20 L36,13 L-37,16 Z M1,18 L1,56 L-16,57 M-23,26 L-55,55 M21,27 L53,52", 2610.05, 861.812, 38.267, 0.985, 0.995,   // 京
            "M-55,-18 L54,-26 M-4.5,-55 L-3,-12 C-6,18 -20,47 -51,60 M2,-12 C8,12 32,40 59,48", 581.859, 1795.91, 92.494, 0.985, 0.988,   // 大
            "M-64,-24 L-27,-24 M-44,-59 L-45,28 M-66,37 L-28,24 M-17,-30 L-16,-51 L52,-50 L52,-28 M-4,-22 L46,-23 M9,-20 C20,-4 25,12 24,35 L24,58 L2,59 M12,-7 L-16,14 M22,20 L-25,51 M46,-8 L30,12 M30,16 L57,49", 582.094, 1951.62, 85.416, 0.988, 0.982,   // 塚
            "M-34.5,41 L-34.5,-36 L35.5,-36 L35.5,39 M-34,27 L35,27", 595.672, 2090.19, 79.035, 0.978, 0.971,   // ロ
            "M-37,0 L38,0", 622.188, 2193, 74.025, 0.972, 1,   // ー
            "M-32,-43 L38,-43 M-50,-11 L56,-11 M9,-10 L9,3 C7,25 -2,42 -15,54", 663, 2298.38, 68.874, 0.973, 0.985,   // テ
            "M-24,-26 L-17,-4 M3,-29 L9,-7 M46,-24 C36,10 15,33 -19,41", 693.625, 2412.75, 63.738, 0.995, 0.987,   // ッ
            "M-33,-3 L-9,-36 L43,-34 C40,0 10,38 -21,50", 763.375, 2506.41, 58.655, 1.002, 0.972,   // ク
            "M-42,-60 L-49,-46 L-4,-44 M-26,-61 L-26,12 M-48,3 L-48,-26 L-3,-25 L-3,6 M20,-53 L18,-4 M43,-58 L40,12 M-62,14 L52,20 M-36,22 L-62,43 M-33,24 L-33,53 L-6,50 M-16,18 C-4,38 20,52 48,59 M31,28 L16,42", 843.438, 2629.05, 52.12, 0.983, 0.978,   // 製
            "M-32,47 L-34,-43 L33,-45 L35,43 M-33,-5 L34,-7 M-32,34 L34,33", 2865.14, 2575.19, -55.505, 0.972, 0.987,   // 日
            "M-32,-52 L-21,-38 M0,-58 L0,-36 M30,-54 L20,-38 M-47,-15 L-46,-33 L47,-34 L48,-17 M-25,12 L-25,-11 L25,-12 L25,10 M-40,49 L-40,16 L43,15 L42,45 L27,46 M1,16 L2,52", 2934.09, 2443.05, -61.998, 0.973, 0.986,   // 常
            "M-26,-50 L-45,-11 M-31,-32 L50,-32 M-30,0 L45,0 M-48,37 L56,37 M7,-60 L7,36", 3004.19, 2304.91, -68.965, 0.97, 0.992,   // 生
            "M-45,-54 L-30,-43 M-49,-25 L-33,-16 M-29,9 L-47,42 M-17,-47 L42,-56 M15,-50 L15,5 M-22,-22 L55,-23 M-9,45 L-9,6 L42,6 L42,45 M-9,38 L42,38", 3050.09, 2157.05, -75.888, 0.985, 0.985,   // 活
            "M-54,49 L-45,-52 L-16,-47 L-28,-19 L-22,10 L-38,27 M13,-60 L13,-35 M-5,-36 L55,-33 M5,-34 C9,-5 0,25 -16,46 M8,-6 L42,-5 L33,50 L14,50", 3079.62, 2007, -82.903, 0.979, 0.989,   // 防
            "M6,-55 L4,-10 L1,48 L-17,48 M-44,-26 L-14,-24 L-51,41 M46,-31 L15,-3 M8,-8 C17,12 33,30 51,43", 3089.77, 1864, -89.427, 0.996, 0.976,   // 水
        };
        // numerals: digit, x, y, rotation, x scale, y scale
        public static readonly double[] Numerals = {
            0, 773.5, 1684.2, -44.64, 1.017, 1.004,
            1, 920.1, 1554.9, -37.99, 1, 1.035,
            2, 1083.4, 1449, -29.25, 0.961, 1.002,
            3, 1259.6, 1362.6, -21.87, 0.961, 1,
            4, 1444.4, 1301.4, -14.94, 0.988, 1.004,
            5, 1636.3, 1264.2, -7.26, 0.977, 1,
            6, 1830, 1252.1, -0.09, 0.991, 0.985,
            7, 2025.6, 1265.7, 7.64, 0.966, 1.014,
            8, 2217.7, 1304.3, 14.74, 0.97, 0.989,
            9, 2401.8, 1369, 22.91, 0.97, 0.992,
            1, 2528.7, 1430.6, 30.22, 1, 1,
            0, 2601.2, 1469.3, 30.22, 1, 1,
            1, 2703.7, 1537.4, 37.7, 1, 1,
            1, 2774.8, 1591.9, 37.95, 1, 1,
            1, 2845.2, 1656.7, 45.26, 1, 0.985,
            2, 2901.4, 1712.5, 46.62, 0.944, 0.983,
            1, 858, 1160.5, -29.84, 1, 1,
            0, 953.3, 1107.1, -29.49, 0.931, 0.921,
            2, 1296.4, 965.2, -14.15, 0.961, 1.004,
            0, 1410.2, 936.7, -14.27, 0.931, 0.917,
            3, 1774, 890.9, 0.62, 0.895, 0.906,
            0, 1889.9, 892.3, 0.8, 0.929, 0.917,
            4, 2264.4, 936.6, 15.29, 1, 1.007,
            0, 2368.4, 970.7, 16.16, 0.928, 0.919,
            5, 2712.1, 1117.8, 30.16, 0.976, 1.002,
            0, 2806.6, 1170.8, 31.28, 0.921, 0.912,
        };
    }

    // ------------------------------------------------------------------ light on the metal
    // Shading curves: how bright each surface is, by direction and depth, measured from the watch's photo on gphg.org.
    static partial class Steel
    {
        // crystal edge / lip: 192 steps along the opening x 25 depths x rgb
        static readonly byte[] RimT = Convert.FromBase64String(
            "zM3Svb/EXFtdwsLGwszVmaa1iZakgImUiImRpJ6hwri78/Dw8ff57ff7vszSanN7XF9jW1pcYV9emZeXsbGytre4uLi6v7/Ay8rLzM/Tub3DQkNFw8TJt8" +
            "LMi5infoyac4CMbHR9g36CvbCy9PDv8fX37vb6y9ngeIKKXmJoXF1eZmRim5qZtbW3t7i5ubm7wsLDzczNzc/Tu8DGP0FFraywsLrDgI6dc4OTYnaETltm" +
            "VlJYoJOU8Ovq8PLz7PP3zt7jgIuTZm10Y2JlZGNimJeXubi6uLm6u7u8wsLDzMzMz9DUvsTMREdLkI2RqbS7d4SQanyKWXB+QFBZP0BEiX+A5+Lg7e/w6v" +
            "D00N/mkZ6ne4CGc3N2ZWRll5aWubm7tre4urq8w8PEysrL0NDUwMjPQ0dNd3V4p7C3dYKNZHeDVW55OktTMTU4cGlp3tnX6+3v5uzx1OLopbK7iZCXenuA" +
            "bm1vmpqbubm7tbW3urq8xcXGyMjJ0NHWwszTQklPVFJUnqSqdoGKX3F9UmlzNkhOKi8yUk1Pvrm5zsbA3N7U1eHjtMHKmaGof4CEd3Z3nJyduLm7tbW3ur" +
            "q8yMjJyMfIz9DVxc7VR09VODY3k5ecdH2EWWduTmRrMkZLKCwwOTY5m5WVvaub2da91uHhucXNqbK4h4iMgYCBm5uct7i6tba3vLy9ycnLyMfIzs/Uy9Pa" +
            "XGVrKCcnjZGWcHmAVGBmSFpgMkJHKS4xPzs/joeHrpSC08qt1+Hgv8nQucLIlpqfjIyPkZGSsrK0tra4vr7AyMjJy8vMzs7Tz9bdYWpwJyUmlJicb3d/Tl" +
            "ZeRlBUOkdMRkpNaGdrmZSV1Mi8393U2+HlyNHYytLYnqOnlJWXiImKp6iqtLW2v7/BxMPFzs3O0dDU0tnfYGlwIyMjnKClcHd+SlBWSExQaW5ykpWYi4uP" +
            "oJ2f083M4N/i3eDm0tng1t7mpKuwmZudgoSFm5yesbK0v7/Bw8LEz83O09PX193iZG50FxcXm56hcHZ9R0tRR0hMhYSInqGkh4iLnpuezcnJ397i3uDl29" +
            "/m4OjwtLrApaiqhomKlZiaqaqtv7/BxMPEzszN1dXZ2+Dkf4mOERARkpOWc3mARklPRERHbGpsmp2ff4GElJKWw7673tzY4OHj4uTq5+/1wMfMrK6xjI+R" +
            "k5aZo6Snvby+xsXGzczM1tba3eHklqCjDQwOkpOWgIiPRUhOPz9CQUFCk5SVhIWIiIaLv7m339zb4uLk5ujs7PP4y9LXrrGzkZSWkJOWnp6iubi6xsXG0t" +
            "DQ19ba3uHloqqtDAsMk5SWkZmgRUlPPkBDOTk7gYGCgIGEbmpvwrq84d/i4+Tm6Ojr7/T30treqa2wkpWXjY+Sm5yftLS1xcPE09LS19fb3+LmrrS3CwsL" +
            "lZOWmaGoRUtRQENGOTs9cnN2cXR2TkhLu7S44uDk4+Pm5+fp8fP23eXoqa6yk5aZiYuOmZqdsLCyw8LC1tXV2djc4+XpvsTGDAwMioiKnKKpSlBXQkZKOT" +
            "w/aGxuZWhrPjg7r6er4t/j4+Pm5+Xm8fLz5ezurbK1l5mciIqNmZqdr7CxwsHB19bV2tre5ufrxszODAwNeXZ4naCmVltiQUNIODo9a25xV1pdNzI2nJOY" +
            "393h4uLl5eLk8fDx6vDysri6mZyfg4aIkpSXrq6wxcTF19XV3Nzf6evuyM7QDA0NaWVmmpyhYmZtQEJHOjw+cnV4SEtPNTE0hHyA3Nnd4+Pl5OHj8e7v7v" +
            "Lzt72/nJ+hgIOFjY6RqqqrxsXG1dPT3dzf6evuydDSCw0OW1ZYm5ugbnN5QkRKP0BDd3p+PkFENDI0bWVp2tXZ4uHj4uHi7uzt8PL0v8XGoaaof4OGjI2Q" +
            "qKipx8bH09LS3dzg6evuzdTVDQ4PUExOnZ6ic3h9Q0ZLTU5Sdnt/ODs/NTI0W1JV2NLV4+Lj4uHj6+rr7/LzxcvMpqqsgoaIj5CTp6eox8XG09HR3dzf6u" +
            "vu0tjaDhARR0RGoaKmeHyBS05TbHB1Z250ODxANTM0S0FE2NHU4+Lk4uLk5+jp7fDxxMjLqKyuhYmKkpSWq6qrysnJ0tHR3dzf6+3v09rbDhARPzw9oqOm" +
            "d3t/WVlei5OaYGlxOj1CNDM1PTU308vO4+Lk4uLk5OXo5+zvvsPHoqSlhYiJk5SVr66vy8rK0M7P4N/i7e/y0dnaDRARNzQ1oqOme3+EY2RqmKCnXGZuPE" +
            "BFNDI1Mistwbi84+Hj4uPk4+Tn5Ontu8DFnJ+ghIaGk5SUtLO0zczNzMvL4+Pm7fHzws3OCw0PLiwtoqKlf4GHamtwnaSsXGdwPkJIMjI1KyUop56i4t/i" +
            "4eLk4uTm4ufrwMXImp2fgoOEk5OUtLS1zMvMyMjJ5eXn7PL1sLu9CAkLJSEin56hiouPi46Sn6iwYWx2P0RKMDE0KCQmhXyA49/h4eLk4eLk3uLlxsrNmJ" +
            "uef3+Ak5OUs7O0ysnKyMjJ5ubp7PP2n6yvBwgJHxoanZmbmpict7zAnqqyaneCQUZOMDEzJyMlbmZp5eHk4OLj3+Dj1tfay87RnJ+heXt8kpKSsrKzxcXG" +
            "yMjK5ubp6/P2mKaqBwgJHBYWmpSWoZ+iw8jMmqWucX2JQkhQLzEzJyQlWVFU5eHj4eLk3t/i0dLVz9HTm52fdnd4j4+QsbGyvr6/xcXG5ubp6fH0kaCkBw" +
            "gKGBISmZKToJ+ivMHFoay1e4iVRU1VLzE0JiMlPTc639re4eLk3d/hz9DT0NHTnqChdXZ3iIiJsLCyu7u8v7/A5+fr5+/zjJyiCAgLFhAQlpCRnJqdur3D" +
            "rbfAhJKfSFFbLzI1JSMlLScr1tHV4eLk29zezM3Oz9DRnqChcnN0f3+Ara2uuLi6urq86ent5e7yg5WbCAgLEw4NlY2PnJmdxcfMxM7XnKy4UFxnMDM3Ji" +
            "MlJiEk0s/S3+Dj09XXxMTEysvNoKKjcHBxeXl6p6epuLi6urq86ens5O3xhZSaCAkLEQwLk4uNoJuf1NXa09zktMbUXW15MDQ5JyQmIx4izMrN3N3gycvN" +
            "urq7w8TGo6Wna21udXV3oqGjtra4urq85+js4Onug5GXCAoLEAsKkIiJpJ2h3d3h2eHpvtDebX2LMDU8KCYoIBwfubi62t3gxsrMsbKzvr/BpaiqaGprcX" +
            "BynJyetLS2t7e55efq1uDlfoySCAsMEAoJjoaIpp+k4uLm2+Tsw9bkeoydMThAKCcpHhweoaCi293hy87Sqqutubu8qKyuZmlqaWhqlZWXsbGzs7O15Obp" +
            "ytXadIKJCQoLEAoJj4WIsKir5ubp3efuyNvohJioND1GJycrHhwefHp93d/izNDUp6irtLW3rLCxZ2prYF5gjIyNr6+wra2v4+bqvcnPbHuBCQoLEAoIkI" +
            "aHtauv6+rt4env0ODtkaa3OENNKCksHx0gYV9i3N3hxsnNo6Wor6+yrLCxaWxsWFZXhIKEr6+xra6v4ubqsr/GZ3V7CQoKEAkIkYWGt6yu7uzv5uzy1uTx" +
            "nrLCP0tVKSsuISAiRkRH29zgwMPHnZ6ipqeqqa6vbG9wUVBRfnx+rKyusLGy4uXqqbW7ZnV5CgsLEAkIjH5/sKOl8e7w6e/02ujzqL3MRVNeKSwvIyIkMz" +
            "Ez19ncs7e6lJSXn6Cjpaqsb3J0TEtNend6qqqssbKz3+Pon6mwaXd7CgsMEQoJh3h5sKCi8+/w6/H13uv0ssjWTFtnKi0xJCIlJyUn0tTWpamrj5CSmJqd" +
            "n6OmcXR2SEdKd3R3qaiqsbGz2t/jmKGobXl9CgwMEgsKiHh4s6Gj9PDx7fH24O32u9LfVWVyKS4zIyIlIR8hwMLEeHl8jo+Rk5WYmp2hdXh7R0VIdXJ0pa" +
            "Snr7Cy09jcj5idbnl9CwwNFA0MfW1ssqGi9vHy7vL24u73wdflXXB8Ki81IyMmHhwepqapent9kpOWjpCTlZiceHt+RkRGcG1xo6Klra2vy8/TiZKXcnyA" +
            "DAwOFQ0NdWRjtaKj9/Hy7/P35PD4xtzpZnmGLDI4JSUnHx0gjIyOkJKTmZqdiIqNjZGVeXx/REJEbWproaCiqqqtwcXKho2TeYOHDQ4QFg4Nd2VkvKmo9+" +
            "/w8vT35vH4yN7rbH+MLjU7JiYpIiEkdnJ1np2fpqqrgIOGiIqOeHx/QkBCamZnoaCjqqqtur3BgoiNeoWIDQ8RFg4Njnt6xbKx9u7u8/T36PL4zN/rcYOR" +
            "MTc+KCcqJiQnYlxgramtsLW3en2AgYOHdnl8QD5AbGhqpKKlrKyvs7a6fYKHeYWHDhARFg4OnYuJwa6u9Ozs8/T36PH3zt/rdYiVNDpBKCcrKScpUk9Spq" +
            "Sor7W3eHt/foGFc3d6PTw/cWxwpaKmsbG0qq2xe4CEfYiKDhASFw8PloSDt6Wl9Ozs8fP15/D2zuHse46cNjxEJygrKSgqS0pNj4+RoaSme36CfYCEc3V4" +
            "PTs+enV5p6WptLS3oKKneX+DhpCTDxIUGBERgnNyp5aW8+zs7/H15fD3z+PugpelOEBIKCkrKiosSElNe3x9mZycfoKGfH+EcXR4Pjw+f3t+q6qusrO3m5" +
            "2ieX6CiZOWEBIUGhITgHBwnY2M8uzs7vH05fD3z+Tvh5yqO0NLKSotKystSUtObm1vnJ6dgISIenyCcnR3QD4/hYCCsrK2ra6xlZideX2BipSXEBIUGxMU" +
            "hnd3nIuL8uvs7e/05e/3z+TviqCuPEVOKywvKywuTU5TXl5fnJycgYWIenyBc3Z5REBCiIKEuLe6qKmsj5OXeH2Bh5GVDxIUHBUUkICAoI+O8urq7e/z5e" +
            "720OTvjaOwPkhRLC0wKywvU1VaU1FUnZycgoeKen2BdXh7SENFioGEu7m8pqeqio6Sen6ChZCSDxITHRYVjn9+noyL8+rq7e/y5O300OTuj6SyQUpULC0w" +
            "KysvXWFoS0pOm5mZhYmLeXyAdnh7TUdJjoSGvbu+pqaqhIiLe3+Cgo6QDxETHhcWk4OCopCP8ujp7e7x5O310OTwj6SxQUxVKywwKiotZGpySUlOpKOmg4" +
            "mLdXd7dXZ5UUlMkoeJvru+paapf4OFfoGEgYyPEBISHxcWlYaFopCP8efo7O3w4u30z+Pwj6SyQUxWKywwKSotaHB4R0hNt7i8gIaLcnV5c3V3U0tMloqL" +
            "vbq8pqirfYCDf4OGgYuOEBMTHxcXloaFpJKS7+bn6+zv4ezzz+TwkKe2Qk5XKywwKSosa3N6TE5Ryc7QeoKHcHN4c3Z3V05Pmo2Ou7e5qaqtfX+Df4OGgo" +
            "2OEhQUIRgXl4WFrZub6+Pk6uvv4Ovyz+PvlKm5RlFZKy0wKCkrbXV9UFVbyc7ReIGFcHN3dXd5X1ZXn5GRurW3q6ywfX+CgISHfYeJExQVIxoZnIqKu6uq" +
            "6eLk6+vv4OryzeHuk6m4R1NbKy0wKCgqcnuDVl5lvcHEeoKGcHJ2d3d7aF9eppeXura3ra6wenx/goWId4GDERMTJxwbpZSUwLOz5+Hk6uvv3+nwzeDtkq" +
            "i2R1JaLC4xKSgqd4KJYm11qq2xfIKGcHF2eXd7cWZlrp+duba2rq+xdnh7g4aJdH6AERITKBwcpJSUvLCw5+Ll6erv3ujwzN/rj6a1RVFZLC4wKikrfIeN" +
            "cH+Gn6WoeoCFcG90eHR3e2xrtqaktbKzq6yvdnd6g4eKc32ADw8QKR0coZKTtqqr5eHk5unu3ufuzN7qjqS0RVBZLC0wLCosgo2TfIySlp2hdXyCa2pud2" +
            "9zhXNxu6upr6yto6WoeHl8hYeKcXx/Dw8PKBwcno+Qs6eo497h5Oft3ObuyNvni6GxRE9ZLC0wLisuiZOaiJqgiZOZb3Z9Y2Jmc2tujXl3va6sqqeomZqe" +
            "fH2Ah4mMcHt+Dw8QKBwbn4+Qsqen39ve4ebr2uTtw9bkhZyrQU1WLC0wLywvjZiekaGmfomPbnZ9W1pfbWJlk3x6va+tpqSllJWZfX6CiIqNcHp9EBAQJx" +
            "wbn4+Rt6yt3Nrd3ePp1uLsvNDfgpioPklSLS4wLy0wjpmflaqueICGb3d+U1NXZltclX57va+toaChkJGWfn6BiIuNcnx+Dw8RKB4doJGSsamr19fc2d/n" +
            "0eDrtcraf5WlPEdQLS4xLSwvjpWam7C1dn+EcXyET1BUYldYl358u66tmJibioqPfn6Bh4qNdX+BDg8QKSEgoZSXqaKm1tfc1t7mzd7qscfYfZSlPUZQLS" +
            "4yLCsuipGXoLO4cXqAc4CKTk5TYVVWmYB/t6usiomNfn6Dfn+DhomNeIOFDg8QKyUkopeaopug1tje0t3ly93qsMfYfJOkPUdQLS8yKyosho6TpbW6cnyB" +
            "eYaOTk5TYFVWmoODsaanfX2BcHF1gIGFh4uOfYeKDhARKyUlnJKWn5id293j0Nzmy9zqsMfZfZSlPUdQLi8zKioth46SprS5d3t+iJOYSktPX1NVm4aGqa" +
            "GhcHF1ZWdrg4WIiY2QgYuNDhARKyYmg3x/mJCU3+Hnz9zmytzpsMfYfZSkPUdPLzAzKyotiI6Tp7K2h4eEnqenQUNHXVBSnIiJoZqbZmdrXF1hiYuOjJCT" +
            "hI+QDhESLCgqaWNmh32A4+Tp0N3mytvorsbXfJKiPUdPMC8yKyoti5CVo6yuk5KNq7WyOj1AWU1OnYqLmJOUXV9jUlNXjY+SjZGTgo6ODhERMCwtc25xiH" +
            "+C4+Tp0d7mytzorMTWeI+fO0RMLy8yLCstjZOXnqeqmZiUt8C/ODo9WUxNn46PlI+RWFldSEpNjpCUio6SfYqLDQ4PNC4veHR3joOG4+Lm09/nydzoqMLT" +
            "c4iXOkJKLi8xKykrj5SYlqCimpaUytLQOTw/VkxLn5GQkY2PVFZaP0FFjpCUiI2QeoaHDAwNNzEyd2xvlIeJ4uDj1N/nx9rmpb7Ob4OSOD9GLS4vKigqkZ" +
            "ecj5mbkIaC1NnWPkJFVUxMn5OTjIuOTVFVODo+jI+ShoyPdoOECwsMOTM0c2lql4iJ5OHj1d/lwtfioLnJa36MNjxDLC0uKCcplpyhhZKTb2Vg1NfTSk9T" +
            "VExMnpWVhoeKREhMNTc7jI6ShIqMcX1+CwoLPzc5i4GDnpKT5OHj1N7kwNTgnbTEZniGNDpAKywtJiUnl6CleYWHZ15ZzdHOUVlbU01Nn5iZfX+COz9CNT" +
            "Y6i4yQgoiLZ3N1CgkKSkFCo5eZo5ia4+Hj1N7iwdPfm7HAYXSCMjg/KistJCQnlqKnaHZ5bGNhyM7NT1lbUk1OnZiZc3d6NTk8NDY5jIyRgYeKYGttCQgK" +
            "UEZHqJ2fpZyd4uDi09vgw9TgmK+/XnF/Mjg/KSosIyMmlKSpVmRngnl8x83PSlNWUk5Qm5macXR3NDg6NDY4jY6Sg4qNXmhsCQgKT0ZHn5WXpJuc4eDi0t" +
            "ngxNXgmK6/XnKAMjk/KSksIyInkaWsSFRaenBzyc/QSlNWVFBUm5qbcXV4Njo8NDY4jpCUhY2RW2ZoCAgJSERGcGtwmpGT4eDi0NjewdLdmK+/YXSCMzpC" +
            "KCkrIiImjaSrO0lPX1JTyc7NTlhbWVZbm52fbXN2ODw/Nzg7j5GViZGUV2NlCAgJR0VIVlNXkYaJ4+Hky9LYu8rUlqy8Y3WCNTxDKCkrIiImiqGpMTxDU0" +
            "dFwsrHVF5hZGJnoKKlanBzQENGPj9CjZCUiZGVT1xdCAcIUE1PXFddnZSW5OTlwcnQtMTNkKWzYG97NjxDKSorIyIngpiiJC0zZlxauMbFT1dcc3F1oqao" +
            "bG9yWVpeX2BkjpKVi5OYR1FUCAcIVlNWYFlfrKOm5Obot8HHr73Ii52qW2hzNjtBKiosJCUpeIyVHCIokpCRs8TGS1FWhIOGpqirbm9ycHF0fn+DjpKWi5" +
            "WaO0RHCQcIVlNXWlNYtq2w4+jqsLrBqbfBhJOfV2FrNjo/KyosJyktcoSMHiImr6+xrsDDT1ValJSWq62ub3ByfHx/kZOWkJSYjJabLjY5CQcIVVJWVE1S" +
            "tauv5Onrrbe+prK8gY6aVFxmNjg9KyosKi0xbHuDJygss7O0s8LGW2FlpKOks7S2cHFzhoaJoaOmj5OYjZabKTE0CQcIY19jbWdrrqeq4+jrrba+oK24fo" +
            "yXUFhhMzY6KikrLDA1ZnR6MjA0tri6pre6b3V5sbCxvL2+a2xujY6Qra+xkJOXjpicJSwuCgcIi4WGqaSns7C03+TntL3CorC6hJKgTFZhMDI3KScqLjE1" +
            "XWVqPj1At7rAkJ6meoCFvbu9wsPEamttmJiasrO1k5WZkZqeJSstDAgJoZmZrqmsv73A2uDkvcXLqbfBi52rSVZhLC80JSUnLTA0UlVaTExQub/HiJaeho" +
            "qRyMfIxMXFaWprnZ2ftba4lpeblJyfJistDwsLqaCgr6utysrM1tvfwsrQr77Hip6tSFZhKi4zIyQmLi8zRkdLX19jvsXMkZ+nlZme0dHSw8TEbGxtoaGj" +
            "urq8mZqemqGkLTM1FRARs6ursa2uz8/S0dbZwsrRr7/IhZqoRVNfKS4yIyMlLzAyOzs/eHd8xMnQo6+1qa6z2tvcwMDBc3JzoqKkvL2+m5ygoaeqNjw+GR" +
            "QVurGytLGy0NPVv8XJq7O6mqizeo6dQU5aKi0yJCMlLy8yNjU4j4uPw8fNsrrAwsfK4uPkvLy+dnV4pKSlvb6/n6Glpq2xPkRHHxkavra1t7W20tXZqLC1" +
            "kJmhjJmlcIORPUpVKi0yJCQmMDAyNzQ4pKGlv8DDysvM29vb6erqt7e4fHx9pKSmuru8o6SoqrG1P0ZJKCMjwLm4tbS10dXZoKethY2WhZGcaHqGPEdRKy" +
            "4zJiYoMDAzODU4sq2wvrq52dfV5uXk7u7usrKzgYGCpaWnurq8pqirsbe6Q0lMNjExxL69sK+xw8bKqrG3gouTgo6aZ3aDPUdQLTA1KSksMjEzPTY4yL6/" +
            "yMPC3NjW6+rp8PHxrKythYWHq6uturu9qaqtuL7BPkRIRkBAycbGqKiqtbe7q7O5gouUgo+baXeDPkhSLjI3KysuMzE0RDo92dHRzMjF39rY7u3r8fLypa" +
            "Wnh4eJsLCyuLm7rq+zwMbKNzw/VE5NzczMra6xur7DnaWsg4uUhJGdbXuIQEpVMDQ6LS4xNDE0T0ZI5d/gzMjI6OPi8O/t8PLynJyeiYmLtrW4tra4uLm8" +
            "xMvPMTQ1YVlYzszMsrK2xsvRi5ObiI+Zh5OecYCNQk1YMjU7LzAzNDI0X1da5eDhysXE8Ozq8PDv7vHxjpCSkJCTurm7sbGzv8DDyM/TMjY2dG1rzMvKr7" +
            "C0ytDWipKajZWfjZmleIeVR1JdNDg+MjI1NjM0dWtt6OPk0crI8+/r8fLw6Oztg4aInp6gurq8r6+xw8THy9HVMjU2g3t6y8nJqKisz9TZlZykmKGplqOw" +
            "fo+cTFdiNzpANTU4OjQ1kYKE8Ovr1c3L9PDq8vPw3uPkeXt9paWmvb2/r6+xyMrM0NXZMzY3jYaGyMfIl5icys7Upq20oquznqu4gpOhUFtmODxCNzY5Pz" +
            "Y3rZ+f9fPy08vJ9e/p8/XyzdLTcHF0paanvr7As7O1ztDS1NncOTo8l5KSxcTGiImNwcTKsLe+rbe/q7nEh5imVGFtOD1CNjU4Qzc6xba39fTz0crJ9e/p" +
            "8/Xzs7i7Z2hro6Olw8PEtre50tPV19zePT4/op+gwcHDgoOHvb/Fr7S8q7S8qrjCiJmoV2VyOT5ENjU4ST1A1MjK8vHxz8bG9O7q8PPyl5yfYWJkoaCiw8" +
            "PEubq71dXY2d7gQEJDqqepu7y+hYaKub3Cn6WrqLC5prO+iZqpWGh0OkBGNjU4T0VH18zP6unp1MrI8+7p6/Due4CDXl1foqCiwsLEuru81tfZ2d7gQ0RF" +
            "rqyusLCzj5CUsLa8j5eemqKsmqaxh5elWGdzOkFHNjU4VUtO1c3P19PT3dPP7+zo5OrpYWZoXl1foZ+iv8DCu7y+2Nnb2d3fRkdJtLGzqamsmp2ho6uyiY" +
            "+YlJymlaCshJSjV2VyO0FJNTU4WlFU1c7RwLq5593Z7Ovn1dzcU1daYmFjnZyfvb7Auru92dnb1trcUlJUuri6p6irn6KnmqOripGZkZmikp2pgpGhWGZ0" +
            "O0NKNzY6Zl5h3NjbtK6t6eLf6ennwcnLT1JVZmVomZmbvL2/ubu82Nnb0dXYXFtewb/Bra+yn6SqjJSciY6Xj5eflZ+rhJOiXGx5PUVNOTc8dW503Nndsa" +
            "qs5+Hg5efnqrK1TE1RZmZolpaZu7u+u72/1tjay9DRaGdqv73ArK+zn6WsipGZjJKblpylmqWwh5elYXB+QUlQPTo/jIiN1dXZtrCz5N/f4eTmk5ufSElN" +
            "ZmZomZqcvr/Bv8DC1NbYx8rNeXh7uri8qaywoKasjJOckpegnKKsnqm0jJ2qZ3eDREtSQ0FGpKOoysrPvri64N3d3uLlfISIRkZLbGtunZ2gvr/CwsTF09" +
            "TXxcbJk5KVtbW5o6WqpKmwnqSsoqixpau1o625kaCubXuHSE5WUVBUubu/v7/FyMLE3tvc2eDjaHB0S0tPeHh7oqOmwMHDxMXH0tPWwsPGnp6is7O2nqCk" +
            "p6uyp621qa+4rbO8qLK9lKOxcX6LTVFZZWRpxcfNtLS4z8nL29na0treWmFkV1ZahISHp6erwMDDw8PF0tLWvsDEnZ6irKywnp+kq661qq+3qrC4q7O8p7" +
            "G8lqWydYGNU1dfeHh9xcbLrauv1NDQ19fZxtDUU1hbZWVnjo6Sr7CzxMXHwsLE0tLWu73BlZWamZqfpKWqr7G4rbG5q7C4q7K7p7G8mKayeYaRWV1kjY2S" +
            "urm+sq+x1dLS09XYt8HGU1VZcXBymZmdurq9xsfIwMHD0dLXt7q/kJGWj4+Tr7C1tbe9s7a9rbK5qrG6pa65mKWwfYiSYWVso6Spsa+zwsDA1NPT0dTYpa" +
            "60W1xgd3d4pKSowsPFycnLv8DC0dLWtbi8lpeblJSYvL3BvsDFvL/FtLnAq7O8pK23mKOvgYqUbnB3vLzAvLu909PR1NbW09fcnKSqY2Vof3+Ar7CzwsLE" +
            "y8zOvb7A0NHWsrS5n56im5qex8nMxsnNw8XKub7ErbS8oaq0mKGshIuVe3yC0dHUz8/Q2drZ2Nra1t3ilqCldHV4hYWHurq9wsLEzs7Qvb2/0dHWs7S5oa" +
            "CiqKeqyMvOyMrOxsjNvsHHsLW9oKmymKCqiIyVi4qQ3dzg19jb2Nra2dvc2OHllZ+kiYqNkI+Rw8PEwcHC0NDSwcHD0tPXtre8p6aos7K1xMXIxcbKxMTJ" +
            "vr/Fr7O6n6ewl5+pi4+WmJed39/j2dve1dfZ19nc1t/imqKnnJ6hnZ2fxsXHwcHC0NDSw8PF1NXYu7zArK2wtbW5v8DEwMHFvr7DuLq/qa61naWul5+ojZ" +
            "GYoaGm3Nzg19rd0dTX09bZ0tndqa+0ra6xq6usycjKwcHCz8/Qx8fI1NXZubu/oqSnsrO3vL7CurzBtri+rrK6oaewnKSul5+pkJWbpqisysrN09bZzdDU" +
            "zdLWz9bavcLGsrO1ubm6ycnLxMPFz8/QysrM1NbZt7q+mp2hr7G3tbi+tLi+rrK6p621naWum6SumaGrk5ifpqiusLG0yMvOxsnNx8zQztTYztLVsbKzwM" +
            "DBzMvNycnL0NDRzc3P1tfawMHFtLa8sra9rbO7sLfAq7K6pq22nqawnKawm6Sul5yjqaqvs7S4xMbKwcPHxMnN0dba297gs7S1v7/AzMzNzMzN0dHSzc3O" +
            "2trdysrOwcPKs7nAqrK6sLnCrLS+p6+6n6m0naeznaawmp+nq6is4d7cxcjJubzAwsbJ1dnc5OXnwMDBu7u7y8vMzMzN0NDRysrL3Nzfzs/Tu7/Gsbe/rL" +
            "S9s73GrrjCqbK+oqy3n6i0oKiynqKqq6ir7OnlwcbDtLa4xMbK293g6errzc3OuLe3zc3NzM3OzMzNxsbH3d7h0dLXub3EsrjAsrvDuMPNsb3Iq7fCpbC8" +
            "oau3oaq0oaWtq6is6eXivsC9s7W3x8jL4OLj7O3v0tLTubm60tLSzM3OyMnLxMXG3t7h1NXYwcTLusDHtr7Hu8bQtsLNr7rGqLTAo625o6u2o6avrqyx6+" +
            "jlxMfFuLq9yszO5OXn7/Dx09PUvr2+19fYy8zNxsfJxsbI3t7g1NXYztHVxcvQusLKwMrUvcjTt8PPrrnGqLO/pq65paiwtrO47e3sztTVvMDEztDT5+jq" +
            "7/Hyz9DRxcbH2NnaxMXGxcXHyMjK3t7g1tbZ3t/hxMfLwsfPxc7Xws3YvMjUsr7LrbjEqrK9qKmyvrq+7vLy0trdwcXK1NXY6Orr7/LzwcLE0tLU1NXXvr" +
            "/Bw8TGx8jK3d3f1tfZ2dvdp6isyczTytPcxM/av8rXt8TQsr3Jr7fCrK21xMLF7vXzz9bZx8nM3Nze6evs7fDxtre43N3ezc/Rury+xcbIxMTG3dze29vd" +
            "5OfqrK+0y8/VzNbfxdDbv8vXu8fTt8HNs7nDtLO529nZ8vn41Nzdz9DT4OLj6Ozs5OfotbW33+DixsjKu72/ycrMvr/B3t3e2tve3eDkrbG3yMzTz9jhx9" +
            "LdwczYvsrVvMbRtrvFvru/7+jm9Pr41t3e09TW4uTk5uvr2dzdubm72drcwMLEvL2/y8vNu7y+3t3f2drdy87VsrW7ur3D09vjy9bhxM/awczXv8nTu8DJ" +
            "w7/D7ubi9Pny2t/f09TW4eTl3uPk0NPVtLS21dbXwMHDvL2/xsfJvb2/3N3f19jcyczTv8DHsbO5193k0dvky9Xfw83YwMnTwsjQxcTJ5ODe6+7p3N/e1N" +
            "TV3uHi0tXYz9HTp6iq0NHSxcbIvb7AwMHDv8DC19bZ1tTX3Nzgz9LWr7C21trh09vlz9jiy9Xfy9LczNDX09TY6Ofo5ebl5OXj3d3d4OLkztDTzM3Pnp6f" +
            "zc3PycnLv8DCvr/BwsPFysnMzczO4ODjz9LVtbi90tbc2d/n2eDp2d7m2d3j3d7j7e7x6uvu5ebp6Ors4uPl3t/jz87Rx8bIn56gyMjJx8jKxMXHwMHDwc" +
            "HDvLy+vLu929vd0tTXvsHG1tfc4ePp5Ofu5efu5eXq7ezv+Pn66uvt5eXo6uzv4eTo3d3izcvOuLS1pqanxcbHwMDCwMDCvr7Av7/Bq6uvpqSn0c7Q3+Dj" +
            "y83Q3N3h6Ojt7O3x7+/z8O/y+Pb3+/z96Ors4uLl5unt3N/l1NTZvri5q6WjsbGxwcLEvr7Avr7AvL2/u7y+pKOonpufzcjI8PDy0dLW4uPn6uvv7+/z8v" +
            "L19fT3+vn6/Pz96Onr19bZ3N7i1tnfwcDEoZaWp6Cdu7q6wMHDwcHDvr/Bvb2/vL2/paSppqSn1tLS8fHz0tPW6ert7e3x8PH09PT39/f5+fn6+Pn64+Tm" +
            "1NPV2tve0dTYqaaql46NrqmnwMDBwcLEwsPFv7/Bv8DCvL2/rq2xwr/D4d/i5OTn2Nnc7u7x7+/y8fH09fX4+Pj68vL04uHj2NXX1dPU4eDhwsPFlpOVop" +
            "2dvLu7w8PFxMTHw8TGwMHDwMDCv7/Bt7a65+fq3d3h09LW5eXo7+/x8PDz8/P1+Pn79/f539/h09DT0MvL1dLP5uXklpWWkY+Pt7a3wcLDxcfIxcbIwsPF" +
            "wsTFwcLEwcLEwsHE8fH1zMzQ0dDV6ens7u7w8PDy9PT2+vr88/T2zcvOxL6/zcbD0s/K4d/fcG9wnJubv8DAwsPEx8jJxcbIw8TGxcbIw8TGwcLExcTH6u" +
            "nsr66y1dTY6urt7ezv7+/x8/P1+vv88PDyhH59cmFZy8G60M7LysvMZ2doo6KiwMHCxMXGx8fJxcbIwsPFxcfJw8TGwMHDx8fK4eHjmZic1dTY5+fr6urt" +
            "7e3w8vL0+vv77+/wU01LPC0lyL61y8zLs7S3a2pqnJycvr6/wcLEw8TGwcLEwMHDw8TGwcLEwMHDzc3Q4eLljIyP0dHV4+To5ubq6+vu8fHz+vr79PT0X1" +
            "paPzEp1MvDx8jJoKGla2prlJOTubq6wMHCw8TGw8TGwsPFwcHDwMHDwMDC2Nfa7u7xh4eKzMzQ3+Dk4uPn6Ojr7+/x+fn79/f4t7O0qJ6W5uDbxcbIjIyP" +
            "bGtsj4+Oubm5wcLEwsPFw8TGxMXHw8TGw8TGw8TG3t3f8fLzgoOGxcXJ2tvf3t/j5OXo7u3v+fn6+Pj51NHTzMTC6+XiyMnLgICEbWtsjIuLuLe4wsLEws" +
            "PFxcbIxsjJxsbIxcbIw8XG3dze8fLzfH2AvL3B1dba2tvf4uLl7Ovt+Pf4+fj51dLUzMLA6+Xh0NDRfn6Bb25uh4aFt7e5wsPFv8DCw8TGxcfJxsfJxsfJ" +
            "w8XG09LU8/P0fX2As7O4zs/U1tbb3t7h6efp9/X2+vr619PVysC+5t3Z39/fhYWHdHJygH99sbGywMHDvr/BwcHDw8TGxMXHxMXHwcPEwb/B9vb3iYmMqq" +
            "qvxcbLzc/U19jc4+Hj9PHy+/z73Nrbx7682dDM7OrqlpWZeXZ3fHl4pKOku7u9uru8vLy+vr7Avr/Bv8DCvr/Bqqmr8fDxpKSmoKCkwcLHxMbLz9DU3dvd" +
            "7enr/Pv74+Ljxb++y8G97urovr7BgH1/e3d2lZOTsrKztba4t7e5ubq8uLi6u7u9ubm7lZSWwr/BxMLDlpWZv8DFw8XKz9DV29nc6OTl+/n57u7uyMTEyr" +
            "677+nj5ubmkI2Qe3d3iIaFrKytsrK0s7S2s7O1tLS2tbW3tbW3hoWIlY2Q19LTmZWYwcDEy8zR1dba3Nve5eLk+Pb29/f2393c0MvK3tjU6+rqnZqcf3p6" +
            "hoOCp6aosrK1srO1sLCys7O1tbW3tLS2i4uNh3x+1tLRo6Civbm819fa2tvf3t7h5uPl9vX1+Pj45uXl1NHRx8TCycfHnJmZg39+iYaFo6Oks7O1srO1sL" +
            "CytLS2t7e5tLS2mJSXgXZ119LPqKSmvri53t7g3Nzg4ODi5uTl9vX09/f35eTk0tHQwb69r6yqm5eWiISCjYqJoqKkr7Cyr6+xsLGztra4tra4sbGzpaGi" +
            "kYiD2tXRo6Chwbu73+Di3Nzg39/h5eTl9/b19vb15eTj09HQw8C+sq6soJuajomHk5CPoqOkrK2vrKyvr6+xs7O1sbK0rq+xj3ddm4x76uTem5WWxsHB3t" +
            "/h3Nzg3t3g5OPk+Pj39fX05eTj1dTSxsPBt7Owp6KgmJKPmZeWo6SmqKmrqamrrq6wr6+xq6yuqaqshG1WtKWW7+zomJGTxsDB3d7g3Nzg3dzf4+Pk+fn4" +
            "8/Py5eTj19TTyMXEura0rKeln5mWnZybpqeqpaaoqKmrr7Cypqepo6SmoaKkgGtXzL+06ennlo2QyMLD3N3e3N3g3Nze5OTl+vr68fHx5OLi1tTTycbEu7" +
            "e1raimoZyapKSkpKSonp6goKGjrq+xoqKknp+hmpudlIN74tjP1dbWlIyNysXG29vc29re3Nvd6Ofo+vr68O/v4+Hg1tPSycXEvLe1r6mnpaCdqausn6Cj" +
            "k5SWl5iaqKmsm5yenJ2flpeZ0Lql6N/Turi3jIODysfH19fZ2Nfb29nc6+rr+vr67+7u4uHg1tPSycbEvbi2sKupqqajrrCylZeajY6SkpOWm5yfk5SWl5" +
            "iajo+S4M2z49rOoJ2biIB/yMbG0NHV09LX2dbZ7Ovs+vr67+7u4+Hh19TTy8fGvrq4s62rsK2rtre6j5CUh4iMjI2QjI2Rh4iLi4yQgIKF2MWr3tbJl5WS" +
            "f3l4w8HCycnNzMzQ1dHV6+jp+vr67+7u4+Hh19TTzMjGv7u5tK6ss6+uvL7CioyQgYKGgYGFent/d3h8eHp9cnN3t5t90Mi8lpSTe3d2uri7wcDGxMTIzs" +
            "rO6OTl+/r68O/v5OLh2NTTzMfGv7q4tK6rsa2rw8bJio6SdXd7cnN2bW9yZ2ltZmdqZ2hrup18zsGvnZuaa2ZmpKCitLO3uLe8wr/C4tzc+/r58fDv5eLh" +
            "2NXTzMfEv7m2s62pramlxsnLkZaaam1xYmRnYWNmWlxfXV5gYGJk0raV0sGpq6ihY2Bhh4aImpqepqWrt7K12NPR+vr48vHv5OLg19TRzcnFwLq2s6yoqq" +
            "SgxMXFo6mtYmZpWFpdWFteU1VXUlVXUlRWzbSd0sGqwbuyVVNUZGRnd3h9h4WLoZqdycLA+vn27Ozq0M3Lz8vH19TQvrm1r6mkpqCcvLy8ur/DYWVpUlNW" +
            "UVNVTE5PTlBRTE5Qp6Gc08a62dbVQkRGOzs/SUlNWlhde3V4sKqp9/b039/gvLi3xcG84uPilZWYc29woZmWsK+vzdLWbHB1U1RXT1FTSktOS01PSkxOmZ" +
            "aZ0M3N3+HkMDI2NDU4QUFFTUxQbWlrnpmZ9PPy3N3fvbq6yMXD0tXYeHuAY19hnJWTpqSj19zff4SJW11gVFZYTE5QTk9ST1BTlpOX0tHS4OLkKSouMTI1" +
            "Pj5BSUhLaWVnmpSU8vLy3N3fwr/Bzs7Qsra7d3l+ZmJkoZqZo6Kg2+DijZKXZ2ptYGJlVVdbU1RXU1VYl5SY0tHTyczOISMnLi4xOjo8RkZIZ2NlmZWV8v" +
            "Hy29vdx8fJztDToKOof3+EbGhqp6KgoJ6d3uLklpufc3V5cHF1Y2VpW11hV1lcmJaZ09PWsbW5ISMmLCwvNzc5RENFZmRkmJaV8vLy2drcy8zOycrNoqSo" +
            "ioqOcm9xramnnZub3+LloaWphIaKf4CEcXN3aWpuYmNmnJue1NXZj5SYISImLCwvNTU3QUFCY2NjlpWU8fLy19jZy8zOxMTIqaqvlZWaeXd5sq6umZiY4u" +
            "TnqKyvjpCUiYqNhIWIent/dHV4oaCkztDVgIWLIiMnLCsvNDQ2Pj4/XV5ejY6O7/DxyMnLt7i6vby+ubq+pKWpgH+CuLW1k5GS5ebosbO3lZaajY6RjI2P" +
            "hoeKhYaJp6erxcbKio6TJScsKysvMjI1OTo7U1VVfX9/4+Tlt7i7hYCEqKSkysvOtbi8i4uNvry9i4qK3+Dhvb/CnZ6hk5OXlJWXj5CSkZKUq6quubq+pa" +
            "itMDM3KCgsMC8yNjY4SUpKam1sw8XGx8jLmZiarqut1NXXyMnOn5+ju7q7kZCRzM3Nz9DSp6iroKGjnp+hmZudmpudqqqurK2wwcXJXWFlKisuMDA0NjY5" +
            "SEdHZGdkio6Nz8/Rzs7QzczO2trc2NndxsfLtLS2q6qrqqqq2tvctre6qKmspaaooaKknqCiqKerpaWpvb/CqK2wUFhdP0RKPD1CSkhJZGZibnJxoaGj19" +
            "bY3t3f3t7g3+Dj3d3gu7u+uLi5oaGizM3NysrMr6+xqKmrpqipoqSmpqWppKSnrKyuwMHEmKOoXmpxUFdeWFthYGJlZ2ptb29xsa+w29rc39/h4uPk4OLk" +
            "zM3QrKyuq6usnp2dzMzMwMDCr6+yrq6wqqqspaSpo6Kmo6KksbCy2dzelJ6mbnqFcnqDg4mPe36BdHR2mZiY1tXS5OPk4+Pk3+Dj0tTXjo6RtLS1fHt7ur" +
            "m41NXWtra5tLS2r7CyoaClnZygmpebpaGj5+boy9LYrLbBqrK8w8jPyczSu7y+uLi219bV4d7g5eTk4OLkxcfLdnZ5n52fdnRytLOy1dbXtre5tra4r7Cy" +
            "oKCjmpidlpCVsamp6ujp5Obq4eTq5erw6u3y5Ojs3uHk3N3f2dja3NbW5uTi1NnahYeKamZojYqHfnp4t7e3xMbHtLW3tbW3sLCyn5+jm5iej4aKyr+67u" +
            "zs7O7x7vD08PH18PH27PDz4unu2tvg0MvO0crJ1dPRlZqdWE5Nb2hmjYqHnJqZvb2/uru9tbW3tra4srK0qKirqKWpl4uN1szI7u3s7fD07/H17/H08PL0" +
            "7/X32OTpxM3OhIiHwMHAlp2jTUpNVElFenJvnJmWtbS1vLy9urq8uLm7tre5tLS2sbG1sK6xnpSV19HP6Orp5+vu5ens5ujr6+vu7fL0097ducO9b3Nutb" +
            "3CcHmARD9BWE5LfXZzpaKgt7e4uLi6ubm7uLi6tra4t7e4tLO3uri8rq2xzMzP09fbw8bLzdDU0tHS5N/f7u7u4ebl3ObgtLy8tMHHYWduSENFXFNSfHZ0" +
            "qaemtLS1sbGztra4ubm6ubm5vr29urq9xsfKtLe+s7nClZukj4ySraaozMLD6N7a8Oji8PDm7fHv4vD2o7G6WFpfVVFRY11ci4aFq6qpsLCxrq6wtLO0vr" +
            "y9xcPD09HQvb2/z9barbW8oKuzdHh/dWxupZmY1snF9eje9urR9fTd8PPv5fP4fYiPUE9SYV1benZ0q6mpq6usr6+xrq2vt7a2xcPC1tTT5OPiurq81d3i" +
            "oauzmKSudnqBdGttqpqY3c/L+O3j+e3T+Pbd8/Xx6fb5eYOLT09SYl5chH99sK+vra2ur6+xsLCxuLa3x8TE2tfW5uTkubi7yM7Ttr7EpLK6g4uUgXyAqJ" +
            "+g18nG8OTc+O3l+vn0+Pr68fr7s8LHW19kXVtbdXBupqSlqamqr6+xsrGztbS2wsDB19TU5OLiv77Cu7q8s7m/p7W+k5uklJefmZyhrKiq0MPA8OPg+ff1" +
            "+vr79vv86vj6tMDGZ2ltXltbbmxrmpmZqqmrs7O1tbS2uLi5ycfI29naycnMvry/rauvsLa9tbzFo6u0lZuilJWbo56h1sfH8ebk+vj3+Pv88fv93+zxnq" +
            "iwW11fTUtNZWJinpydra2utLS2tLS2tbS2y8nKzs7RxsbKpKKmpKOm1NzkrrjCmKGrkZegkZKYqaSo2MzM9/Ly9Pv75fr8ydvjrLa/aXF3R0dKT0tLgX9+" +
            "qaiptbW3t7e5r6+wv76/z8/SysrNqaerkY6Q2eDntMDLm6ezkZumjpKakpOYtrC06+rs5vr7wPL3aYCRd3qEcnqBRkdKTElJc29upKOktLO1u7y+sLCxvb" +
            "y9zs7SyMjMpqWpkI2Q1dzksb3Jl6SyjJahkJaemJmesq2y4+fr3vn6rujwRFdmVVdfZmpwSktOUE5OenZ1qKentLS2vLy+tLS1wMDBzM3Rw8TIiYiLqqmt" +
            "y9LaqLTBkqCuiJGckZObpaGmu7S46e3u5vj6x/D2bH+LXGBoXWBkVVVWV1VUjYqKq6qqtLS2ubm7urq7xsbH");
        // case ring: 72 directions x 69 radii (1400..1740)
        static readonly byte[] RingT = Convert.FromBase64String(
            "aWlpaWl4s6GUkaqrusrNt459uM6tp6uupbOdjaahmZydkJ6YjpCkjZSTl5aWlJqNlZWamKOhqaemnKyqvtjf4dS9oZGRVlZWVlZ4r4iCkZWZrLu7nn15us" +
            "OhnaOen5udlJWQioeQgY6Jg4aVgYaDhY2EhpSKb46Ngoh/iouOhpKcrczW18ijlYaGUlJSUlJ8oGZkdH+JlaOjnY6Ioq6IfIGCg3+CfH15eXZ2ZXJxYmV6" +
            "a3NnaWFnYHFpXm1lZ3Nhc3p4YXJ9mrzDw8CvqZiYTExMTEyBkE9RY2V4fZKjuqedlZlmW11dY19fb1VbXFdTUVtUUENfR15SUllHR1NLTVFHTFxOXWJSU0" +
            "tnhJuous7FuaamSEhISEiGh0U3RUtXVXSvz76rj3g/PkI+Pj9EVTxHSD49LkY2ODNCMjo+LkQwMDQxNUgzNEJAOUcwPjk/a2iGttvSv6ysSkpKSkqIczU4" +
            "O0NFT2y+1ce2m2kyNTc3NjdCYTA6PDUvMDgpLyw8JywwKjAvLTQuLkMtLjQzLUomLCw3WFhhw93XxbGxV1dXV1ePcTw/N1RGUHS91cy1rnEuNjg8Ojc/WT" +
            "tDPkEyOEUpMyxFLTw5Lzs5KzszNDgxNzU0MUEwMDA8WFRfxt3exrKyfn5+fn6qcHSEWHdhYHzD2s6wu3EtNzk/QDdAVz9OPlw+TWFIVkpkUWZgTFxcSWdY" +
            "YV5NVUxIR1NZT0tPd1Fkwd7fvKmpp6enp6fJbZaugoqFYIXJ186qxHcrMzc/P0VDWldfVFZYYHZTZ2R9Ynh0am2GYoVndW16XnFbZX56fGRshVZkvN3fuq" +
            "ioxMTExMTXaqq5l4edbY/R1cqqbj0iKDI6QVVLUkF2YFxhZH9bcGqAZoOEfXGNb4d+h2SSZHZ1e21vfnN9h0dpvNrbwa6u4ODg4ODSdK+4tJGif6LS1sCX" +
            "2XUrLz4/Q15eWFtwbWJpaYhkenGEao6VkXaVfYmUaICPgoV9hI1/jYCLiE93vdbewa6u7+/v7+/JgbC4s5ingafS1sCW3HYqN0A/Q1RsZFV2c3VZd4J5bX" +
            "yTfIyWlpGSkpOeioaYiJOMhZB0lJaQoFV/td3gvqur8vLy8vKyjL2ztJqejLbY17yW4nMwPT5CR1NdYGlmgHV5bomDioibeJqZpZKYkZKjlo+ekIabiph/" +
            "l5mYqkeXwNzev6ys39/f39+Npr2wt5+djsPX0bGV53wxQjxFT1pjb2dxfH91gYuQl4KkfKmhoZyXqJy3nZ6kmZmYmaKLpKabrlyZydrhvqurjo6Ojo5ioM" +
            "O1vKOgl8fayqWf5og6Pj5JWV5te2t8e4Nsh4eVmY2ijpycnaOcqKyyoJqvnqGnmbKHoaegoHKgzt/hvKmpTk5OTk5bn725t6OindDYw6Oy5o83N0NGW1x0" +
            "dnZqio56kYuHoIqknpufqbGkqKC9qqaxrqGsnaeVr6Stk2qxzuDhtqSkQ0NDQ0Nel8W6tqucrdLbupjB4YM1OEBPXGZjd3V8gYeAloeLj4WglqGppa+isr" +
            "Owr6G9qqOzobiQtayemW600d7ft6WlS0tLS0t4pca+t6SZtNXSspbL3pM2P0FWWmJ4fXV8hJKEjZCAi4mhnKyosKyirauxtKO9t7GrqL6irLWttn6x0N7h" +
            "taKib29vb2+SvcfBt7qbvNHUsJ5tiU8tMTZCRlxjgGaFhI2TlJGGlZGfpaixtK2qqbKxrbLFuKyto72rs8CovXq20d7fsqGheHh4eHi0ws7BvrOfydnMq5" +
            "Tb3pFDSkxWVWVuhX53hYmhm5ONn5mdrqS6t62ypLiwpLXBt6WtpbOwqrOzu5S82eLetKKio6Ojo6PFwMzHw6er0Ne9qJfb3pVHSkdgWmZtfHiKfJKRj5WT" +
            "o5ilobSvsrqyqre0pKy0ua6pta24sLitxI+33eHet6WlxsbGxsbMzM7PvaSy1tW4opzT25FDRkxjXmltfnyBeZmJh5OUmZWYpK+rqqW0q6a0ra6zrKydq7" +
            "HDp7eus5653eTYsqGhwsLCwsLOycXMvZ3F2s+znKjT45lNR0NmaHNxdIJ9eZCOe46Xj5Wco52pqaizmaelraa2s6+gq628o7OstbG34ubZtaKiqampqdvG" +
            "xMbIx5HU18mxnbLX4ZZOSUljXWdob3SCfH6BhI2YipWKn5ugo6uzoayoqLCusqihoayyorG4raPD4uTXsqCg0NDQ0OC8xL+7uZ/Y1cexnLvV4JtGT1RmVH" +
            "Zugm6AfX56hoyPepCEmqqcpKe9mK2lp6yjra+op6+5mK60pKDA4+TXsZ+fw8PD28i4xb26n7rX1Maqm77U4Y1BS1FbU21weXhyc4CBfI2Mg4yUmp6eo5Ww" +
            "oqujn56gp6qjn6q+mrGgsKy95ebUtKKizb7F1be6wrmxncnY07emmLnP24pJT01aW2Nicmh0cI16coSLd4SIjpmYm5uioKSglZmkoKSTn6S6maadp6bF4u" +
            "PQrJubvb/HxauxtrCyqtfa0LaocWCVuWc3PDtHT1JZYGpgcH93cIKFdn+FipOSmZihnpmhmpSlk5eYm6KokKyVppzI4eTMq5qauLTEu7Css7GtttjbzLSl" +
            "orvX4JRKVVVnYV5oc3FscHJ0b4B/dXqDhY2Nl5WgnI2hoJmol6KTnqmmkaiXnJvK5OLJrJububDAtrWeubWpx9vcy7anssPc5JZWUl5scG9uhHx0fX18hY" +
            "+PhY6OiIuPmKCZmoSdnpWvhpiUlZmjmKeep6HS5d/Lr52dsqa9t7Sjtbyj0Nvcy7irucjg5JVgYXCAb397lYeBjJSEmJOLi5WRk5qTkq2flI2iop+yiKGY" +
            "mpmalq6eo7fV5ePOuKamsrS2t7SytL6z1dzdzr2xu8zd4JFhYWx9ioiEjouSiJ+VhJygi56djpqWkaSooqKtqpm0nKeUo52hm7CbpL3W5+DMvKmpsbS4uL" +
            "iyvL682t3e0sK5u87g359gbWSAh5WIkpqUkJ6PhqKnlp2NlJecn6WsrquwpaKqo6KgqaSsoLGlpbnX5uDRw6+vtL24uLGsu7S+2+Hd0MK9wNDj36NpbmaI" +
            "ipyXj5mMhKibkJ6ZmKeMnZKno6qmsaalp6m1sq6oo7G2nqWppLzb6OLRxrKypLmxvqunuanH3uLd0sTAxdHl4KNmZ2aDhaKRkaGLk6yejKmWjaaSmaCloa" +
            "2msp61raG6rKqnrK6pmK2qocDe6ubVy7e3m7Wst6mlv6vK4ePe1MTCxdbl3qVrbm95jKOMkpiRlaSOmJ6QnZuMlJqjoK+hqJutoqWso5yZqKSunauerMPd" +
            "6ujZzLi4jq6kppqesZfL3+Ph1MekgZzR0YJbYlpsdY2MmKOJnZqBlZqTlJSHkZCclpucopenqamsm5uYoKqqlaqfncTd6unZzrq6jaqSnIOPqZzF3uTg08" +
            "XEytrp4KJ6gIyGkJ2NopmSpZBzkpaXjI2DjoaVi4aXm5Khl5qql4KKkJieipaTmMHb6enWzLe3f4uLj353mJHI4OTd0MPEyNnp36Z8gpN3j5SImZCNl5Ji" +
            "i4mRiXN9fod7aHZ8iIWBf4qFiGZ8e3eLen99krbV6ebSxrKye3pudmpmcHfJ3eLcy77Cytjp4ppjg458hYR5gWx0fnhfZXVxclFla1VqXl9eb2RgYmVbem" +
            "FnX1txaGxwk6rY5uDMv6ysXFBWZlFPTmTE197Wwbe4xNHm331jhGtnfXxtcmFScF9bWltWSFVNWkJSX0hLak1UYlNFW0NETExNSVJUeJ/Q4t3DtqSkUkNP" +
            "WE1JRmWt2dzLsqqotcjg4nNUb2RYZmhqbmFcbVNOQExRTlRHQ1NET0BDZEBTUUdCPTo2NkQ9PEFSXorG2te3mImJVUVNSz9VQ2uKvsm/mJeMjKbQuHVTWl" +
            "NoWE9TXGNeTEtASURFWEVNOktMVTxQSUxRRzs5QTpEQT9AQkdJX4CmyMGWeW1tjHKBeG5/eqC8u62ZeHOHYnOlyL6cmpOYl5KKjIyFh39xf3xrgn5yb3J4" +
            "hl53en2Db2RYaU9tZHhyXWtleLG8t5poXlRUoo6lop6cnrbX1cKfYkqPaVqn4uHPwbvCxL+1u7msrrOhoJydo62kl5SdnoyUoJyfj4B7lYCLfZGVh4KGpt" +
            "HbyJVLPzk5rKWzt7GosMbb4tmybzpvenzB6eXXzcjN0c7L09POtsCssKytq7O2qqivsZ6iqKiqo4+YqZ+lp6qvmaGSttnl3r9hODMzs7W7v7OyucbX6OG9" +
            "lj+KkYPC7Oje09TS0tHHzc3Avcy3v7y9srrIvbzBxLGwsLW6rJuhqaamrbCtoKWmxeHn5cyFQTo6qKioqKart8DV5+PMoEh2pZHG6ufe1tTY09LLydDIw8" +
            "u+wL3Evb7Ixr7Bv7muu6i3sqehoqilsquvtK6t0OXs5tSYRj8/tLS0tLS0sb/X5ufVplxkppjA6+je19jZ0tfTy9DPy8XDxrzBvb/DycO+ur2xrqurtbCs" +
            "paSooqeltbOpxN/o5tuMR0BAq6urq624rr7X4ufZsWdcq5u/6ujf19za19jXy9LKzs3FzMO7xsK/w8LCu7Wxr7GvrqqrsaqsqaekqqyuyeDs6NqAR0BApa" +
            "WlpbC4tcHO3+PauHhdq5696urg19za1tjWzczKy86/xse8xL3CvL+7xrOwqba1sbW2tLG1qK2osKuyxOXt6duKS0REuLi4uLi6uMXP29/ewYRkoqK96uzj" +
            "29zb1NrWz9TLycrJxsvCxMDGu728wLa3s7S5ube5vbm0s7GntrKxwebs6tqQVEtLuLi4uLi3usfM29/lzptql6nA6+3i2t/e2drX0dTNycbKxcTGwsHAur" +
            "q9wbi9uLe6v7a2ur+7uLaytKe2wuPs6tueWE9PsbGxsbG5vczN4eHn1q5uf7DC6+7j3d3c29rZz9DRysrFwsfFvr+6wra/wbe+tLW7wcK8ucHGvbq8tbq1" +
            "w+Tt7OGsYllZl5eXl5esv8XT2+Do28CKbICh6Ozd0dTPysDMr8jUz8zJx8vFwsbDxsDEx8DCv7u3uby6ubXNw7m4urq7xOXu7ua/aF1dm5ubm5uYucbV3+" +
            "Lp5s2XgcDB7u/i2d/e3tnd0dXY1c3MzM7GxszLy8rIzcnGysLEw8XIub3TycnEvsLDz+ny8em5cWZmhYWFhYWar8bW3+Ln6dmef8LT7/Lo4OPi4+Dg1t7c" +
            "3dTS1tjIytDV1c/Fzc7IwsXGxcjBwMjOycTExcTA0uny8uy/em1tfHx8fHyKqMvT2eDn6d+xfL7V7/Lo4eHi4+Pk3OHe3dXO19fRztDO0tDJzcvJwsPGx8" +
            "zCyr7IxcXDxsDF1Or08+3BgnV1hISEhISPrc3W2eDk6+TGhbHW7/Ln39zf4d/f1t7b1NrS1djVzs/O08nNzMrRwb7AxcS9ycnExry+tMTB0+f09O3FhXh4" +
            "fn5+fn6MtcvM1tzl6uXLkZ3W7vLn3Nrd39za1N3X2tbQy9DRxc3OycjEycTJvr7DxLnCvMW4wbexvL3Czufz8uvBf3Jyd3d3d3eEscHKydni6OXOlozQ7P" +
            "Hl2NfY2tja0NrN0MrLxcnJu9DFw8jDw7vEvbG6ubu8t7e3w66vsrrAzOTx8ei9gHNzd3d3d3dxqrrFzdLg6OPOmH7K6e7i2NXS1NLTys/Nysu/wsTFtL3J" +
            "vb69wrHBuq+2tbmzp7KxwLGmrrm9yeHu7+W0eW1tbGxsbGxnmrS7w8nd4eDMon6/5ezd1NDT1dPQw8TJw8O1wMG5s7jAubi9sK63uKetsLOqpKyxsq+jqL" +
            "C1wd/r7OGydmpqdnZ2dnZVg7GvvsLU3uHQq4WS0+jUx8rR0svDvMbIw8G2vcG1s7a7uLa6r620tqelqaaqqp6uqqqeoKqpu9rq6d2rdGlpgoKCgoJLd6yx" +
            "v8DS3eHUr4at5ujUyc7SzcnDw8jHw7+2ucGys7S3t7W2ra2xtaijr6msqKKloqeYo6+mwNzn5tWqfXBwjo6Ojo5LbqWwvrvR3uHXt5Cj5ujTyMnRxsa/w8" +
            "fCv8G4srSwpaS0q7OvpqaooaKkqKSsoJ6qrqehqKmzxtzl5taoh3l5iIiIiIhGbaa4vbXP2uDXu5ad5+nSysrSycbDxMS9vru3tLu2r6O2t7avs6KpsaKe" +
            "raWoq6CowKStq6i2xt7j49GwmImJg4ODg4NHfay6u7DJ1N7XwJuZ6ObWwcbMycbDyru5vLy7sruwsqSywK2vt7GvpaWitK+zsqiswKO0qrW3ytzi4NO3oJ" +
            "CQfn5+fn5Rg7atub3J0N3Zw5uV5eTUv8bOx8XHyLy8ub26sbuusK+2uLCttbSypKmrs62suaWtwLS0sLG0yt3j4da9qpmZeHh4eHhZj7ensL7N0N3ZxaKS" +
            "4+XOwsfNw8PBwLm9t7e6pL+vra23ta+muq6zq6qpqrCxq66qv7SzqbG8xN/i49jEsJ6eeXl5eXlil7irqbbEztjYwqCQ4eTNwcLHwMO/v7O5s7a6p7iqoa" +
            "S8prGuqaO1qrGir6a5qq+uu6qwqLCzxeDi5NrErZycdXV1dXVwq7Crm7C1xdPTwpmH2t7IuL3AtcC7rKuzp7CqoK6nmZq0maOkqKCpoqCbqqCyqa2ns7Ow" +
            "pK+2x93h5NnErZyc");
        // lower plate: directions 115..245 step 5 x radii 680.. step 60
        static readonly byte[] PlateT = Convert.FromBase64String(
            "y8vLy8vLy8vLy8vLy8rKysrKysrKysrKysrCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwr+/v7+/v7+/v7+/urvFxcXFxcXFxcG6ube2w8PDw8PDv7y6uL" +
            "O2tMTExMTCvLm1s7S1tbK1tbW8vLSzra6ysbKysbGxt7WysKmtr660s7S0sLOvrq6pq6urr7KsrKyqrKmopKampautqamko6SfnJygmpqkpp6em5yfl5aS" +
            "k5OWnJ2NjYyPkYuNiIeDgIuPd3d6f355eXZ0c2p3f2VlZmxqYmBhYllaYGdSUlJWWFRPSEtDRUpQRUVFU1FORz9COz0/R19fX19bWlJLTD9BPkaMjIyMjH" +
            "+FhoF5d3R6pqampqampqalpZ+Ynrm5ubm5ubm5ubm5r6+4uLi4uLi4uLi4uLi4rq6urq6urq6urq6urrGxsbGxsbGxsbGxsbGysrKysrKysrKysrKy");
        // dial: 10 columns x 8 rows, 260 x 270 apart
        static readonly byte[] DialT = Convert.FromBase64String(
            "z8/Pz8/Mzc7R0dLNy8jEwM/Qzce+vbu0zczKxsK6tbPNysnGxcXFxcrJysfGyMjIycnLysnGx8DHzM3Kys7KxMzM0dLS09TQzc3N1dXU19g=");
        // date funnel: 24 directions x 9 depths x rgb
        static readonly byte[] ConeT = Convert.FromBase64String(
            "Y2ZpRkZBUE9MWFdTYF9bZmNfa2plbWllXl1aT1RWRUVDSEhGUVBOWllVXFtXYmFdYWBcUk5LGBsZPz49RURCS0lHUlBOV1ZUXVxaYFxaREA/FBYYQ0JASU" +
            "hHTEpJU1BNWVVSX1xZXlpXTEhFOz08T01KUk1KWlRRX1pWY15bc25pbWllWlJPU1FOVk9NXFdTZWBcbmllenJthHt2e3ZwamFdXFJPZF1Va2FbeG9mfHRr" +
            "hXx0ioF5i4J6cmhiXlZSZ2FZcmlge3FohXtyioJ4j4d8j4Z/d25mWE5JVlJOYl9ZbmpjeHJrgXpyhHt0i4F7fHRqSERAUkxJV1JPYVxYa2Vgc29penVtfn" +
            "lyenBqR0E+SkZDTktIVVJOYFxYbGdedHBndnFodW5kRD89REI/TkxITkxIY15XZmFdbWhidm9lc2pgOjk3QD89RERCTEtGWFVPYltUbWVddm1kdWheNzYz" +
            "Pj07Q0JAS0hEV1JKZGBXbmleeXFreXBnNzg2Pz89RURAT0xIWlZRZ2NZcW1idnNmdnBlNzc4R0VCT05JWVZRZmBccGtldm9qenVvbmliQ0VFVlZRXlpWbG" +
            "ZhdnBpf3lvhYF2gn5zcm1mUVJVXFpUaGRccGxie3dsioJ5j4Z9j4d9d3FpVVZUX15Zc21ke3RshHtyj4Z8l4+DlIt/gXt1Ly8ufHRphHtvhn5zlIuAmI6B" +
            "pZqNqZ6Ri4Z7JScpcWpeeG9kiYByj4Z2npKCoZWFpZeImJKJDAsMY19VbWdffXhrhn1xkYh7lIt9lIt+jIiCEBAPU1JNXFpWbGlfdnFnfHhth4F3fXhuf3" +
            "t2MzM0UFBMVlVRXFtXa2dgcW1mdXFqdXBrcnFr");
        // date funnel chamfer: 24 directions x rgb
        static readonly byte[] ChamT = Convert.FromBase64String(
            "6+bj5+Ph0s7Pqaeph4SIgoCBgX2Afnp8kIyOqaSjwb2939nT7OPd6uHa2tLMwbm0rKaloZuZj4qLg4GDm5iZsa6sx8PD5OHf");
        // outline of the dial opening, clockwise from lower left
        static readonly double[] Outline = {
            539.2,2246.1, 514.8,2155.1, 496.8,2062.6, 485.3,1969.1, 480.4,1875, 482.1,1780.7, 490.3,1686.9, 505,1593.8, 526.2,1502, 553.7,1411.9,
            587.5,1323.9, 627.3,1238.5, 673,1156.1, 724.3,1077.1, 781.1,1001.8, 842.9,930.7, 909.5,864.1, 980.6,802.3, 1055.9,745.5, 1134.9,694.2,
            1217.3,648.5, 1302.7,608.7, 1390.7,574.9, 1480.8,547.4, 1572.6,526.2, 1665.7,511.5, 1759.5,503.3, 1853.8,501.6, 1947.9,506.5, 2041.4,518,
            2133.9,536, 2224.9,560.4, 2314,591.1, 2400.7,627.9, 2484.7,670.7, 2565.5,719.2, 2642.7,773.2, 2715.9,832.5, 2784.8,896.8, 2849.1,965.7,
            2908.4,1038.9, 2962.4,1116.1, 3010.9,1196.9, 3053.7,1280.9, 3090.5,1367.6, 3121.2,1456.7, 3145.6,1547.7, 3163.6,1640.2, 3175.1,1733.7, 3180,1827.8,
            3178.3,1922.1, 3170.1,2015.9, 3155.4,2109, 3134.2,2200.8, 3101,2300, 3075.6,2363.8, 3042.6,2436.2, 3006.2,2507.4, 2970.6,2569.4, 2934.4,2621.7,
            2895.5,2662.5, 2850.5,2692.8, 2801.9,2711.5, 2751.2,2718, 2700.5,2713.1, 2650.7,2699.2, 2602.6,2680.4, 2554.4,2659.4, 2502.5,2637.2, 2450,2616.8,
            2397.8,2598.4, 2340.1,2580.1, 2272.9,2560.7, 2204.1,2542.6, 2131.4,2526.3, 2045,2512.6, 1942.8,2503.9, 1827.2,2501.9, 1710,2506.3, 1608.2,2515,
            1526,2526, 1457.6,2538.4, 1393.1,2553.3, 1323.5,2572.5, 1247.4,2597.1, 1171.5,2624.4, 1105.5,2649.7, 1049.4,2672.5, 997.5,2693.6, 947.3,2708.4,
            897.6,2713.6, 848.8,2709.3, 808.4,2696.8, 774.5,2675.9, 737.8,2643.4, 698.6,2599.2, 666.3,2550, 641.8,2500, 621.8,2451.2, 604,2407.4,
            585.1,2362.4, 560,2300,
        };
        // small dark reflections in the crystal edge: from, to (table steps), depth from, to, rgb
        static readonly float[] Dashes = {
            5.5f,6.88f,37f,51f,47,39,34, 68.62f,74.12f,49f,52f,38,39,43, 2.25f,2.62f,29f,50f,55,54,58, 4f,4.38f,34f,52f,40,40,41,
            10.5f,11f,40f,52f,39,37,41, 22.75f,26.12f,41f,45f,31,23,26, 37.5f,41.38f,49f,52f,21,20,22, 84f,87.25f,53f,56f,38,35,39,
            7.75f,8.12f,37f,51f,32,31,33, 36.88f,38.25f,55f,60f,47,48,51, 64f,67f,65f,68f,41,51,54, 190.25f,191.25f,45f,53f,39,55,66,
            77.25f,80.38f,57f,60f,20,16,20, 39f,40.62f,56f,59f,59,59,62, 182.75f,183.25f,26f,36f,61,50,48, 65f,66.12f,12f,17f,56,45,47,
            68.88f,69.88f,12f,17f,60,46,45, 184.12f,184.5f,26f,36f,59,49,50, 69.75f,72.88f,68f,70f,19,24,26, 18.5f,18.88f,46f,55f,61,53,55,
            12.5f,13.25f,31f,38f,54,53,56, 75.88f,76.5f,11f,17f,28,24,25, 23f,23.5f,17f,22f,38,40,44, 78f,79.88f,66f,68f,41,52,58,
            64.88f,65.88f,50f,52f,46,47,51, 76.62f,77.38f,13f,18f,60,51,52,
        };
    }

    static partial class Steel
    {
        delegate void Shader(double x, double y, double[] c);     // c = r, g, b (0..255), alpha (0..1)

        // Runs a shader over a rectangle of the watch. step = watch units per pixel.
        static ImageDrawing Paint(double x0, double y0, double x1, double y1, double step, Shader f)
        {
            int w = (int)Math.Ceiling((x1 - x0) / step), h = (int)Math.Ceiling((y1 - y0) / step);
            int[] px = new int[w * h];
            Parallel.For(0, h, delegate(int j)
            {
                double[] c = new double[4];
                double y = y0 + (j + 0.5) * step;
                for (int i = 0; i < w; i++)
                {
                    c[0] = c[1] = c[2] = c[3] = 0;
                    f(x0 + (i + 0.5) * step, y, c);
                    double a = c[3];
                    if (a <= 0.002) continue;
                    if (a > 1) a = 1;
                    int r = (int)(Geo.Clamp(c[0], 0, 255) * a + 0.5), g = (int)(Geo.Clamp(c[1], 0, 255) * a + 0.5), b = (int)(Geo.Clamp(c[2], 0, 255) * a + 0.5);
                    px[j * w + i] = ((int)(a * 255 + 0.5) << 24) | (r << 16) | (g << 8) | b;
                }
            });
            BitmapSource bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
            bmp.Freeze();
            return new ImageDrawing(bmp, new Rect(x0, y0, w * step, h * step));
        }

        // ---- small colour helpers
        static void Set(double[] c, double l, double r, double g, double b) { c[0] = l * r; c[1] = l * g; c[2] = l * b; }
        static void Lay(double[] c, double r, double g, double b, double a)
        {
            if (a <= 0) return;
            if (a > 1) a = 1;
            double na = a + c[3] * (1 - a), k = a / na;
            c[0] += (r - c[0]) * k; c[1] += (g - c[1]) * k; c[2] += (b - c[2]) * k; c[3] = na;
        }
        static void Mul(double[] c, double m) { c[0] *= m; c[1] *= m; c[2] *= m; }
        static double Curve(double[] v, double t)
        {
            t = Geo.Clamp(t, 0, 1) * (v.Length - 1); int i = Math.Min((int)t, v.Length - 2);
            return v[i] + (v[i + 1] - v[i]) * (t - i);
        }

        // ---- table look-ups
        static double Ring(double th, double r)
        {
            double a = th / 5, b = Geo.Clamp((r - 1400) / 5, 0, 67.999);
            int i = (int)a % 72, i2 = (i + 1) % 72, j = (int)b; double u = a - Math.Floor(a), v = b - j;
            return Geo.Mix(Geo.Mix(RingT[i * 69 + j], RingT[i * 69 + j + 1], v), Geo.Mix(RingT[i2 * 69 + j], RingT[i2 * 69 + j + 1], v), u);
        }
        static readonly int PlateN = PlateT.Length / 27;
        static double Plate(double th, double r)
        {
            double a = Geo.Clamp((th - 115) / 5, 0, 25.999), b = Geo.Clamp((r - 680) / 60, 0, PlateN - 1.001);
            int i = (int)a, j = (int)b; double u = a - i, v = b - j;
            return Geo.Mix(Geo.Mix(PlateT[i * PlateN + j], PlateT[i * PlateN + j + 1], v), Geo.Mix(PlateT[(i + 1) * PlateN + j], PlateT[(i + 1) * PlateN + j + 1], v), u);
        }
        static double DialL(double x, double y)
        {
            double a = Geo.Clamp((x - 650) / 260, 0, 8.999), b = Geo.Clamp((y - 655) / 270, 0, 6.999);
            int i = (int)a, j = (int)b; double u = Geo.Smooth(0, 1, a - i), v = Geo.Smooth(0, 1, b - j);
            return Geo.Mix(Geo.Mix(DialT[i * 8 + j], DialT[i * 8 + j + 1], v), Geo.Mix(DialT[(i + 1) * 8 + j], DialT[(i + 1) * 8 + j + 1], v), u);
        }

        // ---- brushing, about one standard deviation = 1
        static double TurnedGrain(double r, double th)
        {
            double t = th / 360;
            return 1.95 * Noise.Line(r / 4.8, t * 335, 1, 335) + 1.45 * Noise.Line(r / 5.2, t * 121, 2, 121) + 1.15 * Noise.Line(r / 6.0, t * 41, 3, 41)
                 + 0.38 * Noise.At(r / 7, t * 61, 4, 61) + 0.30 * Noise.At(r / 16, t * 41, 5, 41);
        }
        static double DialGrain(double x, double y)
        {
            return 1.5 * Noise.Line(x / 5.4, y / 12, 11, 0) + 1.4 * Noise.Line(x / 5.8, y / 55, 12, 0) + 1.5 * Noise.Line(x / 7.0, y / 230, 13, 0)
                 + 0.45 * Noise.At(x / 9, y / 160, 16) + 0.45 * Noise.At(x / 24, y / 420, 14);
        }

        // ---- the outline of the dial opening as a distance field
        const int NF = 1536; const double Cell = 48;
        static double[] ox, oy, nx, ny; static int gw, gh; static double gx0, gy0; static int[][] cells;
        static void BuildOutline()
        {
            int n = Outline.Length / 2; List<double> X = new List<double>(), Y = new List<double>();
            for (int i = 0; i < n; i++)
                for (int k = 0; k < 10; k++)
                {
                    double t = k / 10.0;
                    X.Add(Cr(Outline, i, 0, n, t)); Y.Add(Cr(Outline, i, 1, n, t));
                }
            X.Add(X[0]); Y.Add(Y[0]);
            double[] s = new double[X.Count];
            for (int i = 1; i < s.Length; i++) s[i] = s[i - 1] + Math.Sqrt((X[i] - X[i - 1]) * (X[i] - X[i - 1]) + (Y[i] - Y[i - 1]) * (Y[i] - Y[i - 1]));
            ox = new double[NF]; oy = new double[NF]; nx = new double[NF]; ny = new double[NF];
            int j = 0;
            for (int i = 0; i < NF; i++)
            {
                double q = i * s[s.Length - 1] / NF;
                while (s[j + 1] < q) j++;
                double t = (q - s[j]) / (s[j + 1] - s[j]);
                ox[i] = Geo.Mix(X[j], X[j + 1], t); oy[i] = Geo.Mix(Y[j], Y[j + 1], t);
            }
            for (int i = 0; i < NF; i++)
            {
                int a = (i + NF - 6) % NF, b = (i + 6) % NF;
                double dx = ox[b] - ox[a], dy = oy[b] - oy[a], l = Math.Sqrt(dx * dx + dy * dy);
                nx[i] = dy / l; ny[i] = -dx / l;
            }
            gx0 = 300; gy0 = 330; gw = (int)((3360 - gx0) / Cell) + 1; gh = (int)((2930 - gy0) / Cell) + 1;
            cells = new int[gw * gh][];
            Parallel.For(0, gw * gh, delegate(int c)
            {
                double mx = gx0 + (c % gw + 0.5) * Cell, my = gy0 + (c / gw + 0.5) * Cell, best = 1e18;
                for (int i = 0; i < NF; i++) best = Math.Min(best, (ox[i] - mx) * (ox[i] - mx) + (oy[i] - my) * (oy[i] - my));
                best = Math.Sqrt(best);
                if (best > 150) return;
                double lim = best + Cell * 1.5; List<int> l = new List<int>();
                for (int i = 0; i < NF; i++) if ((ox[i] - mx) * (ox[i] - mx) + (oy[i] - my) * (oy[i] - my) < lim * lim) l.Add(i);
                cells[c] = l.ToArray();
            });
        }
        static double Cr(double[] p, int i, int o, int n, double t)
        {
            double a = p[2 * ((i + n - 1) % n) + o], b = p[2 * i + o], c = p[2 * ((i + 1) % n) + o], d = p[2 * ((i + 2) % n) + o];
            return 0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);
        }
        // distance outward from the opening's edge (negative = over the dial) and the position along it
        static bool EdgeAt(double x, double y, out double d, out double s)
        {
            d = 0; s = 0;
            int i = (int)((x - gx0) / Cell), j = (int)((y - gy0) / Cell);
            if (x < gx0 || y < gy0 || i >= gw || j >= gh) return false;
            int[] c = cells[j * gw + i]; if (c == null) return false;
            double best = 1e18; int k = 0;
            for (int q = 0; q < c.Length; q++)
            {
                double dx = x - ox[c[q]], dy = y - oy[c[q]], e = dx * dx + dy * dy;
                if (e < best) { best = e; k = c[q]; }
            }
            double ex = x - ox[k], ey = y - oy[k], along = ey * nx[k] - ex * ny[k];
            d = ex * nx[k] + ey * ny[k];
            if (Math.Abs(along) > 6) d = d < 0 ? -Math.Sqrt(best) : Math.Sqrt(best);
            s = (k + Geo.Clamp(along / 5.354, -1, 1)) / 8.0;
            if (s < 0) s += 192;
            return true;
        }
        static bool Inside(double x, double y)       // is the point over the dial? (only asked far from the edge)
        {
            double r = Math.Sqrt((x - Geo.CX) * (x - Geo.CX) + (y - Geo.CY) * (y - Geo.CY));
            return r < 1350 && y < 2505 + 215 * Geo.Smooth(150, 850, Math.Abs(x - 1832));
        }
        static void Rim(double s, double d, double[] o)
        {
            double b = Geo.Clamp((d + 8) / 4, 0, 23.999); int i = (int)s % 192, i2 = (i + 1) % 192, j = (int)b; double u = s - Math.Floor(s), v = b - j;
            for (int k = 0; k < 3; k++)
                o[k] = Geo.Mix(Geo.Mix(RimT[(i * 25 + j) * 3 + k], RimT[(i * 25 + j + 1) * 3 + k], v), Geo.Mix(RimT[(i2 * 25 + j) * 3 + k], RimT[(i2 * 25 + j + 1) * 3 + k], v), u);
        }

        // ---- front: lower plate, crystal edge, case ring with its eight screws
        public static ImageDrawing Front(double step)
        {
            BuildOutline();
            double e = Geo.CaseR + 4, q = 0.6 / step;
            return Paint(Geo.CX - e, Geo.CY - e, Geo.CX + e, Geo.CY + e, step, delegate(double x, double y, double[] c)
            {
                double dx = x - Geo.CX, dy = y - Geo.CY, r = Math.Sqrt(dx * dx + dy * dy);
                if (r > Geo.CaseR + 2) return;
                double d = 200, s = 0; bool near = false;
                if (r < 1475)
                {
                    near = EdgeAt(x, y, out d, out s);
                    if (!near) { if (Inside(x, y)) return; d = 200; }
                    else if (d < -8) return;
                }
                double th = Math.Atan2(dx, -dy) * 180 / Math.PI; if (th < 0) th += 360;
                double L;
                if (r > 1412) L = Ring(th, r);
                else if (r < 1388) L = Plate(th, r);
                else L = Geo.Mix(Plate(th, r), Ring(th, r), (r - 1388) / 24);
                double polished = Geo.Smooth(1692, 1704, r) + (1 - Geo.Smooth(1500, 1512, r)) * Geo.Smooth(1455, 1470, r);
                double amp = (16.5 - 8 * Geo.Smooth(155, 195, L)) * (1 - 0.75 * polished);
                L += amp * TurnedGrain(r, th);
                Set(c, L, 0.997, 0.998, 1.008);
                c[3] = 1;
                for (int i = 0; i < 8; i++)
                {
                    double a = i * 45, da = Math.Abs(((th - a + 540) % 360) - 180);
                    if (da > 5 || r < 1470 || r > 1696) continue;
                    // each screw is mirrored in the polished steps beside it
                    Mul(c, 1 - ScrewSmear[i] * Math.Exp(-da * da / 0.9) * (Geo.Smooth(1640, 1662, r) * Geo.Smooth(1692, 1672, r) + Geo.Smooth(1545, 1520, r) * Geo.Smooth(1474, 1486, r)));
                    CaseScrew(c, x, y, i, step);
                }
                if (near && d < 90)
                {
                    double w = 1 - Geo.Smooth(70, 88, d);
                    double[] o = new double[3]; Rim(s, d, o);
                    // the crystal's bevel is ground across its width
                    double hatch = 7 * (Noise.At(s * 11, d / 45, 31) + 0.7 * Noise.At(s * 25, d / 60, 32)) * Geo.Smooth(2, 10, d) * (1 - Geo.Smooth(44, 60, d));
                    double grain = 0.55 * (L - (r > 1400 ? Ring(th, r) : Plate(th, r))) * Geo.Smooth(50, 70, d);
                    for (int k = 0; k < 3; k++) c[k] = Geo.Mix(c[k], o[k] + hatch + grain, w);
                    c[3] = Geo.Smooth(-5.5, -1.0, d);
                }
                c[3] *= Geo.Clamp((Geo.CaseR - r) / step + 0.5, 0, 1);
            });
        }

        //                       face light, lobes, slot angle, offset, half width, dark share at both ends, dark side
        static readonly double[] CaseSlots = {
            222, 10,   4,   -9, 10.5, 1.00, 0.18,  1,
            188, 46,  36, -3.5, 11.5, 1.00, 1.00,  1,
            184, 52,  77.5,  0, 10.5, 1.00, 1.00, -1,
            196, 42, -16.5, -4, 10.5, 1.00, 0.95,  1,
            216, 18,  62,    0, 11.0, 1.00, 0.25, -1,
            186, 24,  90,    0, 14.0, 0.38, 0.30, -1,
            186, 36,  61,    4, 12.0, 0.95, 0.22, -1,
            196, 14, -57,    0, 12.0, 0.45, 0.35,  1 };
        static readonly double[] ScrewSmear = { 0.15, 0.45, 0.5, 0.55, 0.42, 0.2, 0.25, 0.25 };
        static readonly double[] CaseOff = { -1, -4, 1, -5, 4, -2, 5, -2, 1, 2, -1, 1, -1, -1, -1, -1 };

        static void CaseScrew(double[] c, double x, double y, int i, double step)
        {
            const double R = 61.5;
            double a = i * Math.PI / 4;
            x -= Geo.CX + 1592 * Math.Sin(a) + CaseOff[2 * i]; y -= Geo.CY - 1592 * Math.Cos(a) + CaseOff[2 * i + 1];
            double r = Math.Sqrt(x * x + y * y);
            // shadow it throws on the ring, lower right
            double sr = Math.Sqrt((x - 6) * (x - 6) + (y - 7) * (y - 7));
            Mul(c, 1 - 0.55 * (1 - Geo.Smooth(R - 5, R + 9, sr)));
            double cover = Geo.Clamp((R - r) / step + 0.5, 0, 1);
            if (cover <= 0) return;
            int o = i * 8;
            double L = CaseSlots[o], lobe = Math.Cos(2 * (Math.Atan2(y, x) + 1.05));
            L += -CaseSlots[o + 1] * Math.Max(0, lobe) * Math.Max(0, lobe) * Geo.Smooth(6, 28, r) * 1.7 + CaseSlots[o + 1] * 0.55 * Math.Max(0, -lobe);
            L += 9 * Noise.At(r / 3.0, Math.Atan2(y, x) * 2 + 20, 41 + i);
            L += 26 * Geo.Smooth(R - 5, R - 2, r) * (x + y < 0 ? 1 : 0.3) - 34 * Geo.Smooth(R - 2.5, R, r) * (x + y > 0 ? 1 : 0.2);
            double t = CaseSlots[o + 2] * Math.PI / 180, u = x * Math.Cos(t) + y * Math.Sin(t), v = -x * Math.Sin(t) + y * Math.Cos(t);
            double hw = CaseSlots[o + 4], w = (v - CaseSlots[o + 3]) * CaseSlots[o + 7];
            double ins = Geo.Clamp((hw - Math.Abs(w)) / step + 0.5, 0, 1);
            if (ins > 0)
            {
                double share = Geo.Mix(CaseSlots[o + 5], CaseSlots[o + 6], (u / R + 1) / 2) * 2 * hw;
                double k = Geo.Smooth(share - 3.5, share + 1, w + hw + 0.7 * Noise.At(u / 14, i, 47));
                double fl = 172 + 34 * Noise.At(w / 2.4, u / 40, 48 + i) + 38 * Geo.Smooth(hw * 0.45, hw, w);
                L = Geo.Mix(L, Geo.Mix(20, fl, k), ins);
            }
            else if (w > hw && w < hw + 6) L += 40 * (1 - (w - hw) / 6);       // lit far edge
            Lay(c, L * 0.998, L * 0.999, L * 1.004, cover);
        }

        // ---- back: soft shadow on the desktop, strap, wire lugs, dial, date funnel, dial screws
        static readonly double[] LugL = { 88, 74, 122, 166, 194, 206, 211, 211, 204, 194, 200, 208, 211, 196, 82, 50, 62 };
        static readonly double[] LugR = { 172, 178, 187, 204, 216, 219, 216, 214, 214, 212, 209, 211, 211, 201, 178, 128, 66 };

        public static ImageDrawing Back(double step)
        {
            return Paint(Geo.X0, Geo.Y0, Geo.X1, Geo.Y1, step, delegate(double x, double y, double[] c)
            {
                double dx = x - Geo.CX, dy = y - Geo.CY, r = Math.Sqrt(dx * dx + dy * dy);
                if (r < 1425) { Dial(x, y, c, step); return; }
                if (r < 1700) return;                                   // hidden by the case ring
                // shadow on whatever is behind the watch
                double sr = Math.Sqrt((dx - 14) * (dx - 14) + (dy - 34) * (dy - 34));
                c[3] = 0.32 * (1 - Geo.Smooth(Geo.CaseR - 40, Geo.CaseR + 95, sr));
                StrapBehind(x, y, c, step);
                Lug(x, y, c, step);
                StrapLoop(x, y, c, step);
            });
        }

        static double Box(double x, double y, double x0, double y0, double x1, double y1, double rad)
        {
            double qx = Math.Abs(x - (x0 + x1) / 2) - (x1 - x0) / 2 + rad, qy = Math.Abs(y - (y0 + y1) / 2) - (y1 - y0) / 2 + rad;
            double ax = Math.Max(qx, 0), ay = Math.Max(qy, 0);
            return Math.Sqrt(ax * ax + ay * ay) + Math.Min(Math.Max(qx, qy), 0) - rad;
        }

        static void Lug(double x, double y, double[] c, double step)
        {
            const double R = 215, T = 176;
            double sd = -Box(x, y, 708, 33, 2953, 3731, R);
            double a = Geo.Clamp(Math.Min(sd, T - sd) / step + 0.5, 0, 1);
            if (a <= 0) return;
            double cx = Geo.Clamp(x, 708 + R, 2953 - R), cy = Geo.Clamp(y, 33 + R, 3731 - R);
            double along = Math.Abs(x - cx) > 0.01 && Math.Abs(y - cy) > 0.01 ? Math.Atan2(y - cy, x - cx) * 150 : (Math.Abs(y - cy) < 0.01 ? y : x);
            double t = sd / T, L = x < Geo.CX ? Curve(LugL, t) : Curve(LugR, t);
            L = L * (x < Geo.CX ? 0.955 : 1.03) + 12 * (1.5 * Noise.Line(sd / 5, along / 45, 51, 0) + 1.3 * Noise.Line(sd / 6, along / 170, 52, 0) + 0.5 * Noise.At(sd / 11, along / 120, 53));
            double warm = 1 - Geo.Smooth(60, 140, L);
            Lay(c, L * (1 + 0.05 * warm), L * (1 - 0.02 * warm), L * (1.004 - 0.08 * warm), a);
        }

        static void Leather(double[] c, double L, double x, double y, double a)
        {
            L += 2.6 * Noise.At(x / 7, y / 7, 61) + 1.8 * Noise.At(x / 3.2, y / 3.2, 62) + 1.6 * Noise.At(x / 60, y / 40, 63);
            Lay(c, L * 0.97, L * 0.99, L * 1.015, a);
        }
        static void StrapBehind(double x, double y, double[] c, double step)
        {
            double a = 0, L = 0;
            if (y < Geo.CY) { double d = -Box(x, y, 899, 60, 2756, 900, 40); a = d / step + 0.5; L = 22 + 16 * Geo.Smooth(200, 380, y); }
            else { double d = -Box(x, y, 1118, 3000, 2618, 3620, 20); a = d / step + 0.5; L = 24 + 10 * Geo.Smooth(3520, 3440, y); }
            Leather(c, L, x, y, Geo.Clamp(a, 0, 1));
        }
        static void StrapLoop(double x, double y, double[] c, double step)
        {
            bool top = y < Geo.CY;
            double wob = 1.3 * Noise.At(y / 60, top ? 1 : 2, 64), xl, xr, d, v;
            if (top)
            {
                xl = 936 + 22 * Geo.Smooth(60, 268, y) + wob; xr = 2735 - 9 * Geo.Smooth(100, 270, y) + wob;
                d = -Box(x, y, xl, -158, xr, 267 + 1.5 * Noise.At(x / 60, 3, 65), 14); v = (y + 158) / 425;
            }
            else
            {
                double yt = 3508 - 26 * Geo.Smooth(2100, 2690, x) - 8 * (1 - Geo.Smooth(925, 1000, x));
                xl = 918 + 9 * Geo.Smooth(3540, 3800, y) + wob; xr = 2703 + 14 * Geo.Smooth(3520, 3700, y) + wob;
                d = -Box(x, y, xl, yt, xr, 3861, 14); v = (3861 - y) / (3861 - yt);
            }
            double a = Geo.Clamp(d / step + 0.5, 0, 1);
            if (a <= 0) return;
            double L = 25 + 22 * Math.Pow(Math.Sin(Math.PI * Geo.Clamp(0.12 + 0.72 * v, 0, 1)), 1.4) - 9 * Geo.Smooth(0.72, 1, v);
            // cut edges: the raw, folded leather at both sides and the seam towards the case
            double e = Math.Min(x - xl, xr - x);
            L += 20 * Math.Exp(-(e - 13) * (e - 13) / 14.0) * (0.6 + 0.5 * Noise.At(y / 14, 5, 66)) - 12 * Math.Exp(-e * e / 60);
            L += 13 * Math.Exp(-(d - 4) * (d - 4) / 9.0);
            Leather(c, L, x, y, a);
        }

        // ---- dial plate: straight brushing, with the date funnel and three screws
        static void Dial(double x, double y, double[] c, double step)
        {
            double L = DialL(x, y), amp = 9.5 - 2.6 * Geo.Smooth(190, 212, L);
            L += amp * DialGrain(x, y) * 0.86 + 2.4 * Noise.At(x / 2.2, y / 2.2, 15);
            Set(c, L, 0.9925, 0.9915, 1.0145); c[3] = 1;
            DialScrew(c, x - 1838, y - 666, 0, step);
            DialScrew(c, x - 1131, y - 2512, 1, step);
            DialScrew(c, x - 2522, y - 2522, 2, step);
            Funnel(c, x, y, step);
        }

        static void DialScrew(double[] c, double x, double y, int i, double step)
        {
            double r = Math.Sqrt(x * x + y * y);
            if (r > 96) return;
            double lr = (x + y) / (r + 1e-6) / 1.414, R = i == 0 ? 73.5 : i == 1 ? 75.5 : 72.5;   // lr: +1 = lower right
            Lay(c, 236, 236, 238, 0.42 * (1 - Geo.Smooth(R, R + 14, r)) * (i == 0 ? 0.5 : 0.55 + 0.45 * lr));
            double cover = Geo.Clamp((R - r) / step + 0.5, 0, 1);
            if (cover <= 0) return;
            double L, inner = i == 0 ? 69.5 : 60, ax, ay = 0;
            if (i == 0) { ax = 0; L = Geo.Mix(150, 78, Geo.Smooth(-0.6, 0.9, (y - x) / (r + 1e-6) / 1.414)); }
            else
            {
                ax = i == 1 ? 3 : 1; ay = i == 1 ? -3 : -2;
                double rough = 12 * Noise.At(Math.Atan2(y, x) * 9, r / 5, 71 + i);
                double open = i == 1 ? Geo.Smooth(0.45, 1, (x - y) / (r + 1e-6) / 1.414) : Geo.Smooth(0.35, 0.95, -y / (r + 1e-6));
                L = Geo.Mix(38 + rough, 150 + rough, open);
            }
            double fr = Math.Sqrt((x - ax) * (x - ax) + (y - ay) * (y - ay));
            double face = Geo.Clamp((inner - fr) / step + 0.5, 0, 1);
            double fl = (i == 0 ? 205 : 226) + (i == 0 ? 7 : 4) * DialGrain(x + 900 * i, y);
            L = Geo.Mix(L, fl, face);
            double t = (i == 0 ? 90 : i == 1 ? 56 : 5) * Math.PI / 180;
            double u = x * Math.Cos(t) + y * Math.Sin(t), v = -x * Math.Sin(t) + y * Math.Cos(t);
            if (i == 0) v -= 1; else if (i == 1) v += 3; else v += 1;
            double hw = i == 0 ? 13 : i == 1 ? 15 : 12.5;
            double ins = Geo.Clamp((hw - Math.Abs(v)) / step + 0.5, 0, 1);
            if (ins > 0)
            {
                double fs = 232 + 10 * Noise.At(v / 3, u / 60, 75 + i) - (i == 2 ? 22 * Geo.Smooth(3, -9, v) : 0);
                double eA = Math.Exp(-(v + hw) * (v + hw) / (i == 0 ? 5.0 : 16.0)), eB = Math.Exp(-(v - hw) * (v - hw) / 3.2);
                fs = Geo.Mix(fs, 26, Geo.Clamp(eA * 1.25, 0, 1)); fs = Geo.Mix(fs, 55, eB * 0.85);
                L = Geo.Mix(L, fs, ins);
            }
            Lay(c, L, L * 0.998, L * 1.003, cover);
        }

        static void Funnel(double[] c, double x, double y, double step)
        {
            double dx = x - 2587.8, dy = y - 2172.7, r = Math.Sqrt(dx * dx + dy * dy);
            if (r > 222) return;
            Lay(c, 240, 240, 241, 0.55 * (1 - Geo.Smooth(206, 217, r)) * Geo.Smooth(-0.75, 0.5, (dx * 0.35 + dy * 0.94) / (r + 1e-6)));   // burr, lit from below
            double cover = Geo.Clamp((206.6 - r) / step + 0.5, 0, 1);
            if (cover <= 0) return;
            double a = Math.Atan2(dx, -dy) * 180 / Math.PI; if (a < 0) a += 360;
            double q = a / 15; int i = (int)q % 24, i2 = (i + 1) % 24; double u = Geo.Smooth(0, 1, q - Math.Floor(q));
            double[] o = new double[3];
            double wall = Geo.Smooth(181.5, 184.5, r);
            // the cone narrows towards an opening that sits a little lower
            double cxi = 2589.3, cyi = 2184, t = Geo.Clamp((r - 108) / 72, 0, 1);
            double ex = x - Geo.Mix(cxi, 2587.8, t), ey = y - Geo.Mix(cyi, 2172.7, t);
            double depth = Geo.Clamp((Math.Sqrt(ex * ex + ey * ey) - 110) / 70, 0, 1) * 8; int j = Math.Min((int)depth, 7); double v = depth - j;
            double g = 4.0 * Noise.At(x / 3.2, y / 3.2, 81) + 3.0 * Noise.At(x / 8, y / 8, 82);
            for (int k = 0; k < 3; k++)
            {
                double cone = Geo.Mix(Geo.Mix(ConeT[(i * 9 + j) * 3 + k], ConeT[(i * 9 + j + 1) * 3 + k], v), Geo.Mix(ConeT[(i2 * 9 + j) * 3 + k], ConeT[(i2 * 9 + j + 1) * 3 + k], v), u) + g;
                double ch = Geo.Mix(ChamT[i * 3 + k], ChamT[i2 * 3 + k], u) + 13 * Noise.At(a * 1.1, r / 9, 83) + 7 * Noise.At(x / 3, y / 3, 84);
                o[k] = Geo.Mix(cone, ch, wall);
            }
            double seam = Math.Exp(-(r - 182) * (r - 182) / 5.0) * 0.42, line = Geo.Smooth(200.3, 202.2, r);
            for (int k = 0; k < 3; k++) o[k] = Geo.Mix(o[k] * (1 - seam), 14, line);
            Lay(c, o[0], o[1], o[2], cover);
        }

        // ---- date disc under its opening
        public static ImageDrawing DateDisc(double step)
        {
            return Paint(Geo.DateX - 112, Geo.DateY - 112, Geo.DateX + 112, Geo.DateY + 112, step, delegate(double x, double y, double[] c)
            {
                double dx = (x - Geo.DateX) / 105, dy = (y - Geo.DateY) / 105;
                double L = 184 + 32 * Geo.Smooth(-0.7, 0.75, dx) - 30 * Geo.Smooth(0.1, 1.0, -dx) - 10 * Math.Max(0, dy) + 5 * Noise.At(x / 5, y / 5, 91) + 4 * Noise.At(x / 2.5, y / 2.5, 92);
                double cool = 1 - Geo.Smooth(170, 225, L);
                Set(c, L, 0.985 - 0.03 * cool, 1.0, 1.03 + 0.045 * cool); c[3] = 1;
            });
        }
        // edge of the opening: shadow falls in from the top left, thin lit lip at the right
        public static ImageDrawing DateShade(double step)
        {
            return Paint(Geo.DateX - 112, Geo.DateY - 112, Geo.DateX + 112, Geo.DateY + 112, step, delegate(double x, double y, double[] c)
            {
                double dx = x - Geo.DateX, dy = y - Geo.DateY, r = Math.Sqrt(dx * dx + dy * dy); if (r > 111) return;
                double tl = -(dx * 0.42 + dy * 0.91) / (r + 1e-6), w = 1.2 + 6.5 * Geo.Smooth(0.0, 0.95, tl);
                double tr = Geo.Smooth(0.55, 0.98, (dx * 0.86 - dy * 0.5) / (r + 1e-6));
                double inn = 107 - r;
                c[3] = 0;
                Lay(c, 16, 17, 20, (1 - Geo.Smooth(w - 1.5, w + 2.5, inn)) * Geo.Mix(0.75, 1, Geo.Smooth(0, 0.3, tl)));
                Lay(c, 38, 44, 52, 0.6 * tr * Math.Exp(-(inn - 8.5) * (inn - 8.5) / 2.0));
                Lay(c, 238, 241, 243, 0.95 * tr * (1 - Geo.Smooth(5, 7, inn)));
                Lay(c, 40, 52, 66, 0.30 * Geo.Smooth(0.2, 1, tl) * (1 - Geo.Smooth(w, w + 26, inn)));
            });
        }

        // ---- seconds window: the movement plate, jewel and post
        public static bool InWindow(double x, double y)
        {
            double dx = x - Geo.WinCX, dy = y - Geo.WinCY;
            return dy > 0 ? Math.Abs(dx) < Geo.WinR + 8 : dx * dx + dy * dy < (Geo.WinR + 8) * (Geo.WinR + 8);
        }
        static double Emboss(double x, double y)
        {
            return Noise.At(x / 9, y / 5.0, 101) + 0.8 * Noise.At(x / 4.6, y / 3.2, 102) + 0.5 * Noise.At(x / 22, y / 11, 103);
        }
        public static ImageDrawing WindowFloor(double step)
        {
            return Paint(1490, 2085, 2165, 2600, step, delegate(double x, double y, double[] c)
            {
                if (!InWindow(x, y)) return;
                double rd = Math.Sqrt((x - Geo.DiscCX) * (x - Geo.DiscCX) + (y - Geo.DiscCY) * (y - Geo.DiscCY)) - Geo.DiscR;
                double L = 171 - 24 * Geo.Smooth(1760, 1580, x) - 12 * Geo.Smooth(1980, 2080, x);
                L -= 34 * (1 - Geo.Smooth(10, 78, rd));
                double pd = Math.Sqrt((x - 1978) * (x - 1978) * 0.9 + (y - 2412) * (y - 2412));       // shade around the post
                double halo = Math.Exp(-pd * pd / (62.0 * 62)) * Geo.Smooth(2465, 2425, y);
                L -= 104 * halo;
                L -= 46 * Geo.Smooth(2112, 2160, x) * Geo.Smooth(2380, 2420, y);
                L -= 34 * Geo.Smooth(1600, 1500, x);
                L += 27 * (Emboss(x, y) - Emboss(x - 2.4, y - 2.6));
                // drilled dots on a square grid, turned 4.7 degrees
                double gx = x - 1590, gy = y - 2260, u = (gx * 0.99665 + gy * 0.0817) / 40.63, v = (-gx * 0.0817 + gy * 0.99665) / 40.63;
                double fu = (u - Math.Round(u)) * 40.63, fv = (v - Math.Round(v)) * 40.63, d = Math.Sqrt(fu * fu + fv * fv);
                double wob = 1.1 * Noise.At(Math.Round(u) * 7.3, Math.Round(v) * 5.1, 105), hl = Math.Sqrt((fu - 3) * (fu - 3) + (fv - 4.2) * (fv - 4.2));
                L += 46 * (1 - Geo.Smooth(2.0, 4.6, hl));
                L = Geo.Mix(L, 40, 0.90 * (1 - Geo.Smooth(2.3 + wob, 4.6 + wob, d)));
                Set(c, L, 0.968 - 0.10 * halo, 0.985, 1.052 + 0.06 * halo); c[3] = 1;
                // the disc's shadow, straight below its rim
                Lay(c, 18, 19, 22, 1 - Geo.Smooth(9, 21, rd - 9 * Geo.Smooth(120, 240, Math.Abs(x - 1829))));
                Jewel(c, x, y, step); Post(c, x, y, step); Bars(c, x, y, step);
            });
        }
        static void Jewel(double[] c, double x, double y, double step)
        {
            double dx = x - 2148, dy = y - 2290, r = Math.Sqrt(dx * dx + dy * dy); if (r > 112) return;
            Lay(c, 24, 26, 30, Geo.Clamp((104 - r) / step + 0.5, 0, 1));
            double L;
            if (r < 98 && r > 76)
            {
                double a = Math.Atan2(-dy, -dx) * 180 / Math.PI;         // 0 = towards the left
                L = 62 + 120 * Math.Exp(-(a - 28) * (a - 28) / 420) + 150 * Math.Exp(-(a + 70) * (a + 70) / 900) + 50 * Noise.At(r / 3.1, a / 40, 111);
                L *= Geo.Smooth(98, 95, r) * (0.35 + 0.65 * Geo.Smooth(76, 80, r));
                Lay(c, L * 1.02, L, L * 0.985, 1);
            }
            else if (r <= 76)
            {
                L = 24 + 12 * Geo.Smooth(76, 40, r) + 34 * Math.Exp(-(r - 52) * (r - 52) / 12) * Geo.Smooth(-1, 0.6, -dx / (r + 1)) + 22 * Math.Exp(-(r - 30) * (r - 30) / 30) + 4 * Noise.At(x / 5, y / 5, 112);
                Lay(c, L * 1.0, L * 0.98, L * 1.18, 1);
            }
        }
        static void Post(double[] c, double x, double y, double step)
        {
            double dx = x - 1978, dy = y - 2443, r = Math.Sqrt(dx * dx + dy * dy); if (r > 48) return;
            Lay(c, 26, 33, 40, 0.9 * (1 - Geo.Smooth(38, 45, r)));
            double L = 212 + 24 * Noise.At(r / 3, Math.Atan2(dy, dx) * 2 + 9, 115) - 40 * Geo.Smooth(24, 20, r) - 60 * Geo.Smooth(0, 30, dy);
            Lay(c, L, L * 0.985, L * 0.965, Geo.Clamp((37 - r) / step + 0.5, 0, 1));
            Lay(c, 88, 84, 78, Geo.Clamp((16 - r) / step + 0.5, 0, 1));
        }
        static void Bars(double[] c, double x, double y, double step)
        {
            double v = (x - 2060) * 0.417 + (y - 2513) * 0.909, u = (x - 2060) * 0.909 - (y - 2513) * 0.417; if (u < -6) return;
            double g = 14 * Noise.At(u / 14, v / 2.5, 118), f = Geo.Smooth(-6, 4, u);
            Lay(c, 26 + g, 32 + g, 40 + g, f * Geo.Smooth(-6, -3, v) * Geo.Smooth(5, 2, v));
            Lay(c, 205 + g, 208 + g, 214 + g, f * 0.85 * Geo.Smooth(4, 6, v) * Geo.Smooth(10, 7, v));
            if (u > 36) { Lay(c, 214 + g, 212 + g, 208 + g, Geo.Smooth(14, 17, v) * Geo.Smooth(24, 21, v)); Lay(c, 58 + g, 50 + g, 42 + g, Geo.Smooth(22, 25, v)); }
        }

        // ---- the seconds disc: turned silver. Its shine stays put while the slots go round.
        public static ImageDrawing DiscFace(double step)
        {
            return Paint(1560, 2080, 2100, 2264, step, delegate(double x, double y, double[] c)
            {
                double dx = x - Geo.DiscCX, dy = y - Geo.DiscCY, r = Math.Sqrt(dx * dx + dy * dy); if (r > Geo.DiscR + 3) return;
                double a = Math.Atan2(dx, dy) * 180 / Math.PI;                          // 0 = straight down, + = right
                double L = 199 + 44 * Math.Exp(-(a - 1) * (a - 1) / 210) + 16 * Math.Exp(-(a + 33) * (a + 33) / 30) + 13 * Math.Exp(-(a - 30) * (a - 30) / 40);
                L += 11 * (1.5 * Noise.Line(r / 5.2, a / 5, 121, 0) + 1.4 * Noise.Line(r / 6, a / 14, 122, 0) + 0.5 * Noise.At(r / 9, a / 12, 123));
                L -= 46 * Geo.Smooth(Geo.DiscR - 4, Geo.DiscR, r);
                Set(c, L, 1.004, 0.997, 0.978); c[3] = Geo.Clamp((Geo.DiscR - r) / step + 0.5, 0, 1);
            });
        }
        // wall of the window: a thick shadow under the top edge, thin at the sides
        public static ImageDrawing WindowShade(double step)
        {
            return Paint(1490, 2085, 2165, 2600, step, delegate(double x, double y, double[] c)
            {
                if (!InWindow(x, y)) return;
                double dx = x - Geo.WinCX, dy = y - Geo.WinCY, r = Math.Sqrt(dx * dx + dy * dy);
                double inn = dy > 0 ? Geo.WinR - Math.Abs(dx) : Geo.WinR - r, up = dy > 0 ? 0 : -dy / (r + 1e-6), side = Geo.Smooth(20, 170, dx);
                double w = 1.5 + 9.5 * Geo.Smooth(0.15, 0.95, up) + side * 6 * Geo.Smooth(1.0, 0.2, Math.Abs(up - 0.45)) * Geo.Smooth(2480, 2380, y);
                w += 0.8 * Noise.At(dx / 7, dy / 40, 131);
                double brown = Geo.Smooth(w - 3, w + 1, inn);
                Lay(c, 18 + 32 * brown, 15 + 22 * brown, 13 + 14 * brown, 1 - Geo.Smooth(w - 1, w + 4.5, inn));
                Lay(c, 30, 24, 20, 0.22 * (1 - Geo.Smooth(w, w + 13, inn)) * Geo.Smooth(0.1, 0.8, up));
            });
        }

        // ---- cam metal: brass (bright, left) and bronze (deeper, right)
        public static ImageDrawing Brass(double step)
        {
            return Paint(1300, 2250, 2000, 3000, step, delegate(double x, double y, double[] c)
            {
                double u = x * 0.80 + y * 0.60, v = -x * 0.60 + y * 0.80;
                double g = 13 * (1.5 * Noise.Line(v / 5.5, u / 34, 141, 0) + 1.3 * Noise.Line(v / 6.5, u / 110, 142, 0) + 0.4 * Noise.At(v / 12, u / 90, 144)), L = 1 + 0.035 * Noise.At(x / 90, y / 60, 143);
                c[0] = 219 * L + g; c[1] = 184 * L + g; c[2] = 141 * L + g; c[3] = 1;
            });
        }
        public static ImageDrawing Bronze(double step)
        {
            return Paint(1700, 2300, 2300, 3000, step, delegate(double x, double y, double[] c)
            {
                double u = x * 0.62 - y * 0.78, v = x * 0.78 + y * 0.62;
                double g = 12 * (1.5 * Noise.Line(v / 5.6, u / 30, 151, 0) + 1.2 * Noise.Line(v / 7, u / 90, 152, 0)), L = 1 + 0.10 * Noise.At(x / 45, y / 40, 153);
                c[0] = 148 * L + g; c[1] = 124 * L + g; c[2] = 90 * L + g; c[3] = 1;
            });
        }
        public static float[] DashTable { get { return Dashes; } }
        // point on the opening's outline, pushed outward by d (s in table steps, 0..192)
        public static Point OutlinePoint(double s, double d)
        {
            double q = ((s * 8) % NF + NF) % NF; int i = (int)q, j = (i + 1) % NF; double t = q - i;
            return new Point(Geo.Mix(ox[i] + nx[i] * d, ox[j] + nx[j] * d, t), Geo.Mix(oy[i] + ny[i] * d, oy[j] + ny[j] * d, t));
        }
    }

    // ------------------------------------------------------------------ slots of the seconds disc
    // Redrawn at every beat: how a milled slot catches the light depends on where it is, not which one it is.
    class DiscSlots : FrameworkElement
    {
        double angle;
        public double Angle
        {
            get { return angle; }
            set { if (value != angle) { angle = value; InvalidateVisual(); } }
        }
        static readonly Pen edge = Art.Pn(Art.B(235, 48, 40, 35), 1.9, true);
        protected override void OnRender(DrawingContext dc)
        {
            dc.PushClip(new EllipseGeometry(new Point(Geo.DiscCX, Geo.DiscCY), Geo.DiscR - 0.5, Geo.DiscR - 0.5));
            for (int i = 0; i < 60; i++)
            {
                double phi = (i * 6 + angle) % 360; if (phi > 180) phi -= 360; if (phi < -180) phi += 360;
                if (Math.Abs(phi) > 48) continue;
                double right = -phi;                                          // + = right-hand side of the window
                double r0 = i % 5 == 0 ? 288 : 351, bright = Geo.Smooth(9, 21, right), x = Geo.DiscCX, y = Geo.DiscCY;
                dc.PushTransform(new RotateTransform(phi, x, y));
                Geometry g = Art.G("M" + Art.F(x - 5.6) + "," + Art.F(y + 416) + " L" + Art.F(x - 5.6) + "," + Art.F(y + r0 + 5.6) +
                    " A5.6,5.6 0 0 1 " + Art.F(x + 5.6) + "," + Art.F(y + r0 + 5.6) + " L" + Art.F(x + 5.6) + "," + Art.F(y + 416));
                double l0 = Geo.Mix(158, 205, bright), l1 = Geo.Mix(198, 248, bright);
                LinearGradientBrush f = new LinearGradientBrush();
                f.MappingMode = BrushMappingMode.Absolute; f.StartPoint = new Point(x - 5, 0); f.EndPoint = new Point(x + 5, 0);
                f.GradientStops.Add(new GradientStop(Tone(l0 * 0.80), 0));
                f.GradientStops.Add(new GradientStop(Tone(l0), 0.35));
                f.GradientStops.Add(new GradientStop(Tone(l1), 0.62));
                f.GradientStops.Add(new GradientStop(Tone(l1 * Geo.Mix(0.82, 1.0, bright)), 1));
                dc.DrawGeometry(f, edge, g);
                if (bright > 0.02)                                             // right wall lights up
                    dc.DrawLine(Art.Pn(Art.B((byte)(215 * bright), 236, 233, 228), 2.4, false), new Point(x + 5.2, y + r0 + 14), new Point(x + 5.2, y + 408));
                dc.DrawLine(Art.Pn(Art.B((byte)(150 + 90 * bright), 34, 28, 25), 1.0 + 1.8 * bright, false), new Point(x - 4.9, y + r0 + 8), new Point(x - 4.9, y + 408));
                dc.DrawGeometry(Art.Lin(new Point(0, y + r0), new Point(0, y + r0 + 13), "#E02A211C", 0.0, "#90352B25", 0.45, "#00403530", 1.0), null,
                    new RectangleGeometry(new Rect(x - 5.6, y + r0, 11.2, 20), 5.6, 5.6));
                dc.Pop();
            }
            dc.Pop();
        }
        static Color Tone(double l)
        {
            l = Geo.Clamp(l, 0, 255); double w = Geo.Smooth(235, 150, l) * 0.075;
            return Color.FromRgb((byte)l, (byte)(l * (1 - w * 0.7)), (byte)(l * (1 - w * 1.7)));
        }
    }

    // ------------------------------------------------------------------ dark slit mirrored in the lip under the window
    // It is a reflection of the window's edge, so it is interrupted wherever a hand passes over it.
    class LipSlit : FrameworkElement
    {
        double hour = 999, minute = 999;
        public void Set(double minDeg, double hourDeg)
        {
            if (Math.Abs(minDeg - minute) < 0.01 && Math.Abs(hourDeg - hour) < 0.01) return;
            minute = minDeg; hour = hourDeg; InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc)
        {
            if (hour > 900) return;
            double a = GapAt(minute), b = GapAt(hour), g1 = Math.Min(a, b), g2 = Math.Max(a, b);
            const double half = 18;
            Segment(dc, 1530, Math.Min(2121, g1 - half)); Segment(dc, Math.Max(1530, g1 + half), Math.Min(2121, g2 - half)); Segment(dc, Math.Max(1530, g2 + half), 2121);
        }
        static double GapAt(double deg) { return Geo.PX + Math.Tan(deg * Math.PI / 180) * 280; }
        static List<Point> up, lo;
        static void Prepare()
        {
            up = new List<Point>(); lo = new List<Point>();
            for (double s = 191.9; s > 0; s -= 0.1)
            {
                Point p = Steel.OutlinePoint(s, 0);
                if (p.Y < 2440 || p.X < 1440 || p.X > 2220) continue;
                double t = Math.Abs(p.X - 1826) / 300;
                up.Add(Steel.OutlinePoint(s, 31.5 + 3 * t * t)); lo.Add(Steel.OutlinePoint(s, 44.5 + 2.5 * t));
            }
        }
        static Point AtX(List<Point> l, double x)
        {
            for (int i = 1; i < l.Count; i++)
                if (l[i].X >= x) { double t = Geo.Clamp((x - l[i - 1].X) / (l[i].X - l[i - 1].X), 0, 1); return new Point(x, Geo.Mix(l[i - 1].Y, l[i].Y, t)); }
            return l[l.Count - 1];
        }
        static readonly Brush dark = Art.B(255, 27, 20, 15);
        static readonly Pen glow = Art.Pn(Art.B(150, 120, 86, 48), 2.6, false);
        void Segment(DrawingContext dc, double x0, double x1)
        {
            if (x1 - x0 < 5) return;
            if (up == null) Prepare();
            StreamGeometry g = new StreamGeometry(), e = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            using (StreamGeometryContext h = e.Open())
            {
                c.BeginFigure(AtX(up, x0), true, true);
                for (double x = x0 + 12; x < x1; x += 12) c.LineTo(AtX(up, x), true, true);
                c.LineTo(AtX(up, x1), true, true);
                Point p = AtX(lo, x1); c.LineTo(p, true, true); h.BeginFigure(p, false, false);
                for (double x = x1 - 12; x > x0; x -= 12) { p = AtX(lo, x); c.LineTo(p, true, true); h.LineTo(p, true, true); }
                p = AtX(lo, x0); c.LineTo(p, true, true); h.LineTo(p, true, true);
            }
            dc.DrawGeometry(dark, null, g); dc.DrawGeometry(null, glow, e);
        }
    }

    // ------------------------------------------------------------------ the watch face
    class WatchFace : Canvas
    {
        readonly RotateTransform rotMin = new RotateTransform(0, Geo.PX, Geo.PY), rotHour = new RotateTransform(0, Geo.PX, Geo.PY);
        readonly RotateTransform rotCamA = new RotateTransform(0, 1990, 2670), rotCamB = new RotateTransform(0, 1610, 2480);
        public readonly RotateTransform RotDateA = new RotateTransform(0, Geo.CX, Geo.CY), RotDateB = new RotateTransform(0, Geo.CX, Geo.CY);
        public readonly Path DateA = new Path(), DateB = new Path();
        public readonly DiscSlots Slots = new DiscSlots();
        readonly LipSlit slit = new LipSlit();
        readonly UIElement deepMin, deepHour, nearMin, nearHour;
        readonly List<UIElement> cached = new List<UIElement>();

        // detail = raster pixels per canvas unit
        public WatchFace(double detail)
        {
            Width = Geo.W; Height = Geo.H;
            Background = null;
            double step = 1 / (Geo.K * detail);

            Drawing front = BuildFront(step), back = BuildBack(step);
            Canvas root = new Canvas();
            root.RenderTransform = new MatrixTransform(Geo.K, 0, 0, Geo.K, -Geo.X0 * Geo.K, -Geo.Y0 * Geo.K);
            Children.Add(root);

            Add(root, back, true);

            // ---- seconds window, from the bottom up
            Canvas win = new Canvas(); win.Clip = WindowGeometry();
            double fine = Math.Min(step, 1.4);
            Add(win, Steel.WindowFloor(fine), true);
            deepMin = DeepShadow(rotMin); deepHour = DeepShadow(rotHour);
            win.Children.Add(deepHour); win.Children.Add(deepMin);
            Add(win, BuildCam(CamB(), Steel.Bronze(fine), 0.42), false).RenderTransform = rotCamB;
            Add(win, BuildCam(CamA(), Steel.Brass(fine), 0.42), false).RenderTransform = rotCamA;
            nearMin = NearShadow(rotMin); nearHour = NearShadow(rotHour);
            Canvas onCam = new Canvas(); Geometry camClip = CamA().CloneCurrentValue(); camClip.Transform = rotCamA; onCam.Clip = camClip;
            onCam.Children.Add(nearHour); onCam.Children.Add(nearMin); win.Children.Add(onCam);
            Add(win, Steel.DiscFace(fine), true);
            win.Children.Add(Slots);
            Add(win, Steel.WindowShade(fine), true);
            root.Children.Add(win);

            // ---- date
            Canvas date = new Canvas();
            date.Clip = new EllipseGeometry(new Point(Geo.DateX, Geo.DateY), Geo.DateR + 1, Geo.DateR + 1);
            Add(date, Steel.DateDisc(fine), true);
            foreach (Path p in new Path[] { DateA, DateB }) { p.Stroke = Art.B(255, 27, 22, 23); p.StrokeLineJoin = PenLineJoin.Round; date.Children.Add(p); }
            DateA.RenderTransform = RotDateA; DateB.RenderTransform = RotDateB;
            Add(date, Steel.DateShade(fine), true);
            root.Children.Add(date);

            // ---- hands
            Canvas shadows = new Canvas();
            Geometry all = new RectangleGeometry(new Rect(300, 300, 3100, 2700));
            all = Geometry.Combine(all, WindowGeometry(), GeometryCombineMode.Exclude, null);
            all = Geometry.Combine(all, new EllipseGeometry(new Point(2587.8, 2172.7), 202, 202), GeometryCombineMode.Exclude, null);
            all.Freeze(); shadows.Clip = all;
            shadows.Children.Add(HandShadow(1337, rotHour)); shadows.Children.Add(HandShadow(1702, rotMin));
            root.Children.Add(shadows);
            Add(root, BuildHand(1337.5, false), false).RenderTransform = rotHour;
            Add(root, BuildHand(1702.5, true), false).RenderTransform = rotMin;

            Add(root, front, true);
            root.Children.Add(slit);
        }

        FrameworkElement Add(Canvas to, Drawing d, bool cache)
        {
            if (d.CanFreeze) d.Freeze();
            DrawingHost h = new DrawingHost(d);
            RenderOptions.SetBitmapScalingMode(h, BitmapScalingMode.HighQuality);
            to.Children.Add(h);
            if (cache) cached.Add(h);
            return h;
        }

        // s = device pixels per canvas unit
        public void SetCacheScale(double s)
        {
            foreach (UIElement e in cached)
            {
                BitmapCache bc = new BitmapCache(Math.Max(0.02, s * Geo.K));
                bc.SnapsToDevicePixels = false;
                e.CacheMode = bc;
            }
        }

        // Hands and everything geared to them: both cams ride on the minute wheel and drop back with it.
        public void SetHands(double minDeg, double hourDeg)
        {
            rotMin.Angle = minDeg; rotHour.Angle = hourDeg;
            double m = (minDeg - Geo.Min0) / Geo.MinStep;
            rotCamA.Angle = 0.573 * (m - 50);
            rotCamB.Angle = 0.21 * (m - 50);
            slit.Set(minDeg, hourDeg);
            deepMin.Opacity = nearMin.Opacity = Geo.Smooth(-6, -26, minDeg);
            deepHour.Opacity = nearHour.Opacity = Geo.Smooth(-6, -26, hourDeg);
        }

        // ---- date numerals: a wide face for one digit, a narrow one for two
        static readonly string[] Wide = {
            "M0,-1 C0.62,-1 1,-0.55 1,0 C1,0.55 0.62,1 0,1 C-0.62,1 -1,0.55 -1,0 C-1,-0.55 -0.62,-1 0,-1 Z",
            "M-0.42,-0.55 L0.12,-1 L0.12,1",
            "M-0.94,-0.48 C-0.86,-0.86 -0.5,-1 0,-1 C0.6,-1 0.94,-0.82 0.94,-0.46 C0.94,-0.1 0.5,0.06 0,0.24 C-0.55,0.44 -0.92,0.62 -0.98,1 L1,1",
            "M-0.94,-0.56 C-0.82,-0.88 -0.45,-1 0,-1 C0.56,-1 0.92,-0.84 0.92,-0.52 C0.92,-0.2 0.56,-0.06 0,-0.06 C0.62,-0.06 1,0.12 1,0.46 C1,0.82 0.6,1 0,1 C-0.5,1 -0.88,0.86 -1,0.52",
            "M0.46,1 L0.46,-1 L-1,0.46 L1,0.46",
            "M0.88,-1 L-0.74,-1 L-0.86,-0.02 C-0.6,-0.22 -0.3,-0.28 0.04,-0.28 C0.62,-0.28 1,-0.04 1,0.36 C1,0.78 0.62,1 0,1 C-0.5,1 -0.86,0.88 -1,0.56",
            "M1.05,-0.74 C0.78,-0.92 0.42,-1.02 0.04,-1.02 C-0.68,-1.02 -1,-0.55 -1,0.06 C-1,0.70 -0.66,1 -0.02,1 C0.70,1 1,0.86 1,0.42 C1,-0.02 0.68,-0.17 0.04,-0.17 C-0.52,-0.17 -0.88,-0.05 -0.99,0.24",
            "M-1,-1 L1,-1 C0.55,-0.45 0.05,0.2 -0.2,1",
            "M0,-0.08 C-0.55,-0.08 -0.9,-0.24 -0.9,-0.54 C-0.9,-0.84 -0.55,-1 0,-1 C0.55,-1 0.9,-0.84 0.9,-0.54 C0.9,-0.24 0.55,-0.08 0,-0.08 C-0.6,-0.08 -1,0.1 -1,0.46 C-1,0.82 -0.6,1 0,1 C0.6,1 1,0.82 1,0.46 C1,0.1 0.6,-0.08 0,-0.08 Z",
            "M-1.05,0.74 C-0.78,0.92 -0.42,1.02 -0.04,1.02 C0.68,1.02 1,0.55 1,-0.06 C1,-0.70 0.66,-1 0.02,-1 C-0.70,-1 -1,-0.86 -1,-0.42 C-1,0.02 -0.68,0.17 -0.04,0.17 C0.52,0.17 0.88,0.05 0.99,-0.24" };

        public static void SetDay(Path p, int day)
        {
            GeometryGroup g = new GeometryGroup();
            string s = day.ToString(Art.IC);
            bool two = s.Length > 1;
            for (int i = 0; i < s.Length; i++)
            {
                double hw = two ? 28 : 62, hh = two ? 45 : 47.5, cx = two ? (i == 0 ? -45 : 45) : 3;
                if (s[i] == '1' && two) cx += i == 0 ? 8 : -4;
                Geometry d = Geometry.Parse(Wide[s[i] - '0']).CloneCurrentValue();
                d.Transform = new MatrixTransform(hw, 0, 0, hh, cx, 0);
                g.Children.Add(d);
            }
            TransformGroup t = new TransformGroup();
            t.Children.Add(new RotateTransform(Geo.DateTilt)); t.Children.Add(new TranslateTransform(Geo.DateX, Geo.DateY));
            g.Transform = t; g.Freeze();
            p.Data = g; p.StrokeThickness = two ? 15 : 17.5;
        }

        // ---- hands: flat top, bevelled flanks, blunt tip
        static Drawing BuildHand(double len, bool minute)
        {
            DrawingGroup dg = new DrawingGroup();
            using (DrawingContext dc = dg.Open())
            {
                double x = Geo.PX, y = Geo.PY, tip = y - len, sh = y - len + 14, full = y - len + 210, foot = y - 60, wide = y - 800, near = y - 430;
                const double w0 = 20.5, w1 = 18.5, wt = 11.5, f0 = 11, f1 = 10.5, f2 = 14;
                Point a = new Point(x, foot), b = new Point(x, tip);
                Brush flat, left, right;
                if (minute)
                {
                    flat = Art.Lin(b, a, "#FFCDCDCB", 0.0, "#FFC4C4C2", 0.10, "#FFB7B7B5", 0.42, "#FFC6C6C4", 0.60, "#FFE0DFDD", 0.72, "#FFDCDBD9", 1.0);
                    left = Art.Lin(b, a, "#FF7C7A76", 0.0, "#FF83817D", 0.4, "#FF928E88", 0.62, "#FFA09A90", 0.75, "#FF8C857A", 1.0);
                    right = Art.Lin(b, a, "#FF4A4845", 0.0, "#FF45433F", 0.16, "#FF75716B", 0.45, "#FF6A6965", 0.72, "#FF5C5B58", 1.0);
                }
                else
                {
                    flat = Art.Lin(b, a, "#FFC5C5C5", 0.0, "#FFB6B6B6", 0.06, "#FFAAAAAA", 0.25, "#FFB4B4B4", 0.45, "#FFE4E4E3", 0.68, "#FFE0E0DF", 1.0);
                    left = Art.Lin(b, a, "#FF777471", 0.0, "#FF7D7A77", 0.35, "#FF7E7B79", 0.65, "#FF747475", 1.0);
                    right = Art.Lin(b, a, "#FF827F7D", 0.0, "#FF737271", 0.25, "#FF8F8E8E", 0.5, "#FF828388", 0.7, "#FF7A7B80", 1.0);
                }
                dc.DrawGeometry(left, null, Art.Poly(x - w0, foot, x - w0, full, x - w1, sh, x - wt, tip, x - f1 + 1, sh + 3, x - f0, wide, x - f2, near, x - f2, foot));
                dc.DrawGeometry(right, null, Art.Poly(x + w0, foot, x + w0, full, x + w1, sh, x + wt, tip, x + f1 - 1, sh + 3, x + f0, wide, x + f2, near, x + f2, foot));
                dc.DrawGeometry(flat, null, Art.Poly(x - f2, foot, x - f2, near, x - f0, wide, x - f1, sh, x - wt + 2, tip, x + wt - 2, tip, x + f1, sh, x + f0, wide, x + f2, near, x + f2, foot));
                Pen hi = Art.Pn(Art.B(105, 255, 255, 255), 1.8, false), lo = Art.Pn(Art.B(110, 40, 38, 36), 1.6, false);
                dc.DrawLine(hi, new Point(x - f0 + 2, wide), new Point(x - f1 + 2, sh)); dc.DrawLine(hi, new Point(x + f0 - 2, wide), new Point(x + f1 - 2, sh));
                dc.DrawLine(lo, new Point(x - w0 + 0.8, foot), new Point(x - w1 + 0.4, sh)); dc.DrawLine(lo, new Point(x + w0 - 0.8, foot), new Point(x + w1 - 0.4, sh));
            }
            return dg;
        }

        static Path HandShadow(double len, RotateTransform rot)
        {
            Path p = new Path();
            double x = Geo.PX, y = Geo.PY;
            p.Data = Art.Poly(x - 20, y - 100, x - 18, y - len, x + 18, y - len, x + 20, y - 100);
            p.Fill = Art.B(92, 20, 22, 30);
            TransformGroup tg = new TransformGroup(); tg.Children.Add(rot); tg.Children.Add(new TranslateTransform(9, 40));
            p.RenderTransform = tg;
            BlurEffect be = new BlurEffect(); be.Radius = 34; be.KernelType = KernelType.Gaussian; be.RenderingBias = RenderingBias.Performance;
            p.Effect = be;
            return p;
        }

        // Inside the window the light comes past the hand at an angle: everything behind it goes dark.
        static UIElement DeepShadow(RotateTransform rot)
        {
            Path p = new Path(); double x = Geo.PX, y = Geo.PY;
            p.Data = Art.Poly(x + 8, y - 150, x + 8, y - 720, x - 300, y - 720, x - 300, y - 150);
            p.Fill = Art.Lin(new Point(x + 8, 0), new Point(x - 300, 0), "#7A08080C", 0.0, "#7408080C", 0.55, "#5808080C", 1.0);
            p.RenderTransform = rot; return p;
        }
        static UIElement NearShadow(RotateTransform rot)
        {
            Path p = new Path(); double x = Geo.PX, y = Geo.PY;
            p.Data = Art.Poly(x + 8, y - 150, x + 8, y - 720, x - 82, y - 720, x - 82, y - 150);
            p.Fill = Art.Lin(new Point(x - 14, 0), new Point(x - 82, 0), "#A0301600", 0.0, "#70301800", 0.45, "#00241200", 1.0);
            p.RenderTransform = rot; return p;
        }

        // ---- the two cams of the retrograde work, drawn where they stand at minute 50
        static Geometry CamA()
        {
            return Art.Smooth(1350, 2280, 1440, 2322, 1498, 2366, 1513, 2392, 1526, 2420, 1545, 2446, 1563, 2460, 1586, 2466, 1610, 2464, 1632, 2455, 1650, 2440,
                1667, 2422, 1682, 2411, 1701, 2406, 1722, 2409, 1760, 2424, 1798, 2440, 1814, 2449, 1820, 2459, 1814, 2467, 1799, 2469, 1781, 2463, 1769, 2465, 1763, 2474,
                1766, 2485, 1779, 2492, 1800, 2498, 1826, 2512, 1850, 2560, 1850, 2900, 1320, 2900, 1300, 2500);
        }
        static Geometry CamB()
        {
            return Art.Smooth(1833, 2478, 1838, 2469, 1851, 2460, 1868, 2452, 1886, 2443, 1910, 2436, 1935, 2429, 1953, 2427, 1970, 2433, 1986, 2446, 1998, 2466, 2009, 2495, 2020, 2530,
                2034, 2900, 1880, 2900, 1880, 2540, 1888, 2508, 1892, 2495, 1887, 2486, 1876, 2483, 1860, 2488, 1845, 2489, 1836, 2485);
        }
        static Drawing BuildCam(Geometry g, ImageDrawing metal, double shade)
        {
            DrawingGroup dg = new DrawingGroup();
            ImageBrush b = new ImageBrush(metal.ImageSource);
            b.ViewportUnits = BrushMappingMode.Absolute; b.Viewport = metal.Rect; b.Stretch = Stretch.Fill;
            RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality); b.Freeze();
            using (DrawingContext dc = dg.Open())
            {
                dc.PushTransform(new TranslateTransform(2, 6));
                dc.DrawGeometry(null, Art.Pn(Art.Gray(shade * 0.7, 8), 17, true), g); dc.DrawGeometry(null, Art.Pn(Art.Gray(shade, 8), 8, true), g); dc.Pop();
                dc.DrawGeometry(b, Art.Pn(Art.B(150, 58, 42, 26), 2.0, true), g);
                dc.PushClip(g); dc.PushTransform(new TranslateTransform(1.5, 2.5));
                dc.DrawGeometry(null, Art.Pn(Art.B(80, 255, 240, 214), 2.4, true), g); dc.Pop(); dc.Pop();
            }
            return dg;
        }

        static Geometry WindowGeometry()
        {
            double l = Geo.WinCX - Geo.WinR, r = Geo.WinCX + Geo.WinR, R = Geo.WinR;
            return Art.G("M" + Art.F(l) + ",2640 L" + Art.F(l) + "," + Art.F(Geo.WinCY) + " A" + Art.F(R) + "," + Art.F(R) + " 0 0 1 " + Art.F(r) + "," + Art.F(Geo.WinCY) + " L" + Art.F(r) + ",2640 Z");
        }

        // ---- back layer: strap, lugs, crown, dial with its engraving
        static Drawing BuildBack(double step)
        {
            DrawingGroup dg = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(dg, BitmapScalingMode.HighQuality);
            ImageDrawing metal = Steel.Back(step);
            using (DrawingContext dc = dg.Open())
            {
                dc.DrawDrawing(metal);
                Crown(dc);
                Geometry e = Engraving();
                Art.Engrave(dc, e);
                foreach (Point p in Dots()) dc.DrawEllipse(Art.Ink, Art.Pn(Art.B(60, 255, 255, 255), 3, false), p, 19.5, 19.5);
                Art.Gloss(dc, e);
                // the window's cut edge: fine bright line around it
                dc.DrawGeometry(null, Art.Pn(Art.B(120, 250, 250, 252), 5, false), WindowGeometry());
            }
            return dg;
        }

        static IEnumerable<Point> Dots()
        {
            for (int i = 0; i <= 60; i += 10) yield return Geo.Polar(Geo.PX, Geo.MinArcCY, 1635.6, Geo.MinuteAngle(i));
        }

        static Geometry Engraving()
        {
            GeometryGroup g = new GeometryGroup(); g.FillRule = FillRule.Nonzero;
            // minute fan
            double cx = Geo.PX, cy = Geo.MinArcCY, r = Geo.MinArcR;
            Arc(g, cx, cy, r, Geo.MinuteAngle(0), Geo.MinuteAngle(60));
            for (int i = 0; i <= 60; i++)
            {
                double a = Geo.MinuteAngle(i);
                Tick(g, cx, cy, i % 10 == 0 ? 1635.6 : r, i % 10 == 0 ? 1780 : i % 5 == 0 ? 1772 : 1747.5, a);
            }
            // hour fan
            cy = Geo.HourArcCY; r = Geo.HourArcR;
            Arc(g, cx, cy, r, Geo.HourAngle(0), Geo.HourAngle(12));
            for (int j = 0; j <= 24; j++) Tick(g, cx, cy, j % 2 == 0 ? 1255 : r, 1388, Geo.HourAngle(j / 2.0));
            // numerals and text
            double[] n = Glyphs.Numerals;
            for (int i = 0; i < n.Length; i += 6) Put(g, Glyphs.Digit[(int)n[i]], n[i + 1], n[i + 2], n[i + 3], n[i + 4], n[i + 5]);
            object[] t = Glyphs.Text;
            for (int i = 0; i < t.Length; i += 6)
                Put(g, (string)t[i], Convert.ToDouble(t[i + 1]), Convert.ToDouble(t[i + 2]), Convert.ToDouble(t[i + 3]), Convert.ToDouble(t[i + 4]), Convert.ToDouble(t[i + 5]));
            g.Freeze(); return g;
        }
        static void Put(GeometryGroup to, string path, double x, double y, double rot, double sx, double sy)
        {
            TransformGroup t = new TransformGroup();
            t.Children.Add(new ScaleTransform(sx, sy)); t.Children.Add(new RotateTransform(rot)); t.Children.Add(new TranslateTransform(x, y));
            Geometry g = Geometry.Parse(path).CloneCurrentValue(); g.Transform = t; to.Children.Add(g);
        }
        static void Tick(GeometryGroup g, double cx, double cy, double r0, double r1, double a) { g.Children.Add(new LineGeometry(Geo.Polar(cx, cy, r0, a), Geo.Polar(cx, cy, r1, a))); }
        static void Arc(GeometryGroup g, double cx, double cy, double r, double a0, double a1)
        {
            g.Children.Add(Art.G("M" + Art.P(Geo.Polar(cx, cy, r, a0)) + " A" + Art.F(r) + "," + Art.F(r) + " 0 0 1 " + Art.P(Geo.Polar(cx, cy, r, a1))));
        }

        // ---- crown: pyramid knurling between a dark neck and a smooth cap
        static readonly double[] Knurl = {          // furrows: left x, y, right x, y
            3372, 936, 3530, 903,   3362, 962, 3545, 936,   3366, 980, 3553, 972,   3381, 1008, 3566, 1015,   3399, 1048, 3588, 1066,   3418, 1090, 3606, 1110,
            3440, 1142, 3626, 1158,   3466, 1190, 3648, 1206,   3486, 1238, 3666, 1249,   3503, 1284, 3678, 1284,   3519, 1322, 3682, 1311,   3536, 1355, 3668, 1337,   3552, 1380, 3616, 1360 };
        static void Crown(DrawingContext dc)
        {
            Geometry body = Art.Smooth(3349, 956, 3353, 950, 3364, 950, 3378, 937, 3394, 931, 3411, 931, 3423, 920, 3440, 915, 3452, 914, 3466, 902, 3482, 896, 3497, 895, 3514, 902, 3541, 917, 3556, 940,
                3566, 961, 3588, 969, 3604, 988, 3626, 1026, 3652, 1078, 3674, 1135, 3690, 1200, 3683, 1236, 3694, 1284, 3687, 1314, 3667, 1334, 3646, 1344, 3632, 1345, 3617, 1357, 3598, 1361, 3584, 1373, 3562, 1379, 3541, 1384,
                3525, 1368, 3440, 1250, 3360, 1050);
            // light dome reflecting at the outside of the cap
            dc.DrawGeometry(Art.Lin(new Point(3560, 1130), new Point(3692, 1075), "#FF6A6968", 0.0, "#FF8E8E8D", 0.28, "#FFB4B4B3", 0.45, "#FF8C8C8C", 0.62, "#FF5E5E60", 0.86, "#FF747476", 1.0),
                Art.Pn(Art.B(120, 90, 90, 92), 2, true), body);
            dc.DrawGeometry(Art.B(255, 30, 25, 23), null, Art.Poly(3352, 956, 3366, 968, 3384, 1008, 3402, 1050, 3421, 1092, 3444, 1144, 3470, 1192, 3488, 1240, 3506, 1286, 3522, 1324, 3542, 1382, 3480, 1330, 3400, 1200, 3346, 1010));
            dc.DrawLine(Art.Pn(Art.B(255, 26, 24, 24), 7, true), new Point(3612, 1052), new Point(3638, 1118));
            dc.DrawLine(Art.Pn(Art.B(255, 34, 32, 32), 8, true), new Point(3578, 978), new Point(3592, 1004));
            dc.DrawLine(Art.Pn(Art.B(200, 40, 38, 38), 4, true), new Point(3648, 1144), new Point(3668, 1196));
            dc.DrawLine(Art.Pn(Art.B(170, 240, 240, 240), 6, true), new Point(3604, 1016), new Point(3660, 1168));
            // knurled band
            dc.PushClip(body);
            double[] k = Knurl; int rows = k.Length / 4 - 1;
            for (int i = 0; i < rows; i++)
            {
                Point a = new Point(k[4 * i], k[4 * i + 1]), b = new Point(k[4 * i + 2], k[4 * i + 3]), c = new Point(k[4 * i + 4], k[4 * i + 5]), d = new Point(k[4 * i + 6], k[4 * i + 7]);
                double t = (i + 0.5) / rows, edge = Math.Sin(Math.PI * Geo.Clamp(t * 1.04, 0, 1)), shade = 0.62 + 0.38 * Math.Pow(edge, 0.7);
                Geometry row = Art.Poly(a.X - 4, a.Y, b.X + 4, b.Y, d.X + 4, d.Y, c.X - 4, c.Y);
                dc.DrawGeometry(Art.Gray(1, 104 * shade), null, row);
                dc.PushClip(row);
                const double n = 3.55; double off = (i % 2) * 0.18, s = 0.92 / n;
                for (int j = -1; j <= 4; j++)
                {
                    double u0 = (j - off) / n, u1 = (j + 1 - off) / n;
                    Point p0 = On(c, d, u0), p1 = On(c, d, u1), q0 = On(a, b, u0 + s), q1 = On(a, b, u1 + s);
                    double jit = 12 * Noise.At(i * 3.7, j * 5.3, 161), mid = Geo.Smooth(0.25, 0.5, t);
                    Point top = On(On(p0, p1, 0.62), On(q0, q1, 0.45), 0.80);          // peak of the pyramid
                    Facet(dc, p0, q0, top, (Geo.Mix(112, 150, mid) + jit) * shade);     // left flank
                    Facet(dc, q0, q1, top, Geo.Mix(74, 116, mid) * shade);              // upper flank
                    Facet(dc, p1, q1, top, (Geo.Mix(128, 104, mid) + jit) * shade);     // right flank
                    Facet(dc, p0, p1, top, (Geo.Mix(206, 178, mid) + jit) * shade);     // lower flank, faces the light
                    dc.DrawLine(Art.Pn(Art.Gray(Geo.Mix(0.75, 0.25, mid), 30), 3.0, false), p1, q1);
                    dc.DrawLine(Art.Pn(Art.Gray(Geo.Mix(0.15, 0.55, mid) * Geo.Smooth(0.85, 0.6, t), 214), 3.0, false), p1, q1);
                }
                dc.Pop();
                dc.DrawLine(Art.Pn(Art.Gray(0.85, 34), 3.4, false), a, b);
                if (i > 2 && i < 9) dc.DrawLine(Art.Pn(Art.Gray(0.6, 204), 3.4, false), new Point(a.X, a.Y - 4), new Point(b.X, b.Y - 4));
            }
            dc.Pop();
            dc.DrawGeometry(null, Art.Pn(Art.Gray(0.55, 52), 5, true), body);
        }
        static Point On(Point a, Point b, double t) { return new Point(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t); }
        static void Facet(DrawingContext dc, Point a, Point b, Point c, double l) { dc.DrawGeometry(Art.Gray(1, l), null, Art.Poly(a.X, a.Y, b.X, b.Y, c.X, c.Y)); }

        // ---- front layer: case ring, crystal edge, lower plate
        static Drawing BuildFront(double step)
        {
            DrawingGroup dg = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(dg, BitmapScalingMode.HighQuality);
            ImageDrawing metal = Steel.Front(step);
            using (DrawingContext dc = dg.Open())
            {
                dc.DrawDrawing(metal);
                float[] t = Steel.DashTable;
                for (int i = 0; i + 6 < t.Length; i += 7)
                {
                    StreamGeometry g = new StreamGeometry();
                    using (StreamGeometryContext c = g.Open())
                    {
                        c.BeginFigure(Steel.OutlinePoint(t[i], t[i + 2]), true, true);
                        int n = Math.Max(1, (int)((t[i + 1] - t[i]) * 3));
                        for (int k = 1; k <= n; k++) c.LineTo(Steel.OutlinePoint(Geo.Mix(t[i], t[i + 1], k / (double)n), t[i + 2]), true, true);
                        for (int k = n; k >= 0; k--) c.LineTo(Steel.OutlinePoint(Geo.Mix(t[i], t[i + 1], k / (double)n), t[i + 3]), true, true);
                    }
                    g.Freeze();
                    dc.DrawGeometry(Art.B(225, (byte)t[i + 4], (byte)t[i + 5], (byte)t[i + 6]), null, g);
                }
            }
            return dg;
        }
    }

    // ------------------------------------------------------------------ hand motion
    class HandMotion
    {
        public bool Active;
        int kind;              // 1 = fly-back to zero, 2 = smooth sweep (startup / big jump)
        double from;
        DateTime start;
        double shown = double.NaN, last = double.NaN;
        readonly double zero;  // angle of the scale's 0

        public HandMotion(double zeroDeg) { zero = zeroDeg; }

        public double Update(double target, DateTime now)
        {
            if (double.IsNaN(shown))
            {
                shown = last = zero;
                Begin(2, shown, now);
            }
            else if (!Active)
            {
                double d = target - last;
                if (d < -0.5) Begin(1, shown, now);          // reached the end of the fan: snap back
                else if (d > 3.0) Begin(2, shown, now);      // e.g. wake from sleep
            }
            last = target;

            if (!Active) { shown = target; return shown; }

            double t = (now - start).TotalSeconds;
            if (kind == 1)
            {
                const double T1 = 0.10, T2 = 0.45, over = 0.7;
                if (t < T1) { double u = t / T1; shown = from + (target - over - from) * u * u; }
                else if (t < T1 + T2) { double v = t - T1; shown = target - over * Math.Exp(-v / 0.07) * Math.Cos(2 * Math.PI * v / 0.13); }
                else { Active = false; shown = target; }
            }
            else
            {
                const double T = 1.3;
                if (t < T)
                {
                    double u = t / T;
                    double e = u < 0.5 ? 4 * u * u * u : 1 - Math.Pow(-2 * u + 2, 3) / 2;
                    shown = from + (target - from) * e;
                }
                else { Active = false; shown = target; }
            }
            return shown;
        }

        void Begin(int k, double f, DateTime now) { kind = k; from = f; start = now; Active = true; }

        // Minutes shown for a second of the hour (0..3600). The hand runs evenly, rests on the 60 mark
        // for its last seconds, drops to 0, and takes a moment to get going again.
        public static double Minutes(double s)
        {
            if (s < 60) return s < 12 ? 0 : Ease((s - 12) / 48, 0, 0.8);
            if (s > 3540) return 59 + (s > 3580 ? 1 : 1 - Ease((3580 - s) / 40, 0, 0.6667));
            return s / 60;
        }
        // cubic from 0 to 1 with the given slopes at its ends
        static double Ease(double u, double s0, double s1)
        {
            return ((s0 + s1 - 2) * u + (3 - 2 * s0 - s1)) * u * u + s0 * u;
        }
    }

    // ------------------------------------------------------------------ settings
    class Settings
    {
        public double Left = double.NaN, Top = double.NaN, Size = 380;
        public bool Topmost, Locked;
        static string Dir { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OtsukaNo6Widget"); } }
        static string FilePath { get { return System.IO.Path.Combine(Dir, "settings.txt"); } }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i < 0) continue;
                    string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                    double d;
                    bool ok = double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
                    if (k == "Left" && ok) s.Left = d;
                    else if (k == "Top" && ok) s.Top = d;
                    else if (k == "Size" && ok) s.Size = Math.Max(160, Math.Min(1400, d));
                    else if (k == "Topmost") s.Topmost = v == "1";
                    else if (k == "Locked") s.Locked = v == "1";
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                CultureInfo ic = CultureInfo.InvariantCulture;
                File.WriteAllLines(FilePath, new string[] {
                    "Left=" + Left.ToString(ic), "Top=" + Top.ToString(ic), "Size=" + Size.ToString(ic),
                    "Topmost=" + (Topmost ? "1" : "0"), "Locked=" + (Locked ? "1" : "0") });
            }
            catch { }
        }
    }

    // ------------------------------------------------------------------ window
    class WatchWindow : Window
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "OtsukaNo6Widget";

        readonly WatchFace face = new WatchFace(2.0);
        readonly HandMotion minMotion = new HandMotion(Geo.Min0), hourMotion = new HandMotion(Geo.Hour0);
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Render);
        readonly Settings st = Settings.Load();
        int shownDay = -1, nextDay = -1;
        bool dateRolling; DateTime dateRollStart;
        const double DateStep = 360.0 / 31.0, DateRollSecs = 2.4;

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);

        public WatchWindow()
        {
            Title = "Otsuka No.6";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Topmost = st.Topmost;
            UseLayoutRounding = false;

            Viewbox vb = new Viewbox();
            vb.Stretch = Stretch.Uniform;
            vb.Child = face;
            Content = vb;
            ApplySize();

            if (double.IsNaN(st.Left) || !OnScreen(st.Left, st.Top))
            {
                Rect wa = SystemParameters.WorkArea;
                st.Left = wa.Right - Width - 40; st.Top = wa.Top + 40;
            }
            Left = st.Left; Top = st.Top;

            DateA_Init();
            BuildMenu();

            MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (st.Locked) return;
                try { DragMove(); } catch { }
                st.Left = Left; st.Top = Top; st.Save();
            };
            MouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                double cx = Left + Width / 2, cy = Top + Height / 2;
                st.Size = Math.Max(160, Math.Min(1400, st.Size + (e.Delta > 0 ? 20 : -20)));
                ApplySize();
                Left = cx - Width / 2; Top = cy - Height / 2;
                st.Left = Left; st.Top = Top; st.Save();
            };
            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                int ex = GetWindowLong(h, -20);
                SetWindowLong(h, -20, (ex | 0x80) & ~0x40000);   // tool window: no taskbar / Alt+Tab entry
            };
            DpiChangedOrLoaded();
            Loaded += delegate { DpiChangedOrLoaded(); };

            timer.Tick += delegate { Tick(); };
            timer.Interval = TimeSpan.FromMilliseconds(15);
            timer.Start();
            Tick();
        }

        void DateA_Init()
        {
            face.DateB.Visibility = Visibility.Hidden;
        }

        static bool OnScreen(double l, double t)
        {
            return l > SystemParameters.VirtualScreenLeft - 100 && t > SystemParameters.VirtualScreenTop - 100 &&
                   l < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 &&
                   t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100;
        }

        void ApplySize()
        {
            Height = st.Size;
            Width = st.Size * Geo.W / Geo.H;
            DpiChangedOrLoaded();
        }

        void DpiChangedOrLoaded()
        {
            double dpi = 1.0;
            PresentationSource ps = PresentationSource.FromVisual(this);
            if (ps != null && ps.CompositionTarget != null) dpi = ps.CompositionTarget.TransformToDevice.M11;
            face.SetCacheScale(st.Size / Geo.H * dpi);
        }

        // Demo mode: watch time runs fast so the sweep and fly-back can be seen.
        double speed = 1;
        DateTime demoRealStart, demoWatchStart;
        public void SetDemo(bool on)
        {
            demoRealStart = DateTime.Now;
            demoWatchStart = demoRealStart;
            speed = on ? 240 : 1;
        }

        void Tick()
        {
            DateTime real = DateTime.Now;
            DateTime now = speed == 1 ? real : demoWatchStart + TimeSpan.FromTicks((long)((real - demoRealStart).Ticks * speed));
            double secs = now.TimeOfDay.TotalSeconds;
            double beat = Math.Floor(secs * Geo.BeatsPerSecond) / Geo.BeatsPerSecond;   // 28,800 vph: 8 steps per second

            double minT = Geo.MinuteAngle(HandMotion.Minutes(beat % 3600.0));
            double hourT = Geo.HourAngle((beat % 43200.0) / 3600.0);
            face.SetHands(minMotion.Update(minT, real), hourMotion.Update(hourT, real));
            face.Slots.Angle = (beat % 60.0) * 6.0;

            // date
            int day = now.Day;
            if (shownDay < 0)
            {
                shownDay = day;
                WatchFace.SetDay(face.DateA, day);
            }
            else if (day != shownDay && !dateRolling)
            {
                nextDay = day;
                WatchFace.SetDay(face.DateB, day);
                face.DateB.Visibility = Visibility.Visible;
                dateRolling = true; dateRollStart = real;
            }
            if (dateRolling)
            {
                double u = Math.Min(1, (real - dateRollStart).TotalSeconds / DateRollSecs);
                double e = u < 0.5 ? 2 * u * u : 1 - Math.Pow(-2 * u + 2, 2) / 2;
                face.RotDateA.Angle = -DateStep * e;
                face.RotDateB.Angle = DateStep * (1 - e);
                if (u >= 1)
                {
                    dateRolling = false; shownDay = nextDay;
                    WatchFace.SetDay(face.DateA, shownDay); face.RotDateA.Angle = 0;
                    face.DateB.Visibility = Visibility.Hidden;
                }
            }

            if (minMotion.Active || hourMotion.Active || dateRolling || speed != 1)
                timer.Interval = TimeSpan.FromMilliseconds(15);
            else
            {
                double next = (Math.Floor(secs * Geo.BeatsPerSecond) + 1) / Geo.BeatsPerSecond - secs;
                timer.Interval = TimeSpan.FromSeconds(Math.Max(0.004, next + 0.002));
            }
        }

        // ---- context menu
        void BuildMenu()
        {
            ContextMenu m = new ContextMenu();

            MenuItem mv = new MenuItem(); mv.Header = "Movement";
            foreach (string line in new string[] {
                "MIYOTA 9015 + in-house retrograde module",
                "Automatic, 26 jewels",
                "28,800 vibrations per hour (8 beats per second)",
                "Power reserve: about 40 hours" })
            {
                MenuItem li = new MenuItem(); li.Header = line; li.IsEnabled = false; mv.Items.Add(li);
            }
            m.Items.Add(mv);
            m.Items.Add(new Separator());

            MenuItem size = new MenuItem(); size.Header = "Size";
            int[] sizes = { 260, 340, 420, 520, 680 };
            string[] names = { "Small", "Medium", "Large", "Extra large", "Huge" };
            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                MenuItem it = new MenuItem(); it.Header = names[i];
                it.Click += delegate
                {
                    double cx = Left + Width / 2, cy = Top + Height / 2;
                    st.Size = sz; ApplySize();
                    Left = cx - Width / 2; Top = cy - Height / 2;
                    st.Left = Left; st.Top = Top; st.Save();
                };
                size.Items.Add(it);
            }
            m.Items.Add(size);

            MenuItem top = new MenuItem(); top.Header = "Always on top"; top.IsCheckable = true; top.IsChecked = st.Topmost;
            top.Click += delegate { st.Topmost = top.IsChecked; Topmost = st.Topmost; st.Save(); };
            m.Items.Add(top);

            MenuItem lk = new MenuItem(); lk.Header = "Lock position"; lk.IsCheckable = true; lk.IsChecked = st.Locked;
            lk.Click += delegate { st.Locked = lk.IsChecked; st.Save(); };
            m.Items.Add(lk);

            MenuItem run = new MenuItem(); run.Header = "Start with Windows"; run.IsCheckable = true; run.IsChecked = StartupEnabled();
            run.Click += delegate { SetStartup(run.IsChecked); run.IsChecked = StartupEnabled(); };
            m.Items.Add(run);

            MenuItem demo = new MenuItem(); demo.Header = "Demo mode (fast time)"; demo.IsCheckable = true;
            demo.Click += delegate { SetDemo(demo.IsChecked); };
            m.Items.Add(demo);

            m.Items.Add(new Separator());
            MenuItem exit = new MenuItem(); exit.Header = "Close";
            exit.Click += delegate { st.Left = Left; st.Top = Top; st.Save(); Application.Current.Shutdown(); };
            m.Items.Add(exit);

            ContextMenu = m;
        }

        static bool StartupEnabled()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(RunName) != null;
            }
            catch { return false; }
        }

        static void SetStartup(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(RunName, "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\"");
                    else k.DeleteValue(RunName, false);
                }
            }
            catch { }
        }
    }

    // ------------------------------------------------------------------ entry point
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // Preview mode: OtsukaNo6.exe --render out.png HH:mm:ss day [heightPx]
            if (args.Length >= 4 && args[0] == "--render")
            {
                TimeSpan t = TimeSpan.Parse(args[2], CultureInfo.InvariantCulture);
                int day = int.Parse(args[3], CultureInfo.InvariantCulture);
                double px = args.Length >= 5 ? double.Parse(args[4], CultureInfo.InvariantCulture) : 1140;
                Render(args[1], t, day, px);
                return 0;
            }

            bool created;
            using (Mutex mx = new Mutex(true, "OtsukaNo6Widget_SingleInstance", out created))
            {
                if (!created) return 0;
                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                WatchWindow w = new WatchWindow();
                if (args.Length > 0 && args[0] == "--demo") w.SetDemo(true);
                app.Run(w);
            }
            return 0;
        }

        static void Render(string path, TimeSpan t, int day, double px)
        {
            WatchFace f = new WatchFace(Math.Max(2.0, Math.Min(3.6, px / Geo.H * 1.25)));
            double s = t.TotalSeconds;
            f.SetHands(Geo.MinuteAngle(HandMotion.Minutes(s % 3600)), Geo.HourAngle((s % 43200) / 3600));
            f.Slots.Angle = (s % 60) * 6;
            WatchFace.SetDay(f.DateA, day);
            f.DateB.Visibility = Visibility.Hidden;
            f.Measure(new Size(Geo.W, Geo.H));
            f.Arrange(new Rect(0, 0, Geo.W, Geo.H));
            f.UpdateLayout();
            double scale = px / Geo.H;
            RenderTargetBitmap rtb = new RenderTargetBitmap((int)(Geo.W * scale), (int)(Geo.H * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            rtb.Render(f);
            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (FileStream fs = File.Create(path)) enc.Save(fs);
        }
    }
}
