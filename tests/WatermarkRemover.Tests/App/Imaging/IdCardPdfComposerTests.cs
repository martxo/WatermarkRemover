using SkiaSharp;
using WatermarkRemover.App.Imaging;
using WatermarkRemover.Core.Features.Ocr;

namespace WatermarkRemover.Tests.App;

/// <summary>
/// The PDF-page side of the ID-card feature: selected pages are rendered, cropped, read for
/// side/姓名 and composed one A4 sheet per person; anything that is not an ID card is skipped
/// with a reason instead of being forced into the template.
/// </summary>
public class IdCardPdfComposerTests
{
    private const string PdfPath = @"C:\tmp\scan.pdf";

    private static byte[] Card(int width = 1600, int height = 1010)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColors.LightBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>Canned OCR output in call order — one call per page.</summary>
    private sealed class QueueOcr(params IReadOnlyList<string>[] results) : IOcrEngine
    {
        private int _index;

        public string DisplayName => "测试 OCR";

        public Task<IReadOnlyList<string>> RecognizeAsync(byte[] imageBytes) =>
            Task.FromResult(results[Math.Min(_index++, results.Length - 1)]);
    }

    private sealed class FakeRenderer(Func<int, byte[]>? imageFactory = null) : IPdfPageRenderer
    {
        public Task<int> GetPageCountAsync(string pdfPath) => Task.FromResult(20);

        public Task<byte[]> RenderPageAsync(string pdfPath, int pageIndex, int dpi, bool priority = false) =>
            Task.FromResult((imageFactory ?? (_ => Card()))(pageIndex));

        public Task<IReadOnlyList<byte[]>> RenderPagesAsync(string pdfPath, int dpi) =>
            throw new NotSupportedException();

        public Task<byte[]> RenderFirstPageAsync(string pdfPath, int dpi) =>
            throw new NotSupportedException();
    }

    private static readonly string[] Front =
    {
        "姓名 李文亨", "性别 男", "民族 汉", "出生 1990年1月1日",
        "住址 某省某市某路1号", "公民身份号码 110101199001011234",
    };

    private static readonly string[] Back =
    {
        "中华人民共和国", "居民身份证", "签发机关 某市公安局", "有效期限 2020.01.01-2040.01.01",
    };

    private static readonly string[] BankCard =
    {
        "中国工商银行", "6222 0821 1110 0934", "VALID THRU 05/33", "UnionPay 银联",
    };

    [Fact]
    public async Task A_reversed_pair_is_grouped_and_both_sides_are_used()
    {
        var ocr = new QueueOcr(Back, Front);

        IdCardComposeResult result = await IdCardPdfComposer.ComposeAsync(
            PdfPath, new[] { 0, 1 }, new FakeRenderer(), ocr);

        Assert.Single(result.Pages);
        Assert.Empty(result.Skipped);
        Assert.Equal(2, result.Detected.Count);
        Assert.Contains(result.Detected, item => item.Name == "李文亨");
    }

    [Fact]
    public async Task Two_people_are_grouped_by_name()
    {
        var ocr = new QueueOcr(
            Front,
            Back,
            new[]
            {
                "姓名 王小明", "性别 女", "民族 汉", "出生 1992年2月2日",
                "住址 某省某市某路2号", "公民身份号码 110101199202022222",
            },
            Back);

        IdCardComposeResult result = await IdCardPdfComposer.ComposeAsync(
            PdfPath, new[] { 0, 1, 2, 3 }, new FakeRenderer(), ocr);

        Assert.Equal(2, result.Pages.Count);
        Assert.Empty(result.Skipped);
        Assert.Equal(4, result.Detected.Count);
    }

    [Fact]
    public async Task A_bank_card_page_uses_the_same_a4_template()
    {
        var ocr = new QueueOcr(BankCard);

        IdCardComposeResult result = await IdCardPdfComposer.ComposeAsync(
            PdfPath, new[] { 0 }, new FakeRenderer(), ocr);

        Assert.Single(result.Pages);
        Assert.Empty(result.Skipped);
        IdCardPageUsed used = Assert.Single(result.Detected);
        Assert.False(used.IsIdCard);
        Assert.Null(used.Name);
    }

    [Fact]
    public async Task Two_bank_card_sides_share_one_sheet()
    {
        var ocr = new QueueOcr(BankCard, BankCard);

        IdCardComposeResult result = await IdCardPdfComposer.ComposeAsync(
            PdfPath, new[] { 0, 1 }, new FakeRenderer(), ocr);

        Assert.Single(result.Pages);
        Assert.Empty(result.Skipped);
        Assert.Equal(2, result.Detected.Count);
    }

    [Fact]
    public async Task A_third_bank_card_starts_a_new_sheet()
    {
        var ocr = new QueueOcr(BankCard, BankCard, BankCard);

        IdCardComposeResult result = await IdCardPdfComposer.ComposeAsync(
            PdfPath, new[] { 0, 1, 2 }, new FakeRenderer(), ocr);

        Assert.Equal(2, result.Pages.Count);
        Assert.Empty(result.Skipped);
    }

    [Fact]
    public async Task A_non_card_page_is_still_skipped_with_a_reason()
    {
        var ocr = new QueueOcr(BankCard);
        // A portrait document crop: 1000×1400 ≈ A4, far outside the card aspect window.
        var renderer = new FakeRenderer(_ => Card(1000, 1400));

        IdCardComposeResult result = await IdCardPdfComposer.ComposeAsync(
            PdfPath, new[] { 0 }, renderer, ocr);

        Assert.Empty(result.Pages);
        IdCardPageSkip skip = Assert.Single(result.Skipped);
        Assert.Equal(0, skip.PageIndex);
        Assert.Equal("未识别为身份证或银行卡", skip.Reason);
    }

    [Fact]
    public async Task A_single_side_still_composes_an_a4_sheet()
    {
        var ocr = new QueueOcr(Front);

        IdCardComposeResult result = await IdCardPdfComposer.ComposeAsync(
            PdfPath, new[] { 0 }, new FakeRenderer(), ocr);

        Assert.Single(result.Pages);
        Assert.Empty(result.Skipped);
        Assert.Equal("李文亨", Assert.Single(result.Detected).Name);
    }

    [Fact]
    public async Task A_single_back_side_also_composes()
    {
        var ocr = new QueueOcr(Back);

        IdCardComposeResult result = await IdCardPdfComposer.ComposeAsync(
            PdfPath, new[] { 0 }, new FakeRenderer(), ocr);

        Assert.Single(result.Pages);
        Assert.Empty(result.Skipped);
    }
}
