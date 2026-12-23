// Otsuka Lotec No.6 style desktop widget for Windows.
// Retrograde hours (inner fan, 0-12) and minutes (outer fan, 0-60): both hands sweep
// the fan, then fly back to zero. A recessed seconds disc turns in the round window at
// 8 beats per second (MIYOTA 9015: 28,800 vph), date in the round aperture. Synced to the PC clock.
//
// Build:  build.cmd   (uses the C# compiler that ships with Windows)
// Usage:  drag to move, right-click for options, Ctrl+mouse wheel to resize.

using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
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
    static class Geo
    {
        public const double W = 1040, H = 1140;          // canvas (design units)
        public const double CX = 520, CY = 570;          // case centre
        public const double CaseR = 490;                 // case outer radius
        public const double DialR = 404;                 // visible dial (bezel inner edge)
        public const double PX = CX, PY = CY + 272;      // hand pivot (hidden under plate)
        public const double Span = 43.0;                 // fan half-angle, degrees
        public const double MinArcR = 494, HourArcR = 400;
        public const double MinLabelR = 548, HourLabelR = 436;
        public static readonly Point DateC = new Point(CX + 224, CY + 102);
        public const double DateR = 33, DateRecessR = 56;
        public const double WinHalfW = 90, WinArcCY = CY + 167;   // seconds window arch
        // Seconds disc: sits deep under the dial, centre hidden above the window;
        // only its lower rim (with the scale) shows across the top of the opening.
        public static readonly Point WheelC = new Point(CX, CY - 6);
        public const double WheelR = 160;
        // MIYOTA 9015: 28,800 vibrations per hour = 8 beats per second.
        public const double BeatsPerSecond = 28800.0 / 3600.0;

        public static Point Polar(double cx, double cy, double r, double deg)
        {
            double a = deg * Math.PI / 180.0;
            return new Point(cx + r * Math.Sin(a), cy - r * Math.Cos(a));
        }
        public static Point FromPivot(double r, double deg) { return Polar(PX, PY, r, deg); }
        public static Point FromCenter(double r, double deg) { return Polar(CX, CY, r, deg); }
        public static Point C(double dx, double dy) { return new Point(CX + dx, CY + dy); }
    }

    // ------------------------------------------------------------------ drawing helpers
    static class Art
    {
        public static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        public static readonly Brush Ink = B("#FF1C1C1E");

        public static readonly Typeface Num = new Typeface(new FontFamily("Bahnschrift Light, Bahnschrift, Segoe UI Semilight"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        public static readonly Typeface Jp = new Typeface(new FontFamily("Yu Gothic UI Semibold, Yu Gothic UI, Meiryo UI, MS Gothic"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        public static string F(double v) { return v.ToString("0.###", IC); }
        public static string P(Point p) { return F(p.X) + "," + F(p.Y); }
        public static string P(double dx, double dy) { return P(Geo.C(dx, dy)); }

        public static Geometry G(string s) { Geometry g = Geometry.Parse(s); g.Freeze(); return g; }

        public static SolidColorBrush B(string hex)
        {
            SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze(); return b;
        }
        public static SolidColorBrush B(byte a, byte r, byte g, byte bl)
        {
            SolidColorBrush b = new SolidColorBrush(Color.FromArgb(a, r, g, bl));
            b.Freeze(); return b;
        }
        public static Pen Pn(Brush b, double w, bool round)
        {
            Pen p = new Pen(b, w);
            p.StartLineCap = p.EndLineCap = round ? PenLineCap.Round : PenLineCap.Flat;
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
        public static LinearGradientBrush Lin(Point s, Point e, bool absolute, params object[] stops)
        {
            LinearGradientBrush b = new LinearGradientBrush(Stops(stops), s, e);
            if (absolute) b.MappingMode = BrushMappingMode.Absolute;
            b.Freeze(); return b;
        }
        public static RadialGradientBrush Rad(Point c, double rx, double ry, Point origin, params object[] stops)
        {
            RadialGradientBrush b = new RadialGradientBrush(Stops(stops));
            b.MappingMode = BrushMappingMode.Absolute;
            b.Center = c; b.GradientOrigin = origin; b.RadiusX = rx; b.RadiusY = ry;
            b.Freeze(); return b;
        }

#pragma warning disable 618
        static FormattedText FT(string s, Typeface tf, double size)
        {
            return new FormattedText(s, IC, FlowDirection.LeftToRight, tf, size, Brushes.Black);
        }
#pragma warning restore 618

        public static Geometry TextGeometry(string s, Typeface tf, double size, Point at, double rotDeg, double sx, bool inkCenter)
        {
            FormattedText ft = FT(s, tf, size);
            Geometry g = ft.BuildGeometry(new Point(0, 0));
            double cx, cy;
            if (inkCenter) { Rect b = g.Bounds; cx = b.Left + b.Width / 2; cy = b.Top + b.Height / 2; }
            else { cx = ft.WidthIncludingTrailingWhitespace / 2; cy = ft.Baseline - size * 0.38; }
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(new TranslateTransform(-cx, -cy));
            if (sx != 1) tg.Children.Add(new ScaleTransform(sx, 1));
            tg.Children.Add(new RotateTransform(rotDeg));
            tg.Children.Add(new TranslateTransform(at.X, at.Y));
            Geometry outG = g.CloneCurrentValue();
            outG.Transform = tg;
            outG.Freeze();
            return outG;
        }

        public static void Text(DrawingContext dc, string s, Typeface tf, double size, Brush br, Point at, double rotDeg, double sx, bool inkCenter)
        {
            dc.DrawGeometry(br, null, TextGeometry(s, tf, size, at, rotDeg, sx, inkCenter));
        }

        // Glyph-by-glyph text on a circle around the case centre.
        public static void ArcText(DrawingContext dc, string s, double r, double startDeg, double stepDeg, bool topsOut, double size)
        {
            for (int i = 0; i < s.Length; i++)
            {
                double a = startDeg + i * stepDeg;
                Point p = Geo.FromCenter(r, a);
                Text(dc, s[i].ToString(), Jp, size, Ink, p, topsOut ? a : a + 180, 1, false);
            }
        }

        public static string Arc(Point a, Point b, double r, bool sweepCw)
        {
            return "M" + P(a) + " A" + F(r) + "," + F(r) + " 0 0 " + (sweepCw ? "1 " : "0 ") + P(b);
        }

        // Slotted screw head.
        public static void Screw(DrawingContext dc, Point c, double r, double slotDeg)
        {
            // counterbore: recess is lit on its lower-right wall
            dc.DrawEllipse(Lin(new Point(0, 0), new Point(1, 1), false, "#FF2A2C2F", 0.0, "#FF5E6266", 0.55, "#FFE4E6E8", 1.0),
                null, c, r + 3.2, r + 3.2);
            // head's shadow inside the recess
            dc.DrawEllipse(B(150, 0, 0, 0), null, new Point(c.X + 1.6, c.Y + 2.2), r + 0.6, r + 0.6);
            // domed head
            dc.DrawEllipse(Rad(new Point(c.X - r * 0.25, c.Y - r * 0.3), r * 1.45, r * 1.45, new Point(c.X - r * 0.45, c.Y - r * 0.5),
                "#FFFFFFFF", 0.0, "#FFDADDE0", 0.25, "#FF9EA2A6", 0.65, "#FF5D6165", 1.0), Pn(B("#FF3A3D40"), 1.0, false), c, r, r);
            // slot: dark floor, lit far wall, soft dark near wall
            Point d = Geo.Polar(0, 0, r * 0.93, slotDeg);
            Point a = new Point(c.X - d.X, c.Y - d.Y), b = new Point(c.X + d.X, c.Y + d.Y);
            dc.DrawLine(Pn(B("#FF1B1C1E"), r * 0.34, false), a, b);
            double nx = -d.Y / (r * 0.93), ny = d.X / (r * 0.93);          // unit normal to the slot
            if (nx + ny < 0) { nx = -nx; ny = -ny; }                          // point it toward lower-right
            double o = r * 0.13;
            dc.DrawLine(Pn(B(200, 235, 237, 240), r * 0.07, false), new Point(a.X + nx * o, a.Y + ny * o), new Point(b.X + nx * o, b.Y + ny * o));
            // small specular dot
            dc.DrawEllipse(B(200, 255, 255, 255), null, new Point(c.X - r * 0.45, c.Y - r * 0.5), r * 0.16, r * 0.12);
        }
    }

    // A FrameworkElement that just paints a frozen Drawing over the full canvas.
    class DrawingHost : FrameworkElement
    {
        readonly Drawing drawing;
        public DrawingHost(Drawing d)
        {
            drawing = d; Width = Geo.W; Height = Geo.H; IsHitTestVisible = true;
        }
        protected override void OnRender(DrawingContext dc) { dc.DrawDrawing(drawing); }
    }

    // ------------------------------------------------------------------ the watch face
    class WatchFace : Canvas
    {
        public readonly RotateTransform RotMin = new RotateTransform(-Geo.Span, Geo.PX, Geo.PY);
        public readonly RotateTransform RotHour = new RotateTransform(-Geo.Span, Geo.PX, Geo.PY);
        readonly RotateTransform rotMinSh = new RotateTransform(-Geo.Span, Geo.PX, Geo.PY);
        readonly RotateTransform rotHourSh = new RotateTransform(-Geo.Span, Geo.PX, Geo.PY);
        public readonly RotateTransform RotWheel = new RotateTransform(0, Geo.WheelC.X, Geo.WheelC.Y);
        public readonly RotateTransform RotDateA = new RotateTransform(0, Geo.CX, Geo.CY);
        public readonly RotateTransform RotDateB = new RotateTransform(0, Geo.CX, Geo.CY);
        public readonly Path DateA = new Path(), DateB = new Path();
        readonly UIElement[] cached;

        public WatchFace()
        {
            Width = Geo.W; Height = Geo.H;
            Background = Brushes.Transparent;

            DrawingHost back = new DrawingHost(BuildBack());

            // seconds window
            Canvas win = new Canvas(); win.Width = Geo.W; win.Height = Geo.H;
            win.Clip = ArchGeometry(0);
            win.Children.Add(new DrawingHost(BuildWindowBg()));
            DrawingHost wheel = new DrawingHost(BuildWheel());
            wheel.RenderTransform = RotWheel;
            win.Children.Add(wheel);
            win.Children.Add(new DrawingHost(BuildWindowFront()));

            // date aperture
            Canvas date = new Canvas(); date.Width = Geo.W; date.Height = Geo.H;
            date.Clip = new EllipseGeometry(Geo.DateC, Geo.DateR, Geo.DateR);
            date.Children.Add(new DrawingHost(BuildDateBg()));
            foreach (Path p in new Path[] { DateA, DateB }) { p.Fill = Art.Ink; date.Children.Add(p); }
            DateA.RenderTransform = RotDateA; DateB.RenderTransform = RotDateB;
            date.Children.Add(new DrawingHost(BuildDateShade()));

            Children.Add(back);
            Children.Add(win);
            Children.Add(date);
            Children.Add(Hand(Geo.HourArcR + 6, 7, rotHourSh, true));
            Children.Add(Hand(Geo.MinArcR + 6, 7, rotMinSh, true));
            Children.Add(Hand(Geo.HourArcR + 6, 7, RotHour, false));
            Children.Add(Hand(Geo.MinArcR + 6, 7, RotMin, false));
            DrawingHost front = new DrawingHost(BuildFront());
            Children.Add(front);

            cached = new UIElement[] { back, front, wheel };
        }

        public void SetCacheScale(double s)
        {
            foreach (UIElement e in cached)
            {
                BitmapCache bc = new BitmapCache(Math.Max(0.1, s));
                bc.SnapsToDevicePixels = false;
                e.CacheMode = bc;
            }
        }

        public void SetHands(double minDeg, double hourDeg)
        {
            RotMin.Angle = rotMinSh.Angle = minDeg;
            RotHour.Angle = rotHourSh.Angle = hourDeg;
        }

        public static Geometry DayGeometry(int day)
        {
            Point c = new Point(Geo.DateC.X, Geo.DateC.Y + 0.5);
            return Art.TextGeometry(day.ToString(Art.IC), Art.Num, 38, c, 0, day >= 10 ? 0.9 : 1, true);
        }

        // ---- hands
        static Path Hand(double len, double baseW, RotateTransform rot, bool shadow)
        {
            double px = Geo.PX, py = Geo.PY;
            string d = "M" + Art.P(new Point(px - baseW / 2, py + 25)) +
                       " L" + Art.P(new Point(px - 1.3, py - len + 14)) +
                       " L" + Art.P(new Point(px, py - len)) +
                       " L" + Art.P(new Point(px + 1.3, py - len + 14)) +
                       " L" + Art.P(new Point(px + baseW / 2, py + 25)) + " Z";
            Path p = new Path();
            p.Data = Art.G(d);
            p.IsHitTestVisible = false;
            if (shadow)
            {
                p.Fill = Art.B(120, 0, 0, 0);
                TransformGroup tg = new TransformGroup();
                tg.Children.Add(rot);
                tg.Children.Add(new TranslateTransform(8, 13));
                p.RenderTransform = tg;
                BlurEffect be = new BlurEffect(); be.Radius = 7; be.KernelType = KernelType.Gaussian;
                p.Effect = be;
            }
            else
            {
                p.Fill = Art.Lin(new Point(0, 0.5), new Point(1, 0.5), false,
                    "#FF6E7276", 0.0, "#FFDADDE0", 0.3, "#FFFFFFFF", 0.5, "#FFB4B8BC", 0.68, "#FF5E6266", 1.0);
                p.Stroke = Art.B(150, 70, 73, 77);
                p.StrokeThickness = 0.7;
                p.RenderTransform = rot;
            }
            return p;
        }

        // ---- shapes
        public static Geometry ArchGeometry(double grow)
        {
            EllipseGeometry g = new EllipseGeometry(new Point(Geo.CX, Geo.WinArcCY), Geo.WinHalfW + grow, Geo.WinHalfW + grow);
            g.Freeze(); return g;
        }

        static string PlateEdge()
        {
            return "M" + Art.P(-350, 440) +
                   " C" + Art.P(-345, 390) + " " + Art.P(-335, 340) + " " + Art.P(-315, 305) +
                   " C" + Art.P(-285, 255) + " " + Art.P(-245, 231) + " " + Art.P(-200, 226) +
                   " Q" + Art.P(0, 204) + " " + Art.P(200, 226) +
                   " C" + Art.P(245, 231) + " " + Art.P(285, 255) + " " + Art.P(315, 305) +
                   " C" + Art.P(335, 340) + " " + Art.P(345, 390) + " " + Art.P(350, 440);
        }

        static Geometry PlateGeometry()
        {
            Geometry raw = Art.G(PlateEdge() + " L" + Art.P(350, 560) + " L" + Art.P(-350, 560) + " Z");
            Geometry g = Geometry.Combine(raw, new EllipseGeometry(new Point(Geo.CX, Geo.CY), 470, 470), GeometryCombineMode.Intersect, null);
            g.Freeze(); return g;
        }

        // Concentric fine lines for a circular-brushed steel look.
        static void CircularBrush(DrawingContext dc, Point c, double r0, double r1, double step, int seed, byte maxA)
        {
            Random rnd = new Random(seed);
            for (double r = r0; r < r1; r += step * (0.6 + rnd.NextDouble() * 0.8))
            {
                bool light = rnd.Next(2) == 0;
                byte a = (byte)rnd.Next(maxA / 3, maxA);
                dc.DrawEllipse(null, Art.Pn(light ? Art.B(a, 255, 255, 255) : Art.B(a, 0, 0, 0), 0.7, false), c, r, r);
            }
        }

        // ---- back layer: shadow, lugs, crown, case base, dial print
        static Drawing BuildBack()
        {
            DrawingGroup dg = new DrawingGroup();
            using (DrawingContext dc = dg.Open())
            {
                double cx = Geo.CX, cy = Geo.CY;

                // soft drop shadow on the desktop
                dc.DrawEllipse(Art.Rad(new Point(cx + 6, cy + 12), 515, 515, new Point(cx + 6, cy + 12),
                    "#90000000", 0.0, "#70000000", 0.88, "#00000000", 1.0), null, new Point(cx + 6, cy + 12), 515, 515);

                // wire lugs (top and bottom)
                foreach (int s in new int[] { -1, 1 })
                {
                    double yEnd = cy + s * 552, yIn = cy + s * 420, xL = cx - 182, xR = cx + 182, rr = 26;
                    string d = "M" + Art.P(new Point(xL, yIn)) + " L" + Art.P(new Point(xL, yEnd - s * rr)) +
                               " Q" + Art.P(new Point(xL, yEnd)) + " " + Art.P(new Point(xL + rr, yEnd)) +
                               " L" + Art.P(new Point(xR - rr, yEnd)) +
                               " Q" + Art.P(new Point(xR, yEnd)) + " " + Art.P(new Point(xR, yEnd - s * rr)) +
                               " L" + Art.P(new Point(xR, yIn));
                    Geometry g = Art.G(d);
                    dc.DrawGeometry(null, Art.Pn(Art.B("#FF4E5155"), 19, true), g);
                    dc.DrawGeometry(null, Art.Pn(Art.B("#FFA9ADB1"), 14, true), g);
                    dc.DrawGeometry(null, Art.Pn(Art.B("#FFD5D8DB"), 7, true), g);
                    dc.DrawGeometry(null, Art.Pn(Art.B("#FFF6F7F8"), 2.5, true), g);
                }

                // crown at about 2 o'clock, knurled
                dc.PushTransform(new RotateTransform(63, cx, cy));
                dc.DrawRectangle(Art.Lin(new Point(cx - 15, 0), new Point(cx + 15, 0), true,
                    "#FF5F6367", 0.0, "#FFD8DBDE", 0.45, "#FF6A6E72", 1.0), null, new Rect(cx - 15, cy - 506, 30, 30));
                Rect body = new Rect(cx - 37, cy - 552, 74, 50);
                RectangleGeometry bodyG = new RectangleGeometry(body, 7, 7);
                dc.DrawGeometry(Art.Lin(new Point(cx - 37, 0), new Point(cx + 37, 0), true,
                    "#FF55595D", 0.0, "#FFB9BCBF", 0.25, "#FFF1F2F3", 0.45, "#FF9FA3A7", 0.7, "#FF4C5054", 1.0),
                    Art.Pn(Art.B("#FF3E4145"), 1.5, false), bodyG);
                dc.PushClip(bodyG);
                for (double k = -120; k < 120; k += 6.5)
                {
                    dc.DrawLine(Art.Pn(Art.B(110, 20, 22, 25), 1.6, false), new Point(cx + k, cy - 552), new Point(cx + k + 50, cy - 502));
                    dc.DrawLine(Art.Pn(Art.B(110, 20, 22, 25), 1.6, false), new Point(cx + k, cy - 502), new Point(cx + k + 50, cy - 552));
                }
                dc.Pop();
                dc.DrawRoundedRectangle(Art.B(120, 255, 255, 255), null, new Rect(cx - 33, cy - 552, 66, 4), 2, 2);
                dc.Pop();

                // case base
                dc.DrawEllipse(Art.B("#FF6C7074"), null, new Point(cx, cy), Geo.CaseR, Geo.CaseR);

                // ---- dial
                EllipseGeometry dialClip = new EllipseGeometry(new Point(cx, cy), Geo.DialR + 8, Geo.DialR + 8);
                dc.PushClip(dialClip);
                dc.DrawEllipse(Art.Rad(new Point(cx, cy - 120), 560, 560, new Point(cx - 60, cy - 200),
                    "#FFF7F7F4", 0.0, "#FFEDEDEA", 0.55, "#FFD9D9D5", 1.0), null, new Point(cx, cy), Geo.DialR + 8, Geo.DialR + 8);
                Random rnd = new Random(6);
                for (double y = cy - Geo.DialR - 8; y < cy + Geo.DialR + 8; y += 1.1 + rnd.NextDouble() * 1.4)
                {
                    bool light = rnd.Next(3) != 0;
                    byte a = (byte)rnd.Next(4, light ? 30 : 14);
                    dc.DrawLine(Art.Pn(light ? Art.B(a, 255, 255, 255) : Art.B(a, 90, 90, 90), 0.8, false),
                        new Point(cx - Geo.DialR - 8, y), new Point(cx + Geo.DialR + 8, y));
                }
                dc.Pop();

                Pen arcPen = Art.Pn(Art.Ink, 2.6, false);
                // outer minute fan
                dc.DrawGeometry(null, arcPen, Art.G(Art.Arc(Geo.FromPivot(Geo.MinArcR, -Geo.Span), Geo.FromPivot(Geo.MinArcR, Geo.Span), Geo.MinArcR, true)));
                for (int i = 0; i <= 60; i++)
                {
                    double a = -Geo.Span + 2 * Geo.Span * i / 60.0;
                    double r0 = Geo.MinArcR, r1;
                    if (i == 0 || i == 60) { r1 = r0 + 22; r0 -= 12; }
                    else if (i % 10 == 0) { r1 = r0 + 19; r0 -= 9; }
                    else if (i % 5 == 0) r1 = r0 + 17;
                    else r1 = r0 + 10;
                    dc.DrawLine(Art.Pn(Art.Ink, (i % 5 == 0) ? 2.4 : 1.7, false), Geo.FromPivot(r0, a), Geo.FromPivot(r1, a));
                    if (i % 10 == 0)
                        dc.DrawEllipse(Art.Ink, null, Geo.FromPivot(Geo.MinArcR - 17, a), 4.2, 4.2);
                    if (i % 10 == 0 && i > 0 && i < 60)
                        Art.Text(dc, i.ToString(Art.IC), Art.Num, 40, Art.Ink, Geo.FromPivot(Geo.MinLabelR, a), a, 1, true);
                }

                // inner hour fan
                dc.DrawGeometry(null, arcPen, Art.G(Art.Arc(Geo.FromPivot(Geo.HourArcR, -Geo.Span), Geo.FromPivot(Geo.HourArcR, Geo.Span), Geo.HourArcR, true)));
                for (int j = 0; j <= 24; j++)
                {
                    double a = -Geo.Span + 2 * Geo.Span * j / 24.0;
                    double r0, r1;
                    if (j == 0 || j == 24) { r0 = Geo.HourArcR - 30; r1 = Geo.HourArcR + 8; }
                    else if (j % 2 == 0) { r0 = Geo.HourArcR - 22; r1 = Geo.HourArcR + 5; }
                    else { r0 = Geo.HourArcR - 12; r1 = Geo.HourArcR; }
                    dc.DrawLine(Art.Pn(Art.Ink, j % 2 == 0 ? 2.4 : 1.8, false), Geo.FromPivot(r0, a), Geo.FromPivot(r1, a));
                    if (j % 2 == 0)
                    {
                        int h = j / 2;
                        Art.Text(dc, h.ToString(Art.IC), Art.Num, 38, Art.Ink, Geo.FromPivot(Geo.HourLabelR, a), a, h >= 10 ? 0.74 : 1, true);
                    }
                }

                // printed text
                Art.ArcText(dc, "6号", 360, -39.5, 5.0, true, 27);
                Art.ArcText(dc, "機械式", 358, -27, 5.4, true, 30);
                Art.ArcText(dc, "豊島", 360, 11.5, 5.4, true, 30);
                Art.ArcText(dc, "東京", 360, 26.5, 5.4, true, 30);
                Art.ArcText(dc, "大塚ローテック製", 372, 269, -5.3, false, 28);
                Art.ArcText(dc, "日常生活防水", 383, 125, -7.0, false, 29);

                // seconds-window cut edge highlight (inside gets covered by window contents)
                dc.DrawGeometry(null, Art.Pn(Art.B(255, 250, 250, 248), 5, false), ArchGeometry(0));
                dc.DrawGeometry(null, Art.Pn(Art.B(60, 0, 0, 0), 1.2, false), ArchGeometry(2.6));

                // date recess
                Point dcn = Geo.DateC;
                dc.DrawEllipse(Art.B(255, 250, 250, 248), null, new Point(dcn.X, dcn.Y + 1.5), Geo.DateRecessR + 2.5, Geo.DateRecessR + 2.5);
                dc.DrawEllipse(Art.Rad(new Point(dcn.X + 10, dcn.Y + 14), 70, 70, new Point(dcn.X + 18, dcn.Y + 22),
                    "#FF6B6F73", 0.0, "#FF3E4144", 0.55, "#FF1D1E20", 1.0), Art.Pn(Art.B("#FF2A2B2D"), 1.5, false), dcn, Geo.DateRecessR, Geo.DateRecessR);
                dc.PushClip(new EllipseGeometry(dcn, Geo.DateRecessR, Geo.DateRecessR));
                CircularBrush(dc, dcn, Geo.DateR + 2, Geo.DateRecessR, 1.4, 11, 40);
                dc.Pop();
                dc.DrawEllipse(null, Art.Pn(Art.Lin(new Point(0, 0), new Point(1, 1), false, "#FF101112", 0.0, "#FF8A8D90", 1.0), 3, false), dcn, Geo.DateR + 1.5, Geo.DateR + 1.5);

                // shadow of the bezel wall falling on the dial (light from the upper-left)
                dc.PushClip(new EllipseGeometry(new Point(cx, cy), Geo.DialR + 1, Geo.DialR + 1));
                dc.DrawEllipse(Art.Rad(new Point(cx + 14, cy + 18), Geo.DialR + 6, Geo.DialR + 6, new Point(cx + 14, cy + 18),
                    "#00000000", 0.0, "#00000000", 0.9, "#38000000", 0.965, "#8A000000", 1.0), null, new Point(cx, cy), Geo.DialR + 40, Geo.DialR + 40);
                dc.Pop();

                // dial screws
                Art.Screw(dc, Geo.C(0, -352), 15, 62);
                Art.Screw(dc, Geo.C(-208, 203), 14, 115);
                Art.Screw(dc, Geo.C(209, 196), 14, 35);
            }
            dg.Freeze();
            return dg;
        }

        // ---- seconds window: recess background
        static Drawing BuildWindowBg()
        {
            DrawingGroup dg = new DrawingGroup();
            using (DrawingContext dc = dg.Open())
            {
                double cx = Geo.CX;
                // deep, nearly black movement cavity
                dc.DrawRectangle(Art.Rad(new Point(cx + 20, Geo.CY + 170), 130, 110, new Point(cx + 30, Geo.CY + 160),
                    "#FF1E1F22", 0.0, "#FF0D0E0F", 0.6, "#FF050506", 1.0), null,
                    new Rect(cx - 100, Geo.CY + 60, 200, 200));
                // a dark jewel setting / screw down in the shadows, lower right
                Point j = Geo.C(58, 148);
                dc.DrawEllipse(Art.Rad(new Point(j.X - 3, j.Y - 4), 16, 16, new Point(j.X - 5, j.Y - 6),
                    "#FF3E4044", 0.0, "#FF1C1D1F", 0.7, "#FF0B0B0C", 1.0), Art.Pn(Art.B(90, 120, 124, 128), 1.2, false), j, 14, 14);
                dc.DrawEllipse(Art.B("#FF0A0A0B"), Art.Pn(Art.B(70, 150, 150, 150), 0.8, false), j, 6, 6);
            }
            dg.Freeze(); return dg;
        }

        // ---- the seconds disc (turns once a minute, 8 steps a second)
        static Drawing BuildWheel()
        {
            DrawingGroup dg = new DrawingGroup();
            using (DrawingContext dc = dg.Open())
            {
                Point c = Geo.WheelC; double R = Geo.WheelR;
                // silver disc face, darker toward the rim (it sits deep under the dial)
                dc.DrawEllipse(Art.Rad(c, R, R, new Point(c.X, c.Y),
                    "#FFD9DCDE", 0.0, "#FFC2C5C8", 0.7, "#FF9A9EA2", 0.93, "#FF6C7074", 1.0), null, c, R, R);
                dc.PushClip(new EllipseGeometry(c, R, R));
                CircularBrush(dc, c, 40, R, 1.2, 21, 40);
                dc.Pop();
                // graduated scale on the lower rim, ticks pointing in toward the centre
                for (int i = 0; i < 120; i++)
                {
                    double a = i * 3.0;
                    double len = (i % 10 == 0) ? 34 : (i % 5 == 0) ? 24 : 13;
                    double w = (i % 5 == 0) ? 1.9 : 1.3;
                    Point p0 = Geo.Polar(c.X, c.Y, R - 3, a), p1 = Geo.Polar(c.X, c.Y, R - 3 - len, a);
                    dc.DrawLine(Art.Pn(Art.B(230, 40, 42, 45), w, false), p0, p1);
                    // bright edge of the engraved line catching light
                    Point q0 = Geo.Polar(c.X + 1.2, c.Y, R - 3, a), q1 = Geo.Polar(c.X + 1.2, c.Y, R - 3 - len, a);
                    dc.DrawLine(Art.Pn(Art.B(150, 255, 255, 255), 0.7, false), q0, q1);
                }
                // rim edge
                dc.DrawEllipse(null, Art.Pn(Art.B(255, 40, 42, 45), 2.2, false), c, R - 0.5, R - 0.5);
                dc.DrawEllipse(null, Art.Pn(Art.B(120, 255, 255, 255), 1.0, false), c, R - 2.5, R - 2.5);
            }
            dg.Freeze(); return dg;
        }

        // ---- seconds window: depth shading in front of the disc
        static Drawing BuildWindowFront()
        {
            DrawingGroup dg = new DrawingGroup();
            using (DrawingContext dc = dg.Open())
            {
                double cx = Geo.CX;
                // shadow thrown by the dial wall onto the recessed disc (light from above)
                dc.DrawRectangle(Art.Lin(new Point(0, Geo.CY + 74), new Point(0, Geo.CY + 120), true,
                    "#90000000", 0.0, "#30000000", 0.45, "#00000000", 1.0), null, new Rect(cx - 100, Geo.CY + 60, 200, 70));
                // the disc's rim casts a soft shadow into the cavity below it
                Point c = Geo.WheelC;
                dc.DrawEllipse(null, Art.Pn(Art.B(140, 0, 0, 0), 10, false), new Point(c.X, c.Y + 6), Geo.WheelR + 4, Geo.WheelR + 4);
                // inner shadow of the window wall
                Geometry arch = ArchGeometry(0);
                dc.DrawGeometry(null, Art.Pn(Art.B(150, 0, 0, 0), 14, false), arch);
                dc.DrawGeometry(null, Art.Pn(Art.B(100, 0, 0, 0), 5, false), arch);
            }
            dg.Freeze(); return dg;
        }

        static Geometry Shift(Geometry g, double dx, double dy)
        {
            Geometry c = g.CloneCurrentValue();
            c.Transform = new TranslateTransform(dx, dy);
            c.Freeze(); return c;
        }

        // ---- date aperture
        static Drawing BuildDateBg()
        {
            DrawingGroup dg = new DrawingGroup();
            using (DrawingContext dc = dg.Open())
            {
                Point c = Geo.DateC;
                dc.DrawEllipse(Art.Rad(new Point(c.X - 6, c.Y - 8), 42, 42, new Point(c.X - 10, c.Y - 12),
                    "#FFEDEDEA", 0.0, "#FFD3D3CF", 0.7, "#FFB4B4B0", 1.0), null, c, Geo.DateR + 2, Geo.DateR + 2);
            }
            dg.Freeze(); return dg;
        }

        static Drawing BuildDateShade()
        {
            DrawingGroup dg = new DrawingGroup();
            using (DrawingContext dc = dg.Open())
            {
                Point c = Geo.DateC;
                dc.DrawEllipse(null, Art.Pn(Art.B(110, 0, 0, 0), 7, false), new Point(c.X - 1.5, c.Y - 2.5), Geo.DateR + 1, Geo.DateR + 1);
            }
            dg.Freeze(); return dg;
        }

        // ---- front layer: plate, bezel, case screws, glass
        static Drawing BuildFront()
        {
            DrawingGroup dg = new DrawingGroup();
            using (DrawingContext dc = dg.Open())
            {
                double cx = Geo.CX, cy = Geo.CY;

                // soft shadow of the raised plate onto the dial
                Geometry plate = PlateGeometry();
                dc.PushClip(new EllipseGeometry(new Point(cx, cy), Geo.DialR + 2, Geo.DialR + 2));
                dc.DrawGeometry(Art.B(40, 0, 0, 0), null, Shift(plate, 0, -5));
                dc.DrawGeometry(Art.B(40, 0, 0, 0), null, Shift(plate, 0, -2.5));
                dc.Pop();

                // brushed steel cover plate
                dc.DrawGeometry(Art.Lin(new Point(cx - 400, cy + 200), new Point(cx + 400, cy + 420), true,
                    "#FF8C8F93", 0.0, "#FFCDD0D3", 0.22, "#FFA2A6AA", 0.42, "#FFDDE0E2", 0.64, "#FF9A9EA2", 0.85, "#FF7E8286", 1.0), null, plate);
                dc.PushClip(plate);
                CircularBrush(dc, new Point(cx, cy + 720), 150, 700, 1.25, 4, 38);
                // radial sheen from the brushing centre
                dc.DrawGeometry(Art.Rad(new Point(cx - 60, cy + 250), 260, 120, new Point(cx - 60, cy + 250),
                    "#40FFFFFF", 0.0, "#00FFFFFF", 1.0), null, plate);
                dc.Pop();
                // plate edge: rounded, polished lip catching the light, then a dark turn-under
                Geometry edge = Art.G(PlateEdge());
                dc.PushClip(new EllipseGeometry(new Point(cx, cy), Geo.DialR + 2, Geo.DialR + 2));
                dc.DrawGeometry(null, Art.Pn(Art.B(255, 45, 47, 50), 3.0, false), edge);
                dc.DrawGeometry(null, Art.Pn(Art.B(255, 252, 252, 253), 3.4, false), Shift(edge, 0, 3.2));
                dc.DrawGeometry(null, Art.Pn(Art.B(170, 255, 255, 255), 6, false), Shift(edge, 0, 7));
                dc.DrawGeometry(null, Art.Pn(Art.B(45, 0, 0, 0), 5, false), Shift(edge, 0, 13));
                dc.Pop();

                // ---- case ring / bezel, built as separate lit surfaces (light from upper-left)
                Point c0 = new Point(cx, cy);
                Geometry ring = Geometry.Combine(new EllipseGeometry(c0, Geo.CaseR, Geo.CaseR),
                    new EllipseGeometry(c0, Geo.DialR, Geo.DialR), GeometryCombineMode.Exclude, null);
                ring.Freeze();
                // wide brushed top ring: circular graining shows two bright lobes along the light axis
                dc.DrawGeometry(Art.Lin(new Point(cx + 360, cy - 360), new Point(cx - 360, cy + 360), true,
                    "#FF7F8387", 0.0, "#FFB9BCBF", 0.3, "#FFE8EAEC", 0.5, "#FFB3B6BA", 0.7, "#FF7A7E82", 1.0), null, ring);
                dc.PushClip(ring);
                CircularBrush(dc, c0, Geo.DialR, Geo.CaseR, 0.9, 8, 55);
                dc.DrawEllipse(Art.Rad(new Point(cx - 320, cy - 320), 230, 230, new Point(cx - 320, cy - 320), "#55FFFFFF", 0.0, "#00FFFFFF", 1.0), null, new Point(cx - 320, cy - 320), 230, 230);
                dc.Pop();

                // rounded outer edge: bright where it faces the light, dark where it turns away
                dc.DrawEllipse(null, Art.Pn(Art.Lin(new Point(0, 0), new Point(1, 1), false,
                    "#FFFDFDFD", 0.0, "#FFC9CCCF", 0.35, "#FF7C8084", 0.65, "#FF34373A", 1.0), 9, false), c0, Geo.CaseR - 4.5, Geo.CaseR - 4.5);
                dc.DrawEllipse(null, Art.Pn(Art.B(255, 35, 37, 40), 1.6, false), c0, Geo.CaseR - 0.5, Geo.CaseR - 0.5);
                dc.DrawEllipse(null, Art.Pn(Art.B(110, 255, 255, 255), 1.0, false), c0, Geo.CaseR - 9.5, Geo.CaseR - 9.5);

                // step down from the brushed ring to the polished inner bezel
                dc.DrawEllipse(null, Art.Pn(Art.Lin(new Point(0, 0), new Point(1, 1), false,
                    "#FF2E3134", 0.0, "#FF55595D", 0.5, "#FFE9EBEC", 1.0), 2.6, false), c0, 438, 438);

                // polished inner slope: faces inward, so it is dark top-left and bright bottom-right
                dc.DrawEllipse(null, Art.Pn(Art.Lin(new Point(0, 0), new Point(1, 1), false,
                    "#FF3D4145", 0.0, "#FF6E7276", 0.3, "#FFC5C8CB", 0.62, "#FFFFFFFF", 0.85, "#FFCED1D4", 1.0), 26, false), c0, 424, 424);
                // sharp specular streaks on the polished slope
                dc.PushClip(Geometry.Combine(new EllipseGeometry(c0, 437, 437), new EllipseGeometry(c0, 411, 411), GeometryCombineMode.Exclude, null));
                dc.DrawEllipse(Art.Rad(new Point(cx + 300, cy + 300), 110, 110, new Point(cx + 300, cy + 300), "#C0FFFFFF", 0.0, "#00FFFFFF", 1.0), null, new Point(cx + 300, cy + 300), 110, 110);
                dc.DrawEllipse(Art.Rad(new Point(cx - 330, cy - 250), 70, 70, new Point(cx - 330, cy - 250), "#70FFFFFF", 0.0, "#00FFFFFF", 1.0), null, new Point(cx - 330, cy - 250), 70, 70);
                dc.Pop();
                dc.DrawEllipse(null, Art.Pn(Art.B(255, 255, 255, 255), 1.2, false), c0, 436, 436);

                // dark gasket where the crystal meets the dial
                dc.DrawEllipse(null, Art.Pn(Art.B(255, 30, 31, 33), 6, false), c0, Geo.DialR + 3, Geo.DialR + 3);
                dc.DrawEllipse(null, Art.Pn(Art.B(90, 255, 255, 255), 1.0, false), c0, Geo.DialR + 6.5, Geo.DialR + 6.5);

                // eight screws seated in the brushed ring
                double[] slot = { 70, 20, 135, 95, 160, 40, 110, 5 };
                for (int i = 0; i < 8; i++)
                    Art.Screw(dc, Geo.FromCenter(461, i * 45), 15, slot[i]);

                // crystal: bright rim reflection and a soft glare
                dc.PushClip(new EllipseGeometry(c0, Geo.DialR, Geo.DialR));
                dc.DrawEllipse(null, Art.Pn(Art.Lin(new Point(0, 0), new Point(1, 1), false,
                    "#B0FFFFFF", 0.0, "#10FFFFFF", 0.4, "#00FFFFFF", 0.6, "#60FFFFFF", 1.0), 3, false), c0, Geo.DialR - 2, Geo.DialR - 2);
                dc.PushTransform(new RotateTransform(-32, cx - 170, cy - 250));
                dc.DrawEllipse(Art.Rad(new Point(cx - 170, cy - 250), 300, 95, new Point(cx - 170, cy - 270),
                    "#30FFFFFF", 0.0, "#12FFFFFF", 0.6, "#00FFFFFF", 1.0), null, new Point(cx - 170, cy - 250), 300, 95);
                dc.Pop();
                dc.Pop();
            }
            dg.Freeze(); return dg;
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

        public double Update(double target, DateTime now)
        {
            if (double.IsNaN(shown))
            {
                shown = last = -Geo.Span;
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
                const double T1 = 0.14, T2 = 0.6, over = 1.4;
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

        readonly WatchFace face = new WatchFace();
        readonly HandMotion minMotion = new HandMotion(), hourMotion = new HandMotion();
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
            face.SetCacheScale(st.Size / Geo.H * dpi * 1.25);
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

            double minT = -Geo.Span + 2 * Geo.Span * ((beat % 3600.0) / 3600.0);
            double hourT = -Geo.Span + 2 * Geo.Span * ((beat % 43200.0) / 43200.0);
            face.SetHands(minMotion.Update(minT, real), hourMotion.Update(hourT, real));
            face.RotWheel.Angle = (beat % 60.0) * 6.0;

            // date
            int day = now.Day;
            if (shownDay < 0)
            {
                shownDay = day;
                face.DateA.Data = WatchFace.DayGeometry(day);
            }
            else if (day != shownDay && !dateRolling)
            {
                nextDay = day;
                face.DateB.Data = WatchFace.DayGeometry(day);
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
                    face.DateA.Data = face.DateB.Data; face.RotDateA.Angle = 0;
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
            WatchFace f = new WatchFace();
            double s = t.TotalSeconds;
            f.SetHands(-Geo.Span + 2 * Geo.Span * ((s % 3600) / 3600), -Geo.Span + 2 * Geo.Span * ((s % 43200) / 43200));
            f.RotWheel.Angle = (s % 60) * 6;
            f.DateA.Data = WatchFace.DayGeometry(day);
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
