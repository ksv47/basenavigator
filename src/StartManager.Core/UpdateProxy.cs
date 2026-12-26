using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StartManager.Core;

/// <summary>How the program reaches GitHub for its own updates, as the original's page «PROXY» (issue #8). The system proxy is the
/// first value: a profile of an older build has no such field and keeps working through it.</summary>
public enum UpdateProxyMode { System, None, Manual }

/// <summary>The settings of the profile. The password is not here: it lives in <see cref="PasswordVault"/>.</summary>
public sealed record UpdateProxySettings
{
    public UpdateProxyMode Mode { get; init; }
    public string Server { get; init; } = "";
    public string Port { get; init; } = "";
    public string User { get; init; } = "";
    /// <summary>Fields of another version, kept through loads and saves.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }

    private const int MaxLength = 255;

    /// <summary>What a profile may hold. An incomplete manual proxy does not make the profile unreadable: it is refused by the
    /// settings window and by the update itself (<see cref="Address"/>).</summary>
    public void Validate()
    {
        if (!Enum.IsDefined(Mode) || new[] { Server, Port, User }.Any(x => x is null || x.Length > MaxLength || x.Any(char.IsControl)))
            throw new InvalidDataException("Повреждены настройки прокси для обновлений.");
    }

    /// <summary>The address of the manual proxy; an ArgumentException says what is wrong with it.</summary>
    public Uri Address()
    {
        var server = Server.Trim();
        if (server.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) server = server[7..].TrimEnd('/');
        LaunchAuthentication.CheckProxy(server, Port, "Прокси-сервер: укажите адрес и порт или выберите другой способ.");
        if (server.Contains("://", StringComparison.Ordinal)) throw new ArgumentException("Поддерживается только HTTP-прокси: укажите адрес без «https://» и «socks://».");
        if (server.IndexOfAny(['/', '@', '?', '#', '\\']) >= 0 || !Uri.TryCreate($"http://{server}:{Port.Trim()}", UriKind.Absolute, out var address) || address.Host.Length == 0)
            throw new ArgumentException("Адрес прокси-сервера: укажите только имя или IP-адрес, порт — в отдельном поле.");
        return address;
    }
}

/// <summary>The proxy ready for use, with its password. A class, not a record: its text never shows the password.</summary>
public sealed class UpdateProxy
{
    // One value beside those of the bases: the vault names it «<list>/<base>/<role>», and no list has this key.
    private const string VaultSource = "update-proxy";
    private static readonly string[] Variables = ["HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY", "NO_PROXY"];

    private readonly UpdateProxyMode mode;
    private readonly Uri? address;
    private readonly string user = "", password = "";

    private UpdateProxy(UpdateProxyMode mode) => this.mode = mode;
    private UpdateProxy(Uri address, string user, string password)
    { mode = UpdateProxyMode.Manual; this.address = address; this.user = user; this.password = password; }

    public static UpdateProxy System { get; } = new(UpdateProxyMode.System);

    /// <summary>The proxy of a profile. Throws when the manual one is incomplete or its saved password cannot be read.</summary>
    public static UpdateProxy Read(UpdateProxySettings settings, string settingsPath)
    {
        if (settings.Mode != UpdateProxyMode.Manual) return settings.Mode == UpdateProxyMode.System ? System : new(settings.Mode);
        var user = settings.User.Trim();
        return new(settings.Address(), user, user.Length == 0 ? "" : SavedPassword(settings, settingsPath) ?? "");
    }

    /// <summary>The saved password of this very proxy and user; null when there is none (<see cref="ProxyPassword"/>).</summary>
    public static string? SavedPassword(UpdateProxySettings settings, string settingsPath) => ProxyPassword.Unpack(settings.Server, settings.Port, settings.User,
        new PasswordVault(settingsPath).Get(new Library(), VaultSource, Guid.Empty, PasswordRole.Proxy));

    /// <summary>Saves the password for this proxy and user; an empty one removes what was saved.</summary>
    public static void SavePassword(UpdateProxySettings settings, string settingsPath, string? password)
    {
        var vault = new PasswordVault(settingsPath);
        if (string.IsNullOrEmpty(password) && !File.Exists(vault.PathName)) return;
        vault.Write(VaultSource, Guid.Empty, new Dictionary<PasswordRole, string?>
        {
            [PasswordRole.Proxy] = string.IsNullOrEmpty(password) ? null : ProxyPassword.Pack(settings.Server, settings.Port, settings.User, password)
        });
    }

    /// <summary>The connection of HttpClient. Without a name the account of the Windows session answers the proxy (NTLM, Kerberos);
    /// a proxy that asks for a name and password (Basic) never gets that account.</summary>
    internal SocketsHttpHandler Handler()
    {
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(10) };
        var session = OperatingSystem.IsWindows() ? CredentialCache.DefaultCredentials : null;
        if (mode == UpdateProxyMode.None) handler.UseProxy = false;
        else if (mode == UpdateProxyMode.System) handler.DefaultProxyCredentials = session;
        else handler.Proxy = new WebProxy(address!) { Credentials = user.Length == 0 ? session : Login() };
        return handler;
    }

    private NetworkCredential Login() => user.Split('\\', 2) is [{ Length: > 0 } domain, var name] ? new(name, password, domain) : new(user, password);

    /// <summary>gh reads its proxy from the environment only: that of its own process is changed. The system way leaves it as it is.</summary>
    internal void Apply(ProcessStartInfo start)
    {
        if (mode == UpdateProxyMode.System) return;
        foreach (var name in Variables) { start.Environment.Remove(name); start.Environment.Remove(name.ToLowerInvariant()); }
        if (mode == UpdateProxyMode.Manual) start.Environment["HTTPS_PROXY"] = $"http://{UserInfo}{address!.Authority}";
    }

    private string UserInfo => user.Length == 0 ? "" : $"{Uri.EscapeDataString(user)}:{Uri.EscapeDataString(password)}@";

    /// <summary>The output of gh without the name and password it may repeat from the address.</summary>
    internal string Clean(string text)
    {
        if (user.Length > 0) text = text.Replace(UserInfo, "", StringComparison.Ordinal);
        foreach (var secret in new[] { password, Uri.EscapeDataString(password) })
            if (secret.Length > 0) text = text.Replace(secret, "***", StringComparison.Ordinal);
        return text;
    }

    /// <summary>What to do when the proxy refuses (HTTP 407).</summary>
    internal ProxyAuthenticationException Refused(Exception? inner = null) => new(user.Length > 0
        ? "Прокси-сервер не принял имя и пароль (HTTP 407). Проверьте их: Настройки → Прокси."
        : "Прокси-сервер требует авторизацию (HTTP 407). Укажите имя и пароль: Настройки → Прокси → «Ручная настройка прокси».", inner);
}

/// <summary>The proxy wants another name or password: GitHub was not reached, so advice about gh and repositories does not apply.</summary>
public sealed class ProxyAuthenticationException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

/// <summary>Releases cannot be asked for: the settings of the proxy do not allow it. The local work of <see cref="Updater"/> goes on.</summary>
public sealed class UnavailableReleaseSource(Exception reason) : IReleaseSource
{
    public ReleaseInfo Latest() => throw Failure();
    public void Download(ReleaseInfo release, IReadOnlyList<string> assets, string directory) => throw Failure();
    private InvalidOperationException Failure() => new("Прокси для обновлений: " + LegacyImport.ErrorMessage(reason), reason);
}
