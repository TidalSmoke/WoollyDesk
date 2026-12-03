using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;
using Pen = System.Windows.Media.Pen;
using Color = System.Windows.Media.Color;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace WoollyDesk.App.Controls;

/// <summary>
/// 手绘画笔蒙版控件：显示标准化底图与当前擦除结果，编辑结果只保存在内存蒙版中，
/// 由 ViewModel 调用草稿服务落盘。左下角棋盘格表示透明区域。
/// </summary>
public sealed class BrushMaskPad : FrameworkElement
{
    public static readonly DependencyProperty BaseImageProperty = DependencyProperty.Register(
        nameof(BaseImage),
        typeof(ImageSource),
        typeof(BrushMaskPad),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnBaseImageChanged));

    public static readonly DependencyProperty IsEraseModeProperty = DependencyProperty.Register(
        nameof(IsEraseMode),
        typeof(bool),
        typeof(BrushMaskPad),
        new FrameworkPropertyMetadata(true));

    public static readonly DependencyProperty BrushSizeProperty = DependencyProperty.Register(
        nameof(BrushSize),
        typeof(double),
        typeof(BrushMaskPad),
        new FrameworkPropertyMetadata(64.0));

    public static readonly DependencyProperty BrushSoftnessProperty = DependencyProperty.Register(
        nameof(BrushSoftness),
        typeof(double),
        typeof(BrushMaskPad),
        new FrameworkPropertyMetadata(60.0));

    private static readonly Brush CheckerBrush = CreateCheckerBrush();

    private BitmapSource? _baseBitmap;
    private byte[]? _basePixels;
    private byte[]? _mask;
    private WriteableBitmap? _composite;
    private int _width;
    private int _height;
    private bool _isDrawing;
    private int _lastX = -1;
    private int _lastY = -1;
    private Point _cursor;
    private bool _hasCursor;

    static BrushMaskPad()
    {
        FocusableProperty.OverrideMetadata(typeof(BrushMaskPad), new FrameworkPropertyMetadata(true));
    }

    public event EventHandler? MaskChanged;

    public ImageSource? BaseImage
    {
        get => (ImageSource?)GetValue(BaseImageProperty);
        set => SetValue(BaseImageProperty, value);
    }

    public bool IsEraseMode
    {
        get => (bool)GetValue(IsEraseModeProperty);
        set => SetValue(IsEraseModeProperty, value);
    }

    public double BrushSize
    {
        get => (double)GetValue(BrushSizeProperty);
        set => SetValue(BrushSizeProperty, value);
    }

    public double BrushSoftness
    {
        get => (double)GetValue(BrushSoftnessProperty);
        set => SetValue(BrushSoftnessProperty, value);
    }

    public int MaskWidth => _width;

    public int MaskHeight => _height;

    public byte[]? GetMask() => _mask is null ? null : [.. _mask];

    public void LoadMask(byte[]? mask)
    {
        if (_mask is null || mask is null || mask.Length != _mask.Length)
        {
            return;
        }

        Buffer.BlockCopy(mask, 0, _mask, 0, mask.Length);
        RebuildComposite();
        InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new BrushMaskPadAutomationPeer(this);

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var bounds = new Rect(RenderSize);
        drawingContext.DrawRectangle(CheckerBrush, null, bounds);

        if (_composite is null || _width == 0 || _height == 0)
        {
            return;
        }

        var rect = ImageRect();
        drawingContext.DrawImage(_composite, rect);
        drawingContext.DrawRectangle(
            null,
            new Pen(new SolidColorBrush(Color.FromArgb(60, 120, 120, 120)), 1),
            rect);

        if (_hasCursor && IsMouseOver && rect.Contains(_cursor))
        {
            var scale = rect.Width / _width;
            var radius = Math.Max(2.0, BrushSize * scale / 2);
            var color = IsEraseMode ? Color.FromArgb(220, 201, 105, 105) : Color.FromArgb(220, 91, 141, 120);
            drawingContext.DrawEllipse(
                null,
                new Pen(new SolidColorBrush(color), 1.5),
                _cursor,
                radius,
                radius);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_mask is null)
        {
            return;
        }

        Focus();
        CaptureMouse();
        _isDrawing = true;
        var point = ToCanvas(e.GetPosition(this));
        if (point is { } canvas)
        {
            _lastX = canvas.X;
            _lastY = canvas.Y;
            Dab(canvas.X, canvas.Y);
        }

        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _cursor = e.GetPosition(this);
        _hasCursor = true;

        if (_isDrawing && _mask is not null)
        {
            var point = ToCanvas(_cursor);
            if (point is { } canvas)
            {
                if (_lastX >= 0 && _lastY >= 0)
                {
                    StrokeLine(_lastX, _lastY, canvas.X, canvas.Y);
                }
                else
                {
                    Dab(canvas.X, canvas.Y);
                }

                _lastX = canvas.X;
                _lastY = canvas.Y;
            }
            else
            {
                _lastX = -1;
                _lastY = -1;
            }
        }

        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_isDrawing)
        {
            return;
        }

        _isDrawing = false;
        _lastX = -1;
        _lastY = -1;
        ReleaseMouseCapture();
        MaskChanged?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hasCursor = false;
        InvalidateVisual();
    }

    private static void OnBaseImageChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((BrushMaskPad)d).LoadBase();
    }

    private void LoadBase()
    {
        _baseBitmap = null;
        _basePixels = null;
        _mask = null;
        _composite = null;
        _width = 0;
        _height = 0;
        _lastX = -1;
        _lastY = -1;

        if (BaseImage is not BitmapSource source || source.PixelWidth <= 0 || source.PixelHeight <= 0)
        {
            InvalidateVisual();
            return;
        }

        BitmapSource frame = source;
        if (frame.Format != PixelFormats.Bgra32)
        {
            var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            frame = converted;
        }

        _width = frame.PixelWidth;
        _height = frame.PixelHeight;
        _baseBitmap = frame;
        var stride = _width * 4;
        _basePixels = new byte[checked(stride * _height)];
        frame.CopyPixels(_basePixels, stride, 0);
        _mask = new byte[checked(_width * _height)];
        Array.Fill(_mask, byte.MaxValue);

        _composite = new WriteableBitmap(_width, _height, 96, 96, PixelFormats.Pbgra32, null);
        RebuildComposite();
        InvalidateVisual();
    }

    private void RebuildComposite()
    {
        if (_composite is null || _basePixels is null || _mask is null)
        {
            return;
        }

        var pixels = new byte[checked(_width * _height * 4)];
        for (var index = 0; index < _mask.Length; index++)
        {
            var offset = index * 4;
            var alpha = (_basePixels[offset + 3] * _mask[index] + 127) / 255;
            pixels[offset] = (byte)((_basePixels[offset] * alpha + 127) / 255);
            pixels[offset + 1] = (byte)((_basePixels[offset + 1] * alpha + 127) / 255);
            pixels[offset + 2] = (byte)((_basePixels[offset + 2] * alpha + 127) / 255);
            pixels[offset + 3] = (byte)alpha;
        }

        _composite.WritePixels(
            new Int32Rect(0, 0, _width, _height),
            pixels,
            _width * 4,
            0);
    }

    private void StrokeLine(int x0, int y0, int x1, int y1)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var distance = Math.Sqrt((dx * dx) + (dy * dy));
        var radius = Math.Max(1.0, BrushSize / 2);
        var steps = Math.Max(1, (int)Math.Ceiling(distance / Math.Max(1.0, radius * 0.25)));

        for (var step = 1; step <= steps; step++)
        {
            var t = (double)step / steps;
            Dab(
                (int)Math.Round(x0 + (dx * t)),
                (int)Math.Round(y0 + (dy * t)));
        }
    }

    private void Dab(int centerX, int centerY)
    {
        if (_mask is null || _basePixels is null || _composite is null)
        {
            return;
        }

        var radius = Math.Max(1.0, BrushSize / 2);
        var softness = Math.Clamp(BrushSoftness / 100.0, 0, 1);
        var innerRadius = radius * (1 - softness);
        var target = IsEraseMode ? 0 : 255;
        var left = Math.Max(0, (int)Math.Floor(centerX - radius));
        var top = Math.Max(0, (int)Math.Floor(centerY - radius));
        var right = Math.Min(_width - 1, (int)Math.Ceiling(centerX + radius));
        var bottom = Math.Min(_height - 1, (int)Math.Ceiling(centerY + radius));

        if (left > right || top > bottom)
        {
            return;
        }

        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                var dx = x - centerX;
                var dy = y - centerY;
                var distance = Math.Sqrt((dx * dx) + (dy * dy));
                if (distance > radius)
                {
                    continue;
                }

                double coverage;
                if (distance <= innerRadius || radius <= innerRadius)
                {
                    coverage = 1;
                }
                else
                {
                    var t = (radius - distance) / (radius - innerRadius);
                    coverage = t * t * (3 - (2 * t));
                }

                if (coverage <= 0)
                {
                    continue;
                }

                var index = (y * _width) + x;
                _mask[index] = (byte)Math.Clamp(
                    (int)Math.Round((_mask[index] * (1 - coverage)) + (target * coverage)),
                    0,
                    255);
            }
        }

        UpdateCompositeRect(left, top, right, bottom);
        InvalidateVisual();
    }

    private void UpdateCompositeRect(int left, int top, int right, int bottom)
    {
        if (_composite is null || _basePixels is null || _mask is null)
        {
            return;
        }

        var width = right - left + 1;
        var height = bottom - top + 1;
        var stride = width * 4;
        var pixels = new byte[checked(stride * height)];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var sourceIndex = ((top + y) * _width) + left + x;
                var sourceOffset = sourceIndex * 4;
                var targetOffset = (y * stride) + (x * 4);
                var alpha = (_basePixels[sourceOffset + 3] * _mask[sourceIndex] + 127) / 255;
                pixels[targetOffset] = (byte)((_basePixels[sourceOffset] * alpha + 127) / 255);
                pixels[targetOffset + 1] = (byte)((_basePixels[sourceOffset + 1] * alpha + 127) / 255);
                pixels[targetOffset + 2] = (byte)((_basePixels[sourceOffset + 2] * alpha + 127) / 255);
                pixels[targetOffset + 3] = (byte)alpha;
            }
        }

        _composite.WritePixels(new Int32Rect(left, top, width, height), pixels, stride, 0);
    }

    private (int X, int Y)? ToCanvas(Point point)
    {
        if (_width == 0 || _height == 0)
        {
            return null;
        }

        var rect = ImageRect();
        if (!rect.Contains(point) || rect.Width <= 0)
        {
            return null;
        }

        var x = (int)Math.Floor((point.X - rect.X) / rect.Width * _width);
        var y = (int)Math.Floor((point.Y - rect.Y) / rect.Height * _height);
        return (
            Math.Clamp(x, 0, _width - 1),
            Math.Clamp(y, 0, _height - 1));
    }

    private Rect ImageRect()
    {
        var side = Math.Min(ActualWidth, ActualHeight);
        return new Rect(
            (ActualWidth - side) / 2,
            (ActualHeight - side) / 2,
            side,
            side);
    }

    private static Brush CreateCheckerBrush()
    {
        var group = new DrawingGroup();
        using (var context = group.Open())
        {
            context.DrawRectangle(
                new SolidColorBrush(Color.FromRgb(0xF8, 0xF6, 0xF2)),
                null,
                new Rect(0, 0, 32, 32));
            var dark = new SolidColorBrush(Color.FromRgb(0xE7, 0xE3, 0xDC));
            context.DrawRectangle(dark, null, new Rect(0, 0, 16, 16));
            context.DrawRectangle(dark, null, new Rect(16, 16, 16, 16));
        }

        group.Freeze();
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 32, 32),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None,
        };
        brush.Freeze();
        return brush;
    }

    private sealed class BrushMaskPadAutomationPeer(BrushMaskPad owner)
        : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(BrushMaskPad);

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.Custom;

        protected override string GetNameCore() =>
            string.IsNullOrWhiteSpace(base.GetNameCore()) ? "手绘画笔蒙版" : base.GetNameCore();
    }
}