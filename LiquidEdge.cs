using System.Windows;
using System.Windows.Media;

namespace Ostrovok.Views;

/// <summary>Spring-driven ferrofluid edge. The host advances it on rendered frames only while active.</summary>
public sealed class LiquidEdge : FrameworkElement
{
    double _x = 115, _targetX = 115, _velocityX;
    double _pull, _targetPull, _velocityPull;
    double _musicMix, _level, _peak, _sampleIn;
    public Brush MusicTint { get; set; }
    public double RevealOrigin { get; set; } = 0.5;
    public double RevealPull { get; set; }
    public double Pull => _pull;
    public bool CompactMode { get; set; } = true;
    double _dropTime = -1;

    public bool IsAnimating => _dropTime >= 0
        || Math.Abs(_targetX - _x) > 0.25 || Math.Abs(_velocityX) > 1.2
        || Math.Abs(_targetPull - _pull) > 0.008 || Math.Abs(_velocityPull) > 0.04
        || _musicMix > 0.01;

    public LiquidEdge()
    {
        IsHitTestVisible = false;
        Unloaded += (_, _) => Theme.Applied -= OnTheme;
        Loaded += (_, _) => Theme.Applied += OnTheme;
    }

    void OnTheme() => InvalidateVisual();

    public void Follow(double x, double strength)
    {
        _targetPull = Math.Clamp(strength, 0, 1);
        _targetX = _targetPull > 0.02
            ? Math.Clamp(x, -24, Math.Max(24, ActualWidth + 24))
            : _x;
    }

    /// <summary>A short fluid bead emitted for a greeting, notice, or other island event.</summary>
    public void EmitDroplet() => _dropTime = 0;

    /// <returns>True while another frame is needed to finish a transition.</returns>
    public bool Advance(double elapsedSeconds, bool musicPlaying)
    {
        double dt = Math.Clamp(elapsedSeconds, 0, 0.05);
        if (dt <= 0) return IsAnimating;

        if (musicPlaying && (_sampleIn -= dt) <= 0)
        {
            _peak = Hub.Volume.OutputPeak;
            _sampleIn = 1.0 / 30;
        }
        if (!musicPlaying) { _sampleIn = 0; _peak = 0; }
        _level += (_peak - _level) * (1 - Math.Exp(-dt * (_peak > _level ? 35 : 9)));
        double xAcceleration = (_targetX - _x) * 190 - _velocityX * 25;
        _velocityX += xAcceleration * dt;
        _x += _velocityX * dt;

        double pullAcceleration = (_targetPull - _pull) * 220 - _velocityPull * 27;
        _velocityPull += pullAcceleration * dt;
        _pull += _velocityPull * dt;
        _pull = Math.Clamp(_pull, 0, 1.15);

        double musicTarget = musicPlaying ? 1 : 0;
        _musicMix += (musicTarget - _musicMix) * (1 - Math.Exp(-dt * (musicPlaying ? 5 : 8)));
        if (_dropTime >= 0)
        {
            _dropTime += dt;
            if (_dropTime > 0.72) _dropTime = -1;
        }

        if (!IsAnimating)
        {
            _x = _targetX; _velocityX = 0;
            _pull = _targetPull; _velocityPull = 0;
            _musicMix = 0;
        }
        InvalidateVisual();
        return IsAnimating;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 40 || h < 8) return;
        var fill = TryFindResource("Bg") as Brush ?? Brushes.Black;
        var edge = TryFindResource("Edge") as Brush ?? Brushes.Transparent;
        var outline = new Pen(edge, 1);
        double r = Math.Min(28, h / 2 - 0.5);
        bool docked = Hub.S.EdgeMode;
        double top = docked ? -Math.Min(14, r * 0.75) : r;
        double inset = Math.Max(r + 1, w * 0.09);
        double span = w - 2 * inset;
        if (span <= 0) return;
        double center = Math.Clamp(_x, inset, w - inset);
        double Depth(double u)
        {
            if (!CompactMode)
            {
                double d = (inset + span * u - RevealOrigin * w) / (20 + 0.08 * w);
                return RevealPull * Math.Sin(Math.PI * u) * Math.Exp(-0.5 * d * d);
            }
            double taper = Math.Sin(Math.PI * u);
            double distance = (inset + span * u - center) / 18;
            double tug = 17 * _pull * Math.Exp(-0.5 * distance * distance);
            double ridge = 1 - Math.Pow(Math.Abs(Math.Cos(13 * Math.PI * u)), 0.72);
            ridge *= 0.85 + 0.15 * Math.Cos(6 * Math.PI * u);
            double rest = 0.9 + 0.8 * Math.Sin(4 * Math.PI * u);
            return taper * (rest * (1 - _musicMix) + tug + ridge * _musicMix * (3 + 17 * Math.Sqrt(_level)));
        }

        // The outline and its inset highlight share every sample, including the cursor stretch.
        var body = new StreamGeometry();
        var highlight = new StreamGeometry();
        using (var c = body.Open())
        using (var line = highlight.Open())
        {
            const double b = 0.5;
            c.BeginFigure(new Point(b + top, b), true, true);
            c.LineTo(new Point(w - b - top, b), true, false);
            c.QuadraticBezierTo(new Point(w - b, b), new Point(w - b, b + Math.Abs(top)), true, true);
            c.LineTo(new Point(w - b, h - b - r), true, false);
            c.QuadraticBezierTo(new Point(w - b, h - b), new Point(w - b - r, h - b), true, true);
            int steps = CompactMode || RevealPull > 0.02 ? 144 : 1;
            for (int i = steps; i >= 0; i--)
            {
                double u = (double)i / steps;
                var point = new Point(inset + span * u, h - b + Depth(u));
                c.LineTo(point, true, true);
                point.Y -= 1.5;
                if (i == steps) line.BeginFigure(point, false, false);
                else line.LineTo(point, true, true);
            }
            c.LineTo(new Point(b + r, h - b), true, false);
            c.QuadraticBezierTo(new Point(b, h - b), new Point(b, h - b - r), true, true);
            c.LineTo(new Point(b, b + Math.Abs(top)), true, false);
            c.QuadraticBezierTo(new Point(b, b), new Point(b + top, b), true, true);
        }
        dc.DrawGeometry(fill, outline, body);
        if (!CompactMode) return;
        var tint = _musicMix > 0.02 ? MusicTint ?? TryFindResource("Accent") as Brush : TryFindResource("FgDim") as Brush;
        tint ??= Brushes.Gray;
        dc.PushOpacity(0.12 + 0.84 * _musicMix);
        dc.DrawGeometry(null, new Pen(tint, 1.25), highlight);
        dc.Pop();
        if (_dropTime >= 0)
        {
            double progress = _dropTime / 0.72;
            double y = h + Depth((center - inset) / span) + 2 + progress * progress * 24;
            dc.PushOpacity(1 - progress);
            dc.DrawEllipse(fill, outline, new Point(center, y), 2, 2.8);
            dc.Pop();
        }
    }
}
