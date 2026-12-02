using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using WatermarkRemover.Pdf;

namespace WatermarkRemover.Tests.Pdf;

/// <summary>Page clipboard extraction: chosen pages leave as a standalone PDF, in the chosen
/// order, with their original page geometry.</summary>
public class PdfPageExtractorTests : IDisposable
{
    private readonly string _dir = Path.Combine(
        Path.GetTempPath(), "wm-page-extract-" + Guid.NewGuid().ToString("N"));

    public PdfPageExtractorTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    /// <summary>One page per width (pt) — the width is the page's identity.</summary>
    private string WritePdf(string name, params double[] widths)
    {
        string path = Path.Combine(_dir, name);
        using (var doc = new PdfDocument())
        {
            foreach (double width in widths)
            {
                var page = doc.AddPage();
                page.MediaBox = new PdfRectangle(new PdfSharp.Drawing.XRect(0, 0, width, 100));
            }
            doc.Save(path);
        }
        return path;
    }

    private static double[] WidthsOf(string path)
    {
        using var doc = PdfReader.Open(path, PdfDocumentOpenMode.InformationOnly);
        return doc.Pages.Cast<PdfPage>().Select(page => page.MediaBox.Width).ToArray();
    }

    [Fact]
    public void Selected_pages_are_copied_in_the_requested_order()
    {
        string source = WritePdf("source.pdf", 100, 200, 300, 400);
        string destination = Path.Combine(_dir, "copy.pdf");

        int count = PdfPageExtractor.Extract(source, new[] { 2, 0 }, destination);

        Assert.Equal(2, count);
        Assert.Equal(new[] { 300d, 100d }, WidthsOf(destination));
        Assert.Equal(4, WidthsOf(source).Length);
    }

    [Fact]
    public void Out_of_range_pages_are_ignored()
    {
        string source = WritePdf("source.pdf", 100, 200);
        string destination = Path.Combine(_dir, "copy.pdf");

        int count = PdfPageExtractor.Extract(source, new[] { 1, 99, -1 }, destination);

        Assert.Equal(1, count);
        Assert.Equal(new[] { 200d }, WidthsOf(destination));
    }

    [Fact]
    public void No_valid_pages_throws_and_leaves_no_file()
    {
        string source = WritePdf("source.pdf", 100);
        string destination = Path.Combine(_dir, "copy.pdf");

        Assert.Throws<InvalidOperationException>(() =>
            PdfPageExtractor.Extract(source, new[] { 5 }, destination));
        Assert.False(File.Exists(destination));
    }
}
