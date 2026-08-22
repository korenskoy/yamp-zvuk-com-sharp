using Microsoft.Extensions.DependencyInjection;

namespace ZvukPlayer.Services;

/// <summary>Контейнер зависимостей приложения (синглтоны сервисов).</summary>
public static class AppServices
{
    private static IServiceProvider? _provider;

    public static void Init()
    {
        var services = new ServiceCollection();
        services.AddSingleton<AuthService>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<LogService>();
        services.AddSingleton<ZvukService>();
        services.AddSingleton<CacheService>();
        services.AddSingleton<CollectionService>();
        services.AddSingleton<LastFmService>();
        services.AddSingleton<ListeningHistoryStore>();
        services.AddSingleton<NavigationService>();
        services.AddSingleton<NewsService>();
        services.AddSingleton<PlayerService>();
        _provider = services.BuildServiceProvider();
    }

    public static T Get<T>() where T : notnull =>
        (_provider ?? throw new InvalidOperationException("AppServices.Init не вызван")).GetRequiredService<T>();
}
