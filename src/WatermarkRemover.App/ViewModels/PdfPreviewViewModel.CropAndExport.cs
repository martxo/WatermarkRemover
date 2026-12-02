using System.IO;
using System.Windows;
using WatermarkRemover.App.Imaging;
using WatermarkRemover.App.Logging;
using WatermarkRemover.Core.Logging;
using WatermarkRemover.Pdf;

namespace WatermarkRemover.App.ViewModels;

public sealed partial class PdfPreviewViewModel
{
    /// <summary>The PDF this preview edits — used for save-dialog defaults.</summary>
    public string FilePath => _file.Path;

    /// <summary>Writes the ticked pages to a standalone PDF, leaving the open document untouched.</summary>
    internal async Task ExportMarkedPagesAsync(string destinationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        if (IsCancelled || IsRotating || IsOrienting) return;

        List<int> indices = TargetPageIndices();
        if (indices.Count == 0) return;

        using var op = AppLog.BeginOperation(LogCategory.Preview, "导出勾选页", $"{indices.Count} 页");
        IsRotating = true;
        IsComposingIdCards = true;
        StatusText = $"正在导出 {indices.Count} 页…";
        try
        {
            int count = await Task.Run(
                    () => PdfPageExtractor.Extract(_file.Path, indices, destinationPath),
                    _cancellationToken)
                .ConfigureAwait(true);
            StatusText = $"已导出 {count} 页到 {Path.GetFileName(destinationPath)}。";
            op.Complete($"导出 {count} 页");
        }
        catch (Exception ex)
        {
            op.Fail("导出勾选页失败", ex);
            StatusText = $"导出失败：{ex.Message}";
        }
        finally
        {
            IsComposingIdCards = false;
            IsRotating = false;
        }
    }

    /// <summary>Renders the current page at 200 dpi, crops it to the selected region and inserts
    /// the result right after it — a true-scale crop, original page kept.</summary>
    internal async Task CropCurrentPageAsync(Rect normalized)
    {
        if (IsCancelled || IsRotating || IsOrienting) return;
        if (IsAnnotating)
        {
            ShowTransientStatus("请先退出标注再裁剪");
            return;
        }
        if (normalized.Width < 0.01 || normalized.Height < 0.01)
        {
            ShowTransientStatus("裁剪区域太小");
            return;
        }

        int pageIndex = PageIndex;
        using var op = AppLog.BeginOperation(
            LogCategory.Preview, "裁剪页面", Path.GetFileName(_file.Path));
        IsRotating = true;
        IsComposingIdCards = true;
        StatusText = "正在裁剪当前页…";
        string? temporaryPdf = null;
        try
        {
            byte[] rendered = await _renderer
                .RenderPageAsync(_file.Path, pageIndex, 200, priority: true)
                .ConfigureAwait(true);
            byte[] jpeg = await Task.Run(
                    () => PageCropper.CropToA4Jpeg(rendered, normalized),
                    _cancellationToken)
                .ConfigureAwait(true);

            temporaryPdf = Path.Combine(
                Path.GetTempPath(), $"wm-crop-{Guid.NewGuid():N}.pdf");
            // A4 canvas encoded at 300 dpi: the inserted sheet stays A4.
            await File.WriteAllBytesAsync(
                    temporaryPdf, JpegPdfAssembler.Build("裁剪页", new[] { jpeg }))
                .ConfigureAwait(true);

            PdfInsertResult? insert = await InsertWhenUnlockedAsync(pageIndex, temporaryPdf, op)
                .ConfigureAwait(true);
            if (insert is null)
            {
                op.Complete("已取消：文件被占用，未插入");
                return;
            }
            if (insert.AddedPages == 0)
            {
                StatusText = "裁剪页没有写入文件。";
                op.Complete("新增 0 页");
                return;
            }

            await GrowStripAfterInsertAsync(pageIndex, insert.AddedPages).ConfigureAwait(true);
            if (IsCancelled)
            {
                op.Complete("已取消（文件已保存）");
                return;
            }

            await RenderAsync(Math.Min(pageIndex + 1, PageCount - 1), force: true)
                .ConfigureAwait(true);
            StatusText =
                $"已裁剪当前页的图片（A4 大小不变），插入到第 {pageIndex + 1} 页后（原页保留）。";
            op.Complete("插入 1 页");
        }
        catch (Exception ex)
        {
            op.Fail("裁剪页面失败", ex);
            if (!IsCancelled) StatusText = $"裁剪失败：{ex.Message}";
        }
        finally
        {
            IsComposingIdCards = false;
            IsRotating = false;
            if (temporaryPdf is not null && File.Exists(temporaryPdf))
            {
                try { File.Delete(temporaryPdf); }
                catch (IOException) { }
            }
        }
    }
}
