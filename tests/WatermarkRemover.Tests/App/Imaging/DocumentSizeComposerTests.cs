using SkiaSharp;
using WatermarkRemover.App.Imaging;
using WatermarkRemover.Core.Features.Ocr;

namespace WatermarkRemover.Tests.App;

/// <summary>Certificate pages are re-placed at their real millimetres on A4 — one output page
/// per selected page, with no OCR dependency.</summary>
public class DocumentSizeComposerTests
{
    private static byte[] Page(int width = 1200, int height = 1700)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColors.LightBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class FakeRenderer(Func<int, byte[]> factory) : IPdfPageRenderer
    {
        public Task<int> GetPageCountAsync(string pdfPath) => Task.FromResult(10);

        public Task<byte[]> RenderPageAsync(string pdfPath, int pageIndex, int dpi, bool priority = false) =>
            Task.FromResult(factory(pageIndex));

        public Task<IReadOnlyList<byte[]>> RenderPagesAsync(string pdfPath, int dpi) =>
            throw new NotSupportedException();

        public Task<byte[]> RenderFirstPageAsync(string pdfPath, int dpi) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task Every_selected_page_becomes_one_a4_sheet()
    {
        var result = await DocumentSizeComposer.ComposeAsync(
            @"C:\tmp\scan.pdf",
            new[] { 0, 2 },
            new FakeRenderer(_ => Page()),
            DocumentSizePresets.MarriageCertificate);

        Assert.Equal(2, result.Pages.Count);
        Assert.Empty(result.SkippedPages);
        foreach (byte[] page in result.Pages)
        {
            using SKBitmap decoded = SKBitmap.Decode(page);
            Assert.Equal(2480, decoded.Width);
            Assert.Equal(3508, decoded.Height);
        }
    }

    [Fact]
    public async Task A_failed_page_is_reported_and_the_rest_still_compose()
    {
        var renderer = new FakeRenderer(index =>
            index == 0 ? throw new InvalidOperationException("boom") : Page());

        var result = await DocumentSizeComposer.ComposeAsync(
            @"C:\tmp\scan.pdf",
            new[] { 0, 1 },
            renderer,
            DocumentSizePresets.HouseholdRegister);

        Assert.Single(result.Pages);
        Assert.Equal(new[] { 0 }, result.SkippedPages);
    }
}
