using SkiaSharp;
using WatermarkRemover.App.Logging;
using WatermarkRemover.Core.Features.Ocr;
using WatermarkRemover.Imaging;

namespace WatermarkRemover.App.Imaging;

/// <summary>One selected page that was skipped, with the reason shown to the user.</summary>
public sealed record IdCardPageSkip(int PageIndex, string Reason);

/// <summary>One selected page that read as a card (ID card or a same-sized card such as a bank
/// card), and the name found on it when it is an ID card.</summary>
public sealed record IdCardPageUsed(int PageIndex, string? Name, bool IsIdCard = true);

/// <summary>The A4 sheets to insert, plus what was read and what was skipped.</summary>
public sealed record IdCardComposeResult(
    IReadOnlyList<byte[]> Pages,
    IReadOnlyList<IdCardPageUsed> Detected,
    IReadOnlyList<IdCardPageSkip> Skipped,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Turns selected pages of one PDF into 85.6×54 mm A4 ID-card sheets: render each page, cut the
/// white scan margin, read the side and 姓名 with the shared OCR engine, pair the two sides by
/// name, and compose one A4 sheet per person. Cards the OCR does not recognise (bank cards,
/// document pages) are reported as skipped instead of being forced into the template.
/// </summary>
public static class IdCardPdfComposer
{
    /// <summary>Page render DPI: an A4 landscape page lands near the renderer's 2400 px cap and
    /// keeps the card's printed glyphs readable for the side/name verdict.</summary>
    public const int RenderDpi = 200;

    private const double CardAspect = 1.586;

    /// <summary>How far the cropped aspect may drift and still count as an 85.6×54 mm card.
    /// A4 (1.414) stays outside this window, so document pages are not swallowed.</summary>
    private const double CardShapeTolerance = 0.08;

    public static async Task<IdCardComposeResult> ComposeAsync(
        string pdfPath,
        IReadOnlyList<int> pageIndices,
        IPdfPageRenderer renderer,
        IOcrEngine ocr,
        Action<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        ArgumentNullException.ThrowIfNull(pageIndices);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(ocr);

        var detected = new List<IdCardPageUsed>();
        var skipped = new List<IdCardPageSkip>();
        var warnings = new List<string>();
        var people = new List<Person>();

        for (int i = 0; i < pageIndices.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int pageIndex = pageIndices[i];
            progress?.Invoke($"正在识别第 {i + 1}/{pageIndices.Count} 页…");

            byte[] image;
            try
            {
                image = await renderer
                    .RenderPageAsync(pdfPath, pageIndex, RenderDpi, priority: true)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                AppLog.Warn($"身份证拼版：第 {pageIndex + 1} 页渲染失败：{ex.Message}");
                skipped.Add(new IdCardPageSkip(pageIndex, "页面渲染失败"));
                continue;
            }

            // The user explicitly marked these pages as cards, so cut to the content edge.
            byte[] card = DocumentCropper.Crop(image, new CropSettings(CropMode.Content));
            double? aspect = TryGetAspect(card);

            IdCardFace face;
            try
            {
                face = await IdCardInspector
                    .AnalyzeAsync(card, ocr, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppLog.Warn($"身份证拼版：第 {pageIndex + 1} 页识别失败：{ex.Message}");
                skipped.Add(new IdCardPageSkip(pageIndex, "识别失败"));
                continue;
            }

            bool idLike = face.IsFront || face.IsBack || face.HasCitizenId;
            // 银行卡、社保卡等同样是 85.6×54mm：没读到身份证文字时用裁边后的长宽比兜底，
            // 让它们也能套用同一张 A4 模板；文档页比例不符，仍然跳过。
            bool cardShaped = aspect is { } ratio &&
                              Math.Abs(ratio - CardAspect) <= CardAspect * CardShapeTolerance;
            if (!idLike && !cardShaped)
            {
                skipped.Add(new IdCardPageSkip(pageIndex, "未识别为身份证或银行卡"));
                continue;
            }

            if (idLike && aspect is { } odd && Math.Abs(odd - CardAspect) > CardAspect * 0.25)
            {
                warnings.Add($"第 {pageIndex + 1} 页裁边后长宽比 {odd:0.00}，可能不是身份证扫描");
            }

            detected.Add(new IdCardPageUsed(pageIndex, face.Name, idLike));
            if (idLike)
            {
                Person person = FindPerson(people, face) ?? AddPerson(people, face.Name, true);
                if (face.IsBack)
                    person.Back ??= card;
                else
                    person.Front ??= card;
            }
            else
            {
                // 银行卡等没有姓名/正反面文字：按勾选顺序配对，前一张放上半页、后一张放下半页，
                // 同一张卡的两面就会拼到同一张 A4；第三张卡再新起一页。
                Person? person = people.LastOrDefault(p =>
                    !p.IsIdCard && (p.Front is null || p.Back is null));
                person ??= AddPerson(people, null, false);
                if (person.Front is null)
                    person.Front = card;
                else
                    person.Back ??= card;
            }
        }

        progress?.Invoke("正在生成 A4 拼版…");
        var pages = new List<byte[]>(people.Count);
        foreach (Person person in people)
        {
            if (person.Front is null && person.Back is null) continue;
            pages.Add(ImagePageComposer.ComposeIdCardPage(person.Front, person.Back));
        }

        return new IdCardComposeResult(pages, detected, skipped, warnings);
    }

    /// <summary>Same person: the free side of the most recent group with that name. Unnamed
    /// pages pair with the most recent unnamed group — the fallback keeps both sides when OCR
    /// could not read a name at all.</summary>
    private static Person? FindPerson(List<Person> people, IdCardFace face)
    {
        if (face.Name is { Length: > 0 })
        {
            Person? same = people.FirstOrDefault(p =>
                string.Equals(p.Name, face.Name, StringComparison.Ordinal) && HasFreeSlot(p, face));
            if (same is not null) return same;

            // The back side carries no 姓名: when it was read first it formed an unnamed group,
            // which the named front now adopts instead of becoming a second, single-sided sheet.
            Person? unnamed = people.LastOrDefault(p => p.Name is null && HasFreeSlot(p, face));
            if (unnamed is not null) unnamed.Name = face.Name;
            return unnamed;
        }

        // An unreadable name pairs with the most recent group still missing this side.
        return people.LastOrDefault(p => HasFreeSlot(p, face));
    }

    private static bool HasFreeSlot(Person person, IdCardFace face) =>
        face.IsBack ? person.Back is null : person.Front is null;

    private static Person AddPerson(List<Person> people, string? name, bool isIdCard)
    {
        var person = new Person(name, isIdCard);
        people.Add(person);
        return person;
    }

    private static double? TryGetAspect(byte[] image)
    {
        try
        {
            using SKBitmap? decoded = SKBitmap.Decode(image);
            if (decoded is null || decoded.Height == 0) return null;
            return decoded.Width / (double)decoded.Height;
        }
        catch
        {
            return null;
        }
    }

    private sealed class Person(string? name, bool isIdCard)
    {
        public string? Name { get; set; } = name;

        public bool IsIdCard { get; } = isIdCard;

        public byte[]? Front { get; set; }

        public byte[]? Back { get; set; }
    }
}
