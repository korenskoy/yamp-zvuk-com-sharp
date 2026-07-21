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

    private string? _memoryToken;
    private bool _vaultBroken;

    public string? LoadToken()
    {
        if (_memoryToken != null) return _memoryToken;
        if (_vaultBroken) return null;
        try
        {
            var credential = new PasswordVault().Retrieve(Resource, UserName);
            credential.RetrievePassword();
            return credential.Password;
        }
        catch (Exception ex) when (ex is not UnauthorizedAccessException)
        {
            // NotFound — токена ещё нет; COMException и т.п. — vault недоступен.
            if (ex.HResult != unchecked((int)0x80070490)) _vaultBroken = true;
            return null;
        }
    }

    public void SaveToken(string token)
    {
        _memoryToken = token;
        if (_vaultBroken) return;
        try
        {
            ClearVault();
            new PasswordVault().Add(new PasswordCredential(Resource, UserName, token));
        }
        catch { _vaultBroken = true; }
    }

    public void ClearToken()
    {
        _memoryToken = null;
        if (!_vaultBroken) ClearVault();
    }

    private static void ClearVault()
    {
        try { new PasswordVault().Remove(new PasswordCredential(Resource, UserName, "")); }
        catch { /* уже пусто */ }
    }
}
