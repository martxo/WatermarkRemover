using System.IO;
using WatermarkRemover.App.Logging;
using WatermarkRemover.App.Services;
using WatermarkRemover.Core.Logging;
using WatermarkRemover.Pdf;

namespace WatermarkRemover.App.ViewModels;

public sealed partial class PdfPreviewViewModel
{
    /// <summary>True when another preview copied pages that can be pasted here.</summary>
    public bool HasClipboardPages => PdfPageClipboard.HasPages;

    public string ClipboardHint => PdfPageClipboard.HasPages
        ? $"已复制 {PdfPageClipboard.PageCount} 页（{PdfPageClipboard.SourceName}）"
        : "剪贴板没有页面";

    /// <summary>Ticked pages → a temporary PDF kept in <see cref="PdfPageClipboard"/>.</summary>
    public RelayCommand CopyMarkedPagesCommand { get; private set; } = new(() => { });

    /// <summary>Inserts the copied pages right after the page on screen.</summary>
    public RelayCommand PastePagesCommand { get; private set; } = new(() => { });

    /// <summary>Rail ＋: insert a picked PDF after the last page.</summary>
    internal void InsertFileAtEnd(string sourcePdfPath) =>
        _ = InsertFileAfterAsync(PageCount - 1, sourcePdfPath);

    /// <summary>勾选的页；一页都没勾时默认就是当前大图这一页，方便直接操作。</summary>
    private List<int> TargetPageIndices()
    {
        List<int> marked = Thumbnails
            .Where(t => t.IsMarked)
            .Select(t => t.Index)
            .OrderBy(index => index)
            .ToList();
        if (marked.Count > 0) return marked;
        return PageCount > 0
            ? new List<int> { Math.Clamp(PageIndex, 0, PageCount - 1) }
            : new List<int>();
    }

    private async Task CopyMarkedPagesAsync()
    {
        if (IsCancelled || IsRotating || IsOrienting) return;

        List<int> indices = TargetPageIndices();
        if (indices.Count == 0) return;

        string temporary = Path.Combine(Path.GetTempPath(), $"wm-pages-{Guid.NewGuid():N}.pdf");
        IsRotating = true;
        StatusText = $"正在复制 {indices.Count} 页…";
        try
        {
            int count = await Task.Run(
                    () => PdfPageExtractor.Extract(_file.Path, indices, temporary),
                    _cancellationToken)
                .ConfigureAwait(true);
            PdfPageClipboard.Set(temporary, count, Path.GetFileName(_file.Path));
            OnClipboardChanged();
            StatusText = $"已复制 {count} 页，可在另一份 PDF 的 ⋯ 菜单里「粘贴复制的页」。";
            AppLog.Info($"PDF 页复制：{count} 页 → 剪贴板");
        }
        catch (Exception ex)
        {
            StatusText = $"复制页面失败：{ex.Message}";
            AppLog.Warn($"PDF 页复制失败：{ex.Message}");
            TryDelete(temporary);
        }
        finally
        {
            IsRotating = false;
        }
    }

    private async Task PastePagesAsync()
    {
        string? path = PdfPageClipboard.GetPath();
        if (path is null)
        {
            ShowTransientStatus("剪贴板没有可粘贴的页");
            return;
        }

        string label = $"剪贴板 {PdfPageClipboard.PageCount} 页（{PdfPageClipboard.SourceName}）";
        await InsertFileAfterAsync(PageIndex, path, label).ConfigureAwait(true);
        OnClipboardChanged();
    }

    private void OnClipboardChanged()
    {
        OnPropertyChanged(nameof(HasClipboardPages));
        OnPropertyChanged(nameof(ClipboardHint));
        CopyMarkedPagesCommand.RaiseCanExecuteChanged();
        PastePagesCommand.RaiseCanExecuteChanged();
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
