using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// Branches of the saved passwords and of the start keys that the vault fixtures of AuthenticationTests do not reach: names in
// «passwords.json» this build never writes, a vault without its file or its key, a notice without a saved password, and the page
// keys for a designer without a repository user or a repository password.
public sealed class VaultCoverageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "bn-vault-cov-" + Guid.NewGuid().ToString("N"));
    private string Settings => Path.Combine(root, "Settings", "settings.json");
    private static readonly Guid Base = Guid.Parse("33333333-3333-4333-8444-555555555501");
    private static readonly Guid Other = Guid.Parse("33333333-3333-4333-8444-555555555502");
    private static readonly Library Lib = new();
    private string Source => ActivityStore.Source(Settings, "");

    public VaultCoverageTests() => Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
    public void Dispose() => Directory.Delete(root, true);

    // A vault file written by hand: «passwords.json» and «passwords.key» of a folder, as an earlier build or another program may
    // leave them. Every value is sealed exactly as this build seals it, so only the names differ.
    private static string Seal(byte[] key, string name, string password)
    {
        var plain = Encoding.UTF8.GetBytes(password);
        var output = new byte[28 + plain.Length];
        RandomNumberGenerator.Fill(output.AsSpan(0, 12));
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(output.AsSpan(0, 12), plain, output.AsSpan(28), output.AsSpan(12, 16), Encoding.UTF8.GetBytes("BaseNavigator password v1\0" + name));
        return Convert.ToBase64String(output);
    }

    private PasswordVault SealedVault(params (string Name, string Password)[] values)
    {
        var vault = new PasswordVault(Settings);
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(vault.KeyPath, key);
        var passwords = values.ToDictionary(x => x.Name, x => Seal(key, x.Name, x.Password));
        File.WriteAllText(vault.PathName, JsonSerializer.Serialize(new { Version = 1, Passwords = passwords }));
        return vault;
    }

    // A vault with only the notice of removed passwords of an earlier build (RetiredTotal/ShownUpTo/generation) and no key.
    private PasswordVault NoticeVault(int total, int shown, string generation)
    {
        var vault = new PasswordVault(Settings);
        File.WriteAllText(vault.PathName, JsonSerializer.Serialize(new
        { Version = 1, Passwords = new Dictionary<string, string>(), RetiredTotal = total, ShownUpTo = shown, RetiredGeneration = generation }));
        return vault;
    }

    private static Dictionary<string, string> SavedNames(PasswordVault vault)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(vault.PathName));
        return json.RootElement.GetProperty("Passwords").EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString()!);
    }

    private static (int Bases, int UpTo) Counts(RetiredNotice notice) => (notice.Bases, notice.UpTo);

    [Fact] public void NamesThisBuildNeverWritesAreNotGivenToABase()
    {
        var vault = SealedVault(
            ("noslash", "a"),
            ("/Enterprise", "b"),
            (Source + "/" + Base + "/UnknownRole", "c"),
            (Source + "/not-a-guid/Enterprise", "d"),
            (Source + "/" + Base + "/Enterprise", "valid"));
        var read = vault.Read(Lib, Source, Base).Passwords;
        var single = Assert.Single(read);
        Assert.Equal(PasswordRole.Enterprise, single.Key);
        Assert.Equal("valid", single.Value);
        // The whole value is found: no other base of the same list reads one.
        Assert.Equal("valid", vault.Get(Lib, Source, Base, PasswordRole.Enterprise));
    }

    [Fact] public void ForWithAnExplicitSourceReadsThatList()
    {
        var list = Path.Combine(root, "a.v8i");
        var source = ActivityStore.Source(Settings, list);
        var vault = new PasswordVault(Settings);
        vault.Write(source, Base, new Dictionary<PasswordRole, string?> { [PasswordRole.Enterprise] = "listed" });
        vault.Write(Source, Base, new Dictionary<PasswordRole, string?> { [PasswordRole.Enterprise] = "local" });
        var passwords = vault.For(Lib, source);
        Assert.Equal(source, passwords.Source);
        Assert.Equal("listed", passwords.Read(Base)[PasswordRole.Enterprise]);
        // The open list of the profile without an explicit source keeps its own value.
        Assert.Equal("local", vault.For(Lib).Read(Base)[PasswordRole.Enterprise]);
    }

    [Fact] public void RetireLegacyWithoutAFileDoesNothing()
    {
        var vault = new PasswordVault(Settings);
        Assert.Equal(0, vault.RetireLegacy());
        Assert.False(File.Exists(vault.PathName));
        Assert.False(File.Exists(vault.KeyPath));
    }

    [Fact] public void ALegacyValueIsRemovedBesideANameThisBuildNeverWrites()
    {
        var valid = Source + "/" + Other + "/Enterprise";
        var vault = SealedVault(("broken", "x"), (Base.ToString("D") + "/Enterprise", "old"), (valid, "kept"));
        Assert.Empty(vault.Read(Lib, Source, Base).Passwords);
        Assert.Equal(1, vault.RetireLegacy());
        Assert.Equal(["broken", valid], SavedNames(vault).Keys.Order());
        Assert.Equal("kept", vault.Get(Lib, Source, Other, PasswordRole.Enterprise));
        Assert.Equal((1, 1), Counts(vault.PendingRetired()));
        Assert.Equal(0, vault.RetireLegacy());
    }

    [Fact] public void ANoticeOfNothingOrOfNoPendingBaseIsNotAcknowledged()
    {
        var vault = NoticeVault(2, 2, "gen-1");
        Assert.Equal((0, 2), Counts(vault.PendingRetired()));
        vault.Acknowledge(new RetiredNotice(0, 0, "gen-1"));   // nothing shown: no write
        vault.Acknowledge(new RetiredNotice(2, 2, "gen-1"));   // no base pending: no write
        vault.Acknowledge(new RetiredNotice(2, 2));            // a snapshot without a generation: no write
        Assert.Equal((0, 2), Counts(vault.PendingRetired()));
        Assert.False(File.Exists(vault.KeyPath));
        // A notice with bases pending is acknowledged and leaves the pending state.
        var pending = NoticeVault(1, 0, "gen-3");
        Assert.Equal((1, 1), Counts(pending.PendingRetired()));
        pending.Acknowledge(new RetiredNotice(1, 1, "gen-3"));
        Assert.Equal((0, 1), Counts(pending.PendingRetired()));
    }

    [Fact] public void WriteWithoutChangesTouchesNoFile()
    {
        var vault = new PasswordVault(Settings);
        vault.Write(Source, Base, new Dictionary<PasswordRole, string?>());
        Assert.False(File.Exists(vault.PathName));
        Assert.False(File.Exists(vault.KeyPath));
        vault.Write(Source, Base, new Dictionary<PasswordRole, string?> { [PasswordRole.Enterprise] = "secret" });
        var written = File.ReadAllBytes(vault.PathName);
        vault.Write(Source, Base, new Dictionary<PasswordRole, string?>());
        Assert.Equal(written, File.ReadAllBytes(vault.PathName));
    }

    [Fact] public void AChangeThatChangesNothingDoesNotRewriteTheFile()
    {
        var vault = new PasswordVault(Settings);
        vault.Write(Source, Base, new Dictionary<PasswordRole, string?> { [PasswordRole.Enterprise] = "secret" });
        var written = File.ReadAllBytes(vault.PathName);
        var time = File.GetLastWriteTimeUtc(vault.PathName);
        Thread.Sleep(30);
        vault.Remove(Source, Other);   // this base has no saved role: the content stays the same
        Assert.Equal(written, File.ReadAllBytes(vault.PathName));
        Assert.Equal(time, File.GetLastWriteTimeUtc(vault.PathName));
        Assert.Equal("secret", vault.Get(Lib, Source, Base, PasswordRole.Enterprise));
        // The same number of values with another one: every saved value is compared before the write.
        vault.Write(Source, Base, new Dictionary<PasswordRole, string?> { [PasswordRole.Enterprise] = "changed" });
        Assert.Equal("changed", vault.Get(Lib, Source, Base, PasswordRole.Enterprise));
        // The same number again, but another role: the saved name is not found among the old ones.
        vault.Write(Source, Base, new Dictionary<PasswordRole, string?> { [PasswordRole.Enterprise] = "", [PasswordRole.Designer] = "designed" });
        Assert.Equal(new[] { PasswordRole.Designer }, vault.Read(Lib, Source, Base).Passwords.Keys.Order());
    }

    [Fact] public void ANoticeIsWrittenWithoutAKeyFile()
    {
        var vault = NoticeVault(2, 0, "gen-2");
        vault.Acknowledge(new RetiredNotice(2, 2, "gen-2"));
        Assert.Equal((0, 2), Counts(vault.PendingRetired()));
        Assert.False(File.Exists(vault.KeyPath));
    }

    [Fact] public void AKeyFileOfAWrongLengthIsRefused()
    {
        var vault = new PasswordVault(Settings);
        vault.Write(Source, Base, new Dictionary<PasswordRole, string?> { [PasswordRole.Enterprise] = "secret" });
        File.WriteAllBytes(vault.KeyPath, new byte[16]);
        var read = Assert.Throws<InvalidDataException>(() => vault.Read(Lib, Source, Base).Passwords);
        Assert.Contains("Файл ключа паролей повреждён", read.Message);
        var write = Assert.Throws<InvalidDataException>(() =>
            vault.Write(Source, Other, new Dictionary<PasswordRole, string?> { [PasswordRole.Enterprise] = "new" }));
        Assert.Contains("Файл ключа паролей повреждён", write.Message);
    }

    [Fact] public void TheFolderOfTheSettingsIsRequired()
    {
        var driveRoot = Path.GetPathRoot(Path.GetTempPath())!;
        var error = Assert.Throws<ArgumentException>(() => new PasswordVault(driveRoot));
        Assert.Contains("Не задан каталог настроек", error.Message);
    }

    [Fact] public void NullNamesOfThePageAreRefused()
    {
        static string Message(AuthenticationSettings settings) => Assert.Throws<ArgumentException>(settings.Validate).Message;
        const string text = "Повреждены параметры аутентификации.";
        Assert.Equal(text, Message(new AuthenticationSettings { EnterpriseUser = null! }));
        Assert.Equal(text, Message(new AuthenticationSettings { DesignerUser = null! }));
        Assert.Equal(text, Message(new AuthenticationSettings { RepositoryPath = null! }));
        Assert.Equal(text, Message(new AuthenticationSettings { RepositoryUser = null! }));
        // A filled page of the same fields is accepted.
        new AuthenticationSettings { EnterpriseUser = "user", DesignerUser = "Admin", RepositoryPath = "tcp://repo/erp", RepositoryUser = "dev" }.Validate();
    }

    private static BaseEntry Entry(AuthenticationSettings? authentication = null, bool ask = false) => new()
    { Id = Base, Name = "База", Kind = ConnectionKind.Server, Location = "server\\base", Authentication = authentication, AskCredentials = ask };

    [Fact] public void TheEnterprisePasswordIsPassedOnlyWhenItHasText()
    {
        var entry = Entry(new AuthenticationSettings { EnterpriseLogin = true, EnterpriseUser = "user" });
        Assert.Equal(["/N", "user", "/WA-"], LaunchAuthentication.Arguments(entry, false, _ => ""));
        Assert.Equal(["/N", "user", "/P", "secret", "/WA-"], LaunchAuthentication.Arguments(entry, false, _ => "secret"));
    }

    [Fact] public void TheRepositoryIsPassedByItsFolderItsUserAndItsPassword()
    {
        // The folder alone: no user, no password.
        var withoutUser = Entry(new AuthenticationSettings { Repository = true, RepositoryPath = "tcp://repo/erp", RepositoryUser = "" });
        Assert.Equal(["/ConfigurationRepositoryF", "tcp://repo/erp"], LaunchAuthentication.Arguments(withoutUser, true, _ => null));
        // The user without a saved password, and with one.
        var withUser = Entry(new AuthenticationSettings { Repository = true, RepositoryPath = "tcp://repo/erp", RepositoryUser = "dev" });
        Assert.Equal(["/ConfigurationRepositoryF", "tcp://repo/erp", "/ConfigurationRepositoryN", "dev"],
            LaunchAuthentication.Arguments(withUser, true, _ => ""));
        Assert.Equal(["/ConfigurationRepositoryF", "tcp://repo/erp", "/ConfigurationRepositoryN", "dev", "/ConfigurationRepositoryP", "secret"],
            LaunchAuthentication.Arguments(withUser, true, _ => "secret"));
        // The check box without a folder passes nothing.
        var withoutPath = Entry(new AuthenticationSettings { Repository = true, RepositoryPath = "", RepositoryUser = "dev" });
        Assert.Empty(LaunchAuthentication.Arguments(withoutPath, true, _ => "secret"));
    }

    [Fact] public void AnUnknownArgumentIsNoConflictAndTheKnownOnesAre()
    {
        // A key of another program in either list is not one of the page's.
        LaunchAuthentication.CheckConflicts(["/Unknown"], []);
        LaunchAuthentication.CheckConflicts(["/WA+"], ["/Unknown"]);
        // Every switch the page passes is recognised when no parameter repeats it.
        foreach (var key in new[] { "/WA", "/WSA", "/WSA+", "/WSA-", "/O", "/Proxy", "/NoProxy", "/PPASSWD", "-PPASSWD", "-PSrv", "-PPort", "-PUser", "-PPwd" })
            LaunchAuthentication.CheckConflicts([key], []);
        // The same key in the parameters is refused with its own name.
        Assert.Contains("/WSA", Assert.Throws<ArgumentException>(() => LaunchAuthentication.CheckConflicts(["/WSA-"], ["/WSA+"])).Message);
        Assert.Contains("/O", Assert.Throws<ArgumentException>(() => LaunchAuthentication.CheckConflicts(["/O"], ["/O", "Normal"])).Message);
        Assert.Contains("/ConfigurationRepository",
            Assert.Throws<ArgumentException>(() => LaunchAuthentication.CheckConflicts(["/ConfigurationRepositoryF", "tcp://repo/erp"], ["/ConfigurationRepositoryN", "dev"])).Message);
    }

    [Fact] public void ASavedProxyPasswordNeedsANonEmptyPasswordForItsProxy()
    {
        var proxy = new BaseEntry { ProxyServer = " proxy.local ", ProxyPort = " 3128 ", ProxyUser = " ivanov " };
        Assert.Equal("secret", ProxyPassword.Unpack(proxy, ProxyPassword.Pack(proxy, "secret")));
        // An empty password is no password, and another proxy does not take it.
        Assert.Null(ProxyPassword.Unpack(proxy, ProxyPassword.Pack(proxy, "")));
        Assert.Null(ProxyPassword.Unpack(proxy, ProxyPassword.Pack(proxy with { ProxyPort = "8080" }, "secret")));
    }
}
