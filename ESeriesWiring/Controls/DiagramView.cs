using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Localization;

namespace ESeriesWiring.Controls;

public sealed class CodeClickedEventArgs(string code, bool newTab) : EventArgs
{
    public string Code { get; } = code;

    public bool NewTab { get; } = newTab;
}

public sealed class WireClickedEventArgs(Wire wire) : EventArgs
{
    public Wire Wire { get; } = wire;
}

/// <summary>A wiring diagram: zoom, move, click on components and wires, find texts.</summary>
public sealed class DiagramView : ZoomView
{
    public static readonly DependencyProperty DiagramProperty = DependencyProperty.Register(nameof(Diagram), typeof(Diagram), typeof(DiagramView),
        new FrameworkPropertyMetadata(null, (d, _) => ((DiagramView)d).Reload()));

    /// <summary>The component whose details are open: marked everywhere it appears.</summary>
    public static readonly DependencyProperty SelectedCodeProperty = DependencyProperty.Register(nameof(SelectedCode), typeof(string), typeof(DiagramView),
        new FrameworkPropertyMetadata(null, (d, _) => ((DiagramView)d).RedrawOverlay()));

    /// <summary>The wire that is being followed: marked from end to end.</summary>
    public static readonly DependencyProperty SelectedWireProperty = DependencyProperty.Register(nameof(SelectedWire), typeof(Wire), typeof(DiagramView),
        new FrameworkPropertyMetadata(null, (d, _) => ((DiagramView)d).RedrawMarks()));

    public static readonly DependencyProperty FindTextProperty = DependencyProperty.Register(nameof(FindText), typeof(string), typeof(DiagramView),
        new FrameworkPropertyMetadata("", (d, _) => ((DiagramView)d).UpdateMatches(show: true)));

    public static readonly DependencyProperty ShowWireColoursProperty = DependencyProperty.Register(nameof(ShowWireColours), typeof(bool), typeof(DiagramView),
        new FrameworkPropertyMetadata(true, (d, _) => ((DiagramView)d).RedrawMarks()));

    /// <summary>Draw the wires themselves in their colours.</summary>
    public static readonly DependencyProperty PaintWiresProperty = DependencyProperty.Register(nameof(PaintWires), typeof(bool), typeof(DiagramView),
        new FrameworkPropertyMetadata(true, (d, _) => ((DiagramView)d).Redraw()));

    /// <summary>White paper in the dark theme too.</summary>
    public static readonly DependencyProperty AlwaysLightProperty = DependencyProperty.Register(nameof(AlwaysLight), typeof(bool), typeof(DiagramView),
        new FrameworkPropertyMetadata(false, (d, _) => ((DiagramView)d).Redraw()));

    static readonly DependencyPropertyKey MatchTextPropertyKey = DependencyProperty.RegisterReadOnly(nameof(MatchText), typeof(string), typeof(DiagramView),
        new PropertyMetadata(""));

    public static readonly DependencyProperty MatchTextProperty = MatchTextPropertyKey.DependencyProperty;

    static readonly Brush MatchBrush = Frozen(Color.FromArgb(0x70, 0xFF, 0xD0, 0x00));
    static readonly Brush CurrentMatchBrush = Frozen(Color.FromArgb(0xB0, 0xFF, 0x98, 0x00));

    readonly ToolTip tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };
    IReadOnlyList<DiagramSpot> spots = [];
    IReadOnlyList<WireMark> wires = [];
    List<DiagramSpot> matches = [];
    int match;
    DiagramSpot? hover;
    Wire? hoverWire;

    public DiagramView()
    {
        tip.PlacementTarget = this;
        Unloaded += (_, _) => tip.IsOpen = false;
    }

    public event EventHandler<CodeClickedEventArgs>? CodeClicked;

    public event EventHandler<WireClickedEventArgs>? WireClicked;

    public Diagram? Diagram
    {
        get => (Diagram?)GetValue(DiagramProperty);
        set => SetValue(DiagramProperty, value);
    }

    public string? SelectedCode
    {
        get => (string?)GetValue(SelectedCodeProperty);
        set => SetValue(SelectedCodeProperty, value);
    }

    public Wire? SelectedWire
    {
        get => (Wire?)GetValue(SelectedWireProperty);
        set => SetValue(SelectedWireProperty, value);
    }

    public string FindText
    {
        get => (string)GetValue(FindTextProperty);
        set => SetValue(FindTextProperty, value);
    }

    public bool ShowWireColours
    {
        get => (bool)GetValue(ShowWireColoursProperty);
        set => SetValue(ShowWireColoursProperty, value);
    }

    public bool PaintWires
    {
        get => (bool)GetValue(PaintWiresProperty);
        set => SetValue(PaintWiresProperty, value);
    }

    public bool AlwaysLight
    {
        get => (bool)GetValue(AlwaysLightProperty);
        set => SetValue(AlwaysLightProperty, value);
    }

    /// <summary>"2 / 5" while a text is being looked for.</summary>
    public string MatchText
    {
        get => (string)GetValue(MatchTextProperty);
        private set => SetValue(MatchTextPropertyKey, value);
    }

    protected override object? Source => Diagram;

    protected override Rect Extent => Diagram is { } d ? DiagramRenderer.AreaOf(d) : Rect.Empty;

    protected override Cursor IdleCursor => hover?.Code == null && hoverWire == null ? Cursors.Arrow : Cursors.Hand;

    static Color Accent(bool dark) => dark ? Color.FromRgb(0x6C, 0xB8, 0xFF) : Color.FromRgb(0x00, 0x5F, 0xB8);

    protected override Brush Paper => Diagram == null ? base.Paper : IsDarkTheme && !AlwaysLight ? Frozen(DiagramRenderer.DarkPaper) : Brushes.White;

    protected override void Draw(DrawingContext dc)
    {
        bool dark = IsDarkTheme && !AlwaysLight;
        (var drawing, spots, wires) = DiagramRenderer.Render(Diagram!, dark, Accent(dark), PaintWires);
        hover = null;
        hoverWire = null;
        UpdateMatches(show: false);
        dc.DrawDrawing(drawing);
        InvalidateVisual();
    }

    protected override void DrawMarks(DrawingContext dc)
    {
        if (SelectedWire != null)
            DrawWire(dc, SelectedWire, 0x90);
        if (ShowWireColours)
            DiagramRenderer.DrawWires(dc, wires, Zoom);
    }

    /// <summary>
    /// Over the wire itself, and at least so wide that it can be seen when the whole diagram is in the window. A wire that has
    /// its own colour is marked on both sides instead, so that the colour can still be seen.
    /// </summary>
    void DrawWire(DrawingContext dc, Wire wire, byte strength)
    {
        var accent = Accent(IsDarkTheme && !AlwaysLight);
        var pen = new Pen(Frozen(Color.FromArgb(strength, accent.R, accent.G, accent.B)), Math.Max(WireMap.Of(Diagram!).Unit * 0.8, 5 / Zoom))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();
        // All in one go: where pieces meet, the colour must not get stronger
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            foreach (var line in wire.Lines)
            {
                path.BeginFigure(new Point(line.From.X, line.From.Y), false, false);
                path.LineTo(new Point(line.To.X, line.To.Y), true, false);
            }
        }
        geometry.Freeze();
        if (PaintWires && WireMap.Of(Diagram!).Pieces is [var piece, ..])
        {
            double inside = piece.Width * DiagramRenderer.PaintedWidth * 1.1;
            var outer = new Pen(Brushes.Black, inside + 2 * Math.Max(piece.Width * 0.7, 3 / Zoom)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var sides = Geometry.Combine(geometry.GetWidenedPathGeometry(outer), geometry.GetWidenedPathGeometry(new Pen(Brushes.Black, inside)), GeometryCombineMode.Exclude, null);
            dc.DrawGeometry(Frozen(Color.FromArgb((byte)(strength * 3 / 2), accent.R, accent.G, accent.B)), null, sides);
            return;
        }
        dc.DrawGeometry(null, pen, geometry);
    }

    /// <summary>The wire under the mouse, or beside the label under the mouse.</summary>
    Wire? WireAt(Point p)
    {
        if (Diagram == null)
            return null;
        var map = WireMap.Of(Diagram);
        if (map.WireAt(p.X, p.Y, Math.Max(map.Unit * 0.4, 6 / Zoom)) is { } wire)
            return wire;
        return spots.LastOrDefault(s => s.Code == null && !Diagram.IsBusDiagram && s.Bounds.Contains(p) && WireColours.Parse(s.Text) != null) is { } label
            ? map.WireAt(label.Bounds.Left, label.Bounds.Top + label.Bounds.Height / 2, map.Unit * 1.5) : null;
    }

    /// <summary>Moves the diagram when a place of it is not in sight.</summary>
    public void ShowPlace(DiagramPoint place)
    {
        if (!VisiblePart.Contains(new Point(place.X, place.Y)))
            BringIntoView(new Rect(place.X, place.Y, 0, 0), Zoom);
    }

    protected override void DrawOverlay(DrawingContext dc)
    {
        var accent = Accent(IsDarkTheme && !AlwaysLight);
        if (hoverWire != null && hoverWire != SelectedWire)
            DrawWire(dc, hoverWire, 0x48);
        if (SelectedCode != null)
        {
            foreach (var spot in spots.Where(s => s.Code == SelectedCode))
                Frame(spot, 0x38, 0xC0);
        }
        if (hover?.Code != null && hover.Code != SelectedCode)
            Frame(hover, 0x22, 0x80);
        for (int i = 0; i < matches.Count; i++)
            dc.DrawRoundedRectangle(i == match ? CurrentMatchBrush : MatchBrush, null, Around(matches[i]), 4, 4);

        void Frame(DiagramSpot spot, byte fill, byte line)
        {
            var area = Around(spot);
            double radius = area.Height * 0.15;
            dc.DrawRoundedRectangle(Frozen(Color.FromArgb(fill, accent.R, accent.G, accent.B)),
                new Pen(Frozen(Color.FromArgb(line, accent.R, accent.G, accent.B)), area.Height * 0.05), area, radius, radius);
        }
    }

    static Rect Around(DiagramSpot spot) => Rect.Inflate(spot.Bounds, spot.Bounds.Height * 0.25, spot.Bounds.Height * 0.08);

    static SolidColorBrush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }

    protected override void OnHover(Point? position)
    {
        var spot = position is { } p ? spots.LastOrDefault(s => Around(s).Contains(p)) : null;
        var wire = position is { } at && spot?.Code == null ? WireAt(at) : null;
        if (spot == hover && wire == hoverWire)
            return;
        bool sameSpot = spot == hover;
        hover = spot;
        hoverWire = wire;
        RedrawOverlay();
        if (sameSpot)
            return;
        // Wire labels are abbreviations of German colour names: say what they mean
        tip.IsOpen = false;
        if (spot is { Code: null } && Diagram is { IsBusDiagram: false } && WireColours.Parse(spot.Text) is { } colours)
        {
            tip.Content = $"{spot.Text}: " + string.Join(" / ", colours.Select(c => Loc.T("Wire." + c.Code)));
            tip.IsOpen = true;
        }
    }

    protected override void OnClick(Point position, MouseButton button)
    {
        if (spots.LastOrDefault(s => s.Code != null && Around(s).Contains(position)) is { Code: { } code })
            CodeClicked?.Invoke(this, new CodeClickedEventArgs(code, button == MouseButton.Middle || Keyboard.Modifiers == ModifierKeys.Control));
        else if (button == MouseButton.Left && WireAt(position) is { } wire)
            WireClicked?.Invoke(this, new WireClickedEventArgs(wire));
    }

    void UpdateMatches(bool show)
    {
        string text = FindText?.Trim() ?? "";
        matches = text.Length == 0 ? [] : Containing(text);
        // "fuel pump relay" is not always in one line: then each of the words counts
        if (matches.Count == 0)
            matches = spots.Where(s => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => w.Length > 1 && s.Text.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        match = 0;
        MatchText = text.Length == 0 ? "" : matches.Count == 0 ? "0" : $"1 / {matches.Count}";
        if (!show)
            return;
        RedrawOverlay();
        ShowMatch();

        List<DiagramSpot> Containing(string part) => spots.Where(s => s.Text.Contains(part, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Goes to the next (or with -1 the previous) place where the text was found.</summary>
    public void NextMatch(int step = 1)
    {
        if (matches.Count == 0)
            return;
        match = (match + step + matches.Count) % matches.Count;
        MatchText = $"{match + 1} / {matches.Count}";
        RedrawOverlay();
        ShowMatch();
    }

    void ShowMatch()
    {
        if (matches.Count > 0)
            BringIntoView(matches[match].Bounds, 14 / Math.Max(matches[match].Bounds.Height, 1));
    }
}
