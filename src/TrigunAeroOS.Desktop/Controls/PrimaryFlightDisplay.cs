using System.Globalization;
using System.Windows;
using System.Windows.Media;
using TrigunAeroOS.Desktop.Themes;

namespace TrigunAeroOS.Desktop.Controls;

/// <summary>
/// The compact primary flight display from the owner's design of 2026-12-15: heading tape on
/// top, attitude indicator (sky, ground, pitch ladder, roll arc) in the middle, ground-speed tape
/// on the left and altitude tape on the right. Drawn on a 294 × 222 grid and scaled to fit.
/// Values it does not have are shown as "—" and the attitude area says so: nothing is invented.
/// It shows telemetry only and has no controls.
/// </summary>
public sealed class PrimaryFlightDisplay : FrameworkElement
{
    public static readonly DependencyProperty RollProperty = Register(nameof(Roll));
    public static readonly DependencyProperty PitchProperty = Register(nameof(Pitch));
    public static readonly DependencyProperty HeadingProperty = Register(nameof(Heading));
    public static readonly DependencyProperty SpeedProperty = Register(nameof(Speed));
    public static readonly DependencyProperty AltitudeProperty = Register(nameof(Altitude));

    /// <summary>Optional dashed amber line on the altitude tape (an altitude ceiling), in metres.</summary>
    public static readonly DependencyProperty AltitudeLimitProperty = Register(nameof(AltitudeLimit));

    private const double DesignWidth = 294;
    private const double DesignHeight = 222;
    private const double CentreX = 147;
    private const double CentreY = 137;
    private const double PixelsPerPitchDegree = 3.2;
    private const double PixelsPerHeadingDegree = 4;
    private const double PixelsPerSpeedUnit = 12;
    private const double PixelsPerMetre = 3;

    public PrimaryFlightDisplay()
    {
        ClipToBounds = true;
        Loaded += (_, _) => ThemeManager.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    public double? Roll { get => (double?)GetValue(RollProperty); set => SetValue(RollProperty, value); }

    public double? Pitch { get => (double?)GetValue(PitchProperty); set => SetValue(PitchProperty, value); }

    public double? Heading { get => (double?)GetValue(HeadingProperty); set => SetValue(HeadingProperty, value); }

    public double? Speed { get => (double?)GetValue(SpeedProperty); set => SetValue(SpeedProperty, value); }

    public double? Altitude { get => (double?)GetValue(AltitudeProperty); set => SetValue(AltitudeProperty, value); }

    public double? AltitudeLimit { get => (double?)GetValue(AltitudeLimitProperty); set => SetValue(AltitudeLimitProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? DesignWidth : availableSize.Width;
        return new Size(width, width * DesignHeight / DesignWidth);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (ActualWidth <= 0)
        {
            return;
        }

        var dc = drawingContext;
        var scale = ActualWidth / DesignWidth;
        dc.PushTransform(new ScaleTransform(scale, scale));
        var b = new Palette(this);

        DrawAttitude(dc, b);
        DrawHeadingTape(dc, b);
        DrawSpeedTape(dc, b);
        DrawAltitudeTape(dc, b);
        dc.Pop();
    }

    private static DependencyProperty Register(string name) => DependencyProperty.Register(
        name, typeof(double?), typeof(PrimaryFlightDisplay), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private void DrawAttitude(DrawingContext dc, Palette b)
    {
        dc.PushClip(new RectangleGeometry(new Rect(52, 48, 190, 174)));
        if (Roll is not { } roll || Pitch is not { } pitch)
        {
            dc.DrawRectangle(b.Raised, null, new Rect(52, 48, 190, 174));
            Text(dc, "NO ATTITUDE DATA", CentreX, CentreY - 10, 10.5, b.Secondary, TextAlignment.Center, FontWeights.SemiBold, mono: false);
            Text(dc, "Waiting for vehicle", CentreX, CentreY + 6, 11, b.Tertiary, TextAlignment.Center, FontWeights.Normal, mono: false);
            dc.Pop();
            return;
        }

        var horizon = Math.Clamp(pitch, -60, 60) * PixelsPerPitchDegree;
        dc.PushTransform(new TranslateTransform(CentreX, CentreY));
        dc.PushTransform(new RotateTransform(-roll));
        dc.DrawRectangle(b.Sky, null, new Rect(-300, -300, 600, 300 + horizon));
        dc.DrawRectangle(b.Ground, null, new Rect(-300, horizon, 600, 300));
        dc.DrawLine(new Pen(b.Primary, 1.4), new Point(-300, horizon), new Point(300, horizon));

        // Pitch ladder: long bars with numbers every 10°, short bars every 5°.
        for (var step = -40; step <= 40; step += 5)
        {
            if (step == 0)
            {
                continue;
            }

            var y = horizon - (step * PixelsPerPitchDegree);
            if (step % 10 == 0)
            {
                var half = Math.Abs(step) % 20 == 0 ? 30 : 24;
                var pen = new Pen(b.Primary, 1.2);
                dc.DrawLine(pen, new Point(-half, y), new Point(-9, y));
                dc.DrawLine(pen, new Point(9, y), new Point(half, y));
                var label = Math.Abs(step).ToString(CultureInfo.InvariantCulture);
                Text(dc, label, -half - 4, y - 6.5, 10, b.Primary, TextAlignment.Right);
                Text(dc, label, half + 4, y - 6.5, 10, b.Primary, TextAlignment.Left);
            }
            else
            {
                dc.DrawLine(new Pen(b.Primary, 1), new Point(-10, y), new Point(10, y));
            }
        }

        // Roll pointer (moves with the horizon).
        var pointer = Geometry.Parse("M0 -74 L-5 -66 L5 -66 Z");
        dc.DrawGeometry(b.Accent, new Pen(b.Halo, 1), pointer);
        dc.Pop();

        // Roll scale (fixed): ticks at 0, ±10, ±20, ±30, ±45 degrees on a 79 px arc.
        var arcPen = new Pen(b.Primary, 1.3);
        foreach (var angle in new[] { -45, -30, -20, -10, 0, 10, 20, 30, 45 })
        {
            var rad = angle * Math.PI / 180;
            var inner = 79.0;
            var outer = angle == 0 ? 86 : Math.Abs(angle) % 30 == 0 || Math.Abs(angle) == 45 ? 86 : 83;
            dc.DrawLine(arcPen, new Point(Math.Sin(rad) * inner, -Math.Cos(rad) * inner), new Point(Math.Sin(rad) * outer, -Math.Cos(rad) * outer));
        }

        var arc = Geometry.Parse("M-55.9 -55.9 A79 79 0 0 1 55.9 -55.9");
        dc.DrawGeometry(null, new Pen(b.Primary, 1), arc);
        dc.Pop();

        // Fixed index and aircraft symbol.
        dc.DrawGeometry(b.Primary, null, Geometry.Parse("M147 65 l-5 -8 h10 z"));
        var wings = Geometry.Parse("M99 137 h30 v7 M195 137 h-30 v7");
        dc.DrawGeometry(null, new Pen(b.Halo, 5), wings);
        dc.DrawGeometry(null, new Pen(b.Accent, 3), wings);
        dc.DrawEllipse(b.Accent, new Pen(b.Halo, 1.5), new Point(CentreX, CentreY), 3, 3);
        dc.Pop();
    }

    private void DrawHeadingTape(DrawingContext dc, Palette b)
    {
        dc.DrawRectangle(b.Raised, null, new Rect(0, 0, DesignWidth, 30));
        var tick = new Pen(b.Secondary, 1);
        if (Heading is { } heading)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, DesignWidth, 30)));
            var first = (int)Math.Floor((heading - 40) / 5) * 5;
            for (var h = first; h <= heading + 40; h += 5)
            {
                var x = CentreX + ((h - heading) * PixelsPerHeadingDegree);
                var major = h % 10 == 0;
                dc.DrawLine(tick, new Point(x, major ? 17 : 22), new Point(x, 30));
                if (major)
                {
                    Text(dc, Wrap(h).ToString(CultureInfo.InvariantCulture), x, 1, 10, b.Secondary, TextAlignment.Center);
                }
            }

            dc.Pop();
        }

        dc.DrawRoundedRectangle(b.App, new Pen(b.Primary, 1), new Rect(127, 30, 40, 17), 2, 2);
        var label = Heading is { } value ? Wrap((int)Math.Round(value)).ToString("000", CultureInfo.InvariantCulture) + "°" : "—";
        Text(dc, label, CentreX, 31.5, 12, b.Primary, TextAlignment.Center, FontWeights.SemiBold);
        dc.DrawLine(new Pen(b.Hairline, 1), new Point(0, 30), new Point(DesignWidth, 30));
    }

    private void DrawSpeedTape(DrawingContext dc, Palette b)
    {
        var box = new Rect(2, 52, 46, 166);
        dc.DrawRectangle(b.Raised, new Pen(b.Hairline, 1), box);
        if (Speed is { } speed)
        {
            dc.PushClip(new RectangleGeometry(box));
            var tick = new Pen(b.Secondary, 1);
            for (var v = Math.Floor(speed - 8); v <= speed + 8; v += 1)
            {
                var y = CentreY - ((v - speed) * PixelsPerSpeedUnit) + 0.8;
                dc.DrawLine(tick, new Point(41, y), new Point(48, y));
                if (v % 2 == 0 && v >= 0 && y > TapeLabelTop)
                {
                    Text(dc, v.ToString("0", CultureInfo.InvariantCulture), 5, y - 6.5, 10, b.Secondary, TextAlignment.Left);
                }
            }

            dc.Pop();
        }

        Text(dc, "GS m/s", 25, 56.5, 9.5, b.Tertiary, TextAlignment.Center, FontWeights.Medium);
        dc.DrawRoundedRectangle(b.App, new Pen(b.Primary, 1), new Rect(2, 128, 46, 18), 2, 2);
        Text(dc, Speed is { } s ? s.ToString("0.0", CultureInfo.InvariantCulture) : "—", 25, 129.5, 12, b.Primary, TextAlignment.Center, FontWeights.SemiBold);
    }

    /// <summary>Tape numbers above this line would run into the "GS m/s" and "ALT m" captions.</summary>
    private const double TapeLabelTop = 72;

    private void DrawAltitudeTape(DrawingContext dc, Palette b)
    {
        var box = new Rect(246, 52, 46, 166);
        dc.DrawRectangle(b.Raised, new Pen(b.Hairline, 1), box);
        if (Altitude is { } altitude)
        {
            dc.PushClip(new RectangleGeometry(box));
            var tick = new Pen(b.Secondary, 1);
            var first = Math.Floor((altitude - 30) / 5) * 5;
            for (var a = first; a <= altitude + 30; a += 5)
            {
                var y = CentreY - ((a - altitude) * PixelsPerMetre) - 4.8;
                var major = a % 10 == 0;
                dc.DrawLine(tick, new Point(246, y), new Point(major ? 258 : 254, y));
                if (major && y > TapeLabelTop)
                {
                    Text(dc, a.ToString("0", CultureInfo.InvariantCulture), 290, y - 6.5, 10, b.Secondary, TextAlignment.Right);
                }
            }

            if (AltitudeLimit is { } limit)
            {
                var y = CentreY - ((limit - altitude) * PixelsPerMetre) - 4.8;
                var pen = new Pen(b.Caution, 1.6) { DashStyle = new DashStyle([3 / 1.6, 2 / 1.6], 0) };
                dc.DrawLine(pen, new Point(246, y), new Point(292, y));
            }

            dc.Pop();
        }

        Text(dc, "ALT m", 269, 56.5, 9.5, b.Tertiary, TextAlignment.Center, FontWeights.Medium);
        dc.DrawRoundedRectangle(b.App, new Pen(b.Primary, 1), new Rect(246, 128, 46, 18), 2, 2);
        Text(dc, Altitude is { } alt ? alt.ToString("0.0", CultureInfo.InvariantCulture) : "—", 269, 129.5, 12, b.Primary, TextAlignment.Center, FontWeights.SemiBold);
    }

    private static int Wrap(int degrees) => ((degrees % 360) + 360) % 360;

    private void Text(DrawingContext dc, string text, double x, double top, double size, Brush brush, TextAlignment alignment, FontWeight? weight = null, bool mono = true)
    {
        var family = (FontFamily?)TryFindResource(mono ? "Font.Mono" : "Font.Sans") ?? new FontFamily(mono ? "Consolas" : "Segoe UI");
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(family, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            TextAlignment = alignment,
        };
        dc.DrawText(formatted, new Point(x, top));
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();

    /// <summary>The palette brushes, read at draw time so a theme switch shows on the next frame.</summary>
    private readonly struct Palette(FrameworkElement owner)
    {
        public Brush App { get; } = Find(owner, "Brush.Bg.App");

        public Brush Raised { get; } = Find(owner, "Brush.Bg.Raised");

        public Brush Hairline { get; } = Find(owner, "Brush.Border.Hairline");

        public Brush Primary { get; } = Find(owner, "Brush.Text.Primary");

        public Brush Secondary { get; } = Find(owner, "Brush.Text.Secondary");

        public Brush Tertiary { get; } = Find(owner, "Brush.Text.Tertiary");

        public Brush Accent { get; } = Find(owner, "Brush.Accent");

        public Brush Halo { get; } = Find(owner, "Brush.Map.Halo");

        public Brush Sky { get; } = Find(owner, "Brush.Pfd.Sky");

        public Brush Ground { get; } = Find(owner, "Brush.Pfd.Ground");

        public Brush Caution { get; } = Find(owner, "Brush.Status.Caution.Fill");

        private static Brush Find(FrameworkElement owner, string key) => owner.TryFindResource(key) as Brush ?? Brushes.Gray;
    }
}
