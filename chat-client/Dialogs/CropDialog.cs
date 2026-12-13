using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AiChatClient.Dialogs;

/// <summary>
/// 头像裁剪：圆形视窗，拖动移动、滚轮缩放，确定后输出 256×256 的 PNG（圆外透明）。
/// </summary>
public partial class CropDialog : Window
{
    private const int OutputSize = 256;

    private readonly BitmapSource _source;
    private Point _dragStart;
    private bool _dragging;

    public byte[]? Result { get; private set; }

    public CropDialog(string path)
    {
        InitializeComponent();

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(path);
        bmp.EndInit();

        _source = bmp;
        PreviewImage.Source = bmp;

        // 让短边先铺满圆
        var fit = 300.0 / Math.Min(bmp.PixelWidth, bmp.PixelHeight);
        ImageScale.ScaleX = fit;
        ImageScale.ScaleY = fit;

        Loaded += (_, _) => CenterImage();
    }

    private void CenterImage()
    {
        ImageOffset.X = (300 - _source.PixelWidth * ImageScale.ScaleX) / 2;
        ImageOffset.Y = (300 - _source.PixelHeight * ImageScale.ScaleY) / 2;
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e) => DragMove();

    private void Image_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragging = true;
        _dragStart = e.GetPosition(Viewport);
        PreviewImage.CaptureMouse();
    }

    private void Image_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dragging = false;
        PreviewImage.ReleaseMouseCapture();
    }

    private void Image_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var now = e.GetPosition(Viewport);
        ImageOffset.X += now.X - _dragStart.X;
        ImageOffset.Y += now.Y - _dragStart.Y;
        _dragStart = now;
    }

    private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var factor = e.Delta > 0 ? 1.1 : 1 / 1.1;
        var next = Math.Clamp(ImageScale.ScaleX * factor, 0.1, 8);

        // 以圆心为基准缩放，避免图跑掉
        var center = new Point(150, 150);
        var imagePoint = new Point(
            (center.X - ImageOffset.X) / ImageScale.ScaleX,
            (center.Y - ImageOffset.Y) / ImageScale.ScaleY);

        ImageScale.ScaleX = next;
        ImageScale.ScaleY = next;

        ImageOffset.X = center.X - imagePoint.X * next;
        ImageOffset.Y = center.Y - imagePoint.Y * next;

        e.Handled = true;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Viewport.UpdateLayout();

        var rtb = new RenderTargetBitmap(300, 300, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(Viewport);

        // 缩到 256×256
        var scale = OutputSize / 300.0;
        var transformed = new TransformedBitmap(
            rtb,
            new ScaleTransform(scale, scale));

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(transformed));

        using var ms = new MemoryStream();
        encoder.Save(ms);
        Result = ms.ToArray();

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
