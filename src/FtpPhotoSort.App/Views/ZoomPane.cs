using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FtpPhotoSort.Shared;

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
        nameof(Center), typeof(ZoomPoint), typeof(ZoomPane), new FrameworkPropertyMetadata(ZoomPoint.Middle, TwoWay));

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
    public ZoomPoint Center { get => (ZoomPoint)GetValue(CenterProperty); set => SetValue(CenterProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        // An invisible background so clicks beside the photo are still received.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Source is { } source && ImageRect() is { } r) dc.DrawImage((BitmapSource)source.Bitmap, new Rect(r.X, r.Y, r.Width, r.Height));
    }

    private ZoomRect? ImageRect()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        return ZoomMath.ImageRect(Source, ActualWidth, ActualHeight, IsZoomed, Center, dpi.DpiScaleX, dpi.DpiScaleY);
    }

    private void Pan(Vector delta)
    {
        if (ImageRect() is { } rect)
            SetCurrentValue(CenterProperty, ZoomMath.Pan(Center, rect, delta.X, delta.Y, ActualWidth, ActualHeight));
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

        if (!IsZoomed && ImageRect() is { } rect)
        {
            var p = e.GetPosition(this);
            SetCurrentValue(CenterProperty, ZoomMath.SpotAt(rect, p.X, p.Y));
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
