using ZvukApiSharp;

namespace ZvukPlayer.Models;

/// <summary>Параметры персональной волны (порт PlaybackContext.WaveParams из yamp-zvuk-com).</summary>
public sealed record WaveParams(
    double Energy,
    double Fun,
    IReadOnlyList<WaveGenre> Genres,
    WaveLanguage? Language,
    bool Instrumental,
    WavePopularity? Popularity);
