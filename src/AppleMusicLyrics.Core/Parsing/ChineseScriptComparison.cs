using System.Runtime.InteropServices;
using AppleMusicLyrics.Core.Matching;
using AppleMusicLyrics.Core.Models;

namespace AppleMusicLyrics.Core.Parsing;

/// <summary>Comparison only, for provider rows and saved lyrics without TTML replacement tags.</summary>
internal static class ChineseScriptComparison
{
    // A kanji-only line in a Japanese song may have a real Chinese subtitle, e.g. 東京 / 东京.
    public static bool HasKana(IReadOnlyList<LyricsLine> lines) => lines.Any(line => line.Text.Any(c =>
        c is >= '\u3041' and <= '\u3096' or >= '\u30A1' and <= '\u30FA' or >= '\uFF66' and <= '\uFF9D'));

    public static bool IsCopy(LyricsLine line, string translation)
    {
        if (line.Language is { Length: > 0 } language && !language.Equals("zh", StringComparison.OrdinalIgnoreCase)
            && !language.StartsWith("zh-", StringComparison.OrdinalIgnoreCase)
            && !language.StartsWith("zh_", StringComparison.OrdinalIgnoreCase)) return false;
        if (!line.Text.Any(c => c is >= '\u3400' and <= '\u9fff')) return false;
        var original = MetadataMatching.Normalize(line.Text);
        var alternate = MetadataMatching.Normalize(translation);
        if (original.Length != alternate.Length) return false;
        if (original == alternate) return true;
        if (!OperatingSystem.IsWindows()) return false;

        return Fold(original) == Fold(alternate);
    }

    // Compare Unicode directly, independent of the system's legacy code page. Fold ambiguous
    // forms only for whole-line equality, never in the displayed text or word timestamps.
    private static string Fold(string text)
    {
        const uint simplifiedChinese = 0x02000000; // LCMAP_SIMPLIFIED_CHINESE
        var output = new char[text.Length];
        var length = LCMapStringEx("zh-CN", simplifiedChinese, text, text.Length, output, output.Length,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return (length > 0 ? new string(output, 0, length) : text)
            .Replace('後', '后').Replace('於', '于').Replace('麽', '么').Replace('綑', '捆');
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int sourceLength,
        [Out] char[] destination, int destinationLength, IntPtr versionInformation, IntPtr reserved, IntPtr sortHandle);
}
