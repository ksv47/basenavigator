using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// Issue #8: updates through a proxy that wants a name and password (HTTP 407).
public sealed class UpdateProxyTests : IDisposable
{
    private readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "bn-proxy-" + Guid.NewGuid().ToString("N"))).FullName;
    private string Settings => Path.Combine(folder, "library.json");
    public void Dispose() => Directory.Delete(folder, true);

    private const string Secret = "p@ss:w/rd";
    private static UpdateProxySettings Manual(int port = 8080, string user = "ivan", string server = "127.0.0.1") =>
        new() { Mode = UpdateProxyMode.Manual, Server = server, Port = port.ToString(), User = user };

    /// <summary>A proxy with Basic: 407 until the name and password are right, then «GET» is answered and «CONNECT» gets 502 (no
    /// network in a test). It keeps the request lines and what was sent to log in.</summary>
    private sealed class LocalProxy : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly string expected;
        public List<string> Requests { get; } = [];
        public List<string?> Logins { get; } = [];
        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        public LocalProxy(string login)
        {
            expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(login));
            listener.Start();
            _ = Task.Run(async () =>
            {
                try { while (true) _ = Serve(await listener.AcceptTcpClientAsync()); }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
            });
        }

        private async Task Serve(TcpClient client)
        {
            using (client)
            using (var reader = new StreamReader(client.GetStream(), Encoding.ASCII))
                try
                {
                    while (await reader.ReadLineAsync() is { Length: > 0 } request)
                    {
                        string? login = null;
                        while (await reader.ReadLineAsync() is { Length: > 0 } header)
                            if (header.StartsWith("Proxy-Authorization:", StringComparison.OrdinalIgnoreCase)) login = header[20..].Trim();
                        lock (Requests) { Requests.Add(request); Logins.Add(login); }
                        var answer = login != expected ? "407 Proxy Authentication Required\r\nProxy-Authenticate: Basic realm=\"test\""
                            : request.StartsWith("CONNECT", StringComparison.Ordinal) ? "502 Bad Gateway" : "200 OK";
                        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {answer}\r\nContent-Length: 0\r\n\r\n"));
                    }
                }
                catch (IOException) { }
        }

        public void Dispose() => listener.Stop();
    }

    private UpdateProxy Read(UpdateProxySettings settings, string? password)
    {
        UpdateProxy.SavePassword(settings, Settings, password);
        return UpdateProxy.Read(settings, Settings);
    }

    [Theory, InlineData("ivan", "ivan"), InlineData("CORP\\ivan", "CORP\\ivan")]
    public async Task TheSavedNameAndPasswordOpenTheProxy(string user, string sent)
    {
        using var proxy = new LocalProxy($"{sent}:{Secret}");
        using var client = new HttpClient(Read(Manual(proxy.Port, user), Secret).Handler());
        using var answer = await client.GetAsync("http://releases.invalid/latest");
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.StartsWith("GET http://releases.invalid/latest", proxy.Requests[^1]);
    }

    // The tunnel of HTTPS, as in the report of the issue: refused without a login, passed with the right one.
    [Fact]
    public void ARefusedTunnelIsSaidWithoutAdviceAboutGitHub()
    {
        using var proxy = new LocalProxy("ivan:" + Secret);
        var missing = new GitHubReleaseSource(gh: Path.Combine(folder, "no-gh"));
        Exception Failure(UpdateProxy settings) => Assert.ThrowsAny<InvalidOperationException>(() =>
            new FallbackReleaseSource(new GitHubHttpReleaseSource(proxy: settings), missing).Latest());

        var wrong = Failure(Read(Manual(proxy.Port), "wrong"));
        Assert.Equal("Не удалось проверить выпуски: Прокси-сервер не принял имя и пароль (HTTP 407). Проверьте их: Настройки → Прокси.", wrong.Message);
        Assert.DoesNotContain("wrong", wrong.ToString());
        // A name with an empty password and no name at all. On Windows the account of the session is not given to a Basic proxy.
        Assert.Contains("не принял имя и пароль", Failure(Read(Manual(proxy.Port), null)).Message);
        Assert.Contains("требует авторизацию", Failure(Read(Manual(proxy.Port, ""), null)).Message);
        Assert.All(proxy.Logins, x => Assert.True(x is null || x.StartsWith("Basic ", StringComparison.Ordinal)));

        var passed = Failure(Read(Manual(proxy.Port), Secret));
        Assert.DoesNotContain("407", passed.Message);
        Assert.Contains("gh auth login", passed.Message);
        Assert.StartsWith("CONNECT api.github.com:443", proxy.Requests[^1]);
        Assert.DoesNotContain(Secret, passed.ToString());
    }

    private sealed class Refusing(string status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => throw new HttpRequestException(
            HttpRequestError.ProxyTunnelError, $"The proxy tunnel request to proxy 'http://proxy407.example:4070/' failed with status code '{status}'.");
    }

    // The digits in the address of the proxy are not its answer.
    [Theory, InlineData("407", true), InlineData("503", false)]
    public void OnlyTheStatusOfTheTunnelIsARefusal(string status, bool refused)
    {
        using var handler = new Refusing(status);
        var error = Assert.ThrowsAny<InvalidOperationException>(() => new GitHubHttpReleaseSource(handler: handler).Latest());
        Assert.Equal(refused, error is ProxyAuthenticationException);
    }

    private sealed class Failing(Exception error) : IReleaseSource
    {
        public ReleaseInfo Latest() => throw error;
        public void Download(ReleaseInfo release, IReadOnlyList<string> assets, string directory) => throw error;
    }

    // gh is installed but not logged in: its advice does not hide the refusal of the proxy.
    [Fact]
    public void TheRefusalOfTheProxyOutweighsWhatGhSays()
    {
        var source = new FallbackReleaseSource(new Failing(Read(Manual(), Secret).Refused()), new Failing(new InvalidOperationException("Выполните «gh auth login» и повторите.")));
        var release = new ReleaseInfo(new(1, 0), "v1.0", "", null) { AssetUrls = new Dictionary<string, string>() };
        foreach (var error in new[] { Assert.Throws<InvalidOperationException>(source.Latest), Assert.Throws<InvalidOperationException>(() => source.Download(release, [], folder)) })
        {
            Assert.EndsWith("Прокси-сервер не принял имя и пароль (HTTP 407). Проверьте их: Настройки → Прокси.", error.Message);
            Assert.DoesNotContain("gh auth login", error.Message);
        }
    }

    [Fact]
    public void TheWaysOfTheProxyReachHttpClient()
    {
        using var none = UpdateProxy.Read(new() { Mode = UpdateProxyMode.None }, Settings).Handler();
        Assert.False(none.UseProxy);
        using var system = UpdateProxy.Read(new(), Settings).Handler();
        Assert.True(system.UseProxy); Assert.Null(system.Proxy);
        Assert.Same(OperatingSystem.IsWindows() ? CredentialCache.DefaultCredentials : null, system.DefaultProxyCredentials);
        using var manual = UpdateProxy.Read(Manual(3128, "", "proxy.example"), Settings).Handler();
        Assert.Equal(new Uri("http://proxy.example:3128/"), manual.Proxy!.GetProxy(new("https://api.github.com/")));
        Assert.Same(OperatingSystem.IsWindows() ? CredentialCache.DefaultCredentials : null, manual.Proxy.Credentials);
    }

    [Fact]
    public void GhGetsTheProxyInItsOwnEnvironmentOnly()
    {
        ProcessStartInfo Start()
        {
            var start = new ProcessStartInfo("gh");
            start.Environment["HTTPS_PROXY"] = "http://old:1"; start.Environment["http_proxy"] = "http://old:1"; start.Environment["NO_PROXY"] = "github.com";
            return start;
        }
        string[] Proxies(ProcessStartInfo x) => [.. x.Environment.Keys.Where(y => y.ToUpperInvariant() is "HTTPS_PROXY" or "HTTP_PROXY" or "ALL_PROXY" or "NO_PROXY")];
        var system = Start(); UpdateProxy.System.Apply(system);
        Assert.Equal("http://old:1", system.Environment["HTTPS_PROXY"]);
        var none = Start(); UpdateProxy.Read(new() { Mode = UpdateProxyMode.None }, Settings).Apply(none);
        Assert.Empty(Proxies(none));
        var start = Start(); var manual = Read(Manual(user: "CORP\\ivan"), Secret); manual.Apply(start);
        Assert.Equal("http://CORP%5Civan:p%40ss%3Aw%2Frd@127.0.0.1:8080", start.Environment["HTTPS_PROXY"]);
        Assert.Equal(["HTTPS_PROXY"], Proxies(start));
        Assert.Empty(start.ArgumentList);
        var cleaned = manual.Clean($"proxyconnect {start.Environment["HTTPS_PROXY"]}: {Secret} refused");
        Assert.Equal("proxyconnect http://127.0.0.1:8080: *** refused", cleaned);
        Assert.DoesNotContain(Secret, manual.ToString());
    }

    // A saved password belongs to the address, port and user it was typed for.
    [Fact]
    public void ThePasswordStaysInTheVaultAndWithItsProxy()
    {
        var settings = Manual();
        UpdateProxy.SavePassword(settings, Settings, null);
        Assert.False(File.Exists(new PasswordVault(Settings).PathName));
        UpdateProxy.SavePassword(settings, Settings, Secret);
        Assert.Equal(Secret, UpdateProxy.SavedPassword(settings, Settings));
        Assert.Null(UpdateProxy.SavedPassword(settings with { Server = "other" }, Settings));
        Assert.Null(UpdateProxy.SavedPassword(settings with { Port = "1" }, Settings));
        Assert.Null(UpdateProxy.SavedPassword(settings with { User = "petr" }, Settings));
        Assert.DoesNotContain(Secret, File.ReadAllText(new PasswordVault(Settings).PathName));

        // The start of the program and the passwords of a base leave it alone.
        var vault = new PasswordVault(Settings);
        Assert.Equal(0, vault.RetireLegacy());
        vault.Write("list", Guid.NewGuid(), new Dictionary<PasswordRole, string?> { [PasswordRole.Proxy] = "base" });
        vault.Remove("list", Guid.Empty);
        Assert.Equal(Secret, UpdateProxy.SavedPassword(settings, Settings));

        // A moved portable folder keeps it.
        var moved = Directory.CreateDirectory(Path.Combine(folder, "moved")).FullName;
        foreach (var file in new[] { vault.PathName, vault.KeyPath }) File.Copy(file, Path.Combine(moved, Path.GetFileName(file)));
        var there = Path.Combine(moved, "library.json");
        var before = File.ReadAllText(Path.Combine(moved, "passwords.json"));
        // The keys of the lists follow the folder; the one of the updates is not a list.
        new PasswordVault(there).Write(ActivityStore.Source(Settings, ""), Guid.NewGuid(), new Dictionary<PasswordRole, string?> { [PasswordRole.Proxy] = "base" });
        new PasswordVault(there).Adopt(ProfileRelocation.Detect(Settings, [], there)!);
        Assert.NotEqual(before, File.ReadAllText(Path.Combine(moved, "passwords.json")));
        Assert.Equal(Secret, UpdateProxy.SavedPassword(settings, there));

        // Without its key the proxy is refused, not used with an empty password.
        File.Delete(vault.KeyPath);
        Assert.Throws<IOException>(() => UpdateProxy.Read(settings, Settings));
        UpdateProxy.Read(settings with { User = "" }, Settings);
    }

    [Fact]
    public void RemovingThePasswordRemovesIt()
    {
        UpdateProxy.SavePassword(Manual(), Settings, Secret);
        UpdateProxy.SavePassword(Manual(), Settings, "");
        Assert.Null(UpdateProxy.SavedPassword(Manual(), Settings));
    }

    [Fact]
    public void TheProfileKeepsTheProxyAndItsUnknownFields()
    {
        File.WriteAllText(Settings, "{\"Version\":1}");
        Assert.Equal(UpdateProxyMode.System, new LibraryStore(Settings).Load().UpdateProxy.Mode);
        File.WriteAllText(Settings, "{\"Version\":1,\"UpdateProxy\":{\"Mode\":2,\"Server\":\"proxy.example\",\"Port\":\"3128\",\"User\":\"ivan\",\"Later\":7}}");
        var store = new LibraryStore(Settings);
        var library = store.Load();
        store.Save(library with { UpdateProxy = library.UpdateProxy with { Port = "3129" } });
        var read = new LibraryStore(Settings).Load().UpdateProxy;
        Assert.Equal((UpdateProxyMode.Manual, "proxy.example", "3129", "ivan"), (read.Mode, read.Server, read.Port, read.User));
        Assert.Equal(7, read.Extra!["Later"].GetInt32());
    }

    [Theory, InlineData("{\"Mode\":9}"), InlineData("null"), InlineData("{\"Server\":null}"), InlineData("{\"User\":\"a\\nb\"}")]
    public void ADamagedProxyIsRefused(string json)
    {
        File.WriteAllText(Settings, "{\"Version\":1,\"UpdateProxy\":" + json + "}");
        Assert.Throws<InvalidDataException>(() => new LibraryStore(Settings).Load());
    }

    // An incomplete manual proxy keeps the profile readable; only the updates say what is missing.
    [Fact]
    public void AnIncompleteManualProxyStopsOnlyTheUpdates()
    {
        File.WriteAllText(Settings, "{\"Version\":1,\"UpdateProxy\":{\"Mode\":2}}");
        var settings = new LibraryStore(Settings).Load().UpdateProxy;
        var reason = Assert.Throws<ArgumentException>(() => UpdateProxy.Read(settings, Settings));
        var source = new UnavailableReleaseSource(reason);
        Assert.StartsWith("Прокси для обновлений: Прокси-сервер: укажите адрес и порт", Assert.Throws<InvalidOperationException>(source.Latest).Message);
        Assert.Throws<InvalidOperationException>(() => source.Download(new(new(1, 0), "v1.0", "", null), [], folder));
    }

    [Theory]
    [InlineData("proxy.example", "8080", "http://proxy.example:8080/")]
    [InlineData(" http://proxy.example/ ", " 8080 ", "http://proxy.example:8080/")]
    [InlineData("10.0.0.1", "80", "http://10.0.0.1/")]
    [InlineData("[::1]", "8080", "http://[::1]:8080/")]
    [InlineData("proxy.example:8080", "8080", null)]
    [InlineData("https://proxy.example", "8080", null)]
    [InlineData("socks5://proxy.example", "8080", null)]
    [InlineData("ivan@example.com", "8080", null)]
    [InlineData("proxy.example/path", "8080", null)]
    [InlineData("proxy example", "8080", null)]
    [InlineData("proxy.example", "0", null)]
    [InlineData("proxy.example", "", null)]
    public void TheAddressIsAHostAndAPort(string server, string port, string? expected)
    {
        var settings = new UpdateProxySettings { Mode = UpdateProxyMode.Manual, Server = server, Port = port };
        if (expected is null) Assert.Throws<ArgumentException>(settings.Address);
        else Assert.Equal(expected, settings.Address().ToString());
    }
}
