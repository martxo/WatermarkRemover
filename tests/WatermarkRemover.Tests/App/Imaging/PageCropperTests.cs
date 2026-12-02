using System.Windows;
using SkiaSharp;
using WatermarkRemover.App.Imaging;

namespace WatermarkRemover.Tests.App;

/// <summary>Manual crop keeps the A4 sheet: only the selected part of the picture survives,
/// in its original position and at its original scale; everything else turns white.</summary>
public class PageCropperTests
{
    private static byte[] Image(int width, int height)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(
            width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColors.Blue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKBitmap Decode(byte[] jpeg)
    {
        SKBitmap bitmap = SKBitmap.Decode(jpeg);
        Assert.NotNull(bitmap);
        return bitmap;
    }

    private static bool IsBlue(SKColor color) => color.Blue > 180 && color.Red < 90;

    private static bool IsWhite(SKColor color) =>
        color.Red > 235 && color.Green > 235 && color.Blue > 235;

    [Fact]
    public void The_cropped_picture_stays_on_an_a4_sheet_in_its_original_place()
    {
        byte[] jpeg = PageCropper.CropToA4Jpeg(
            Image(1000, 2000), new Rect(0.25, 0.1, 0.5, 0.8));

        using SKBitmap page = Decode(jpeg);
        Assert.Equal(2480, page.Width);
        Assert.Equal(3508, page.Height);

        // Selection x 0.25–0.75, y 0.1–0.9 → pixels 620–1860 / 351–3157.
        Assert.True(IsBlue(page.GetPixel(1240, 1700)), "cropped picture missing");
        Assert.True(IsWhite(page.GetPixel(100, 100)), "outside must be white");
        Assert.True(IsWhite(page.GetPixel(2300, 1700)), "right margin must be white");
        Assert.True(IsWhite(page.GetPixel(1240, 100)), "top margin must be white");
    }

    [Fact]
    public void A_rectangle_hanging_off_the_page_is_clamped()
    {
        byte[] jpeg = PageCropper.CropToA4Jpeg(
            Image(1000, 2000), new Rect(-0.5, -0.5, 0.75, 0.75));

        using SKBitmap page = Decode(jpeg);
        Assert.Equal(2480, page.Width);
        Assert.Equal(3508, page.Height);
        Assert.True(IsBlue(page.GetPixel(300, 400)), "clamped picture missing");
        Assert.True(IsWhite(page.GetPixel(1000, 1000)), "outside must be white");
    }

    [Fact]
    public void A_too_small_rectangle_is_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            PageCropper.CropToA4Jpeg(Image(1000, 2000), new Rect(0.5, 0.5, 0.001, 0.001)));
    }
}
