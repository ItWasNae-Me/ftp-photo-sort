using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FtpPhotoSort.Shared;

namespace FtpPhotoSort.Linux.Views;

/// <summary>
/// Shows a photo fitted to the pane or at 100%, where one photo pixel is exactly one screen pixel.
/// Click to zoom to a spot, drag to move. Panes that bind the same <see cref="IsZoomed"/> and
/// <see cref="Center"/> stay in step, which is how Compare lines up two photos.
/// </summary>
public sealed class ZoomPane : Control
{
    private const double DragDistance = 4;
    private const double WheelStep = 120; // one notch moves as far as it does on Windows

    public static readonly StyledProperty<LoadedImage?> SourceProperty = AvaloniaProperty.Register<ZoomPane, LoadedImage?>(nameof(Source));
    public static readonly StyledProperty<bool> IsZoomedProperty =
        AvaloniaProperty.Register<ZoomPane, bool>(nameof(IsZoomed), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<ZoomPoint> CenterProperty =
        AvaloniaProperty.Register<ZoomPane, ZoomPoint>(nameof(Center), ZoomPoint.Middle, defaultBindingMode: BindingMode.TwoWay);

    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);
    private static readonly Cursor MoveCursor = new(StandardCursorType.SizeAll);

    private Point? _pressed;
    private Point _last;
    private bool _dragged;

    static ZoomPane() => AffectsRender<ZoomPane>(SourceProperty, IsZoomedProperty, CenterProperty);

    public ZoomPane()
    {
        ClipToBounds = true;
        Cursor = HandCursor;
    }

    public LoadedImage? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public bool IsZoomed { get => GetValue(IsZoomedProperty); set => SetValue(IsZoomedProperty, value); }

    /// <summary>The spot in the middle of the pane when zoomed, as a fraction of the photo (0..1 each way).</summary>
    public ZoomPoint Center { get => GetValue(CenterProperty); set => SetValue(CenterProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsZoomedProperty) Cursor = IsZoomed ? MoveCursor : HandCursor;
    }

    public override void Render(DrawingContext context)
    {
        // An invisible background so clicks beside the photo are still received.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Source is not { } source || ImageRect() is not { } r) return;
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            context.DrawImage((Bitmap)source.Bitmap, new Rect(r.X, r.Y, r.Width, r.Height));
    }

    private ZoomRect? ImageRect()
    {
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        return ZoomMath.ImageRect(Source, Bounds.Width, Bounds.Height, IsZoomed, Center, scale, scale);
    }

    private void Pan(double dx, double dy)
    {
        if (ImageRect() is { } rect)
            SetCurrentValue(CenterProperty, ZoomMath.Pan(Center, rect, dx, dy, Bounds.Width, Bounds.Height));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressed = _last = e.GetPosition(this);
        _dragged = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_pressed is not { } start || !IsZoomed) return;
        var now = e.GetPosition(this);
        if (!_dragged && Math.Abs(now.X - start.X) < DragDistance && Math.Abs(now.Y - start.Y) < DragDistance) return;
        _dragged = true;
        Pan(now.X - _last.X, now.Y - _last.Y);
        _last = now;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        bool click = _pressed is not null && !_dragged;
        _pressed = null;
        e.Pointer.Capture(null);
        if (!click) return;

        if (!IsZoomed && ImageRect() is { } rect)
        {
            var p = e.GetPosition(this);
            SetCurrentValue(CenterProperty, ZoomMath.SpotAt(rect, p.X, p.Y));
        }
        SetCurrentValue(IsZoomedProperty, !IsZoomed);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _pressed = null;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!IsZoomed) return;
        // Shift scrolls sideways; touchpads also send sideways movement of their own.
        var (dx, dy) = (e.Delta.X, e.Delta.Y);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && dx == 0) (dx, dy) = (dy, 0);
        Pan(dx * WheelStep, dy * WheelStep);
        e.Handled = true;
    }
}
