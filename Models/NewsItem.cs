using ZvukApiSharp.Models;

namespace ZvukPlayer.Models;

/// <summary>Что открывать по клику на новости. У эпизодов и книг в плеере страниц нет — строка не кликается.</summary>
public enum NewsKind { Release, Episode, Book, Playlist }

/// <summary>
/// Строка ленты новостей — порт NotificationRowView. Union уведомления разворачивается
/// в плоский набор строк ещё во ViewModel: в XAML остаётся один шаблон на все четыре вида,
/// без DataTemplateSelector (см. граблю 13 в AGENTS.md).
/// </summary>
public sealed class NewsItem
{
    public required NewsKind Kind { get; init; }
    /// <summary>Идентификатор для навигации: релиз или плейлист.</summary>
    public string? TargetId { get; init; }
    /// <summary>Трек эпизода — единственное, что из подкаста умеет играть плеер.</summary>
    public string? TrackId { get; init; }
    /// <summary>Автор новости: артист, подкаст, автор книги или профиль друга.</summary>
    public string? AuthorName { get; init; }
    public string? AuthorImageUrl { get; init; }
    /// <summary>Что именно сделал друг («добавил 3 трека в плейлист») — над заголовком, как в оригинале.</summary>
    public string? Action { get; init; }
    public string Title { get; init; } = "";
    /// <summary>Артисты релиза, авторы книги, длительность эпизода.</summary>
    public string? Line2 { get; init; }
    /// <summary>Тип релиза или число треков в плейлисте.</summary>
    public string? Line3 { get; init; }
    public string? CoverUrl { get; init; }
    public string When { get; init; } = "";
    /// <summary>Момент события — по нему лента разбивается на дни.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Есть ли куда вести по клику: у эпизода и книги страницы нет.</summary>
    public bool CanOpen => TargetId != null && Kind is NewsKind.Release or NewsKind.Playlist;

    /// <summary>Строка, из которой можно собрать очередь: релиз, плейлист или трек эпизода.</summary>
    public bool IsPlayable => Kind switch
    {
        NewsKind.Release or NewsKind.Playlist => TargetId != null,
        NewsKind.Episode => TrackId != null,
        _ => false
    };

    /// <summary>Разворачивает тело уведомления в строку. null — тип, которого мы не знаем.</summary>
    public static NewsItem? FromNotification(ZvukNotification notification)
    {
        var when = FormatWhen(notification.CreatedAt);
        var at = DateTimeOffset.TryParse(notification.CreatedAt, out var parsed) ? parsed.ToLocalTime() : DateTimeOffset.Now;
        return notification.Body switch
        {
            NewReleaseNotification { Release: { } release } n => new NewsItem
            {
                Kind = NewsKind.Release,
                TargetId = release.Id,
                AuthorName = n.Author?.Title,
                AuthorImageUrl = n.Author?.Image?.GetUrl(40, 40),
                Title = release.Title,
                Line2 = release.ArtistsString,
                Line3 = ReleaseTypeName(release.Type),
                CoverUrl = release.Image?.GetUrl(160, 160),
                When = when,
                CreatedAt = at
            },
            NewPodcastEpisodeNotification { Episode: { } episode } => new NewsItem
            {
                Kind = NewsKind.Episode,
                TrackId = episode.TrackId,
                AuthorName = episode.Podcast?.Title,
                AuthorImageUrl = episode.Podcast?.Image?.GetUrl(40, 40),
                Title = episode.Title,
                Line2 = episode.Duration > 0 ? episode.DurationString : null,
                CoverUrl = episode.Image?.GetUrl(160, 160),
                When = when,
                CreatedAt = at
            },
            NewBookNotification { Book: { } book } n => new NewsItem
            {
                Kind = NewsKind.Book,
                TargetId = book.Id,
                AuthorName = n.Author?.Rname,
                AuthorImageUrl = n.Author?.Image?.GetUrl(40, 40),
                Title = book.Title,
                Line2 = book.AuthorsString,
                CoverUrl = book.Image?.GetUrl(160, 160),
                When = when,
                CreatedAt = at
            },
            NewProfilePlaylistNotification { Playlist: { } playlist } n =>
                Playlist(playlist, n.Author, "создал плейлист", when, at),
            PlaylistTracksAddedNotification { Playlist: { } playlist } n =>
                Playlist(playlist, n.Author, $"добавил {n.AddedTracksCount} {TrackWord(n.AddedTracksCount)} в плейлист", when, at),
            PlaylistLikedNotification { Playlist: { } playlist } n =>
                Playlist(playlist, n.Author, "лайкнул плейлист", when, at),
            _ => null
        };
    }

    private static NewsItem Playlist(NotificationPlaylist playlist, NotificationProfileAuthor? author, string action, string when, DateTimeOffset at) => new()
    {
        Kind = NewsKind.Playlist,
        TargetId = playlist.Id,
        AuthorName = author?.Name,
        AuthorImageUrl = author?.Image?.GetUrl(40, 40),
        Action = action,
        Title = playlist.Title,
        Line2 = $"{playlist.TrackCount} {TrackWord(playlist.TrackCount)}",
        CoverUrl = playlist.Cover?.GetUrl(160, 160),
        When = when,
        CreatedAt = at
    };

    private static string ReleaseTypeName(string? type) => type?.ToLowerInvariant() switch
    {
        null => "",
        "single" => "Сингл",
        "album" => "Альбом",
        "ep" => "EP",
        "compilation" => "Сборник",
        _ => type
    };

    /// <summary>Относительное время справа: минуты, часы, дальше дата (порт formatRelativeDate).</summary>
    private static string FormatWhen(string createdAt)
    {
        if (!DateTimeOffset.TryParse(createdAt, out var at)) return "";
        var ago = DateTimeOffset.Now - at;
        if (ago.TotalHours < 1) return $"{Math.Max(1, (int)ago.TotalMinutes)} мин";
        if (ago.TotalDays < 1) return $"{(int)ago.TotalHours} ч";
        return at.Year == DateTimeOffset.Now.Year
            ? at.ToLocalTime().ToString("d MMMM", NewsCulture)
            : at.ToLocalTime().ToString("d MMMM, yyyy 'г'", NewsCulture);
    }

    internal static readonly System.Globalization.CultureInfo NewsCulture = new("ru-RU");

    internal static string TrackWord(int count)
    {
        if (count % 100 is >= 11 and <= 19) return "треков";
        return (count % 10) switch { 1 => "трек", >= 2 and <= 4 => "трека", _ => "треков" };
    }
}

/// <summary>Новости одного дня: «Сегодня», «Вчера», дальше дата — как в оригинале.</summary>
public sealed class NewsGroup
{
    public required string Label { get; init; }
    public required IReadOnlyList<NewsItem> Items { get; init; }
}
