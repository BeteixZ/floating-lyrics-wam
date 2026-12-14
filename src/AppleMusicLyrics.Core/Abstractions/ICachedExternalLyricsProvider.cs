using AppleMusicLyrics.Core.Models;

namespace AppleMusicLyrics.Core.Abstractions;

/// <summary>Reads a previously downloaded document without contacting the provider, even on a miss.</summary>
public interface ICachedExternalLyricsProvider : IExternalLyricsProvider
{
    LyricsDocument? ReadCachedLyrics(PlayerState player);
}
