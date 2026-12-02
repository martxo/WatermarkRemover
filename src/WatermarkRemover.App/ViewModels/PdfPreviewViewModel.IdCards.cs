using System.IO;
using WatermarkRemover.App.Imaging;
using WatermarkRemover.App.Logging;
using WatermarkRemover.Core.Logging;
using WatermarkRemover.Pdf;

namespace WatermarkRemover.App.ViewModels;

public sealed partial class PdfPreviewViewModel
{
    /// <summary>How many pages are ticked for 身份证拼版.</summary>
    public int MarkedCount => Thumbnails.Count(t => t.IsMarked);

    public bool HasMarkedPages => MarkedCount > 0;

    /// <summary>True while the batch runs (render + OCR + compose + write); drives the
    /// indeterminate bars in the strip rail and the full-screen viewer.</summary>
    public bool IsComposingIdCards
    {
        get => _isComposingIdCards;
        private set => SetProperty(ref _isComposingIdCards, value);
    }

    /// <summary>Ticked pages → OCR side/name verdict → one A4 sheet per person, inserted right
    /// after the last selected page. The scanned pages stay in the document.</summary>
    public RelayCommand ComposeIdCardsCommand { get; private set; } = new(() => { });

    private bool _isComposingIdCards;

    /// <summary>Tile side: a mark changed, so the button and its counter must re-evaluate.</summary>
    internal void OnMarkedChanged()
    {
        OnPropertyChanged(nameof(MarkedCount));
        OnPropertyChanged(nameof(HasMarkedPages));
        ComposeIdCardsCommand.RaiseCanExecuteChanged();
    }

    private void ClearMarks()
    {
        foreach (PdfPreviewThumbnailViewModel thumb in Thumbnails) thumb.ResetMark();
        OnMarkedChanged();
    }

    private async Task ComposeIdCardsAsync()
    {
        if (IsCancelled || IsRotating || IsOrienting) return;
        if (IsAnnotating)
        {
            ShowTransientStatus("请先退出标注再做身份证拼版");
            return;
        }
        if (_ocrEngine is null)
        {
            StatusText = "文字识别不可用，无法判断身份证正反面。";
            return;
        }

        List<int> indices = TargetPageIndices();
        if (indices.Count == 0) return;

        using var op = AppLog.BeginOperation(
            LogCategory.Preview, "身份证拼版", Path.GetFileName(_file.Path));

        IsRotating = true;
        IsComposingIdCards = true;
        StatusText = "正在识别身份证…";
        string? temporaryPdf = null;
        // 识别是 CPU 密集的同步调用：放到线程池，界面才能持续重绘进度；Progress 回到 UI 线程。
        bool acceptingProgress = true;
        var progress = new Progress<string>(message =>
        {
            if (acceptingProgress) StatusText = message;
        });
        try
        {
            IdCardComposeResult result = await Task.Run(
                    () => IdCardPdfComposer.ComposeAsync(
                        _file.Path,
                        indices,
                        _renderer,
                        _ocrEngine,
                        ((IProgress<string>)progress).Report,
                        _cancellationToken),
                    _cancellationToken)
                .ConfigureAwait(true);
            acceptingProgress = false;

            foreach (IdCardPageSkip skip in result.Skipped)
            {
                AppLog.Info($"身份证拼版：跳过第 {skip.PageIndex + 1} 页（{skip.Reason}）");
            }
            foreach (string warning in result.Warnings)
            {
                AppLog.Warn($"身份证拼版：{warning}");
            }

            if (IsCancelled) return;

            if (result.Pages.Count == 0)
            {
                StatusText = result.Skipped.Count > 0
                    ? "没有可拼版的身份证页，已跳过：" + DescribeSkipped(result.Skipped)
                    : "没有得到可拼版的身份证页。";
                op.Complete("没有可拼版的身份证页");
                return;
            }

            temporaryPdf = Path.Combine(
                Path.GetTempPath(), $"wm-idcard-{Guid.NewGuid():N}.pdf");
            await File.WriteAllBytesAsync(
                    temporaryPdf, JpegPdfAssembler.Build("身份证拼版", result.Pages))
                .ConfigureAwait(true);

            int insertAfter = indices.Max();
            PdfInsertResult? insert = await InsertWhenUnlockedAsync(insertAfter, temporaryPdf, op)
                .ConfigureAwait(true);
            if (insert is null)
            {
                op.Complete("已取消：文件被占用，未插入");
                return;
            }

            int added = insert.AddedPages;
            if (added == 0)
            {
                StatusText = "身份证拼版页没有写入文件。";
                op.Complete("新增 0 页");
                return;
            }

            op.Step("插入写盘", $"第 {insertAfter + 1} 页后新增 {added} 页");
            await GrowStripAfterInsertAsync(insertAfter, added).ConfigureAwait(true);
            if (IsCancelled)
            {
                op.Complete("已取消（文件已保存）");
                return;
            }

            await RenderAsync(Math.Min(insertAfter + 1, PageCount - 1), force: true)
                .ConfigureAwait(true);
            ClearMarks();

            string slot = insertAfter < 0 ? "开头" : $"第 {insertAfter + 1} 页后";
            string detail =
                $"已生成 {DescribeDetected(result.Detected)} 的 A4 拼版页（{added} 页），插入到{slot}";
            if (result.Skipped.Count > 0)
            {
                detail += "；跳过 " + DescribeSkipped(result.Skipped);
            }
            if (result.Warnings.Count > 0)
            {
                detail += "；注意：" + string.Join("；", result.Warnings);
            }
            StatusText = detail;
            op.Complete($"新增 {added} 页，共 {PageCount} 页");
        }
        catch (Exception ex)
        {
            op.Fail("身份证拼版失败", ex);
            if (!IsCancelled) StatusText = $"身份证拼版失败：{ex.Message}";
        }
        finally
        {
            acceptingProgress = false;
            IsComposingIdCards = false;
            IsRotating = false;
            if (temporaryPdf is not null && File.Exists(temporaryPdf))
            {
                try { File.Delete(temporaryPdf); }
                catch (IOException)
                {
                    // A leftover temp PDF is harmless; the pages already live in the document.
                }
            }
        }
    }

    private static string DescribeDetected(IReadOnlyList<IdCardPageUsed> detected)
    {
        List<string> names = detected
            .Select(item => item.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (names.Count == 0) return $"{detected.Count} 页卡面";
        string joined = string.Join("、", names.Take(3));
        if (names.Count > 3) joined += " 等";
        return $"{names.Count} 位客户（{joined}）";
    }

    private static string DescribeSkipped(IReadOnlyList<IdCardPageSkip> skipped) =>
        string.Join("、", skipped.Select(s => $"第 {s.PageIndex + 1} 页（{s.Reason}）"));
}
