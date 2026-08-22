using CommunityToolkit.Mvvm.ComponentModel;
using ZvukApiSharp.Models;

namespace ZvukPlayer.Models;

public enum CardKind { Release, Artist, Playlist }

/// <summary>Карточка релиза/артиста/плейлиста для горизонтальных списков и сеток.</summary>
public sealed class CardItem
{
    public string Id { get; init; } = "";
    public CardKind Kind { get; init; }
    public string Title { get; init; } = "";
    public string? Subtitle { get; init; }
    public string? CoverUrl { get; init; }
    /// <summary>Радиус скругления обложки: артисты — круг, остальные — 8.</summary>
    public double CoverRadius => Kind == CardKind.Artist ? 76 : 8;

    /// <summary>Имени артиста в оригинале отведены две строки (ArtistThumbnailView),
    /// названию релиза и плейлиста — одна (ReleaseThumbnailView).</summary>
    public int TitleLines => Kind == CardKind.Artist ? 2 : 1;

    public static CardItem FromRelease(SimpleRelease r) => new()
    {
        Id = r.Id, Kind = CardKind.Release, Title = r.Title,
        Subtitle = string.Join(", ", r.Artists.Select(a => a.Title)),
        CoverUrl = r.Image?.GetUrl(300, 300)
    };

    public static CardItem FromRelease(Release r) => new()
    {
        Id = r.Id, Kind = CardKind.Release, Title = r.Title,
        Subtitle = string.Join(", ", r.Artists.Select(a => a.Title)),
        CoverUrl = r.Image?.GetUrl(300, 300)
    };

    public static CardItem FromArtist(SimpleArtist a) => new()
    {
        Id = a.Id, Kind = CardKind.Artist, Title = a.Title, CoverUrl = a.Image?.GetUrl(300, 300)
    };

    public static CardItem FromArtist(Artist a) => new()
    {
        Id = a.Id, Kind = CardKind.Artist, Title = a.Title, CoverUrl = a.Image?.GetUrl(300, 300)
    };

    public static CardItem FromPlaylist(SimplePlaylist p) => new()
    {
        Id = p.Id, Kind = CardKind.Playlist, Title = p.Title, CoverUrl = p.Image?.GetUrl(300, 300)
    };

    public static CardItem FromPlaylist(Playlist p) => new()
    {
        Id = p.Id, Kind = CardKind.Playlist, Title = p.Title, CoverUrl = p.Image?.GetUrl(300, 300)
    };

    public static CardItem FromCollectionRelease(CollectionRelease r) => new()
    {
        Id = r.Id, Kind = CardKind.Release, Title = r.Title,
        Subtitle = string.Join(", ", r.Artists.Select(a => a.Title)),
        CoverUrl = r.Image?.GetUrl(300, 300)
    };

    public static CardItem FromCollectionArtist(CollectionArtist a) => new()
    {
        Id = a.Id, Kind = CardKind.Artist, Title = a.Title, CoverUrl = a.Image?.GetUrl(300, 300)
    };

    public static CardItem FromCollectionPlaylist(CollectionPlaylist p) => new()
    {
        Id = p.Id, Kind = CardKind.Playlist, Title = p.Title, CoverUrl = (p.Image ?? p.CoverV1)?.GetUrl(300, 300)
    };
}

/// <summary>Именованная секция карточек (на главной, в поиске, в медиатеке).</summary>
public sealed class CardSection
{
    public string Title { get; init; } = "";
    public IReadOnlyList<CardItem> Items { get; init; } = Array.Empty<CardItem>();
}

/// <summary>Секция с нумерованным списком треков редакционного плейлиста
/// (grid-секции типа "content" в «Популярном», как в оригинале). Очередь — весь плейлист.</summary>
public sealed class TrackListSection
{
    public string Title { get; init; } = "";
    public string PlaylistId { get; init; } = "";
    public IReadOnlyList<TrackItem> Tracks { get; init; } = Array.Empty<TrackItem>();
}

/// <summary>Карточка радиостанции в каталоге. У станции нет своей страницы — нажатие включает эфир.</summary>
public partial class RadioItem : ObservableObject
{
    public required RadioStation Station { get; init; }
    public string Id => Station.Id;
    public string Name => Station.Name;
    public string? LogoUrl => Station.LogoColored?.Png ?? Station.LogoWhite?.Png ?? Station.LogoBlack?.Png;

    /// <summary>Эта станция сейчас в эфире — подсвечиваем подпись.</summary>
    [ObservableProperty] public partial bool IsCurrent { get; set; }
}

/// <summary>Элемент, который список треков умеет показать строкой: сам трек плюс
/// необязательная приписка справа (в истории — когда слушали).</summary>
public interface ITrackRowItem
{
    TrackItem Track { get; }
    string? Note { get; }
}

/// <summary>Трек в списках и очереди воспроизведения.</summary>
public partial class TrackItem : ObservableObject
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string ArtistsString { get; init; } = "";
    public string DurationString { get; init; } = "";
    public int DurationSeconds { get; init; }
    public string? CoverUrl { get; init; }
    public string? CoverUrlLarge { get; init; }
    public bool Explicit { get; init; }
    public string? ReleaseId { get; init; }
    /// <summary>Название альбома — нужно скробблингу, Last.fm сопоставляет по строкам.</summary>
    public string? ReleaseTitle { get; init; }
    public IReadOnlyList<SimpleArtist> Artists { get; init; } = Array.Empty<SimpleArtist>();

    // Частичное свойство (не поле) — иначе CsWinRT/XamlCompiler падает при x:Bind (MVVMTK0045).
    [ObservableProperty]
    public partial bool IsLiked { get; set; }

    public static TrackItem FromTrack(Track t) => new()
    {
        Id = t.Id, Title = t.Title, ArtistsString = t.ArtistsString,
        DurationString = t.DurationString, DurationSeconds = t.Duration,
        CoverUrl = t.Release?.Image?.GetUrl(96, 96), Explicit = t.Explicit,
        CoverUrlLarge = t.Release?.Image?.GetUrl(600, 600),
        ReleaseId = t.Release?.Id, ReleaseTitle = t.Release?.Title, Artists = t.Artists, IsLiked = t.IsLiked
    };

    public static TrackItem FromSimple(SimpleTrack t) => new()
    {
        Id = t.Id, Title = t.Title, ArtistsString = t.ArtistsString,
        DurationString = t.DurationString, DurationSeconds = t.Duration,
        CoverUrl = t.Release?.Image?.GetUrl(96, 96), Explicit = t.Explicit,
        CoverUrlLarge = t.Release?.Image?.GetUrl(600, 600),
        ReleaseId = t.Release?.Id, ReleaseTitle = t.Release?.Title, Artists = t.Artists
    };

    // Where(t => t is not null): API иногда отдаёт null-элементы в списках (недоступные треки) — STJ кладёт их как есть.
    public static IReadOnlyList<TrackItem> FromTracks(IEnumerable<Track> tracks) => tracks.Where(t => t is not null).Select(FromTrack).ToArray();
    public static IReadOnlyList<TrackItem> FromSimple(IEnumerable<SimpleTrack> tracks) => tracks.Where(t => t is not null).Select(FromSimple).ToArray();

    /// <summary>Минимальный SimpleTrack для истории прослушиваний и очереди.</summary>
    public SimpleTrack ToSimpleTrack() => new(Id, Title, DurationSeconds, Explicit, Artists,
        ReleaseId != null ? new SimpleRelease(Id: ReleaseId) : null);
}
