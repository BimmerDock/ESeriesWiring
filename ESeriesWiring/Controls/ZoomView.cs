using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ESeriesWiring.Controls;

/// <summary>
/// Shows a drawing that can be zoomed with the wheel (at the cursor) and moved by dragging. The drawing is recorded once;
/// moving only changes its transform, so it stays fluid with large diagrams too.
/// </summary>
public abstract class ZoomView : FrameworkElement
{
    /// <summary>How much closer than the whole drawing one can get.</summary>
    const double MostMagnified = 16;
    const double ClickTolerance = 4;

    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(Brush), typeof(ZoomView),
        new FrameworkPropertyMetadata(Brushes.Black, (d, _) => ((ZoomView)d).Redraw()));

    readonly DrawingVisual content = new();
    readonly DrawingVisual marks = new();
    readonly DrawingVisual overlay = new();
    readonly ContainerVisual scene = new();
    readonly MatrixTransform transform = new();
    double marksZoom;
    /// <summary>The whole drawing is shown: it then follows the size of the window.</summary>
    bool fitted = true;
    Point? pressed;
    Matrix pressedMatrix;
    bool dragging;

    protected ZoomView()
    {
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        scene.Transform = transform;
        scene.Children.Add(content);
        scene.Children.Add(marks);
        scene.Children.Add(overlay);
        AddVisualChild(scene);
        // Follows the light / dark theme: a new text colour means everything has to be drawn again
        SetResourceReference(InkProperty, "TextFillColorPrimaryBrush");
    }

    public Brush Ink
    {
        get => (Brush)GetValue(InkProperty);
        set => SetValue(InkProperty, value);
    }

    public bool IsDarkTheme => Ink is SolidColorBrush { Color: var c } && c.R + c.G + c.B > 380;

    /// <summary>What is shown; null when there is nothing.</summary>
    protected abstract object? Source { get; }

    /// <summary>The area of the drawing, in its own units.</summary>
    protected abstract Rect Extent { get; }

    protected abstract void Draw(DrawingContext dc);

    /// <summary>What depends on the zoom; drawn again when it changes.</summary>
    protected virtual void DrawMarks(DrawingContext dc)
    {
    }

    /// <summary>Marks on top of the drawing (hover, selection, search hits); redrawn often, so it has its own layer.</summary>
    protected virtual void DrawOverlay(DrawingContext dc)
    {
    }

    /// <summary>The mouse was clicked (not dragged) at a point of the drawing.</summary>
    protected virtual void OnClick(Point position, MouseButton button)
    {
    }

    protected virtual void OnHover(Point? position)
    {
    }

    protected virtual Cursor IdleCursor => Cursors.Arrow;

    /// <summary>Screen pixels per unit.</summary>
    public double Zoom => transform.Matrix.M11;

    /// <summary>1 is the whole drawing in the window.</summary>
    public double Magnification => Source == null || ActualWidth < 1 || Extent.Width <= 0 ? 1 : Zoom / FitZoom;

    /// <summary>The part of the drawing that is in the window, in the units of the drawing.</summary>
    public Rect VisiblePart
    {
        get
        {
            if (Source == null || ActualWidth < 1 || ActualHeight < 1)
                return Extent;
            var part = new Rect(ToDrawing(new Point(0, 0)), ToDrawing(new Point(ActualWidth, ActualHeight)));
            part.Intersect(Extent);
            return part;
        }
    }

    public event Action? ZoomChanged;

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => scene;

    /// <summary>A new source always begins as a whole, whatever the zoom of the one before.</summary>
    protected void Reload()
    {
        pressed = null;
        dragging = false;
        Redraw();
        Fit();
    }

    protected void Redraw()
    {
        using (var dc = content.RenderOpen())
        {
            if (Source != null)
                Draw(dc);
        }
        RedrawMarks();
        RedrawOverlay();
    }

    protected void RedrawMarks()
    {
        using var dc = marks.RenderOpen();
        marksZoom = Zoom;
        if (Source != null)
            DrawMarks(dc);
    }

    protected void RedrawOverlay()
    {
        using var dc = overlay.RenderOpen();
        if (Source != null)
            DrawOverlay(dc);
    }

    double FitZoom => Math.Min(ActualWidth / Extent.Width, ActualHeight / Extent.Height);

    /// <summary>The whole drawing, centred.</summary>
    public void Fit()
    {
        fitted = true;
        if (Source == null || Extent.IsEmpty || Extent.Width <= 0 || Extent.Height <= 0 || ActualWidth < 1 || ActualHeight < 1)
            return;
        double zoom = FitZoom;
        Set(new Matrix(zoom, 0, 0, zoom, (ActualWidth - Extent.Width * zoom) / 2 - Extent.X * zoom, (ActualHeight - Extent.Height * zoom) / 2 - Extent.Y * zoom), fitted: true);
    }

    public void ZoomIn() => ZoomAt(1.4, new Point(ActualWidth / 2, ActualHeight / 2));

    public void ZoomOut() => ZoomAt(1 / 1.4, new Point(ActualWidth / 2, ActualHeight / 2));

    void ZoomAt(double factor, Point center)
    {
        if (Source == null)
            return;
        double least = FitZoom;
        double target = Math.Clamp(Zoom * factor, least, Math.Max(least * MostMagnified, Zoom));
        // All the way out is the same as "fit": it then also follows the size of the window
        if (target <= least * 1.001)
        {
            Fit();
            return;
        }
        var matrix = transform.Matrix;
        matrix.ScaleAt(target / Zoom, target / Zoom, center.X, center.Y);
        Set(matrix, fitted: false);
    }

    /// <summary>Moves a part of the drawing to the middle, and zooms in when it would be too small to read.</summary>
    protected void BringIntoView(Rect part, double minimumZoom)
    {
        if (Source == null || ActualWidth < 1)
            return;
        double zoom = Math.Max(Zoom, minimumZoom);
        Set(new Matrix(zoom, 0, 0, zoom, ActualWidth / 2 - (part.X + part.Width / 2) * zoom, ActualHeight / 2 - (part.Y + part.Height / 2) * zoom), fitted: false);
    }

    void Set(Matrix matrix, bool fitted)
    {
        transform.Matrix = matrix;
        this.fitted = fitted;
        Limit();
        if (Zoom != marksZoom)
            RedrawMarks();
        ZoomChanged?.Invoke();
    }

    /// <summary>Keeps the drawing in the window: centred where it is smaller, without a gap where it is larger.</summary>
    void Limit()
    {
        var matrix = transform.Matrix;
        double zoom = matrix.M11;
        matrix.OffsetX = Limited(matrix.OffsetX, Extent.X * zoom, Extent.Width * zoom, ActualWidth);
        matrix.OffsetY = Limited(matrix.OffsetY, Extent.Y * zoom, Extent.Height * zoom, ActualHeight);
        transform.Matrix = matrix;

        static double Limited(double offset, double start, double length, double available) =>
            length <= available ? (available - length) / 2 - start : Math.Clamp(offset, available - length - start, -start);
    }

    protected Point ToDrawing(Point screen)
    {
        var inverse = transform.Matrix;
        inverse.Invert();
        return inverse.Transform(screen);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (fitted)
            Fit();
        else if (Source != null)
            Set(transform.Matrix, fitted: false);
    }

    /// <summary>What is behind the drawing. Never null: the empty parts would not receive the mouse.</summary>
    protected virtual Brush Paper => Brushes.Transparent;

    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Paper, null, new Rect(RenderSize));

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ZoomAt(Math.Pow(1.25, e.Delta / 120.0), e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        if (e.ChangedButton is MouseButton.Left && e.ClickCount == 2)
        {
            // Double click: closer, or back to the whole picture
            if (fitted)
                ZoomAt(2.5, e.GetPosition(this));
            else
                Fit();
            e.Handled = true;
        }
        else if (e.ChangedButton is MouseButton.Left or MouseButton.Middle)
        {
            pressed = e.GetPosition(this);
            pressedMatrix = transform.Matrix;
            dragging = false;
            CaptureMouse();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var position = e.GetPosition(this);
        if (pressed is { } start)
        {
            var delta = position - start;
            if (!dragging && delta.Length < ClickTolerance)
                return;
            dragging = true;
            Cursor = Cursors.SizeAll;
            var matrix = pressedMatrix;
            matrix.Translate(delta.X, delta.Y);
            Set(matrix, fitted && Zoom <= FitZoom * 1.001);
            return;
        }
        OnHover(ToDrawing(position));
        Cursor = IdleCursor;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (pressed == null)
            OnHover(null);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (pressed is not { } start || e.ChangedButton is not (MouseButton.Left or MouseButton.Middle))
            return;
        bool click = !dragging;
        pressed = null;
        dragging = false;
        ReleaseMouseCapture();
        Cursor = IdleCursor;
        if (click)
            OnClick(ToDrawing(start), e.ChangedButton);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        pressed = null;
        dragging = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        const double step = 80;
        if (Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Control or ModifierKeys.Shift))
            return;
        switch (e.Key)
        {
            case Key.OemPlus or Key.Add:
                ZoomIn();
                break;
            case Key.OemMinus or Key.Subtract:
                ZoomOut();
                break;
            case Key.D0 or Key.NumPad0 or Key.Home:
                Fit();
                break;
            case Key.Left:
                Move(step, 0);
                break;
            case Key.Right:
                Move(-step, 0);
                break;
            case Key.Up:
                Move(0, step);
                break;
            case Key.Down:
                Move(0, -step);
                break;
            default:
                return;
        }
        e.Handled = true;

        void Move(double x, double y)
        {
            var matrix = transform.Matrix;
            matrix.Translate(x, y);
            Set(matrix, fitted);
        }
    }
}
