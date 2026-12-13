using System.Windows;
using System.Windows.Media;

namespace Ostrovok.Views;

/// <summary>Эквалайзер из четырёх столбиков для пилюли.</summary>
public class Equalizer : FrameworkElement
{
    public Brush MusicTint { get; set; }
    double _phase, _gain;
    public bool Advance(double dt, bool playing)
    {
        if (!playing && _gain == 0) return false;
        _phase += dt;
        _gain += ((playing ? 1 : 0) - _gain) * (1 - Math.Exp(-dt * (playing ? 18 : 14)));
        if (!playing && _gain < .01) _gain = 0;
        InvalidateVisual();
        return playing || _gain > 0;
    }

    public Equalizer() { Width = 22; Height = 18; }

    protected override void OnRender(DrawingContext dc)
    {
        double t = _phase;
        var brush = MusicTint ?? (Brush)Application.Current.Resources["Accent"];
        for (int i = 0; i < 4; i++)
        {
            double h = 3 + _gain * (7 + 4.5 * Math.Sin(t * (6 + i * 1.37) + i * 1.6) + 2 * Math.Sin(t * 3.8 + i));
            dc.DrawRoundedRectangle(brush, null, new Rect(i * 5.5, (ActualHeight - h) / 2, 3, h), 1.5, 1.5);
        }
    }
}

/// <summary>Кольцо прогресса (таймер / помодоро).</summary>
public class Ring : FrameworkElement
{
    public double Progress { get; set; }
    public bool Indeterminate { get; set; }

    public Ring() { Width = 22; Height = 22; }

    protected override void OnRender(DrawingContext dc)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2 - 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var back = (Brush)Application.Current.Resources["Card"];
        dc.DrawEllipse(null, new Pen(back, 3), c, r, r);
        double p = Math.Clamp(Progress, 0, 0.9999);
        if (p <= 0) return;
        double a = -Math.PI / 2 + p * Math.PI * 2;
        var g = new StreamGeometry();
        using (var s = g.Open())
        {
            s.BeginFigure(new Point(c.X, c.Y - r), false, false);
            s.ArcTo(new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)), new Size(r, r), 0, p > 0.5, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, new Pen((Brush)Application.Current.Resources["Accent"], 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
    }
}
