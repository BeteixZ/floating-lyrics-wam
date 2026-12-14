using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using AppleMusicLyrics.Core.Models;
using AppleMusicLyrics.Core.Parsing;

namespace AppleMusicLyrics.Infrastructure.Windows.Import;

/// <summary>Reads a self-contained candidate. Only the selection window can apply or save it.</summary>
public static class LocalLyricsImporter
{
    public const int MaxFileBytes = 2 * 1024 * 1024;

    public static LyricsChoice Read(string path, PlayerState player, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".lrc" or ".ttml")) throw new FormatException("Unsupported lyrics format.");

        byte[] bytes;
        using (var stream = File.OpenRead(path))
        {
            if (stream.Length > MaxFileBytes) throw new InvalidDataException("Lyrics file is too large.");
            bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
        }

        token.ThrowIfCancellationRequested();
        // Choices are persisted and the source is printed in diagnostics. Keep the path private,
        // and distinguish two revisions even when the user edited the same file in place.
        var source = "local:" + Convert.ToHexString(SHA256.HashData(bytes)) + extension;
        var document = extension == ".lrc"
            ? new LrcLyricsParser().Parse(DecodeLrc(bytes), source, durationSeconds: player.Duration)
            : ReadTtml(bytes, source);

        token.ThrowIfCancellationRequested();
        // Repeated [mm:ss] tags can expand a tiny LRC into many copies of the same text.
        if (document.Lines.Count > 4096 || document.Lines.Sum(line => (long)line.Text.Length) > MaxFileBytes
            || document.Lines.Any(line => line.Text.Length > 4096 || line.Translation?.Length > 4096
                || line.Romanization?.Length > 4096))
            throw new InvalidDataException("Lyrics are too large to display.");

        var lines = document.Lines.Where(line => line.End > line.Begin).OrderBy(line => line.Begin).ToArray();
        var cleaned = LyricsContentFilter.Clean(document with { Lines = lines }, player);
        if (!cleaned.Lines.Any(line => line.Begin + cleaned.NativeOffsetSeconds < player.Duration))
            throw new FormatException("No timed lyrics for this recording.");
        return new LyricsChoice(SqueezedVocalsFolder.Fold(cleaned), LyricsResolutionSource.LocalFile);
    }

    private static string DecodeLrc(ReadOnlySpan<byte> bytes)
    {
        string text;
        if (bytes.StartsWith(Encoding.Unicode.Preamble) || bytes.StartsWith(Encoding.BigEndianUnicode.Preamble))
        {
            var bigEndian = bytes.StartsWith(Encoding.BigEndianUnicode.Preamble);
            text = new UnicodeEncoding(bigEndian, true, true).GetString(bytes[2..]);
        }
        else
        {
            var hasBom = bytes.StartsWith(Encoding.UTF8.Preamble);
            try
            {
                text = new UTF8Encoding(false, true).GetString(hasBom ? bytes[3..] : bytes);
            }
            catch (DecoderFallbackException) when (!hasBom)
            {
                // Legacy Chinese LRC files often use GBK. Avoid changing the process-wide encodings.
                var gb18030 = CodePagesEncodingProvider.Instance.GetEncoding(54936,
                    EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                if (gb18030 is null) throw;
                text = gb18030.GetString(bytes);
            }
        }
        if (text.Contains('\0')) throw new FormatException("Invalid LRC text.");
        return text;
    }

    private static LyricsDocument ReadTtml(byte[] bytes, string source)
    {
        using var input = new MemoryStream(bytes, writable: false);
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        });
        var xml = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        // The native parser recursively visits inline spans. Bound recursion for imported files.
        if (xml.Root?.Name.LocalName != "tt" || xml.Descendants().Any(e => e.Ancestors().Skip(64).Any()))
            throw new FormatException("Invalid TTML document.");
        return new TtmlLyricsParser().ParseTtml(xml, source);
    }
}
