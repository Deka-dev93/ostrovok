using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ostrovok.Views;

/// <summary>A soft, cursor-following pull on the collapsed island's lower edge.</summary>
public sealed class LiquidEdge : FrameworkElement
{
    readonly DispatcherTimer _motion = new() { Interval = TimeSpan.FromMilliseconds(24) };
    double _x = 115, _targetX = 115, _pull, _targetPull;

    public LiquidEdge()
    {
        IsHitTestVisible = false;
        _motion.Tick += (_, _) => Step();
        Unloaded += (_, _) => { _motion.Stop(); Theme.Applied -= OnTheme; };
        Loaded += (_, _) => Theme.Applied += OnTheme;
    }

    void OnTheme() => InvalidateVisual();

    public void Follow(double x, double strength)
    {
        _targetX = Math.Clamp(x, -24, Math.Max(24, ActualWidth + 24));
        _targetPull = Math.Clamp(strength, 0, 1);
        if (!_motion.IsEnabled) _motion.Start();
    }

    void Step()
    {
        _x += (_targetX - _x) * 0.28;
        _pull += (_targetPull - _pull) * 0.24;
        InvalidateVisual();
        if (Math.Abs(_targetX - _x) < 0.35 && Math.Abs(_targetPull - _pull) < 0.01)
        {
            _x = _targetX; _pull = _targetPull;
            _motion.Stop();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        if (w < 40) return;
        double x = Math.Clamp(_x, 0, w);
        double radius = Math.Min(50, Math.Max(24, w * 0.22));
        double depth = 11 * _pull;
        var geometry = new StreamGeometry();
        using (var c = geometry.Open())
        {
            c.BeginFigure(new Point(0, 0), true, true);
            c.LineTo(new Point(Math.Max(0, x - radius), 0), true, false);
            c.BezierTo(new Point(x - radius * 0.38, 0), new Point(x - radius * 0.38, depth), new Point(x, depth), true, false);
            c.BezierTo(new Point(x + radius * 0.38, depth), new Point(x + radius * 0.38, 0), new Point(Math.Min(w, x + radius), 0), true, false);
            c.LineTo(new Point(w, 0), true, false);
        }
        geometry.Freeze();
        var fill = Application.Current?.Resources["Bg"] as Brush ?? Brushes.Black;
        dc.DrawGeometry(fill, null, geometry);
        if (_pull > 0.03)
        {
            var accent = Application.Current?.Resources["Accent"] as Brush ?? Brushes.White;
            var lip = new StreamGeometry();
            using (var c = lip.Open())
            {
                c.BeginFigure(new Point(Math.Max(0, x - radius), 0), false, false);
                c.BezierTo(new Point(x - radius * 0.38, 0), new Point(x - radius * 0.38, depth), new Point(x, depth), true, false);
                c.BezierTo(new Point(x + radius * 0.38, depth), new Point(x + radius * 0.38, 0), new Point(Math.Min(w, x + radius), 0), true, false);
            }
            lip.Freeze();
            var pen = new Pen(accent, 1.1 + _pull * 0.6); pen.Freeze();
            dc.DrawGeometry(null, pen, lip);
            dc.DrawEllipse(Brushes.White, null, new Point(x, depth + 1), 2.2 * _pull, 1.4 * _pull);
        }
    }
}