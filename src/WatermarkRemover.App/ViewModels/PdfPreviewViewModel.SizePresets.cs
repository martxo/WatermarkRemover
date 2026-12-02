using System.IO;
using WatermarkRemover.App.Imaging;
using WatermarkRemover.App.Logging;
using WatermarkRemover.Core.Logging;
using WatermarkRemover.Pdf;

namespace WatermarkRemover.App.ViewModels;

public sealed partial class PdfPreviewViewModel
{
    /// <summary>结婚证 / 户口本：把勾选的页缩放到原件毫米尺寸，居中放在 A4 上。</summary>
    public RelayCommand ComposeMarriageCertificateCommand { get; private set; } = new(() => { });

    public RelayCommand ComposeHouseholdRegisterCommand { get; private set; } = new(() => { });

    private Task ComposeMarriageCertificateAsync() =>
        ComposePresetAsync(DocumentSizePresets.MarriageCertificate);

    private Task ComposeHouseholdRegisterAsync() =>
        ComposePresetAsync(DocumentSizePresets.HouseholdRegister);

    private async Task ComposePresetAsync(DocumentSizePreset preset)
    {
        if (IsCancelled || IsRotating || IsOrienting) return;
        if (IsAnnotating)
        {
            ShowTransientStatus("请先退出标注再调整尺寸");
            return;
        }

        List<int> indices = TargetPageIndices();
        if (indices.Count == 0) return;

        using var op = AppLog.BeginOperation(
            LogCategory.Preview, $"按实际尺寸（{preset.Title}）", Path.GetFileName(_file.Path));

        IsRotating = true;
        IsComposingIdCards = true;
        StatusText = $"正在按 {preset.Title} 实际尺寸调整…";
        bool acceptingProgress = true;
        var progress = new Progress<string>(message =>
        {
            if (acceptingProgress) StatusText = message;
        });
        string? temporaryPdf = null;
        try
        {
            DocumentSizeComposeResult result = await Task.Run(
                    () => DocumentSizeComposer.ComposeAsync(
                        _file.Path,
                        indices,
                        _renderer,
                        preset,
                        ((IProgress<string>)progress).Report,
                        _cancellationToken),
                    _cancellationToken)
                .ConfigureAwait(true);
            acceptingProgress = false;

            if (IsCancelled) return;

            if (result.Pages.Count == 0)
            {
                StatusText = "没有可处理的页。";
                op.Complete("没有可处理的页");
                return;
            }

            temporaryPdf = Path.Combine(
                Path.GetTempPath(), $"wm-size-{Guid.NewGuid():N}.pdf");
            await File.WriteAllBytesAsync(
                    temporaryPdf, JpegPdfAssembler.Build(preset.Title, result.Pages))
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
                StatusText = "拼版页没有写入文件。";
                op.Complete("新增 0 页");
                return;
            }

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
                $"已按 {preset.Title} 实际尺寸（{preset.SizeLabel}）生成 {added} 页，插入到{slot}";
            if (result.SkippedPages.Count > 0)
            {
                detail += "；跳过 " + string.Join(
                    "、", result.SkippedPages.Select(index => $"第 {index + 1} 页"));
            }
            StatusText = detail;
            op.Complete($"新增 {added} 页，共 {PageCount} 页");
        }
        catch (Exception ex)
        {
            op.Fail("按实际尺寸处理失败", ex);
            if (!IsCancelled) StatusText = $"按实际尺寸处理失败：{ex.Message}";
        }
        finally
        {
            acceptingProgress = false;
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
