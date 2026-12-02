using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace WatermarkRemover.Pdf;

/// <summary>
/// Copies chosen pages of one PDF into a new, standalone PDF — the page-clipboard behind
/// “勾选某页 → 复制 → 在另一份文件里粘贴”. Page objects are imported, not re-rendered, so text
/// stays selectable and the file size stays close to the source pages.
/// </summary>
public static class PdfPageExtractor
{
    /// <summary>Writes the given zero-based pages, in the requested order, to
    /// <paramref name="destinationPath"/> and returns how many pages were written.</summary>
    public static int Extract(
        string sourcePdfPath,
        IReadOnlyList<int> pageIndices,
        string destinationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePdfPath);
        ArgumentNullException.ThrowIfNull(pageIndices);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        PdfSharpRuntime.EnsureInitialized();

        using PdfDocument source = PdfReader.Open(sourcePdfPath, PdfDocumentOpenMode.Import);
        using var destination = new PdfDocument();
        foreach (int index in pageIndices)
        {
            if (index < 0 || index >= source.PageCount) continue;
            destination.AddPage(source.Pages[index]);
        }

        int count = destination.PageCount;
        if (count == 0)
        {
            throw new InvalidOperationException("没有可复制的页。");
        }

        destination.Save(destinationPath);
        return count;
    }
}
