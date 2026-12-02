using WatermarkRemover.Core.Features.Ocr;
using WatermarkRemover.Imaging;

namespace WatermarkRemover.App.Imaging;

/// <summary>Composed A4 pages (one per selected document page) and pages that failed to render.</summary>
public sealed record DocumentSizeComposeResult(
    IReadOnlyList<byte[]> Pages,
    IReadOnlyList<int> SkippedPages);

/// <summary>
/// Scales photographed certificate pages back to their real-world size: each selected PDF page
/// is rendered, its white scan margin is cut, and the remaining document is centred on A4 at the
/// preset millimetres. No OCR is involved — this is pure geometry, so it works with recognition
/// switched off.
/// </summary>
public static class DocumentSizeComposer
{
    public const int RenderDpi = 200;

    public static async Task<DocumentSizeComposeResult> ComposeAsync(
        string pdfPath,
        IReadOnlyList<int> pageIndices,
        IPdfPageRenderer renderer,
        DocumentSizePreset preset,
        Action<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        ArgumentNullException.ThrowIfNull(pageIndices);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(preset);

        var pages = new List<byte[]>(pageIndices.Count);
        var skipped = new List<int>();

        for (int i = 0; i < pageIndices.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int pageIndex = pageIndices[i];
            progress?.Invoke($"正在调整第 {i + 1}/{pageIndices.Count} 页（{preset.Title}）…");

            byte[] image;
            try
            {
                image = await renderer
                    .RenderPageAsync(pdfPath, pageIndex, RenderDpi, priority: true)
                    .ConfigureAwait(false);
            }
            catch (Exception)
            {
                skipped.Add(pageIndex);
                continue;
            }

            byte[] cropped = DocumentCropper.Crop(image, new CropSettings(CropMode.Content));
            pages.Add(ImagePageComposer.ComposeAtSize(cropped, preset.WidthMm, preset.HeightMm));
        }

        return new DocumentSizeComposeResult(pages, skipped);
    }
}
