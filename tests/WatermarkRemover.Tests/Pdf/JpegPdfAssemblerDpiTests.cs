using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SkiaSharp;
using WatermarkRemover.Pdf;

namespace WatermarkRemover.Tests.Pdf;

public class JpegPdfAssemblerDpiTests
{
    private static byte[] Jpeg(int width, int height)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height));
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    [Fact]
    public void An_explicit_dpi_drives_the_physical_page_size()
    {
        byte[] pdf = JpegPdfAssembler.Build("裁剪页", new[] { Jpeg(1000, 2000) }, 200);

        using var stream = new MemoryStream(pdf);
        using var document = PdfReader.Open(stream, PdfDocumentOpenMode.InformationOnly);
        PdfPage page = document.Pages[0];
        // 1000 px / 200 dpi × 72 = 360 pt; 2000 px → 720 pt.
        Assert.Equal(360, page.Width.Point, 1);
        Assert.Equal(720, page.Height.Point, 1);
    }
}
