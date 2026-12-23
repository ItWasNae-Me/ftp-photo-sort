using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using FtpPhotoSort.App.Services;

namespace FtpPhotoSort.App.Views;

/// <summary>
/// Shows a photo fitted to the pane or at 100%, where one photo pixel is exactly one screen pixel.
/// Click to zoom to a spot, drag to move. Panes that bind the same <see cref="IsZoomed"/> and
/// <see cref="Center"/> stay in step, which is how Compare lines up two photos.
/// </summary>
public sealed class ZoomPane : FrameworkElement
{
    private const FrameworkPropertyMetadataOptions Render = FrameworkPropertyMetadataOptions.AffectsRender;
    private const FrameworkPropertyMetadataOptions TwoWay = Render | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault;

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(LoadedImage), typeof(ZoomPane), new FrameworkPropertyMetadata(null, Render));

    public static readonly DependencyProperty IsZoomedProperty = DependencyProperty.Register(
        nameof(IsZoomed), typeof(bool), typeof(ZoomPane), new FrameworkPropertyMetadata(false, TwoWay,
            (d, e) => ((ZoomPane)d).Cursor = (bool)e.NewValue ? Cursors.ScrollAll : Cursors.Hand));

    public static readonly DependencyProperty CenterProperty = DependencyProperty.Register(
        nameof(Center), typeof(Point), typeof(ZoomPane), new FrameworkPropertyMetadata(new Point(0.5, 0.5), TwoWay));

    private Point? _pressed;
    private Point _last;
    private bool _dragged;

    public ZoomPane()
    {
        ClipToBounds = true;
        Cursor = Cursors.Hand;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public LoadedImage? Source { get => (LoadedImage?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public bool IsZoomed { get => (bool)GetValue(IsZoomedProperty); set => SetValue(IsZoomedProperty, value); }

    /// <summary>The spot in the middle of the pane when zoomed, as a fraction of the photo (0..1 each way).</summary>
    public Point Center { get => (Point)GetValue(CenterProperty); set => SetValue(CenterProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        // An invisible background so clicks beside the photo are still received.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Source is { } source && ImageRect() is { IsEmpty: false } rect) dc.DrawImage(source.Bitmap, rect);
    }

    /// <summary>Where the whole photo sits relative to the pane (larger than the pane when zoomed).</summary>
    private Rect ImageRect()
    {
        if (Source is not { } s || ActualWidth <= 0 || ActualHeight <= 0) return Rect.Empty;
        if (!IsZoomed)
        {
            double scale = Math.Min(ActualWidth / s.FullWidth, ActualHeight / s.FullHeight);
            double fw = s.FullWidth * scale, fh = s.FullHeight * scale;
            return new Rect((ActualWidth - fw) / 2, (ActualHeight - fh) / 2, fw, fh);
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        double w = s.FullWidth / dpi.DpiScaleX, h = s.FullHeight / dpi.DpiScaleY;
        return new Rect(Offset(Center.X, w, ActualWidth, dpi.DpiScaleX), Offset(Center.Y, h, ActualHeight, dpi.DpiScaleY), w, h);
    }

    private static double Offset(double center, double size, double pane, double dpiScale)
    {
        double offset = size <= pane ? (pane - size) / 2 : Math.Clamp(pane / 2 - center * size, pane - size, 0);
        return Math.Round(offset * dpiScale) / dpiScale; // whole screen pixels, otherwise 100% would look soft
    }

    private void Pan(Vector delta)
    {
        var rect = ImageRect();
        if (rect.IsEmpty) return;
        SetCurrentValue(CenterProperty, new Point(
            Clamp(Center.X, delta.X, rect.Width, ActualWidth),
            Clamp(Center.Y, delta.Y, rect.Height, ActualHeight)));

        static double Clamp(double center, double delta, double size, double pane)
        {
            if (size <= pane) return center;
            double half = pane / 2 / size;
            return Math.Clamp(Math.Clamp(center, half, 1 - half) - delta / size, half, 1 - half);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _pressed = _last = e.GetPosition(this);
        _dragged = false;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed is not { } start || !IsZoomed) return;
        var now = e.GetPosition(this);
        if (!_dragged && Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
                      && Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragged = true;
        Pan(now - _last);
        _last = now;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        bool click = _pressed is not null && !_dragged;
        _pressed = null;
        ReleaseMouseCapture();
        if (!click) return;

        if (!IsZoomed && ImageRect() is { IsEmpty: false } rect)
        {
            var p = e.GetPosition(this);
            SetCurrentValue(CenterProperty, new Point(
                Math.Clamp((p.X - rect.X) / rect.Width, 0, 1), Math.Clamp((p.Y - rect.Y) / rect.Height, 0, 1)));
        }
        SetCurrentValue(IsZoomedProperty, !IsZoomed);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _pressed = null;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!IsZoomed) return;
        Pan(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? new Vector(e.Delta, 0) : new Vector(0, e.Delta));
        e.Handled = true;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
    }
}
