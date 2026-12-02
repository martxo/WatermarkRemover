using System.Windows;
using SkiaSharp;

namespace WatermarkRemover.App.Imaging;

/// <summary>
/// Crops the picture inside a PDF page while keeping the sheet A4, the way WPS crops an image:
/// the selected region stays where it was, at its original scale, and everything outside it
/// turns white. The rectangle is normalised (0–1) so it is independent of the zoom level.
/// </summary>
public static class PageCropper
{
    private const int A4WidthPx = 2480;
    private const int A4HeightPx = 3508;
    private const int JpegQuality = 92;
    private const double MinimumExtent = 0.005;

    public static byte[] CropToA4Jpeg(byte[] renderedImage, Rect normalized)
    {
        ArgumentNullException.ThrowIfNull(renderedImage);

        double left = Math.Clamp(Math.Min(normalized.Left, normalized.Right), 0, 1);
        double right = Math.Clamp(Math.Max(normalized.Left, normalized.Right), 0, 1);
        double top = Math.Clamp(Math.Min(normalized.Top, normalized.Bottom), 0, 1);
        double bottom = Math.Clamp(Math.Max(normalized.Top, normalized.Bottom), 0, 1);
        if (right - left < MinimumExtent || bottom - top < MinimumExtent)
        {
            throw new ArgumentException("裁剪区域太小", nameof(normalized));
        }

        using SKBitmap source = SKBitmap.Decode(renderedImage)
            ?? throw new InvalidOperationException("页面图片无法解码");

        int x = Math.Clamp((int)Math.Round(left * source.Width), 0, source.Width - 1);
        int y = Math.Clamp((int)Math.Round(top * source.Height), 0, source.Height - 1);
        int width = Math.Clamp(
            (int)Math.Round((right - left) * source.Width), 1, source.Width - x);
        int height = Math.Clamp(
            (int)Math.Round((bottom - top) * source.Height), 1, source.Height - y);

        // Same position and scale on the A4 canvas: the paper size never changes, and the
        // cropped picture keeps its true physical size for printing.
        int destinationLeft = (int)Math.Round(left * A4WidthPx);
        int destinationTop = (int)Math.Round(top * A4HeightPx);
        int destinationWidth = Math.Max(
            1, (int)Math.Round((right - left) * A4WidthPx));
        int destinationHeight = Math.Max(
            1, (int)Math.Round((bottom - top) * A4HeightPx));

        using var canvasBitmap = new SKBitmap(new SKImageInfo(
            A4WidthPx, A4HeightPx, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(canvasBitmap))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(
                source,
                new SKRect(x, y, x + width, y + height),
                new SKRect(
                    destinationLeft,
                    destinationTop,
                    destinationLeft + destinationWidth,
                    destinationTop + destinationHeight));
        }

        using SKImage image = SKImage.FromBitmap(canvasBitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        return data.ToArray();
    }
}
