using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace WatermarkRemover.App;

/// <summary>
/// Zoomable crop picker: the page is shown through the same <see cref="Controls.ImageSurface"/>
/// as the viewer, and the user drags a rectangle over it. The result is normalised (0–1) so the
/// caller can crop the full-resolution render rather than the on-screen preview.
/// </summary>
public partial class CropPageDialog : Window
{
    private readonly Canvas _canvas = new() { Background = Brushes.Transparent };
    private readonly Rectangle _selection = new()
    {
        Stroke = new SolidColorBrush(Color.FromRgb(0x4F, 0xA3, 0xFF)),
        StrokeThickness = 2,
        Fill = new SolidColorBrush(Color.FromArgb(40, 0x4F, 0xA3, 0xFF)),
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };

    private Point _origin;
    private bool _dragging;

    public CropPageDialog(ImageSource page)
    {
        InitializeComponent();
        Surface.Source = page;
        _canvas.Children.Add(_selection);
        _canvas.MouseLeftButtonDown += OnMouseDown;
        _canvas.MouseMove += OnMouseMove;
        _canvas.MouseLeftButtonUp += OnMouseUp;
        Surface.Overlay = _canvas;
        Surface.OverlayInteractive = true;
        Loaded += (_, _) => Surface.Fit();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) DialogResult = false;
        };
    }

    /// <summary>The chosen region as fractions of the page, or null when cancelled.</summary>
    public Rect? SelectedNormalizedRect { get; private set; }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        _origin = e.GetPosition(_canvas);
        _dragging = true;
        _selection.Visibility = Visibility.Visible;
        Canvas.SetLeft(_selection, _origin.X);
        Canvas.SetTop(_selection, _origin.Y);
        _selection.Width = 0;
        _selection.Height = 0;
        _canvas.CaptureMouse();
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        Point current = e.GetPosition(_canvas);
        Canvas.SetLeft(_selection, Math.Min(_origin.X, current.X));
        Canvas.SetTop(_selection, Math.Min(_origin.Y, current.Y));
        _selection.Width = Math.Abs(current.X - _origin.X);
        _selection.Height = Math.Abs(current.Y - _origin.Y);
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        _canvas.ReleaseMouseCapture();
        ApplyButton.IsEnabled = _selection.Width >= 8 && _selection.Height >= 8;
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (Surface.Source is not BitmapSource bitmap) return;

        double x = Canvas.GetLeft(_selection);
        double y = Canvas.GetTop(_selection);
        Point first = Surface.PlaneToPixel(new Point(x, y));
        Point second = Surface.PlaneToPixel(
            new Point(x + _selection.Width, y + _selection.Height));

        double imageWidth = bitmap.PixelWidth;
        double imageHeight = bitmap.PixelHeight;
        double left = Math.Clamp(Math.Min(first.X, second.X) / imageWidth, 0, 1);
        double right = Math.Clamp(Math.Max(first.X, second.X) / imageWidth, 0, 1);
        double top = Math.Clamp(Math.Min(first.Y, second.Y) / imageHeight, 0, 1);
        double bottom = Math.Clamp(Math.Max(first.Y, second.Y) / imageHeight, 0, 1);
        if (right - left < 0.01 || bottom - top < 0.01) return;

        SelectedNormalizedRect = new Rect(left, top, right - left, bottom - top);
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
