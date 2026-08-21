using Windows.Security.Credentials;

namespace ZvukPlayer.Services;

/// <summary>
/// Хранение токена Zvuk в Windows Credential Locker (PasswordVault).
/// Токен — полный доступ к аккаунту, в открытом виде на диск не пишем.
/// Если vault недоступен (unpackaged-ограничения), токен живёт только в памяти сессии.
/// </summary>
public sealed class AuthService
{
    private const string Resource = "ZvukPlayer";
    private const string UserName = "zvuk-token";
    private const string LastFmUserName = "lastfm-session";

    private string? _memoryToken;
    private bool _vaultBroken;

    public string? LoadToken() => _memoryToken ?? Retrieve(UserName);

    public void SaveToken(string token)
    {
        _memoryToken = token;
        if (_vaultBroken) return;
        try
        {
            ClearVault(UserName);
            new PasswordVault().Add(new PasswordCredential(Resource, UserName, token));
        }
        catch { _vaultBroken = true; }
    }

    public void ClearToken()
    {
        _memoryToken = null;
        if (!_vaultBroken) ClearVault(UserName);
    }

    /// <summary>Ключ сессии Last.fm — такой же секрет, как токен Zvuk, и лежит там же.</summary>
    public string? LoadLastFmSession() => Retrieve(LastFmUserName);

    public void SaveLastFmSession(string sessionKey)
    {
        if (_vaultBroken) return;
        ClearVault(LastFmUserName);
        try { new PasswordVault().Add(new PasswordCredential(Resource, LastFmUserName, sessionKey)); }
        catch { _vaultBroken = true; }
    }

    public void ClearLastFmSession() => ClearVault(LastFmUserName);

    private string? Retrieve(string userName)
    {
        if (_vaultBroken) return null;
        try
        {
            var credential = new PasswordVault().Retrieve(Resource, userName);
            credential.RetrievePassword();
            return credential.Password;
        }
        catch (Exception ex) when (ex is not UnauthorizedAccessException)
        {
            // NotFound — секрета ещё нет; COMException и т.п. — vault недоступен.
            if (ex.HResult != unchecked((int)0x80070490)) _vaultBroken = true;
            return null;
        }
    }

    private static void ClearVault(string userName)
    {
        try { new PasswordVault().Remove(new PasswordCredential(Resource, userName, "")); }
        catch { /* уже пусто */ }
    }
}
