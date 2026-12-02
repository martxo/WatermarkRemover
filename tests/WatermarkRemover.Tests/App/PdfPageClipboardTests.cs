using WatermarkRemover.App.Services;

namespace WatermarkRemover.Tests.App;

public class PdfPageClipboardTests : IDisposable
{
    private readonly string _dir = Path.Combine(
        Path.GetTempPath(), "wm-page-clipboard-" + Guid.NewGuid().ToString("N"));

    public PdfPageClipboardTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public void Copying_again_replaces_the_previous_temp_file()
    {
        string first = Path.Combine(_dir, "first.pdf");
        string second = Path.Combine(_dir, "second.pdf");
        File.WriteAllText(first, "a");
        File.WriteAllText(second, "b");

        PdfPageClipboard.Set(first, 2, "甲.pdf");
        Assert.True(PdfPageClipboard.HasPages);
        Assert.Equal(2, PdfPageClipboard.PageCount);
        Assert.Equal("甲.pdf", PdfPageClipboard.SourceName);
        Assert.Equal(first, PdfPageClipboard.GetPath());

        PdfPageClipboard.Set(second, 3, "乙.pdf");
        Assert.False(File.Exists(first));
        Assert.Equal(second, PdfPageClipboard.GetPath());
        Assert.Equal("乙.pdf", PdfPageClipboard.SourceName);
    }

    [Fact]
    public void A_missing_temp_file_reads_as_empty()
    {
        string ghost = Path.Combine(_dir, "ghost.pdf");
        File.WriteAllText(ghost, "x");
        PdfPageClipboard.Set(ghost, 1, "已删除.pdf");
        File.Delete(ghost);

        Assert.False(PdfPageClipboard.HasPages);
        Assert.Null(PdfPageClipboard.GetPath());
        Assert.Equal(0, PdfPageClipboard.PageCount);
    }
}
