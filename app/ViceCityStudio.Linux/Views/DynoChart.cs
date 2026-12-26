using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>A dyno's sheet: power and torque over the engine's speed, the run being made over the one it is compared with. Point at it to read it.</summary>
public sealed class DynoChart : Control
{
    private static readonly IBrush Power = Brush.Parse("#64BEFF"), Torque = Brush.Parse("#FFAA50"), Label = Brush.Parse("#96FFFFFF"), PowerThen = Brush.Parse("#9664BEFF"), TorqueThen = Brush.Parse("#96FFAA50");
    private static readonly IPen Grid = new Pen(Brush.Parse("#1CFFFFFF")), At = new Pen(Label);
    private const double Left = 44, Right = 14, Top = 30, Bottom = 26;
    private IReadOnlyList<DynoPoint> _run = Array.Empty<DynoPoint>();
    private IReadOnlyList<DynoPoint>? _other;
    private string _otherName = "";
    private double _hi = 7000, _max = 300, _expected = 250;
    private double? _pointed;

    public DynoChart()
    {
        ClipToBounds = true;
        PointerMoved += (_, e) => Point(e.GetPosition(this).X);
        PointerExited += (_, _) => Point(null);
    }

    private double X(double rpm) => Left + rpm / _hi * Math.Max(Bounds.Width - Left - Right, 1);
    private double Y(double v) => Bounds.Height - Bottom - v / _max * Math.Max(Bounds.Height - Top - Bottom, 1);

    internal void Point(double? x) { _pointed = x; InvalidateVisual(); }

    /// <summary>The engine's range and about how much the car makes, so the sheet is ready before the run.</summary>
    public void Range(double to, double most)
    {
        (_hi, _expected) = (Math.Max(500, Math.Ceiling(to / 500) * 500), most);
        InvalidateVisual();
    }

    public void Show(IReadOnlyList<DynoPoint> run, IReadOnlyList<DynoPoint>? other, string otherName)
    {
        (_run, _other, _otherName) = (run, other, otherName);
        InvalidateVisual();
    }

    private static FormattedText Text(string text, double size, IBrush brush) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);

    public override void Render(DrawingContext d)
    {
        // all of it takes the pointer
        d.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Bounds.Width < 80 || Bounds.Height < 80) return;
        double most = Math.Max(_expected, _run.Concat(_other ?? Array.Empty<DynoPoint>()).Select(p => (double)Math.Max(p.Horsepower, p.Torque)).DefaultIfEmpty(0).Max());
        double step = new[] { 10.0, 20, 25, 50, 100, 200, 250, 500, 1000 }.FirstOrDefault(s => most * 1.08 / s <= 7, 2000);
        _max = Math.Ceiling(most * 1.08 / step) * step;
        for (double v = 0; v <= _max; v += step)
        {
            d.DrawLine(Grid, new(Left, Y(v)), new(Bounds.Width - Right, Y(v)));
            var t = Text($"{v:0}", 11, Label);
            d.DrawText(t, new(Left - 8 - t.Width, Y(v) - t.Height / 2));
        }
        double every = _hi > 9000 ? 2000 : _hi < 3500 ? 500 : 1000;
        for (double rpm = 0; rpm <= _hi; rpm += every)
        {
            d.DrawLine(Grid, new(X(rpm), Top), new(X(rpm), Bounds.Height - Bottom));
            var t = Text($"{rpm:0}", 11, Label);
            d.DrawText(t, new(X(rpm) - t.Width / 2, Bounds.Height - Bottom + 5));
        }
        double x = Left;
        void Name(string text, IBrush brush) { var t = Text(text, 12, brush); d.DrawText(t, new(x, 6)); x += t.Width + 16; }
        Name("Power, hp", Power);
        Name("Torque, N·m", Torque);
        void Curve(IReadOnlyList<DynoPoint> of, Func<DynoPoint, double> value, IPen pen)
        {
            if (of.Count < 2) return;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new(X(of[0].Rpm), Y(value(of[0]))), false);
                for (int i = 1; i < of.Count; i++) c.LineTo(new(X(of[i].Rpm), Y(value(of[i]))));
                c.EndFigure(false);
            }
            d.DrawGeometry(null, pen, g);
        }
        if (_other is { Count: > 1 })
        {
            Name($"- - {_otherName}", Label);
            Curve(_other, p => p.Torque, new Pen(TorqueThen, 1.5, new DashStyle(new double[] { 4, 3 }, 0)));
            Curve(_other, p => p.Horsepower, new Pen(PowerThen, 1.5, new DashStyle(new double[] { 4, 3 }, 0)));
        }
        Curve(_run, p => p.Torque, new Pen(Torque, 2.5, lineJoin: PenLineJoin.Round));
        Curve(_run, p => p.Horsepower, new Pen(Power, 2.5, lineJoin: PenLineJoin.Round));
        if (_pointed is not { } at || Read(at) is not { } read) return;
        d.DrawLine(At, new(X(read.Rpm), Top), new(X(read.Rpm), Bounds.Height - Bottom));
        d.DrawEllipse(Power, null, new(X(read.Rpm), Y(read.Horsepower)), 4, 4);
        d.DrawEllipse(Torque, null, new(X(read.Rpm), Y(read.Torque)), 4, 4);
        var says = Text($"{read.Rpm:0} rpm   {read.Horsepower:0} hp   {read.Torque:0} N·m", 12, Brushes.White);
        d.DrawText(says, new(Math.Clamp(X(read.Rpm) + 10, Left, Math.Max(Left, Bounds.Width - Right - says.Width)), Top + 2));
    }

    /// <summary>What the sheet has at a place across it.</summary>
    internal DynoPoint? Read(double x)
    {
        double rpm = (x - Left) / Math.Max(Bounds.Width - Left - Right, 1) * _hi;
        return Of(_run, rpm) ?? Of(_other, rpm);
    }

    private static DynoPoint? Of(IReadOnlyList<DynoPoint>? run, double rpm)
    {
        if (run is not { Count: > 1 } || rpm < run[0].Rpm || rpm > run[^1].Rpm) return null;
        int i = 1;
        while (i < run.Count - 1 && run[i].Rpm < rpm) i++;
        float t = (float)((rpm - run[i - 1].Rpm) / Math.Max(run[i].Rpm - run[i - 1].Rpm, 1));
        return new((float)rpm, run[i - 1].Horsepower + (run[i].Horsepower - run[i - 1].Horsepower) * t, run[i - 1].Torque + (run[i].Torque - run[i - 1].Torque) * t);
    }
}

/// <summary>A rev counter: the needle, the red end of the engine's range, the gear and the road speed.</summary>
public sealed class DynoGauge : Control
{
    private const double R = 74, From = -220, Sweep = 260;   // degrees, clockwise from the right
    private static readonly IBrush White = Brush.Parse("#E6FFFFFF"), Dim = Brush.Parse("#96FFFFFF"), Red = Brush.Parse("#FF463C"), Face = Brush.Parse("#CD121418"), Hub = Brush.Parse("#34373D");
    private static readonly IPen Rim = new Pen(Brush.Parse("#46FFFFFF"), 1.5), Needle = new Pen(Brush.Parse("#FF7A59"), 3, lineCap: PenLineCap.Round);
    private double _top = 8000, _redline = 7000, _step = 1000, _rpm, _speed;
    private int _gear;

    public DynoGauge() => (Width, Height, IsHitTestVisible) = (2 * R, 2 * R, false);

    private static Point At(double radius, double degrees) => new(R + radius * Math.Cos(degrees * Math.PI / 180), R + radius * Math.Sin(degrees * Math.PI / 180));
    private double Angle(double rpm) => From + Sweep * Math.Clamp(rpm / _top, 0, 1.02);

    /// <summary>Numbers the dial for an engine whose range ends at <paramref name="redline"/>.</summary>
    public void Range(double redline)
    {
        (_redline, _step) = (redline, redline > 10000 ? 2000 : redline < 3800 ? 500 : 1000);
        _top = Math.Ceiling(redline * 1.08 / _step) * _step;
        InvalidateVisual();
    }

    public void Show(double rpm, int gear, double kmh)
    {
        (_rpm, _gear, _speed) = (rpm, gear, kmh);
        InvalidateVisual();
    }

    public override void Render(DrawingContext d)
    {
        d.DrawEllipse(Face, Rim, new Point(R, R), R - 1, R - 1);
        void Text(string text, double size, IBrush brush, Point middle)
        {
            var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: FontWeight.SemiBold), size, brush);
            d.DrawText(t, new(middle.X - t.Width / 2, middle.Y - t.Height / 2));
        }
        var arc = new StreamGeometry();
        using (var c = arc.Open())
        {
            c.BeginFigure(At(R - 6, Angle(_redline)), false);
            c.ArcTo(At(R - 6, Angle(_top)), new Size(R - 6, R - 6), 0, false, SweepDirection.Clockwise);
            c.EndFigure(false);
        }
        d.DrawGeometry(null, new Pen(Red, 4.5), arc);
        for (double rpm = 0; rpm <= _top + 1; rpm += _step / 2)
        {
            bool whole = Math.Abs(rpm / _step - Math.Round(rpm / _step)) < 0.01;
            var brush = rpm >= _redline ? Red : White;
            d.DrawLine(new Pen(brush, whole ? 2 : 1), At(R - 5, Angle(rpm)), At(R - (whole ? 14 : 9), Angle(rpm)));
            if (whole) Text((rpm / 1000).ToString(_step < 1000 ? "0.#" : "0", CultureInfo.CurrentCulture), 12, brush, At(R - 24, Angle(rpm)));
        }
        d.DrawLine(Needle, At(-12, Angle(_rpm)), At(R - 16, Angle(_rpm)));
        d.DrawEllipse(Hub, null, new Point(R, R), 8, 8);
        Text(_gear == 0 ? "N" : _gear.ToString(CultureInfo.CurrentCulture), 28, White, new(R, R + 28));
        Text($"{_speed:0} km/h", 12, Dim, new(R, R + 54));
    }
}
