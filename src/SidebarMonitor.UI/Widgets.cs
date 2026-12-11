using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using SidebarMonitor.Shared;

namespace SidebarMonitor.UI;

/// <summary>Shared chart helpers that are pure functions, so they can be unit-tested — the chart
/// classes themselves are FrameworkElements and need a WPF dispatcher to exist.</summary>
internal static class ChartMath
{
    /// <summary>
    /// True when a window's scanned min/max can be used as axis bounds.
    /// <para>
    /// Deliberately written as <c>hi &gt;= lo</c> rather than <c>!(hi &lt; lo)</c>. Both reject the
    /// empty window (where lo stays MaxValue and hi MinValue), but only this one rejects NaN. A NaN
    /// sample propagates through Math.Min/Max, and every comparison against NaN is false — so the
    /// intuitive test says "these bounds are fine", the axis renders "NaN", the span is NaN, and the
    /// chart draws nothing at all until the sample scrolls out of the buffer. Seen in the wild on the
    /// CPU chart when PDH missed a tick and the agent published NaN, which it does on purpose to mean
    /// "no reading" as distinct from "0%".
    /// </para>
    /// </summary>
    public static bool BoundsUsable(double lo, double hi) => hi >= lo;

    /// <summary>The sample to store when a reading is missing (NaN). Holds the previous value rather
    /// than zeroing: zero would draw a dip to idle that never happened, and on a usage graph an
    /// invented idle moment reads as real.</summary>
    public static float HoldIfMissing(float value, float previous) =>
        float.IsNaN(value) ? (float.IsNaN(previous) ? 0f : previous) : value;
}

/// <summary>Shared helper: the little min/max axis labels every chart draws, with a faint backing
/// so they stay legible over the line. They update every frame, so a moving max/min is the visible
/// cue that the axis is auto-scaling up or down.</summary>
internal static class AxisLabels
{
    private static readonly Brush Backing = Freeze(Color.FromArgb(190, 0x1A, 0x1A, 0x19));
    private static readonly Typeface Face = new(Theme.Mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private static Brush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static void Draw(DrawingContext dc, FrameworkElement el, double lo, double hi, double w, double h, Func<float, string> fmt)
    {
        double pd = VisualTreeHelper.GetDpi(el).PixelsPerDip;
        FormattedText Ft(string s) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 8, Theme.InkMuted, pd);

        var top = Ft(fmt((float)hi));
        var bot = Ft(fmt((float)lo));
        // Top-left (max) and bottom-left (min); the right edge holds the live value overlay.
        Put(dc, top, 2, 1);
        if (h >= 26) Put(dc, bot, 2, h - bot.Height - 1);
    }

    private static void Put(DrawingContext dc, FormattedText t, double x, double y)
    {
        dc.DrawRectangle(Backing, null, new System.Windows.Rect(x - 1, y, t.Width + 2, t.Height));
        dc.DrawText(t, new Point(x, y));
    }
}

/// <summary>
/// Rolling one- or two-series micro-chart. 2px line, translucent fill to the baseline,
/// recessive hairline baseline, chart surface as its own background. No axes: the current
/// value is direct-labeled in the adjacent text row.
/// </summary>
internal sealed class Sparkline : FrameworkElement
{
    private const int Capacity = 120;
    private readonly float[] _a = new float[Capacity];
    private readonly float[]? _b;
    private int _count;

    // Series A is recolourable (see SetSeriesColor) so the CPU total can take the dominant process's
    // colour and match the bars below it. B is not — no caller needs it.
    private Pen _penA;
    private readonly Pen? _penB;
    private Brush _fillA;
    private readonly Brush? _fillB;
    private Color _colorA;
    private readonly Color? _colorB;

    private double _hoverX = -1;
    private readonly ToolTip _tip = Theme.MakeToolTip();

    /// <summary>0 = autoscale. A fixed value pins the top of the axis to it (used for %, 0..100).</summary>
    public double FixedMax { get; init; }

    /// <summary>
    /// Auto fits the Y axis to the min..max of the visible window (plus a margin), lifting the
    /// baseline off zero so low, flat traffic still fills the chart — the whole point of this
    /// being readable at 36 px. Fixed pins 0..<see cref="FixedMax"/>. Toggled per graph.
    /// </summary>
    public bool AutoScale { get; set; } = true;

    /// <summary>Smallest Y span the auto scale will zoom to, so a flat line doesn't magnify noise.
    /// In the series' own unit (%, or bytes/s).</summary>
    public double MinRange { get; set; } = 1;

    /// <summary>Draw the min/max axis labels in the corners, so the current range is always visible.</summary>
    public bool ShowAxis { get; set; } = true;

    // The bounds actually drawn this frame, eased toward the target so the axis doesn't snap.
    private double _lo, _hi;
    private bool _boundsInit;

    /// <summary>How far apart samples are, for the hover tooltip's "hace N s".</summary>
    public double SecondsPerSample { get; set; } = 1;

    /// <summary>
    /// Recolours series A. Cheap to call every tick: unchanged colours return immediately, so the pen
    /// and gradient are only rebuilt when the colour actually moves.
    /// </summary>
    public void SetSeriesColor(Color c)
    {
        if (c == _colorA) return;
        _colorA = c;
        _penA = MakePen(c);
        _fillA = MakeFill(c);
        InvalidateVisual();
    }

    /// <summary>Formats a sample for the tooltip; defaults to a plain number.</summary>
    public Func<float, string> Format { get; set; } = v => v.ToString("F0", System.Globalization.CultureInfo.InvariantCulture);

    public string LabelA { get; set; } = "";
    public string LabelB { get; set; } = "";

    public Sparkline(Color seriesA, Color? seriesB = null, double height = 36)
    {
        Height = height;
        SnapsToDevicePixels = true;

        _colorA = seriesA;
        _penA = MakePen(seriesA);
        _fillA = MakeFill(seriesA);
        if (seriesB is { } b)
        {
            _b = new float[Capacity];
            _colorB = b;
            _penB = MakePen(b);
            _fillB = MakeFill(b);
        }

        // Opening the tooltip manually (IsOpen=true) skips the WPF machinery that would set the
        // PlacementTarget, so without this the popup can't tell which monitor it's on and lands on
        // the primary one until the next mouse move nudges it. Pinning the target fixes the origin.
        _tip.PlacementTarget = this;
        _tip.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 100);
        ToolTipService.SetBetweenShowDelay(this, 0);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _hoverX = e.GetPosition(this).X;
        UpdateTip();
        InvalidateVisual();
    }

    /// <summary>Test hook: place the crosshair without a real mouse, for screenshot verification.</summary>
    public void ForceHover(double fraction)
    {
        _hoverX = ActualWidth * fraction;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hoverX = -1;
        _tip.IsOpen = false;
        InvalidateVisual();
    }

    private int HoverIndex(double w)
    {
        if (_hoverX < 0 || _count < 2) return -1;
        double dx = w / (Capacity - 1);
        double x0 = w - (_count - 1) * dx;
        int i = (int)Math.Round((_hoverX - x0) / dx);
        return Math.Clamp(i, 0, _count - 1);
    }

    private void UpdateTip()
    {
        int i = HoverIndex(ActualWidth);
        if (i < 0) { _tip.IsOpen = false; return; }

        double ago = (_count - 1 - i) * SecondsPerSample;
        string when = ago < 0.5 ? Loc.T("ahora") : Loc.T("hace {0:F0} s", ago);

        var tb = Theme.TipBlock();
        if (_b is null)
        {
            tb.Inlines.Add(Theme.TipHead(Format(_a[i])));
            tb.Inlines.Add(new LineBreak());
            tb.Inlines.Add(Theme.TipDim(when));
        }
        else
        {
            tb.Inlines.Add(Theme.TipDim(when));
            tb.Inlines.Add(new LineBreak());
            if (LabelA.Length > 0) tb.Inlines.Add(new Run(LabelA + " "));
            tb.Inlines.Add(Theme.TipHead(Format(_a[i])));
            tb.Inlines.Add(new LineBreak());
            if (LabelB.Length > 0) tb.Inlines.Add(new Run(LabelB + " "));
            tb.Inlines.Add(Theme.TipHead(Format(_b[i])));
        }

        _tip.Content = tb;
        _tip.HorizontalOffset = _hoverX + 12;
        _tip.VerticalOffset = 4;
        _tip.IsOpen = true;
    }

    private static Pen MakePen(Color c)
    {
        var pen = new Pen(Theme.SeriesBrush(c), 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    private static Brush MakeFill(Color c)
    {
        var brush = new SolidColorBrush(Color.FromArgb(48, c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    public void Push(float a, float b = float.NaN)
    {
        if (_count == Capacity)
        {
            Array.Copy(_a, 1, _a, 0, Capacity - 1);
            if (_b is not null) Array.Copy(_b, 1, _b, 0, Capacity - 1);
            _count--;
        }
        _a[_count] = float.IsNaN(a) ? 0 : a;
        if (_b is not null) _b[_count] = float.IsNaN(b) ? 0 : b;
        _count++;
        InvalidateVisual();
    }

    // Immutable pens — built once and frozen, not rebuilt every OnRender (many sparklines are live).
    private static readonly Pen BaselinePen = FrozenPen(Theme.Baseline);
    private static readonly Pen GridPen = FrozenPen(Theme.Grid);
    private static Pen FrozenPen(Brush b) { var p = new Pen(b, 1); p.Freeze(); return p; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        dc.DrawRoundedRectangle(Theme.Surface, null, new System.Windows.Rect(0, 0, w, h), 3, 3);
        dc.DrawLine(BaselinePen, new System.Windows.Point(0, h - 0.5), new System.Windows.Point(w, h - 0.5));
        if (_count < 2) return;

        ComputeBounds(out double lo, out double hi2);

        Draw(dc, _a, lo, hi2, w, h, _fillA, _penA);
        if (_b is not null) Draw(dc, _b, lo, hi2, w, h, _fillB!, _penB!);

        if (ShowAxis) AxisLabels.Draw(dc, this, lo, hi2, w, h, Format);

        int hoverIdx = HoverIndex(w);
        if (hoverIdx >= 0)
        {
            double dx = w / (Capacity - 1);
            double x = w - (_count - 1) * dx + hoverIdx * dx;
            dc.DrawLine(GridPen, new System.Windows.Point(x, 0), new System.Windows.Point(x, h));
            Dot(dc, x, YOf(_a[hoverIdx], lo, hi2, h), _colorA);
            if (_b is not null && _colorB is { } cb) Dot(dc, x, YOf(_b[hoverIdx], lo, hi2, h), cb);
        }
    }

    /// <summary>Target Y bounds, eased toward so the axis glides instead of snapping each tick.</summary>
    private void ComputeBounds(out double lo, out double hi)
    {
        double dLo = double.MaxValue, dHi = double.MinValue;
        for (int i = 0; i < _count; i++)
        {
            dLo = Math.Min(dLo, _a[i]); dHi = Math.Max(dHi, _a[i]);
            if (_b is not null) { dLo = Math.Min(dLo, _b[i]); dHi = Math.Max(dHi, _b[i]); }
        }
        if (!ChartMath.BoundsUsable(dLo, dHi)) { dLo = 0; dHi = MinRange; }

        double tLo, tHi;
        if (AutoScale)
        {
            // Fit min..max of the window, lifting the baseline off zero to zoom into the detail.
            double range = Math.Max(dHi - dLo, MinRange);
            double margin = range * 0.18;
            tHi = dHi + margin;
            tLo = Math.Max(0, dLo - margin);
            if (tHi - tLo < MinRange) tHi = tLo + MinRange;
        }
        else if (FixedMax > 0)
        {
            tLo = 0; tHi = FixedMax;                 // %: a fixed 0..100 axis
        }
        else
        {
            tLo = 0; tHi = Math.Max(dHi * 1.15, MinRange);   // zero-anchored to the window peak
        }

        if (!_boundsInit) { _lo = tLo; _hi = tHi; _boundsInit = true; }
        else { _lo += (tLo - _lo) * 0.25; _hi += (tHi - _hi) * 0.25; }   // ~4-tick ease
        lo = _lo; hi = _hi;

        // Keep easing until settled; otherwise a one-shot Push wouldn't finish the glide.
        if (Math.Abs(_lo - tLo) > 1e-4 || Math.Abs(_hi - tHi) > 1e-4)
            Dispatcher.BeginInvoke(InvalidateVisual, System.Windows.Threading.DispatcherPriority.Background);
    }

    private static double YOf(float v, double lo, double hi, double h)
    {
        double span = hi - lo;
        double t = span > 1e-9 ? (v - lo) / span : 0;
        return h - 1 - Math.Clamp(t, 0, 1) * (h - 5);
    }

    private static void Dot(DrawingContext dc, double x, double y, Color c)
    {
        dc.DrawEllipse(Theme.Surface, new Pen(Theme.SeriesBrush(c), 1.5), new System.Windows.Point(x, y), 2.5, 2.5);
    }

    private void Draw(DrawingContext dc, float[] values, double lo, double hi, double w, double h, Brush fill, Pen pen)
    {
        double dx = w / (Capacity - 1);
        double x0 = w - (_count - 1) * dx;   // history grows from the right edge leftwards
        double Y(int i) => YOf(values[i], lo, hi, h);

        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var lc = line.Open())
        using (var ac = area.Open())
        {
            lc.BeginFigure(new System.Windows.Point(x0, Y(0)), false, false);
            ac.BeginFigure(new System.Windows.Point(x0, h - 1), true, true);
            ac.LineTo(new System.Windows.Point(x0, Y(0)), false, false);
            for (int i = 1; i < _count; i++)
            {
                var p = new System.Windows.Point(x0 + i * dx, Y(i));
                lc.LineTo(p, true, false);
                ac.LineTo(p, true, false);
            }
            ac.LineTo(new System.Windows.Point(x0 + (_count - 1) * dx, h - 1), false, false);
        }
        line.Freeze();
        area.Freeze();
        dc.DrawGeometry(fill, null, area);
        dc.DrawGeometry(null, pen, line);
    }
}

/// <summary>
/// A GPU's load split by process: the GPU's own load as the translucent area under a thin white line,
/// and on top one line per process in the colour its section assigned it (the same one it wears on the
/// VRAM bar and in the legend below), so the chart says who the load is. A process
/// keeps its line while any of its history is in the window: a game that just closed scrolls out
/// instead of vanishing, and one that just started rises from zero instead of appearing mid-air.
/// </summary>
internal sealed class ProcSparkline : FrameworkElement
{
    private const int Capacity = 120;
    private readonly float[] _total = new float[Capacity];
    private readonly float[] _aux = new float[Capacity];   // a second reading of the total, tooltip only
    private readonly Dictionary<string, float[]> _procs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Pen> _pens = new(StringComparer.OrdinalIgnoreCase);
    // Each line's colour as last assigned by the section; a process that left keeps its last one.
    private readonly Dictionary<string, Brush> _brushes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private int _count;

    private readonly Brush _fill;
    private static readonly Pen TotalPen = MakePen(Theme.InkPrimary, 1.5);

    private double _lo, _hi;
    private bool _boundsInit;

    private double _hoverX = -1;
    private readonly ToolTip _tip = Theme.MakeToolTip();

    /// <summary>Fit the axis to the window's min..max, as <see cref="Sparkline.AutoScale"/>.</summary>
    public bool AutoScale { get; set; } = true;

    /// <summary>Smallest Y span the auto scale will zoom to, in %.</summary>
    public double MinRange { get; set; } = 10;

    /// <summary>Sample spacing, for the hover tooltip's "hace N s".</summary>
    public double SecondsPerSample { get; set; } = 1;

    /// <summary>What the tooltip calls the second reading of the total ("NVML"). Not drawn: it is
    /// there to explain why another tool shows a different figure, not to compete with the line.</summary>
    public string AuxLabel { get; set; } = "";

    public ProcSparkline(Color series, double height = 36)
    {
        Height = height;
        SnapsToDevicePixels = true;
        var fill = new SolidColorBrush(Color.FromArgb(48, series.R, series.G, series.B));
        fill.Freeze();
        _fill = fill;

        // See the Sparkline note: a manually-opened tooltip needs its PlacementTarget pinned.
        _tip.PlacementTarget = this;
        _tip.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 100);
        ToolTipService.SetBetweenShowDelay(this, 0);
    }

    private static Pen MakePen(Brush b, double width)
    {
        var p = new Pen(b, width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        p.Freeze();
        return p;
    }

    private Brush ProcBrush(string name) => _brushes.TryGetValue(name, out var b) ? b : Theme.ProcessBrush(name);

    private Pen ProcPen(string name)
    {
        if (!_pens.TryGetValue(name, out var pen)) _pens[name] = pen = MakePen(ProcBrush(name), 1.5);
        return pen;
    }

    /// <summary>One tick: the GPU's load, each process's %, by name, and optionally a second reading of
    /// the load (<paramref name="aux"/>, NaN for none). <paramref name="colors"/> is the section's own
    /// assignment, so the lines match its bar and legend. A process below
    /// <see cref="GpuProcRanking.MinPct"/> that has no line yet does not get one.</summary>
    public void Push(float total, IReadOnlyList<(string Name, float Pct)> procs, float aux = float.NaN, ProcessColorMap? colors = null)
    {
        if (_count == Capacity)
        {
            Array.Copy(_total, 1, _total, 0, Capacity - 1);
            Array.Copy(_aux, 1, _aux, 0, Capacity - 1);
            foreach (var arr in _procs.Values) Array.Copy(arr, 1, arr, 0, Capacity - 1);
            _count--;
        }

        _total[_count] = ChartMath.HoldIfMissing(total, _count > 0 ? _total[_count - 1] : 0f);
        _aux[_count] = aux;

        _seen.Clear();
        foreach (var (raw, pct) in procs)
        {
            string name = Theme.NormalizeProcess(raw);
            if (!_procs.TryGetValue(name, out var arr))
            {
                if (pct < GpuProcRanking.MinPct) continue;
                _procs[name] = arr = new float[Capacity];   // zeros: it was idle before it showed up
            }
            arr[_count] = float.IsNaN(pct) ? 0 : pct;
            _seen.Add(name);

            var brush = (colors ?? ProcessColorMap.Empty).For(name);
            if (!_brushes.TryGetValue(name, out var had) || had != brush)
            {
                _brushes[name] = brush;
                _pens.Remove(name);   // rebuilt in the new colour on the next render
            }
        }
        foreach (var (name, arr) in _procs)
            if (!_seen.Contains(name)) arr[_count] = 0;
        _count++;

        // Drop a line once its whole history has scrolled down to zero.
        List<string>? gone = null;
        foreach (var (name, arr) in _procs)
            if (!arr.AsSpan(0, _count).ContainsAnyExcept(0f)) (gone ??= []).Add(name);
        if (gone is not null)
            foreach (var name in gone) { _procs.Remove(name); _brushes.Remove(name); _pens.Remove(name); }

        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _hoverX = e.GetPosition(this).X;
        UpdateTip();
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hoverX = -1;
        _tip.IsOpen = false;
        InvalidateVisual();
    }

    /// <summary>Test hook: place the crosshair without a real mouse, for screenshot verification.</summary>
    public void ForceHover(double fraction)
    {
        _hoverX = ActualWidth * fraction;
        UpdateTip();
        InvalidateVisual();
    }

    private int HoverIndex(double w)
    {
        if (_hoverX < 0 || _count < 2) return -1;
        double dx = w / (Capacity - 1);
        double x0 = w - (_count - 1) * dx;
        return Math.Clamp((int)Math.Round((_hoverX - x0) / dx), 0, _count - 1);
    }

    /// <summary>The GPU's load at that instant, then every process that was using it, busiest first,
    /// each name in its line's colour, and whatever of the load they don't account for.</summary>
    private void UpdateTip()
    {
        int i = HoverIndex(ActualWidth);
        if (i < 0) { _tip.IsOpen = false; return; }

        double ago = (_count - 1 - i) * SecondsPerSample;
        string when = ago < 0.5 ? Loc.T("ahora") : Loc.T("hace {0:F0} s", ago);
        var ci = CultureInfo.InvariantCulture;

        var tb = Theme.TipBlock();
        tb.Inlines.Add(Theme.TipHead(Loc.T("Total {0}%", _total[i].ToString("F0", ci))));
        tb.Inlines.Add(Theme.TipDim($"   {when}"));
        if (!float.IsNaN(_aux[i]) && AuxLabel.Length > 0)
            tb.Inlines.Add(Theme.TipDim(string.Create(ci, $"   {AuxLabel} {_aux[i]:F0}%")));

        float listed = 0;
        foreach (var (name, arr) in _procs.Where(p => p.Value[i] >= GpuProcRanking.MinPct).OrderByDescending(p => p.Value[i]))
        {
            listed += arr[i];
            tb.Inlines.Add(new LineBreak());
            tb.Inlines.Add(new Run("● ") { Foreground = ProcBrush(name) });
            tb.Inlines.Add(new Run(string.Create(ci, $"{name}  {arr[i]:F0}%")));
        }

        // Processes below the cut, and work the counter credits to no process. Can't go the other way
        // round meaningfully: two processes on different engines overlap and may sum past the total.
        float rest = _total[i] - listed;
        if (rest >= 1)
        {
            tb.Inlines.Add(new LineBreak());
            tb.Inlines.Add(new Run("● ") { Foreground = Theme.OtherFill });
            tb.Inlines.Add(new Run(Loc.T("otros {0}%", rest.ToString("F0", ci))));
        }

        _tip.Content = tb;
        _tip.HorizontalOffset = _hoverX + 12;
        _tip.VerticalOffset = 4;
        _tip.IsOpen = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        dc.DrawRoundedRectangle(Theme.Surface, null, new System.Windows.Rect(0, 0, w, h), 3, 3);
        dc.DrawLine(new Pen(Theme.Baseline, 1), new Point(0, h - 0.5), new Point(w, h - 0.5));
        if (_count < 2) return;

        ComputeBounds(out double lo, out double hi);
        DrawSeries(dc, _total, lo, hi, w, h, TotalPen, _fill);
        // Processes on top: when one process IS the load (a game), its colour is what shows.
        foreach (var (name, arr) in _procs) DrawSeries(dc, arr, lo, hi, w, h, ProcPen(name), null);

        AxisLabels.Draw(dc, this, lo, hi, w, h, v => v.ToString("F0", CultureInfo.InvariantCulture) + " %");

        int hoverIdx = HoverIndex(w);
        if (hoverIdx >= 0)
        {
            double dx = w / (Capacity - 1);
            double x = w - (_count - 1) * dx + hoverIdx * dx;
            dc.DrawLine(new Pen(Theme.Grid, 1), new Point(x, 0), new Point(x, h));
            foreach (var (name, arr) in _procs)
                if (arr[hoverIdx] >= GpuProcRanking.MinPct)
                    dc.DrawEllipse(Theme.Surface, new Pen(ProcBrush(name), 1.5), new Point(x, YAt(arr[hoverIdx], lo, hi, h)), 2.0, 2.0);
            dc.DrawEllipse(Theme.Surface, new Pen(Theme.InkPrimary, 2), new Point(x, YAt(_total[hoverIdx], lo, hi, h)), 3.0, 3.0);
        }
    }

    private static double YAt(float v, double lo, double hi, double h)
    {
        double span = hi - lo;
        return h - 1 - Math.Clamp(span > 1e-9 ? (v - lo) / span : 0, 0, 1) * (h - 5);
    }

    private void ComputeBounds(out double lo, out double hi)
    {
        double tLo = 0, tHi = 100;
        if (AutoScale)
        {
            double dLo = double.MaxValue, dHi = double.MinValue;
            for (int i = 0; i < _count; i++) { dLo = Math.Min(dLo, _total[i]); dHi = Math.Max(dHi, _total[i]); }
            foreach (var arr in _procs.Values)
                for (int i = 0; i < _count; i++) { dLo = Math.Min(dLo, arr[i]); dHi = Math.Max(dHi, arr[i]); }
            if (!ChartMath.BoundsUsable(dLo, dHi)) { dLo = 0; dHi = MinRange; }
            double range = Math.Max(dHi - dLo, MinRange);
            double margin = range * 0.18;
            tHi = Math.Min(100, dHi + margin);
            tLo = Math.Max(0, dLo - margin);
            if (tHi - tLo < MinRange) tLo = Math.Max(0, tHi - MinRange);
        }

        if (!_boundsInit) { _lo = tLo; _hi = tHi; _boundsInit = true; }
        else { _lo += (tLo - _lo) * 0.25; _hi += (tHi - _hi) * 0.25; }
        lo = _lo; hi = _hi;

        if (Math.Abs(_lo - tLo) > 1e-4 || Math.Abs(_hi - tHi) > 1e-4)
            Dispatcher.BeginInvoke(InvalidateVisual, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void DrawSeries(DrawingContext dc, float[] v, double lo, double hi, double w, double h, Pen pen, Brush? fill)
    {
        double dx = w / (Capacity - 1);
        double x0 = w - (_count - 1) * dx;

        var line = new StreamGeometry();
        using (var lc = line.Open())
        {
            lc.BeginFigure(new Point(x0, YAt(v[0], lo, hi, h)), false, false);
            for (int i = 1; i < _count; i++) lc.LineTo(new Point(x0 + i * dx, YAt(v[i], lo, hi, h)), true, false);
        }
        line.Freeze();

        if (fill is not null)
        {
            var area = new StreamGeometry();
            using (var ac = area.Open())
            {
                ac.BeginFigure(new Point(x0, h - 1), true, true);
                for (int i = 0; i < _count; i++) ac.LineTo(new Point(x0 + i * dx, YAt(v[i], lo, hi, h)), false, false);
                ac.LineTo(new Point(x0 + (_count - 1) * dx, h - 1), false, false);
            }
            area.Freeze();
            dc.DrawGeometry(fill, null, area);
        }
        dc.DrawGeometry(null, pen, line);
    }
}

/// <summary>
/// One line per core on a shared 0..100 scale, each in its own colour (see Theme.CoreColor) so
/// the cores can be told apart and matched to the coloured index numbers in the rows below. No
/// fills — 16 stacked translucent areas would be mud. The total sits on top as a thick white
/// line: the aggregate you actually read, unambiguous against the colour wheel underneath.
/// </summary>
internal sealed class CoreSparkline : FrameworkElement
{
    private const int Capacity = 120;
    private float[][] _cores = [];
    private readonly float[] _total = new float[Capacity];
    private int _count;
    private int _coreCount;

    private readonly List<Pen> _corePens = [];
    private readonly Pen _totalPen;

    private double _lo, _hi;
    private bool _boundsInit;

    private double _hoverX = -1;
    private readonly ToolTip _tip = Theme.MakeToolTip();

    /// <summary>Fit the shared axis to the busiest and quietest core in the window, so 16 low
    /// cores spread across the height instead of hugging the baseline. Off = fixed 0..100.</summary>
    public bool AutoScale { get; set; } = true;

    /// <summary>Sample spacing, for the hover tooltip's "hace N s".</summary>
    public double SecondsPerSample { get; set; } = 1;

    public CoreSparkline(double height = 48)
    {
        Height = height;
        SnapsToDevicePixels = true;

        _totalPen = new Pen(Theme.InkPrimary, 2)
        { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        _totalPen.Freeze();

        // See the Sparkline note: a manually-opened tooltip needs its PlacementTarget pinned or the
        // popup lands on the primary monitor until the next mouse move repositions it.
        _tip.PlacementTarget = this;
        _tip.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 100);
        ToolTipService.SetBetweenShowDelay(this, 0);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _hoverX = e.GetPosition(this).X;
        UpdateTip();
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hoverX = -1;
        _tip.IsOpen = false;
        InvalidateVisual();
    }

    private int HoverIndex(double w)
    {
        if (_hoverX < 0 || _count < 2) return -1;
        double dx = w / (Capacity - 1);
        double x0 = w - (_count - 1) * dx;
        int i = (int)Math.Round((_hoverX - x0) / dx);
        return Math.Clamp(i, 0, _count - 1);
    }

    /// <summary>Test hook: place the crosshair without a real mouse, for screenshot verification.</summary>
    public void ForceHover(double fraction)
    {
        _hoverX = ActualWidth * fraction;
        UpdateTip();
        InvalidateVisual();
    }

    /// <summary>The whole point the user asked for: the total AND every core's % at that instant.</summary>
    private void UpdateTip()
    {
        int i = HoverIndex(ActualWidth);
        if (i < 0) { _tip.IsOpen = false; return; }

        double ago = (_count - 1 - i) * SecondsPerSample;
        string when = ago < 0.5 ? Loc.T("ahora") : Loc.T("hace {0:F0} s", ago);
        string Pct(float v) => v.ToString("F0", CultureInfo.InvariantCulture);

        var tb = Theme.TipBlock();
        tb.Inlines.Add(Theme.TipHead(Loc.T("Total {0}%", Pct(_total[i]))));
        tb.Inlines.Add(Theme.TipDim($"   {when}"));
        for (int c = 0; c < _coreCount; c++)
        {
            // New row every four cores (also before core 0, dropping down from the header). Fixed
            // widths (index 2, value 3) so with the mono font the columns line up like a table.
            if (c % 4 == 0) tb.Inlines.Add(new LineBreak());
            else tb.Inlines.Add(new Run("  "));
            tb.Inlines.Add(new Run(string.Create(CultureInfo.InvariantCulture, $"{c,2} {Pct(_cores[c][i]),3}%")));
        }

        _tip.Content = tb;
        _tip.HorizontalOffset = _hoverX + 12;
        _tip.VerticalOffset = 4;
        _tip.IsOpen = true;
    }

    private Pen CorePen(int index)
    {
        while (_corePens.Count <= index)
        {
            var p = new Pen(Theme.GraphCoreBrush(_corePens.Count), 1) { LineJoin = PenLineJoin.Round };
            p.Freeze();
            _corePens.Add(p);
        }
        return _corePens[index];
    }

    /// <summary>Drop the cached per-core pens so they rebuild against a newly-selected colour palette.</summary>
    public void ResetColors() { _corePens.Clear(); InvalidateVisual(); }

    public void Push(ref Snapshot s)
    {
        int n = s.Cpu.CoreCount;
        if (_coreCount != n)
        {
            _coreCount = n;
            _cores = new float[n][];
            for (int i = 0; i < n; i++) _cores[i] = new float[Capacity];
            _count = 0;
        }

        if (_count == Capacity)
        {
            for (int c = 0; c < n; c++) Array.Copy(_cores[c], 1, _cores[c], 0, Capacity - 1);
            Array.Copy(_total, 1, _total, 0, Capacity - 1);
            _count--;
        }

        // NaN means "PDH could not read this tick", which the agent publishes deliberately — that is
        // not the same statement as 0%. It must not reach the buffer: one NaN sample blanked the whole
        // chart and put "NaN %" on the axis until it scrolled out.
        for (int c = 0; c < n; c++)
            _cores[c][_count] = ChartMath.HoldIfMissing(
                CpuUse.Core(ref s.Cpu, c), _count > 0 ? _cores[c][_count - 1] : 0f);
        _total[_count] = ChartMath.HoldIfMissing(
            CpuUse.Total(ref s.Cpu), _count > 0 ? _total[_count - 1] : 0f);
        _count++;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        dc.DrawRoundedRectangle(Theme.Surface, null, new System.Windows.Rect(0, 0, w, h), 3, 3);
        dc.DrawLine(new Pen(Theme.Baseline, 1), new Point(0, h - 0.5), new Point(w, h - 0.5));
        if (_count < 2) return;

        ComputeBounds(out double lo, out double hi);
        for (int c = 0; c < _coreCount; c++) DrawLine(dc, _cores[c], lo, hi, w, h, CorePen(c));
        DrawLine(dc, _total, lo, hi, w, h, _totalPen);   // white, on top

        AxisLabels.Draw(dc, this, lo, hi, w, h, v => v.ToString("F0", CultureInfo.InvariantCulture) + " %");

        int hoverIdx = HoverIndex(w);
        if (hoverIdx >= 0)
        {
            double dx = w / (Capacity - 1);
            double x = w - (_count - 1) * dx + hoverIdx * dx;
            dc.DrawLine(new Pen(Theme.Grid, 1), new Point(x, 0), new Point(x, h));
            // A dot per core in its own colour, then the total on top in white — the visual echo of
            // the tooltip's numbers, so you can read the spread at a glance.
            for (int c = 0; c < _coreCount; c++)
                dc.DrawEllipse(Theme.Surface, new Pen(Theme.GraphCoreBrush(c), 1.5),
                    new Point(x, YAt(_cores[c][hoverIdx], lo, hi, h)), 2.0, 2.0);
            dc.DrawEllipse(Theme.Surface, new Pen(Theme.InkPrimary, 2),
                new Point(x, YAt(_total[hoverIdx], lo, hi, h)), 3.0, 3.0);
        }
    }

    private static double YAt(float v, double lo, double hi, double h)
    {
        double span = hi - lo;
        return h - 1 - Math.Clamp(span > 1e-9 ? (v - lo) / span : 0, 0, 1) * (h - 5);
    }

    private void ComputeBounds(out double lo, out double hi)
    {
        double tLo = 0, tHi = 100;
        if (AutoScale)
        {
            double dLo = double.MaxValue, dHi = double.MinValue;
            for (int c = 0; c < _coreCount; c++)
                for (int i = 0; i < _count; i++) { dLo = Math.Min(dLo, _cores[c][i]); dHi = Math.Max(dHi, _cores[c][i]); }
            for (int i = 0; i < _count; i++) { dLo = Math.Min(dLo, _total[i]); dHi = Math.Max(dHi, _total[i]); }
            if (!ChartMath.BoundsUsable(dLo, dHi)) { dLo = 0; dHi = 10; }
            double range = Math.Max(dHi - dLo, 8);   // never zoom past an 8-point span
            double margin = range * 0.15;
            tHi = Math.Min(100, dHi + margin);
            tLo = Math.Max(0, dLo - margin);
        }

        if (!_boundsInit) { _lo = tLo; _hi = tHi; _boundsInit = true; }
        else { _lo += (tLo - _lo) * 0.25; _hi += (tHi - _hi) * 0.25; }
        lo = _lo; hi = _hi;

        if (Math.Abs(_lo - tLo) > 1e-4 || Math.Abs(_hi - tHi) > 1e-4)
            Dispatcher.BeginInvoke(InvalidateVisual, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void DrawLine(DrawingContext dc, float[] v, double lo, double hi, double w, double h, Pen pen)
    {
        double dx = w / (Capacity - 1);
        double x0 = w - (_count - 1) * dx;
        double span = hi - lo;
        double Y(int i) => h - 1 - Math.Clamp(span > 1e-9 ? (v[i] - lo) / span : 0, 0, 1) * (h - 5);

        var line = new StreamGeometry();
        using (var lc = line.Open())
        {
            lc.BeginFigure(new Point(x0, Y(0)), false, false);
            for (int i = 1; i < _count; i++) lc.LineTo(new Point(x0 + i * dx, Y(i)), true, false);
        }
        line.Freeze();
        dc.DrawGeometry(null, pen, line);
    }
}

/// <summary>Horizontal capacity meter. Turns status-critical near exhaustion, label alongside.
/// Optionally split into owner segments (the VRAM bar by process): then the fill keeps its owners'
/// colours, and nearing exhaustion shows as a status-coloured end cap instead.</summary>
internal sealed class BarMeter : FrameworkElement
{
    private double _fraction;
    private readonly Brush _fill;
    private (Brush Fill, double Fraction)[] _segments = [];

    public BarMeter(Color series) { Height = 6; _fill = Theme.SeriesBrush(series); SnapsToDevicePixels = true; }

    /// <summary>A gauge where empty is the danger (a battery), not full (RAM, VRAM): turns serious at
    /// 20 % and critical at 10 % instead of at 80 / 90 %.</summary>
    public bool LowIsBad { get; init; }

    public void Update(double fraction)
    {
        _fraction = Math.Clamp(fraction, 0, 1);
        _segments = [];
        InvalidateVisual();
    }

    /// <summary>
    /// A fill of <paramref name="fraction"/>, split left to right into <paramref name="segments"/>
    /// (each a fraction of the whole bar); whatever of the fill they do not cover is drawn as
    /// <see cref="Theme.OtherFill"/> — the driver, the desktop, the processes below the cut.
    /// The fill is the measured total and the segments are cropped to it, never the other way round:
    /// on an iGPU the per-process counters added up to 512 MiB of a 0.3 GiB reading, and letting them
    /// widen the bar painted a 60 % full carve-out as a critical 100 %.
    /// </summary>
    public void Update(double fraction, (Brush Fill, double Fraction)[] segments)
    {
        _fraction = Math.Clamp(fraction, 0, 1);
        _segments = segments;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0) return;
        dc.DrawRoundedRectangle(Theme.Grid, null, new System.Windows.Rect(0, 0, w, h), 3, 3);
        Brush? status = LowIsBad
            ? (_fraction <= 0.10 ? Theme.StatusCritical : _fraction <= 0.20 ? Theme.StatusSerious : null)
            : (_fraction >= 0.90 ? Theme.StatusCritical : _fraction >= 0.80 ? Theme.StatusSerious : null);
        if (_fraction <= 0.005) return;

        var filled = new System.Windows.Rect(0, 0, w * _fraction, h);
        if (_segments.Length == 0)
        {
            dc.DrawRoundedRectangle(status ?? _fill, null, filled, 3, 3);
            return;
        }

        // Square segments inside the fill's rounded outline, so only the bar's two ends are round.
        dc.PushClip(new RectangleGeometry(filled, 3, 3));
        double x = 0;
        foreach (var (fill, f) in _segments)
        {
            double sw = Math.Min(w * Math.Max(0, f), filled.Width - x);
            if (sw <= 0) break;
            dc.DrawRectangle(fill, null, new System.Windows.Rect(x, 0, sw, h));
            x += sw;
        }
        if (filled.Width - x > 0.5)
            dc.DrawRectangle(Theme.OtherFill, null, new System.Windows.Rect(x, 0, filled.Width - x, h));
        if (status is not null)
            dc.DrawRectangle(status, null, new System.Windows.Rect(Math.Max(0, filled.Width - 3), 0, 3, h));
        dc.Pop();
    }
}

/// <summary>
/// Collapsible block: clicking the header folds the body, and the header keeps showing a live
/// summary so a folded section still informs. Sections can also be hidden entirely from the
/// window's context menu.
/// </summary>
internal sealed class Section : StackPanel
{
    public string Key { get; }
    public string Title { get; }
    public UIElement Body { get; }
    private readonly TextBlock _arrow;
    private readonly TextBlock _summary;
    private readonly System.Windows.Documents.Run _titleSuffix;
    public event Action? StateChanged;

    public Section(string key, string title, UIElement body)
    {
        Key = key;
        Title = title;
        Body = body;

        _arrow = Theme.Text("▾", 9, Theme.InkMuted);
        _arrow.Margin = new Thickness(0, 2, 6, 0);
        _summary = Theme.Text("", 11, Theme.InkSecondary, mono: true);
        _summary.HorizontalAlignment = HorizontalAlignment.Right;

        var titleBlock = Theme.Text("", 11, Theme.InkPrimary);
        titleBlock.FontWeight = FontWeights.SemiBold;
        titleBlock.Inlines.Add(new System.Windows.Documents.Run(title));
        // A dimmer, lighter run after the title for an optional model name ("CPU  Ryzen 7 7800X3D").
        _titleSuffix = new System.Windows.Documents.Run("")
        {
            Foreground = Theme.InkMuted,
            FontWeight = FontWeights.Normal,
        };
        titleBlock.Inlines.Add(_titleSuffix);

        // When title and summary don't both fit, the title gives way (ellipsis) and the live summary
        // stays whole: a narrow panel used to run them together, "RTX 4070 Ti SUPER1% 2640MHz".
        titleBlock.TextTrimming = TextTrimming.CharacterEllipsis;
        _summary.Margin = new Thickness(8, 0, 0, 0);

        var headerGrid = new Grid { Margin = new Thickness(8, 5, 8, 3) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_arrow, 0);
        Grid.SetColumn(titleBlock, 1);
        Grid.SetColumn(_summary, 2);
        headerGrid.Children.Add(_arrow);
        headerGrid.Children.Add(titleBlock);
        headerGrid.Children.Add(_summary);

        var header = new Border { Child = headerGrid, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        // A real click only (see ClickGate): a bare release folded or unfolded a section — and saved
        // that to ui.json — when a drag that began on a chart ended over a header.
        ClickGate.Wire(header, () => { Expanded = !Expanded; StateChanged?.Invoke(); });

        var bodyHost = new Border { Child = body, Padding = new Thickness(8, 0, 8, 6) };

        Children.Add(header);
        Children.Add(bodyHost);
        Children.Add(new Border { Height = 1, Background = Theme.Grid });
    }

    /// <summary>Reads the body host, which is what the setter collapses — not Body itself.</summary>
    public bool Expanded
    {
        get => Children[1].Visibility == Visibility.Visible;
        set
        {
            Children[1].Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            _arrow.Text = value ? "▾" : "▸";
        }
    }

    public void SetSummary(string text) => _summary.Text = text;

    /// <summary>Optional model name shown, dimmed, right after the section title. "" clears it.</summary>
    public void SetTitleSuffix(string text) =>
        _titleSuffix.Text = string.IsNullOrEmpty(text) ? "" : "   " + text;
}
