using System.IO;

namespace WatermarkRemover.App.Services;

/// <summary>
/// Session-wide clipboard for copied PDF pages. The pages live in a temporary PDF so they can be
/// pasted into another document in the same process; copying again replaces and deletes the
/// previous temporary file. Nothing is persisted: closing the app drops the clipboard.
/// </summary>
public static class PdfPageClipboard
{
    private static readonly object Sync = new();
    private static string? _path;
    private static int _pageCount;
    private static string? _sourceName;

    public static bool HasPages
    {
        get
        {
            lock (Sync) return HasPagesLocked();
        }
    }

    public static int PageCount
    {
        get
        {
            lock (Sync) return HasPagesLocked() ? _pageCount : 0;
        }
    }

    public static string? SourceName
    {
        get
        {
            lock (Sync) return HasPagesLocked() ? _sourceName : null;
        }
    }

    /// <summary>The temporary PDF to insert, or null when nothing usable is copied.</summary>
    public static string? GetPath()
    {
        lock (Sync) return HasPagesLocked() ? _path : null;
    }

    public static void Set(string path, int pageCount, string sourceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (Sync)
        {
            string? previous = _path;
            _path = path;
            _pageCount = pageCount;
            _sourceName = sourceName;
            if (previous is not null &&
                pageCount > 0 &&
                !string.Equals(previous, path, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(previous);
            }
        }
    }

    private static bool HasPagesLocked() =>
        _pageCount > 0 && _path is not null && File.Exists(_path);

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { /* the paster may still hold it; the OS cleans %TEMP% */ }
        catch (UnauthorizedAccessException) { }
    }
}
