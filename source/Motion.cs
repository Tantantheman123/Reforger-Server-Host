// Everything that moves: the circling outline on buttons, gliding sliders, the radar loading screen, and the camouflage.
// All of it stays still when Windows' "Animation effects" setting is off.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace RefHost
{
    // Two green lines chasing each other around a rounded box.
    public class EdgeRing : FrameworkElement
    {
        public static readonly DependencyProperty LapProperty = DependencyProperty.Register("Lap", typeof(double), typeof(EdgeRing),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public double Lap { get { return (double)GetValue(LapProperty); } set { SetValue(LapProperty, value); } }
        public double Corner { get; set; }

        static readonly Brush Line = Solid("#7BE04F"), Faint = Solid("#597BE04F");
        static Brush Solid(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex); b.Freeze(); return b; }

        public EdgeRing() { Corner = 9; IsHitTestVisible = false; }

        protected override void OnRender(DrawingContext dc)
        {
            double t = 2, inset = t / 2;
            var box = new Rect(0, 0, ActualWidth, ActualHeight);
            if (box.Width < 2 * inset + 4 || box.Height < 2 * inset + 4) return;
            box.Inflate(-inset, -inset);
            double r = Math.Min(Corner, Math.Min(box.Width, box.Height) / 2);
            double length = 2 * (box.Width + box.Height) - 8 * r + 2 * Math.PI * r;
            dc.DrawRoundedRectangle(null, new Pen(Faint, 1), box, r, r);
            if (!SystemParameters.ClientAreaAnimation) { dc.DrawRoundedRectangle(null, new Pen(Line, t), box, r, r); return; }
            // Two equal dashes, half a lap apart. A full lap brings the pattern back to where it began, so the loop has no jump.
            double dash = length * 0.17;
            var pen = new Pen(Line, t) { DashCap = PenLineCap.Round, DashStyle = new DashStyle(new[] { dash / t, (length / 2 - dash) / t }, -Lap * length / t) };
            dc.DrawRoundedRectangle(null, pen, box, r, r);
        }
    }

    // A turning radar beam for the loading screen.
    public class Radar : FrameworkElement
    {
        public static readonly DependencyProperty TurnProperty = DependencyProperty.Register("Turn", typeof(double), typeof(Radar),
            new FrameworkPropertyMetadata(0.12, FrameworkPropertyMetadataOptions.AffectsRender));
        public double Turn { get { return (double)GetValue(TurnProperty); } set { SetValue(TurnProperty, value); } }
        static Color Beam(byte a) { return Color.FromArgb(a, 0x7B, 0xE0, 0x4F); }

        protected override void OnRender(DrawingContext dc)
        {
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            double r = Math.Min(c.X, c.Y) - 2;
            if (r < 10) return;
            var thin = new Pen(new SolidColorBrush(Color.FromRgb(0x3B, 0x4D, 0x36)), 1);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x0C, 0x11, 0x0B)), thin, c, r, r);
            dc.DrawEllipse(null, thin, c, r * 0.66, r * 0.66);
            dc.DrawEllipse(null, thin, c, r * 0.33, r * 0.33);
            dc.DrawLine(thin, new Point(c.X - r, c.Y), new Point(c.X + r, c.Y));
            dc.DrawLine(thin, new Point(c.X, c.Y - r), new Point(c.X, c.Y + r));
            Func<double, Point> at = a => new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
            double now = Turn * 2 * Math.PI;
            const int slices = 24;
            for (int i = 0; i < slices; i++) // the fading tail behind the beam
            {
                double a = now - i * 0.05;
                var g = new StreamGeometry();
                using (var x = g.Open()) { x.BeginFigure(c, true, true); x.LineTo(at(a), false, false); x.LineTo(at(a - 0.052), false, false); }
                dc.DrawGeometry(new SolidColorBrush(Beam((byte)(90 * (slices - i) / slices))), null, g);
            }
            dc.DrawLine(new Pen(new SolidColorBrush(Beam(255)), 2), c, at(now));
            foreach (var blip in new[] { new[] { 0.9, 0.55 }, new[] { 2.7, 0.78 }, new[] { 4.4, 0.42 } }) // light up as the beam passes
            {
                double behind = ((now - blip[0]) % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI);
                dc.DrawEllipse(new SolidColorBrush(Beam((byte)(255 * Math.Max(0.1, 1 - behind / 4)))), null, new Point(c.X + r * blip[1] * Math.Cos(blip[0]), c.Y + r * blip[1] * Math.Sin(blip[0])), 4, 4);
            }
        }
    }

    // Green and black camouflage, worked out by the app itself. One pattern that repeats without a seam, in three strengths.
    public static class Camo
    {
        const int Size = 512;
        static readonly double[][] Spots = Enumerable.Range(0, 3).Select(n => Noise(11 + 7 * n)).ToArray();
        public static readonly Brush Dark = Make("#060806", "#0A0E09", "#0F160D", "#030403", 460);    // window frame and background
        public static readonly Brush Bright = Make("#356B2C", "#28531F", "#437A36", "#1B3716", 210);  // main buttons, white text stays readable
        static readonly BitmapSource CardPicture = Paint("#24371D", "#3A5A2B", "#141E10", "#070A06");

        static Color Hex(string s) { return (Color)ColorConverter.ConvertFromString(s); }

        // Smooth random hills that meet up at the edges, stretched sideways like real camouflage.
        static double[] Noise(int seed)
        {
            var rnd = new Random(seed);
            var all = new double[Size * Size];
            foreach (var layer in new[] { new[] { 4, 7, 1.0 }, new[] { 9, 15, 0.5 }, new[] { 24, 34, 0.16 } })
            {
                int w = (int)layer[0], h = (int)layer[1];
                var grid = Enumerable.Range(0, w * h).Select(i => rnd.NextDouble()).ToArray();
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                    {
                        double gx = (double)x * w / Size, gy = (double)y * h / Size;
                        int x0 = (int)gx, y0 = (int)gy, x1 = (x0 + 1) % w, y1 = (y0 + 1) % h;
                        double fx = gx - x0, fy = gy - y0;
                        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
                        all[y * Size + x] += layer[2] * ((grid[y0 * w + x0] * (1 - fx) + grid[y0 * w + x1] * fx) * (1 - fy) + (grid[y1 * w + x0] * (1 - fx) + grid[y1 * w + x1] * fx) * fy);
                    }
            }
            return all;
        }

        static BitmapSource Paint(string ground, string one, string two, string three)
        {
            var colors = new[] { Hex(ground), Hex(one), Hex(two), Hex(three) };
            var pixels = new byte[Size * Size * 4];
            for (int i = 0; i < Size * Size; i++)
            {
                double r = colors[0].R, g = colors[0].G, b = colors[0].B;
                for (int n = 0; n < 3; n++)
                {
                    double a = Math.Max(0, Math.Min(1, (Spots[n][i] - 0.92) * 45)); // hard edges, just soft enough not to look jagged
                    r += (colors[n + 1].R - r) * a; g += (colors[n + 1].G - g) * a; b += (colors[n + 1].B - b) * a;
                }
                pixels[i * 4] = (byte)b; pixels[i * 4 + 1] = (byte)g; pixels[i * 4 + 2] = (byte)r; pixels[i * 4 + 3] = 255;
            }
            var p = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Bgr32, null, pixels, Size * 4);
            p.Freeze();
            return p;
        }

        static Brush Tile(BitmapSource p, double size, double x, double y)
        {
            var b = new ImageBrush(p) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(x, y, size, size) };
            b.Freeze();
            return b;
        }

        static Brush Make(string ground, string one, string two, string three, double size) { return Tile(Paint(ground, one, two, three), size, 0, 0); }

        // The same pattern for every card, but a different part of it.
        public static Brush Card(string seed)
        {
            int n = 17;
            foreach (char c in seed ?? "") n = unchecked(n * 31 + c);
            var rnd = new Random(n);
            return Tile(CardPicture, 330 + rnd.Next(120), rnd.Next(400), rnd.Next(400));
        }
    }

    // The background of cards without a picture.
    public class CamoCard : FrameworkElement
    {
        public static readonly DependencyProperty SeedProperty = DependencyProperty.Register("Seed", typeof(string), typeof(CamoCard),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
        public string Seed { get { return (string)GetValue(SeedProperty); } set { SetValue(SeedProperty, value); } }
        public CamoCard() { IsHitTestVisible = false; }
        protected override void OnRender(DrawingContext dc) { dc.DrawRoundedRectangle(Camo.Card(Seed), null, new Rect(0, 0, ActualWidth, ActualHeight), 11, 11); }
    }
    // Draws a slider whose knob glides to the value instead of jumping from step to step.
    public class SliderFace : FrameworkElement
    {
        public static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(SliderFace),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty GrowProperty = DependencyProperty.Register("Grow", typeof(double), typeof(SliderFace),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        static readonly Brush Groove = Solid("#2B3A28"), Line = Solid("#3F7A35"), Glow = Solid("#407BE04F");
        static readonly Pen Edge = new Pen(Solid("#B4E08F"), 1);
        static Brush Solid(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex); b.Freeze(); return b; }
        Slider slider;

        public SliderFace() { IsHitTestVisible = false; Loaded += (o, e) => Attach(); }

        void Attach()
        {
            if (slider != null) return;
            slider = TemplatedParent as Slider;
            if (slider == null) return;
            Move(ShownProperty, slider.Value, 0);
            slider.ValueChanged += (o, e) => Move(ShownProperty, slider.Value, slider.IsVisible ? 170 : 0);
            slider.MouseEnter += (o, e) => Move(GrowProperty, 1, 140);
            slider.MouseLeave += (o, e) => Move(GrowProperty, 0, 200);
            DependencyPropertyDescriptor.FromProperty(Slider.MaximumProperty, typeof(Slider)).AddValueChanged(slider, (o, e) => InvalidateVisual());
        }

        void Move(DependencyProperty p, double to, int ms)
        {
            if (ms == 0 || !SystemParameters.ClientAreaAnimation) { BeginAnimation(p, null); SetValue(p, to); return; }
            BeginAnimation(p, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        protected override void OnRender(DrawingContext dc)
        {
            Attach(); // a page that just opened draws before it reports being loaded
            if (slider == null || ActualWidth < 20) return;
            double span = slider.Maximum - slider.Minimum, y = ActualHeight / 2, grow = (double)GetValue(GrowProperty);
            double part = span <= 0 ? 0 : Math.Max(0, Math.Min(1, ((double)GetValue(ShownProperty) - slider.Minimum) / span));
            double x = 8 + part * (ActualWidth - 16);
            dc.DrawRoundedRectangle(Groove, null, new Rect(0, y - 2, ActualWidth, 4), 2, 2);
            dc.DrawRoundedRectangle(Line, null, new Rect(0, y - 2, x, 4), 2, 2);
            if (grow > 0) dc.DrawEllipse(Glow, null, new Point(x, y), 7 + 5 * grow, 7 + 5 * grow);
            dc.DrawEllipse(Line, Edge, new Point(x, y), 7.5 + grow, 7.5 + grow);
        }
    }

    public partial class HostWindow
    {
        public int Pace = 380; // shortest time one loading step stays readable; the self-test sets 0
        readonly Stopwatch stepClock = new Stopwatch();
        bool loaderUp;

        bool Moves { get { return Pace > 0 && SystemParameters.ClientAreaAnimation; } }

        static DoubleAnimation Ease(double from, double to, int ms)
        {
            return new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        }

        void SlideIn(FrameworkElement page)
        {
            if (!Moves) return;
            var t = new TranslateTransform();
            page.RenderTransform = t;
            page.BeginAnimation(UIElement.OpacityProperty, Ease(0, 1, 200));
            t.BeginAnimation(TranslateTransform.YProperty, Ease(16, 0, 260));
        }

        // Shows what the app is doing right now. "lights" is how many of the five bars are on.
        async Task Step(int lights, string title, string text)
        {
            await Hold();
            Lights(lights, "#7BE04F");
            Get<TextBlock>("LoadTitle").Text = title;
            Get<TextBlock>("LoadText").Text = text;
            stepClock.Restart();
            if (loaderUp) return;
            loaderUp = true;
            Show("Loader", true);
            if (!Moves) return;
            El("Loader").BeginAnimation(UIElement.OpacityProperty, Ease(0, 1, 160));
            El("LoadRadar").BeginAnimation(Radar.TurnProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(3)) { RepeatBehavior = RepeatBehavior.Forever });
        }

        async Task Hold()
        {
            int left = loaderUp ? Pace - (int)stepClock.ElapsedMilliseconds : 0;
            if (left > 0) await Task.Delay(left);
        }

        void Lights(int on, string color)
        {
            for (int i = 1; i <= 5; i++) Get<Rectangle>("Light" + i).Fill = Brush(i <= on ? color : "#202B1D");
        }

        // All bars go green, then the loading screen leaves.
        async Task Done(string text)
        {
            await Hold();
            Lights(5, "#D9FFC4");
            Get<TextBlock>("LoadText").Text = text;
            if (Pace > 0) await Task.Delay(Pace + 150);
            HideLoader();
        }

        void HideLoader()
        {
            if (!loaderUp) return;
            loaderUp = false;
            Action gone = () =>
            {
                if (loaderUp) return; // it was needed again while fading
                El("LoadRadar").BeginAnimation(Radar.TurnProperty, null);
                Show("Loader", false);
            };
            if (!Moves) { gone(); return; }
            var fade = Ease(1, 0, 180);
            fade.Completed += (o, e) => gone();
            El("Loader").BeginAnimation(UIElement.OpacityProperty, fade);
        }
    }
}
