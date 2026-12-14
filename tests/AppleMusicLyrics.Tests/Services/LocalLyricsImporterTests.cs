using System.Text;
using System.Xml;
using AppleMusicLyrics.Core.Models;
using AppleMusicLyrics.Core.Sync;
using AppleMusicLyrics.Infrastructure.Windows.Configuration;
using AppleMusicLyrics.Infrastructure.Windows.Import;
using Xunit;

namespace AppleMusicLyrics.Tests.Services;

public sealed class LocalLyricsImporterTests : IDisposable
{
    private static readonly PlayerState Track = new("Song", "Artist", "Album", 4, 180, true);
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("aml-import-");

    [Theory]
    [InlineData("UTF8")]
    [InlineData("UTF8-BOM")]
    [InlineData("Unicode")]
    [InlineData("BE-Unicode")]
    [InlineData("GB18030")]
    public void Read_LrcAppliesFileOffsetAndDoesNotModifyTheSource(string name)
    {
        var encoding = name switch
        {
            "UTF8-BOM" => Encoding.UTF8,
            "Unicode" => Encoding.Unicode,
            "BE-Unicode" => Encoding.BigEndianUnicode,
            "GB18030" => CodePagesEncodingProvider.Instance.GetEncoding(54936)!,
            _ => new UTF8Encoding(false),
        };
        var path = Write("私人目录.LRC", "[offset:+200]\n[00:01.20][00:05.20]两次\n[00:07.20]结束", encoding);
        var original = File.ReadAllBytes(path);
        var choice = LocalLyricsImporter.Read(path, Track);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(LyricsResolutionSource.LocalFile, choice.Source);
        Assert.DoesNotContain(Path.GetFileName(path), choice.Document.SourceFile);
        Assert.Collection(choice.Document.Lines,
            line => { Assert.Equal("两次", line.Text); Assert.Equal(1, line.Begin, 3); },
            line => { Assert.Equal("两次", line.Text); Assert.Equal(5, line.Begin, 3); },
            line => { Assert.Equal("结束", line.Text); Assert.Equal(Track.Duration, line.End); });
    }

    [Fact]
    public void Read_TtmlRetainsWordsTranslationsReadingsAndTimingWhenTheOriginalIsGone()
    {
        var path = Write("test.ttml", """
            <tt xmlns="http://www.w3.org/ns/ttml">
              <head><metadata><iTunesMetadata leadingSilence="0.12"><audio lyricOffset="0.3" /></iTunesMetadata></metadata></head>
              <body dur="2:59.20"><div>
                <p begin="6" end="8">second</p>
                <p begin="1.50" end="3"><span begin="1.50" end="3">日</span><span role="x-translation">day</span><span role="x-roman">hi</span></p>
              </div></body>
            </tt>
            """);
        var directory = Path.Combine(_directory.FullName, "choices");
        new SongLyricsChoiceStore(directory).Save(Track, LocalLyricsImporter.Read(path, Track));
        File.Delete(path);
        var saved = new SongLyricsChoiceStore(directory).Load(Track);
        Assert.NotNull(saved);
        Assert.Equal(LyricsResolutionSource.LocalFile, saved.Source);
        var document = saved.Document;
        Assert.Equal(179.2, document.DurationSeconds!.Value, 3);
        Assert.Equal(.12, document.LeadingSilenceSeconds, 3);
        Assert.Equal(.3, document.NativeOffsetSeconds, 3);
        Assert.Equal("日", document.Lines[0].Text);
        Assert.Equal(1.5, Assert.Single(document.Lines[0].Words!).Begin);
        Assert.Equal("day", document.Lines[0].Translation);
        Assert.Equal("hi", document.Lines[0].Romanization);
        var sync = new LyricsSynchronizer();
        Assert.Null(sync.Resolve(document, Track with { Position = 1.7 }).CurrentLine);
        Assert.Equal("日", sync.Resolve(document, Track with { Position = 1.9 }).CurrentLine?.Text);
    }

    [Theory]
    [InlineData("test.txt", "[00:01]text")]
    [InlineData("test.lrc", "no timestamps")]
    [InlineData("test.lrc", "[05:00]past the end")]
    [InlineData("test.lrc", "[00:01][Chorus]")]
    [InlineData("test.ttml", "<tt><body><p>untimed</p></body></tt>")]
    [InlineData("test.ttml", "<tt><body><p begin='5' end='2'>invalid</p></body></tt>")]
    public void Read_RejectsFilesWithoutUsableSynchronizedLyrics(string filename, string contents)
    {
        var path = Write(filename, contents);
        Assert.Throws<FormatException>(() => LocalLyricsImporter.Read(path, Track));
    }

    [Fact]
    public void Read_RejectsXmlEntitiesAndDeeplyNestedSpans()
    {
        var path = Write("entity.ttml", """
            <!DOCTYPE tt [<!ENTITY x "expanded">]>
            <tt><body><p begin="1" end="2">&x;</p></body></tt>
            """);
        Assert.Throws<XmlException>(() => LocalLyricsImporter.Read(path, Track));
        path = Write("nested.ttml", "<tt><body><p begin='1' end='2'>" +
            string.Concat(Enumerable.Repeat("<span>", 100)) + "nested" +
            string.Concat(Enumerable.Repeat("</span>", 100)) + "</p></body></tt>");
        Assert.Throws<FormatException>(() => LocalLyricsImporter.Read(path, Track));
    }

    [Fact]
    public void Read_RejectsOversizedOrExpandedContentAndHonorsCancellation()
    {
        var path = Write("oversized.lrc", new string('a', LocalLyricsImporter.MaxFileBytes + 1));
        Assert.Throws<InvalidDataException>(() => LocalLyricsImporter.Read(path, Track));
        path = Write("many.lrc", string.Concat(Enumerable.Repeat("[00:03]", 3000)) + new string('a', 1024));
        Assert.Throws<InvalidDataException>(() => LocalLyricsImporter.Read(path, Track));
        Assert.Throws<OperationCanceledException>(() => LocalLyricsImporter.Read(path, Track, new CancellationToken(true)));
    }

    private string Write(string filename, string contents, Encoding? encoding = null)
    {
        var path = Path.Combine(_directory.FullName, filename);
        File.WriteAllText(path, contents, encoding ?? new UTF8Encoding(false));
        return path;
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
