namespace WatermarkRemover.App.Imaging;

/// <summary>A real-world document size used to scale photographed pages back to true size on A4.</summary>
public sealed record DocumentSizePreset(string Id, string Title, double WidthMm, double HeightMm)
{
    public string SizeLabel => $"{WidthMm:0.#}×{HeightMm:0.#}mm";
}

/// <summary>
/// Sizes of common certificates, from the issuing specifications. A phone scan only looks like
/// a flatbed scan once the document is placed at these millimetres — the A4 sheet itself never
/// changes.
/// </summary>
public static class DocumentSizePresets
{
    /// <summary>结婚证：民政部 2003 式样说明的封皮纸规格 188×128mm（内芯半成品 195×135mm，
    /// 成品裁切后为 188×128mm），竖版。</summary>
    public static readonly DocumentSizePreset MarriageCertificate =
        new("marriage-certificate", "结婚证", 128, 188);

    /// <summary>居民户口簿展开两页：单页 143×105mm，摊开为 210×143mm；扫描件通常按竖版
    /// 两页上下排列，因此模板取 143×210mm（否则会把整本缩成单页大小，明显偏小）。</summary>
    public static readonly DocumentSizePreset HouseholdRegister =
        new("household-register", "户口本", 143, 210);
}
