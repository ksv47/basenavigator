using System.Diagnostics;
using System.Text.Json;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// Branch coverage of Library.cs (Launcher, BaseEntry, BaseEdit, LibraryStore) and of Starters.cs.
// A launch is checked with a copied system program under the name of a 1C client («whoami.exe» on Windows, /bin/true on
// Linux): it starts and exits at once, so a real 1C is never run. A web base is never opened in the browser: the starts
// that would open it are refused before anything is started. Every test works in its own temporary folder.
public sealed class LibraryCoverageTests : IDisposable
{
    private const string Address = "https://demo.invalid/erp";
    private static readonly Guid Id = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private readonly string folder = Path.Combine(Path.GetTempPath(), "bn-library-coverage-" + Guid.NewGuid().ToString("N"));

    public LibraryCoverageTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        for (var attempt = 0; ; attempt++)
        {
            try { Directory.Delete(folder, true); return; }
            catch (DirectoryNotFoundException) { return; }
            // A client just started from the folder may hold its file for a moment.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 40) return;
                Thread.Sleep(25);
            }
        }
    }

    private static string Name(string client) => OperatingSystem.IsWindows() ? client + ".exe" : client;

    private static string SystemProgram => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.SystemDirectory, "whoami.exe")
        : File.Exists("/bin/true") ? "/bin/true" : "/usr/bin/true";

    private string FolderAt(params string[] parts)
    {
        var path = Path.Combine([folder, .. parts]);
        Directory.CreateDirectory(path);
        return path;
    }

    // The same harmless program as a client of an installation folder: a start runs it and it ends at once.
    private string CopyClient(string directory, string client = "1cv8")
    {
        var target = Path.Combine(directory, Name(client));
        File.Copy(SystemProgram, target, overwrite: true);
        return target;
    }

    private string Client(string client = "1cv8") => CopyClient(folder, client);

    private string BaseFolder => FolderAt("base");

    private static BaseEntry Local(string executable = "") => new()
    { Id = Id, Name = "База", Kind = ConnectionKind.File, Location = @"D:\Bases\Demo", Executable = executable };

    private static BaseEntry Web() => new() { Name = "Демо", Kind = ConnectionKind.Web, Location = Address };

    private static Dictionary<string, JsonElement> Extra(string key) => new() { [key] = JsonSerializer.SerializeToElement("keep") };

    // ---------- Launcher.Start ----------

    [Fact] public void StartOfAFileBaseLaunchesTheClient()
    {
        var client = Client();
        var entry = Local(client) with { Location = BaseFolder };
        // The copied system program starts and ends at once; Start does not wait for it.
        Launcher.Start(new Library { Executable = client }, entry, false);
    }

    [Fact] public void StartWithLoginAsksTheClientForTheNameAndPassword()
    {
        var client = Client();
        var entry = Local(client) with { Location = BaseFolder };
        var library = new Library { Executable = client };
        Assert.Contains("/WA-", Launcher.Build(library, entry, false, options: LaunchOptions.Login).ArgumentList);
        Launcher.Start(library, entry, false, options: LaunchOptions.Login);
    }

    // «Запустить с выбранной платформой» never opens a web base in the browser: the start goes to the thin client,
    // which the copied installation does not have. Without the option the browser of the machine would be opened.
    [Fact] public void AWebBaseWithAPlatformOptionIsStartedInTheClientAndNotInTheBrowser()
    {
        var bin = FolderAt("platform", "8.9.9.9", "bin");
        CopyClient(bin);
        var entry = Web() with { ClientType = "WebClient" };
        Assert.True(Launcher.OpensInBrowser(entry, false, SessionClient.Auto));
        var options = new LaunchOptions(null, null) { Platform = new PlatformRule { Version = "8.9.9.9" } };
        var error = Assert.Throws<ArgumentException>(() => Launcher.Start(new Library { PlatformFolders = [FolderAt("platform")] }, entry, false, options: options));
        Assert.Contains("тонкий клиент", error.Message);
        Assert.Contains(bin, error.Message);
    }

    // The elevation of the start is computed before the start is built; a refused start never reaches the process.
    [Fact] public void AnElevationOptionIsAppliedBeforeARefusedStart()
    {
        var options = new LaunchOptions(null, null) { Elevated = true };
        var error = Assert.Throws<ArgumentException>(() => Launcher.Start(new Library(), Web(), true, options: options));
        Assert.Contains("Конфигуратор", error.Message);
    }

    [Fact] public void AnExplicitElevationIsAppliedBeforeARefusedStart()
    {
        var error = Assert.Throws<ArgumentException>(() => Launcher.Start(new Library(), Web(), true, elevated: true));
        Assert.Contains("Конфигуратор", error.Message);
    }

    // Only in Windows can a start be elevated: Linux refuses it before any process is started.
    [Fact] public void AnElevatedStartIsRefusedOnLinux()
    {
        if (OperatingSystem.IsWindows()) return;
        var client = Client();
        var entry = Local(client) with { Location = BaseFolder };
        Assert.Throws<PlatformNotSupportedException>(() => Launcher.Start(new Library { Executable = client }, entry, false, elevated: true));
    }

    [Fact] public void StartWithAnExecutableArgumentLaunchesIt()
    {
        var client = Client();
        var entry = Local() with { Location = BaseFolder };
        Launcher.Start(client, entry, false);
    }

    // ---------- Launcher.OpensInBrowser ----------

    [Theory]
    [InlineData(false, SessionClient.Auto, false, true)]
    [InlineData(false, SessionClient.Auto, true, false)]
    [InlineData(false, SessionClient.Thin, false, false)]
    [InlineData(false, SessionClient.Ordinary, false, false)]
    [InlineData(false, SessionClient.Thick, false, false)]
    [InlineData(true, SessionClient.Auto, false, false)]
    public void TheBrowserIsOpenedOnlyForAWebClientOfAnAutomaticStart(bool designer, SessionClient session, bool elevated, bool expected) =>
        Assert.Equal(expected, Launcher.OpensInBrowser(Web() with { ClientType = "WebClient" }, designer, session, elevated));

    [Fact] public void ClientOptionsAndTheKindOfBaseStopTheBrowser()
    {
        var web = Web() with { ClientType = "WebClient" };
        Assert.False(Launcher.OpensInBrowser(web with { AdditionalParameters = "/Debug" }, false, SessionClient.Auto));
        Assert.False(Launcher.OpensInBrowser(web with { ListParameters = "/Debug" }, false, SessionClient.Auto));
        Assert.False(Launcher.OpensInBrowser(web with { ExternalProcessing = @"C:\tools\addon.epf" }, false, SessionClient.Auto));
        Assert.False(Launcher.OpensInBrowser(web with { ClientType = "ThinClient" }, false, SessionClient.Auto));
        Assert.False(Launcher.OpensInBrowser(Local() with { ClientType = "WebClient" }, false, SessionClient.Auto));
        Assert.True(Launcher.OpensInBrowser(web with { AdditionalParameters = "  " }, false, SessionClient.Auto));
    }

    // ---------- Launcher.SessionText / SessionExecutable / Starter ----------

    [Theory]
    [InlineData(SessionClient.Auto, "Авто")]
    [InlineData(SessionClient.Ordinary, "Обычный режим")]
    [InlineData(SessionClient.Thick, "Толстый клиент")]
    [InlineData(SessionClient.Thin, "Тонкий клиент")]
    [InlineData((SessionClient)42, "Авто")]
    public void SessionTextNamesTheChosenClient(SessionClient session, string expected) =>
        Assert.Equal(expected, Launcher.SessionText(session));

    [Fact] public void SessionExecutableKeepsItsArgumentWhenThereIsNothingToChoose()
    {
        var client = Client();
        Assert.Equal(client, Launcher.SessionExecutable(client, SessionClient.Auto));
        Assert.Equal("", Launcher.SessionExecutable("", SessionClient.Thin));
        Assert.Equal(" ", Launcher.SessionExecutable(" ", SessionClient.Thin));
        Assert.Equal("relative/1cv8", Launcher.SessionExecutable("relative/1cv8", SessionClient.Thick));
    }

    [Fact] public void SessionExecutableFindsTheClientOfTheInstallation()
    {
        var thick = Client("1cv8");
        var thin = Client("1cv8c");
        Assert.Equal(thin, Launcher.SessionExecutable(thick, SessionClient.Thin));
        Assert.Equal(thin, Launcher.SessionExecutable(thin, SessionClient.Thin));
        Assert.Equal(thick, Launcher.SessionExecutable(thin, SessionClient.Ordinary));
        Assert.Equal(thick, Launcher.SessionExecutable(thin, SessionClient.Thick));
    }

    [Fact] public void SessionExecutableNamesTheMissingClient()
    {
        var thick = Client("1cv8");
        var error = Assert.Throws<ArgumentException>(() => Launcher.SessionExecutable(thick, SessionClient.Thin));
        Assert.Contains("1cv8c", error.Message);
        Assert.Contains(folder, error.Message);
        var thinOnly = FolderAt("thin-only");
        var thin = CopyClient(thinOnly, "1cv8c");
        error = Assert.Throws<ArgumentException>(() => Launcher.SessionExecutable(thin, SessionClient.Ordinary));
        Assert.Contains("нужен клиент 1cv8", error.Message);
        Assert.Contains(thinOnly, error.Message);
        Assert.Throws<ArgumentException>(() => Launcher.SessionExecutable(thin, SessionClient.Thick));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("relative/1cv8")]
    public void StarterIsUnknownWithoutAFullPath(string? executable) => Assert.Null(Launcher.Starter(executable!));

    [Fact] public void StarterIsTheClientNextToTheChosenOne()
    {
        var thick = Client();
        Assert.Null(Launcher.Starter(thick));
        var starter = CopyClient(folder, "1cv8s");
        Assert.Equal(starter, Launcher.Starter(thick));
    }

    // ---------- Launcher.Elevated / Elevate ----------

    [Fact] public void ElevationComesFromTheRequestOrFromTheBase()
    {
        Assert.False(Launcher.Elevated(Local(), false));
        Assert.True(Launcher.Elevated(Local(), true));
        var admin = Local() with { RunAsAdmin = true };
        // The flag of the base works in Windows only; an explicit request is the error of Linux.
        Assert.Equal(OperatingSystem.IsWindows(), Launcher.Elevated(admin, false));
        Assert.True(Launcher.Elevated(admin, true));
    }

    [Fact] public void ElevateRunsAsAdministratorOnWindowsOnly()
    {
        var start = new ProcessStartInfo("1cv8");
        if (!OperatingSystem.IsWindows())
        {
            Assert.Throws<PlatformNotSupportedException>(() => Launcher.Elevate(start));
            return;
        }
        Assert.Same(start, Launcher.Elevate(start));
        Assert.True(start.UseShellExecute);
        Assert.Equal("runas", start.Verb);
    }

    // ---------- BaseEntry.Validate / ListName ----------

    [Fact] public void TheFixturesOfTheBaseTestsAreValid()
    {
        Web().Validate();
        Local().Validate();
    }

    [Theory]
    [InlineData("Comment", "Повреждены свойства подключения")]
    [InlineData("ListParameters", "Повреждены свойства подключения")]
    [InlineData("ExternalProcessing", "Повреждены свойства подключения")]
    [InlineData("Configuration", "Сведения о конфигурации")]
    [InlineData("ConfigurationRelease", "Сведения о конфигурации")]
    [InlineData("ProxyServer", "прокси-сервера")]
    [InlineData("ProxyPort", "прокси-сервера")]
    [InlineData("ProxyUser", "прокси-сервера")]
    [InlineData("ListProxyPassword", "прокси-сервера")]
    [InlineData("ListUseProxy", "прокси-сервера")]
    [InlineData("BackupFolder", "резервного копирования")]
    [InlineData("BackupPrefix", "резервного копирования")]
    public void NullPropertiesOfABaseAreRefused(string property, string message)
    {
        var entry = property switch
        {
            "Comment" => Web() with { Comment = null! },
            "ListParameters" => Web() with { ListParameters = null! },
            "ExternalProcessing" => Web() with { ExternalProcessing = null! },
            "Configuration" => Web() with { Configuration = null! },
            "ConfigurationRelease" => Web() with { ConfigurationRelease = null! },
            "ProxyServer" => Web() with { ProxyServer = null! },
            "ProxyPort" => Web() with { ProxyPort = null! },
            "ProxyUser" => Web() with { ProxyUser = null! },
            "ListProxyPassword" => Web() with { ListProxyPassword = null! },
            "ListUseProxy" => Web() with { ListUseProxy = null! },
            "BackupFolder" => Web() with { BackupFolder = null! },
            _ => Web() with { BackupPrefix = null! }
        };
        Assert.Contains(message, Assert.Throws<ArgumentException>(entry.Validate).Message);
    }

    [Theory]
    [InlineData("ProxyServer", "proxy\nlocal", "прокси-сервера")]
    [InlineData("ProxyPort", "3128\t", "прокси-сервера")]
    [InlineData("ProxyUser", "user\r", "прокси-сервера")]
    [InlineData("BackupFolder", "C:\\backups\n", "резервного копирования")]
    [InlineData("BackupPrefix", "p\0", "резервного копирования")]
    [InlineData("Configuration", "\u0001", "Сведения о конфигурации")]
    [InlineData("ConfigurationId", "id\t", "Сведения о конфигурации")]
    public void ControlCharactersOfABaseAreRefused(string property, string value, string message)
    {
        var entry = property switch
        {
            "ProxyServer" => Web() with { ProxyServer = value },
            "ProxyPort" => Web() with { ProxyPort = value },
            "ProxyUser" => Web() with { ProxyUser = value },
            "BackupFolder" => Web() with { BackupFolder = value },
            "BackupPrefix" => Web() with { BackupPrefix = value },
            "Configuration" => Web() with { Configuration = value },
            _ => Web() with { ConfigurationId = value }
        };
        Assert.Contains(message, Assert.Throws<ArgumentException>(entry.Validate).Message);
    }

    [Fact] public void UnknownProxyModeIsRefusedAndEveryKnownSpeedPasses()
    {
        Assert.Contains("прокси", Assert.Throws<ArgumentException>(() => (Web() with { UseProxy = (ProxyMode)9 }).Validate()).Message);
        Assert.Contains("скорость", Assert.Throws<ArgumentException>(() => (Web() with { ConnectionSpeed = "Fast" }).Validate()).Message);
        // A record without a usable line is null, a chosen speed is Normal or Low.
        (Web() with { ConnectionSpeed = null! }).Validate();
        (Web() with { ConnectionSpeed = "Normal" }).Validate();
        (Web() with { ConnectionSpeed = "Low" }).Validate();
    }

    [Fact] public void AGroupOfABaseMustBeStoredNormalized()
    {
        (Local() with { Group = "A/B" }).Validate();
        Assert.Contains("Повреждены свойства подключения", Assert.Throws<ArgumentException>(() => (Local() with { Group = " A \\ B " }).Validate()).Message);
    }

    [Theory]
    [InlineData("", "База")]
    [InlineData("  ", "База")]
    [InlineData("1.2.3", "База [1.2.3]")]
    [InlineData(" 2.0 ", "База [2.0]")]
    public void ListNameShowsTheReleaseWhenItIsSet(string release, string expected) =>
        Assert.Equal(expected, (Local() with { ConfigurationRelease = release }).ListName);

    // ---------- BaseEdit.OnCurrent ----------

    [Fact] public void AChangedConnectionWinsOverTheRecordReadAgain()
    {
        var original = Local();
        var now = original with { Name = "Из другого окна" };
        var otherKind = original with { Kind = ConnectionKind.Server, Location = "srv\\base" };
        var merged = BaseEdit.OnCurrent([now], original, otherKind)!;
        Assert.Equal((ConnectionKind.Server, "srv\\base"), (merged.Kind, merged.Location));
        var otherFolder = original with { Location = @"D:\Bases\Other" };
        merged = BaseEdit.OnCurrent([now], original, otherFolder)!;
        Assert.Equal(@"D:\Bases\Other", merged.Location);
        // The dialog did not touch the connection: the record as it is now keeps its own address.
        var moved = original with { Location = @"D:\Bases\Moved" };
        merged = BaseEdit.OnCurrent([moved], original, original with { Comment = "x" })!;
        Assert.Equal(@"D:\Bases\Moved", merged.Location);
        Assert.Null(BaseEdit.OnCurrent([], original, original));
    }

    [Fact] public void AChangedVersionRuleKeepsTheUnknownFieldsOfTheCurrentOne()
    {
        var extraNow = Extra("now");
        var extraEdited = Extra("edited");
        var originalRule = new PlatformRule { Version = "8.3" };
        var original = Local() with { PlatformRule = originalRule };
        var nowRule = new PlatformRule { Version = "8.3", Architecture = PlatformArchitecture.X64, Extra = extraNow };
        // Neither rule has unknown fields: the ones of the record as it is now stay.
        var editedRule = originalRule with { Version = "8.3.27" };
        var merged = BaseEdit.OnCurrent([original with { PlatformRule = nowRule }], original, original with { PlatformRule = editedRule })!;
        Assert.Equal(("8.3.27", PlatformArchitecture.Any), (merged.PlatformRule!.Version, merged.PlatformRule.Architecture));
        Assert.Same(extraNow, merged.PlatformRule.Extra);
        // The edited rule carries unknown fields of its own: they are the change of the user.
        var own = originalRule with { Version = "8.5", Extra = extraEdited };
        merged = BaseEdit.OnCurrent([original with { PlatformRule = nowRule }], original, original with { PlatformRule = own })!;
        Assert.Same(extraEdited, merged.PlatformRule!.Extra);
        // The record as it is now has no rule any more: there is nothing to keep.
        merged = BaseEdit.OnCurrent([original with { PlatformRule = null }], original, original with { PlatformRule = own })!;
        Assert.Same(own, merged.PlatformRule);
        // The dialog opened without a rule, the record read again has one: no unknown fields of the old rule exist.
        var withoutRule = Local();
        merged = BaseEdit.OnCurrent([withoutRule with { PlatformRule = nowRule }], withoutRule, withoutRule with { PlatformRule = editedRule })!;
        Assert.Same(extraNow, merged.PlatformRule!.Extra);
        // The rule was removed in the dialog.
        merged = BaseEdit.OnCurrent([original with { PlatformRule = nowRule }], original, original with { PlatformRule = null })!;
        Assert.Null(merged.PlatformRule);
        // Unchanged: the rule of the record as it is now.
        var equal = new PlatformRule { Version = "8.3" };
        merged = BaseEdit.OnCurrent([original with { PlatformRule = equal }], original, original with { Comment = "x" })!;
        Assert.Same(equal, merged.PlatformRule);
    }

    [Fact] public void AChangedAuthenticationKeepsTheUnknownFieldsOfTheCurrentOne()
    {
        var extraNow = Extra("now");
        var extraEdited = Extra("edited");
        var originalAuth = new AuthenticationSettings { EnterpriseLogin = true, EnterpriseUser = "user" };
        var original = Local() with { Authentication = originalAuth };
        var nowAuth = originalAuth with { Extra = extraNow };
        // Neither settings have unknown fields: the ones of the record as it is now stay.
        var editedAuth = originalAuth with { DesignerLogin = true };
        var merged = BaseEdit.OnCurrent([original with { Authentication = nowAuth }], original, original with { Authentication = editedAuth })!;
        Assert.True(merged.Authentication!.DesignerLogin);
        Assert.Same(extraNow, merged.Authentication.Extra);
        // The edited settings carry unknown fields of their own: they are the change of the user.
        var own = originalAuth with { DesignerLogin = true, Extra = extraEdited };
        merged = BaseEdit.OnCurrent([original with { Authentication = nowAuth }], original, original with { Authentication = own })!;
        Assert.Same(extraEdited, merged.Authentication!.Extra);
        // The record as it is now has no authentication any more: there is nothing to keep.
        merged = BaseEdit.OnCurrent([original with { Authentication = null }], original, original with { Authentication = own })!;
        Assert.Same(own, merged.Authentication);
        // The dialog opened without authentication, the record read again has one: no unknown fields of the old one exist.
        var withoutAuth = Local();
        merged = BaseEdit.OnCurrent([withoutAuth with { Authentication = nowAuth }], withoutAuth, withoutAuth with { Authentication = editedAuth })!;
        Assert.Same(extraNow, merged.Authentication!.Extra);
        // The authentication was removed in the dialog.
        merged = BaseEdit.OnCurrent([original with { Authentication = nowAuth }], original, original with { Authentication = null })!;
        Assert.Null(merged.Authentication);
        // Unchanged: the settings of the record as it is now.
        var equal = new AuthenticationSettings { EnterpriseLogin = true, EnterpriseUser = "user" };
        merged = BaseEdit.OnCurrent([original with { Authentication = equal }], original, original with { Comment = "x" })!;
        Assert.Same(equal, merged.Authentication);
    }

    [Fact] public void SameFolderIgnoresATrailingSeparatorAndTheCaseOfWindows()
    {
        var bases = FolderAt("Bases");
        Assert.True(BaseEdit.SameFolder(bases, bases + Path.DirectorySeparatorChar));
        Assert.False(BaseEdit.SameFolder(bases, bases + " "));
        Assert.False(BaseEdit.SameFolder(bases, FolderAt("Other")));
        // The case matters only where the file system says so.
        Assert.Equal(OperatingSystem.IsWindows(), BaseEdit.SameFolder(@"D:\Bases\Demo", @"d:\bases\demo"));
    }

    // ---------- LibraryStore ----------

    [Fact] public void AnEmptyProfileIsValid()
    {
        LibraryStore.Validate(new Library());
        var store = new LibraryStore(Path.Combine(folder, "settings.json"));
        store.Save(new Library());
        Assert.NotNull(store.Load().ProfilePath);
    }

    [Theory]
    [InlineData("Bases")]
    [InlineData("Executable")]
    [InlineData("Groups")]
    [InlineData("ListPath")]
    [InlineData("Sources")]
    [InlineData("PlatformFolders")]
    [InlineData("PlatformFolderNull")]
    [InlineData("MainVersion")]
    [InlineData("BasesFolder")]
    [InlineData("BackupFolder")]
    [InlineData("Branches")]
    [InlineData("BranchNull")]
    public void AProfileWithMissingSectionsIsRefused(string section)
    {
        var library = section switch
        {
            "Bases" => new Library { Bases = null! },
            "Executable" => new Library { Executable = null! },
            "Groups" => new Library { Groups = null! },
            "ListPath" => new Library { ListPath = null! },
            "Sources" => new Library { Sources = null! },
            "PlatformFolders" => new Library { PlatformFolders = null! },
            "PlatformFolderNull" => new Library { PlatformFolders = [null!] },
            "MainVersion" => new Library { MainVersion = null! },
            "BasesFolder" => new Library { BasesFolder = null! },
            "BackupFolder" => new Library { BackupFolder = null! },
            "Branches" => new Library { Branches = null! },
            _ => new Library { Branches = [null!] }
        };
        Assert.Contains("Повреждён файл настроек", Assert.Throws<InvalidDataException>(() => LibraryStore.Validate(library)).Message);
    }

    [Fact] public void DamagedSourcesAreRefused()
    {
        Assert.Contains("источников", Assert.Throws<InvalidDataException>(
            () => LibraryStore.Validate(new Library { Sources = new() { [""] = new SourceSettings() } })).Message);
        Assert.Contains("источников", Assert.Throws<InvalidDataException>(
            () => LibraryStore.Validate(new Library { Sources = new() { [" "] = new SourceSettings() } })).Message);
        Assert.Contains("источников", Assert.Throws<InvalidDataException>(
            () => LibraryStore.Validate(new Library { Sources = new() { ["local:profile"] = null! } })).Message);
    }

    [Fact] public void ADamagedProfileFileIsNotLoaded()
    {
        var path = Path.Combine(folder, "settings.json");
        File.WriteAllText(path, "{\"Version\":1,\"Bases\":null}");
        Assert.Throws<InvalidDataException>(() => new LibraryStore(path).Load());
        File.WriteAllText(path, "{\"Version\":1,\"Sources\":{\"local:profile\":null}}");
        Assert.Throws<InvalidDataException>(() => new LibraryStore(path).Load());
        File.WriteAllText(path, "not a profile");
        Assert.Throws<InvalidDataException>(() => new LibraryStore(path).Load());
    }

    // A vault that cannot move its values keeps the profile at the new anchor and reports it. The vault has values but no
    // key file: its change is refused, exactly as a folder whose passwords could not be moved (Codex re-check 25.10, R2).
    [Fact] public void PasswordsThatCannotMoveKeepTheProfileAtTheAnchor()
    {
        var settings = Path.Combine(folder, "settings.json");
        File.WriteAllText(Path.Combine(folder, "passwords.json"), "{\"Version\":1,\"Passwords\":{\"local:old\":\"AAAA\"}}");
        var move = ProfileRelocation.Detect(Path.Combine(folder, "old", "settings.json"), [], settings);
        Assert.NotNull(move);
        var store = new LibraryStore(settings);
        store.Save(new Library { Moved = move });
        Assert.Contains("не перенесены", store.RelocationWarning);
        var saved = LibraryStore.ReadStored(settings)!;
        Assert.Equal(Path.GetFullPath(settings), saved.ProfilePath);
        Assert.Null(new LibraryStore(settings).Load().Moved);
    }

    // The saved passwords of a list are read once for a start: two roles of one build need them.
    [Fact] public void SavedPasswordsAreReadOnceForAStart()
    {
        var client = Client();
        var entry = Local(client) with
        {
            Kind = ConnectionKind.Server, Location = "srv\\base",
            Authentication = new AuthenticationSettings
            {
                EnterpriseLogin = true, EnterpriseUser = "user",
                DesignerLogin = true, DesignerUser = "admin",
                Repository = true, RepositoryPath = @"C:\repo", RepositoryUser = "repo-admin"
            }
        };
        var library = new Library { Executable = client };
        var passwords = new PasswordVault(Path.Combine(folder, "profile.json")).For(library);
        Assert.Contains("user", Launcher.Build(library, entry, false, [], passwords: passwords).ArgumentList);
        var designer = Launcher.Build(library, entry, true, [], passwords: passwords).ArgumentList;
        Assert.Contains("admin", designer);
        Assert.Contains("repo-admin", designer);
    }

    // ---------- Starters ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("relative/1cv8")]
    public void StartersNeedAFullPath(string? executable) => Assert.Null(Starters.For(executable!));
}
