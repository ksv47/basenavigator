using System.Formats.Tar;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// Branch coverage of src/StartManager.Core/Updater.cs: the JSON of the GitHub CLI, saved copies, prepared packages
// and the recovery of a committed operation. The statics of Updater are process-wide, so the tests share the
// non-parallel collection of UpdaterTests.
[Collection("First run list")]
public sealed class UpdaterCoverageTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "bn-cov-updater-" + Guid.NewGuid().ToString("N"));
    private readonly string app, releases;
    private static readonly string Exe = OperatingSystem.IsWindows() ? "BaseNavigator.exe" : "BaseNavigator";
    private static readonly string Runtime = OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";
    private static readonly Version Current = new(0, 2, 0, 20), Next = new(0, 2, 0, 21);
    private static readonly string V20 = Path.Combine(Updater.ArchiveFolder, "0.2.0.20");
    private static readonly string V21 = Path.Combine(Updater.ArchiveFolder, "0.2.0.21");

    private sealed class FolderSource(string folder, ReleaseInfo release) : IReleaseSource
    {
        public ReleaseInfo Latest() => release;
        public void Download(ReleaseInfo release, IReadOnlyList<string> assets, string directory)
        {
            foreach (var asset in assets) File.Copy(Path.Combine(folder, asset), Path.Combine(directory, asset));
        }
    }

    public UpdaterCoverageTests()
    {
        Updater.ChangedInThisProcess = false; Updater.HelperFailure = null;
        app = Path.Combine(folder, "app"); releases = Path.Combine(folder, "releases");
        Directory.CreateDirectory(Path.Combine(app, "Settings")); Directory.CreateDirectory(Path.Combine(app, "Assets"));
        Directory.CreateDirectory(releases);
        File.WriteAllText(Path.Combine(app, Exe), "old program");
        File.WriteAllText(Path.Combine(app, "Assets", "basenavigator.png"), "old icon");
        File.WriteAllText(Path.Combine(app, "Settings", "library.json"), "{\"keep\":1}");
        File.WriteAllText(Path.Combine(app, "BaseNavigator.portable"), "");
    }

    public void Dispose()
    {
        Updater.ChangedInThisProcess = false; Updater.HelperFailure = null;
        Updater.BeforeFinish = null; Updater.AfterRecord = null; Updater.BeforeReplace = null;
        Updater.BeforeRetire = null; Updater.AfterPark = null;
        AppContext.SetSwitch("System.IO.DisableFileLocking", false);
        Directory.Delete(folder, true);
    }

    private static void Restart() => Updater.ChangedInThisProcess = false;

    private static Version V(int build) => new(0, 2, 0, build);

    private static ReleaseInfo Release(Version? version = null) => new(version ?? Next, "v" + (version ?? Next), "notes");

    /// <summary>A trial run of a fixture «program»: its text names its version; anything else does not start.</summary>
    private static string? FakeProbe(string candidate)
    {
        var text = File.Exists(candidate) ? File.ReadAllText(candidate) : "";
        return text switch { "old program" => "0.2.0.20", "new program" => "0.2.0.21", _ when text.StartsWith("program ") => text[8..], _ => null };
    }

    private const string ByContent = "by content";

    /// <param name="probe">What a trial run reports for any file; by default the version the fixture file stands for.</param>
    private Updater Create(string? probe = ByContent, string? directory = null, int? keep = 3, bool? light = true) =>
        new(directory ?? app, Path.Combine(directory ?? app, Exe), new FolderSource(releases, Release()), probe == ByContent ? FakeProbe : _ => probe)
        { Keep = keep, Light = light };

    private Dictionary<string, string> Good => new() { ["BaseNavigator/" + Exe] = "new program", ["BaseNavigator/Assets/basenavigator.png"] = "new icon" };

    /// <param name="bare">As given; otherwise the files every release carries (RequiredFiles) are added when missing.</param>
    private string Package(Dictionary<string, string> entries, bool light = true, string? sum = null, Version? version = null, bool bare = false)
    {
        if (!bare && entries.ContainsKey("BaseNavigator/" + Exe))
        {
            entries = new(entries);
            entries.TryAdd("BaseNavigator/Assets/basenavigator.png", "icon");
            entries.TryAdd("BaseNavigator/THIRD-PARTY-NOTICES.txt", "notices");
            if (OperatingSystem.IsWindows()) entries.TryAdd("BaseNavigator/Start-with-log.cmd", "script");
        }
        var name = Updater.AssetName(version ?? Next, Runtime, light);
        var path = Path.Combine(releases, name);
        if (File.Exists(path)) File.Delete(path);
        if (name.EndsWith(".zip"))
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (entry, text) in entries)
                using (var writer = new StreamWriter(zip.CreateEntry(entry).Open())) writer.Write(text);
        }
        else
        {
            using var stream = new GZipStream(File.Create(path), CompressionLevel.Fastest);
            using var tar = new TarWriter(stream, TarEntryFormat.Pax);
            foreach (var (entry, text) in entries)
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, entry) { DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) });
        }
        using (var file = File.OpenRead(path))
            File.WriteAllText(Path.Combine(releases, "SHA256SUMS.txt"), $"{sum ?? Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant()}  {name}\n");
        return name;
    }

    private string Read(params string[] parts) => File.ReadAllText(Path.Combine([app, .. parts]));

    private string HelperFolder { get { var folder = Path.Combine(app, ".helper-test"); Directory.CreateDirectory(folder); return folder; } }

    /// <summary>The helper as started by the program: the program has exited, no restart is performed.</summary>
    private int Helper(Version? current = null, Action<string, IReadOnlyList<string>>? start = null) =>
        Updater.ApplyPending(42, app, Exe, current ?? Current, _ => false, start ?? ((_, _) => { }), HelperFolder, probe: FakeProbe);

    /// <summary>A saved copy written by hand: a program file, version.txt and (optionally) variant.txt.</summary>
    private string SaveCopy(string name, string program, string? version = null, string? variant = null)
    {
        var dir = Path.Combine(app, Updater.ArchiveFolder, name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, Exe), program);
        if (version is not null) File.WriteAllText(Path.Combine(dir, "version.txt"), version);
        if (variant is not null) File.WriteAllText(Path.Combine(dir, "variant.txt"), variant);
        return dir;
    }

    /// <summary>Installs version <paramref name="to"/> over <paramref name="from"/> directly (as --update does), then «restarts».</summary>
    private void InstallVersion(Version from, Version to, int? keep = 3, bool? light = true)
    {
        var release = new ReleaseInfo(to, "v" + to, "");
        Package(new() { ["BaseNavigator/" + Exe] = "program " + to, ["BaseNavigator/Assets/basenavigator.png"] = "icon " + to }, version: to, light: light ?? true);
        new Updater(app, Path.Combine(app, Exe), new FolderSource(releases, release), _ => to.ToString()) { Keep = keep, Light = light }
            .Install(release, from, Runtime, light ?? true);
        Restart();
    }

    /// <summary>Rewrites the inventory of a prepared folder from the files it still holds (a package that passes its own check).</summary>
    private static void WriteInventory(string folder)
    {
        var lines = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Select(x => Path.GetRelativePath(folder, x))
            .Where(x => x is not ("update.txt" or "restart" or "arguments.txt" or "inventory.txt"))
            .Select(x =>
            {
                var bytes = File.ReadAllBytes(Path.Combine(folder, x));
                return $"{Convert.ToHexString(SHA256.HashData(bytes))} {bytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)} {x.Replace(Path.DirectorySeparatorChar, '/')}";
            });
        File.WriteAllLines(Path.Combine(folder, "inventory.txt"), lines);
    }

    // --- the answer of gh ---------------------------------------------------------------------------------------------

    [Fact] public void TheGithubAnswerWithoutATagOrWithANullBodyIsRead()
    {
        // "tagName": null gives an empty tag, which is not a version (line 92).
        var empty = Assert.Throws<InvalidDataException>(() => GitHubReleaseSource.ParseLatest("{\"tagName\":null}"));
        Assert.Equal("Непонятный номер последнего выпуска: .", empty.Message);
        // "body": null means no notes, not an error (line 101).
        var release = GitHubReleaseSource.ParseLatest("{\"tagName\":\"v0.2.0.21\",\"body\":null}");
        Assert.Equal(Next, release.Version);
        Assert.Equal("v0.2.0.21", release.Tag);
        Assert.Equal("", release.Notes);
        Assert.Null(release.AssetSizes);
    }

    [Theory]
    [InlineData("v0.2.0.21", true)]
    [InlineData("vnext", false)]   // starts with "v", but what follows is no version
    [InlineData("1.2.3", false)]   // no "v" at all
    public void TagVersionNeedsAVersionAfterV(string tag, bool valid)
    {
        if (valid) { Assert.Equal(Next, GitHubReleaseSource.TagVersion(tag)); return; }
        Assert.Equal($"Непонятный номер последнего выпуска: {tag}.", Assert.Throws<InvalidDataException>(() => GitHubReleaseSource.TagVersion(tag)).Message);
    }

    [Fact] public void AMissingGithubCliIsRecognised()
    {
        Assert.True(GitHubReleaseSource.IsMissing(new InvalidOperationException("gh", new System.ComponentModel.Win32Exception(2))));
        Assert.False(GitHubReleaseSource.IsMissing(new InvalidOperationException("gh")));
        Assert.False(GitHubReleaseSource.IsMissing(new IOException("gh", new System.ComponentModel.Win32Exception(2))));
    }

    // --- saved versions -----------------------------------------------------------------------------------------------

    [Fact] public void SavedVersionNamesItsVariant()
    {
        var saved = new SavedVersion(Next, "folder", true, DateTime.UtcNow);
        Assert.Equal("лёгкий", saved.Variant);
        Assert.Equal("автономный", (saved with { Light = false }).Variant);
        Assert.Equal("—", (saved with { Light = null }).Variant);
    }

    [Fact] public void LightIsReadFromTheAssemblyMetadata()
    {
        // An assembly without the metadata is light: the attribute is written only into the published build.
        var bare = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("bn-light-" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
        Assert.True(Updater.IsLight(bare));
        Assert.True(Updater.IsLight(WithVariant("light")));
        Assert.False(Updater.IsLight(WithVariant("self-contained")));
    }

    private static Assembly WithVariant(string variant)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("bn-variant-" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
        var ctor = typeof(AssemblyMetadataAttribute).GetConstructor([typeof(string), typeof(string)])!;
        assembly.SetCustomAttribute(new CustomAttributeBuilder(ctor, ["PackageVariant", variant]));
        return assembly;
    }

    [Fact] public void PreviousVersionOfAnEmptyArchiveIsNull()
    {
        Assert.Null(Create().PreviousVersion);
        Assert.Empty(Create().SavedVersions());
    }

    [Fact] public void SavedVersionsIgnoreFoldersAndFilesThatDoNotNameAVersion()
    {
        SaveCopy("0.2.0.20", "old program", V(20).ToString(), "light");
        // Only the version with the separator: no id after it, so the name does not name a second copy (line 335).
        SaveCopy("0.2.0.20~", "old program", V(20).ToString());
        // A real copy kept alongside is a second saved copy of that version.
        SaveCopy("0.2.0.20~abcd1234", "old program", V(20).ToString());
        // version.txt that is no version, and one that is empty: not a saved copy either (line 345).
        SaveCopy("0.2.0.21", "program 0.2.0.21", "not-a-version");
        SaveCopy("0.2.0.22", "program 0.2.0.22", "");
        // A variant file of unknown text leaves the variant unknown (line 347).
        SaveCopy("0.2.0.23", "program 0.2.0.23", V(23).ToString(), "unknown");

        var saved = Create().SavedVersions();
        Assert.Equal(3, saved.Count);
        Assert.DoesNotContain(saved, x => Path.GetFileName(x.Folder) == "0.2.0.20~");
        Assert.Contains(saved, x => Path.GetFileName(x.Folder) == "0.2.0.20~abcd1234");
        Assert.DoesNotContain(saved, x => x.Version == V(21) || x.Version == V(22));
        var unknownVariant = Assert.Single(saved, x => x.Version == V(23));
        Assert.Null(unknownVariant.Light);
        Assert.Equal("—", unknownVariant.Variant);
    }

    [Fact] public void AChosenSavedFolderIsRestoredOrReportedGone()
    {
        var copy = SaveCopy("0.2.0.20", "program 0.2.0.20", V(20).ToString());
        Assert.Equal("0.2.0.20", Create().Rollback(Current, folder: copy));
        Assert.Equal("program 0.2.0.20", Read(Exe));
        Restart();
        var gone = Path.Combine(app, Updater.ArchiveFolder, "0.2.0.21");
        var error = Assert.Throws<InvalidOperationException>(() => Create().Rollback(Next, folder: gone));
        Assert.Contains($"Копия {gone} больше не сохранена в архиве.", error.Message);
        Assert.Equal("program 0.2.0.20", Read(Exe));
    }

    [Fact] public void ThePreviousFolderIsASavedCopyOfTheProgramFolder()
    {
        Directory.CreateDirectory(Path.Combine(app, Updater.PreviousFolder));
        var copy = new Updater(Path.Combine(app, Updater.PreviousFolder), Path.Combine(app, Updater.PreviousFolder, Exe),
            new FolderSource(releases, Release()), FakeProbe);
        Assert.True(copy.FromPrevious);
        Assert.Equal(Path.Combine(app, Updater.ArchiveFolder), copy.ArchivePath);
        Assert.Contains("сохранённая копия", Assert.Throws<InvalidOperationException>(() => copy.Install(Release(), Current, Runtime, true)).Message);
    }

    // --- installing and restoring a saved copy ------------------------------------------------------------------------

    [Fact] public void APackageThatDoesNotStartSaysWhetherTheRuntimeIsNeeded()
    {
        Package(Good, light: false);
        var selfContained = Assert.Throws<InvalidOperationException>(() => Create(probe: null, light: false).Install(Release(), Current, Runtime, false));
        Assert.Equal("Новая версия не запустилась для проверки; установка отменена.", selfContained.Message);
        Package(Good, light: true);
        var light = Assert.Throws<InvalidOperationException>(() => Create(probe: null, light: true).Install(Release(), Current, Runtime, true));
        Assert.Contains(".NET 10 Runtime", light.Message);
        Assert.Equal("old program", Read(Exe));
        Assert.False(Directory.Exists(Path.Combine(app, Updater.ArchiveFolder)));
    }

    [Fact] public void ASavedSelfContainedCopyThatDoesNotStartDoesNotMentionTheRuntime()
    {
        SaveCopy("0.2.0.20", "truncated", V(20).ToString(), "self-contained");
        var error = Assert.Throws<InvalidOperationException>(() => Create(probe: null).Rollback(Current, V(20)));
        Assert.Contains("Сохранённая версия 0.2.0.20 не запустилась для проверки; восстановление отменено.", error.Message);
        Assert.DoesNotContain(".NET 10 Runtime", error.Message);
        Assert.Equal("old program", Read(Exe));
    }

    [Fact] public void ASavedCopyWithAMalformedInventoryIsRefused()
    {
        var copy = SaveCopy("0.2.0.20", "program 0.2.0.20", V(20).ToString());
        File.WriteAllLines(Path.Combine(copy, "inventory.txt"), ["no-size-or-hash"]);
        var error = Assert.Throws<InvalidDataException>(() => Create().Rollback(Current, V(20)));
        Assert.Contains("неверная опись файлов", error.Message);
        Assert.Equal("old program", Read(Exe));
    }

    [Fact] public void ARestorationFromASavedCopyKeepsAProgramFolderThatDoesNotTellItsVersion()
    {
        Package(Good);
        Create().Install(Release(), Current, Runtime, true);
        Restart();
        File.Delete(Path.Combine(app, Exe));
        var copy = new Updater(Path.Combine(app, V20), Path.Combine(app, V20, Exe), new FolderSource(releases, Release()), FakeProbe)
        { Keep = 3, Light = true };
        Assert.True(copy.FromPrevious);
        // The program folder has no executable to ask its version (line 512): its files are kept apart, never dropped.
        Assert.Equal("0.2.0.20", copy.Rollback(Next));
        Assert.Equal("old program", Read(Exe));
        Assert.NotNull(copy.Parked);
        Assert.Contains("версия не определилась", copy.ParkedNote);
        var parked = Assert.Single(Directory.GetDirectories(Path.Combine(app, Updater.ArchiveFolder), ".unidentified-*"));
        Assert.Equal("new icon", File.ReadAllText(Path.Combine(parked, "Assets", "basenavigator.png")));
        Assert.Equal("old icon", Read("Assets", "basenavigator.png"));
    }

    [Fact] public void AProgramFolderWithoutAssetsIsArchivedFromItsTopLevelFiles()
    {
        Directory.Delete(Path.Combine(app, "Assets"), true);
        Package(Good);
        Create().Install(Release(), Current, Runtime, true);
        Assert.Equal("new program", Read(Exe));
        Assert.Equal("new icon", Read("Assets", "basenavigator.png"));
        Assert.Equal("old program", Read(V20, Exe));
        Assert.False(Directory.Exists(Path.Combine(app, V20, "Assets")));
    }

    [Fact] public void AChecksumFileWithoutThePackageLineIsRefused()
    {
        var asset = Package(Good);
        File.WriteAllText(Path.Combine(releases, "SHA256SUMS.txt"), new string('0', 64) + "  other.zip\n");
        var error = Assert.Throws<InvalidDataException>(() => Create().Install(Release(), Current, Runtime, true));
        Assert.Contains($"Для {asset} нет контрольной суммы", error.Message);
        Assert.Equal("old program", Read(Exe));
    }

    // --- prepared packages and the helper -----------------------------------------------------------------------------

    [Fact] public void APendingFolderWithoutAVersionIsRemoved()
    {
        var pending = Path.Combine(app, Updater.PendingFolder);
        Directory.CreateDirectory(pending);
        File.WriteAllText(Path.Combine(pending, "update.txt"), "");
        Assert.Null(Create().PendingVersion);
        Assert.Equal(0, Helper());
        Assert.False(Directory.Exists(pending));
        Assert.Equal("old program", Read(Exe));
    }

    [Fact] public void HelperLaunchUsesTheGivenProcessId()
    {
        Package(Good);
        var updater = Create();
        updater.Stage(Release(), Runtime, true);
        // The fixture «program» is a text file: the copy is made, starting it fails with the system's error.
        Assert.ThrowsAny<System.ComponentModel.Win32Exception>(() => updater.LaunchHelper(Current, [], processId: 4321));
        var helper = Assert.Single(Directory.GetDirectories(app, ".helper-*"));
        Assert.Equal([Environment.CurrentDirectory], File.ReadAllLines(Path.Combine(helper, "arguments.txt")));
    }

    [Fact] public void TheHelperLockGoesNextToTheRunningProgramWhenNoFolderIsGiven()
    {
        // helperFolder: null takes the folder of the running process (the fallback of line 819). The folder of the shared
        // runtime on Linux CI is not writable for the user, so the fallback cannot be exercised there (it is on Windows).
        var expected = Path.GetDirectoryName(Environment.ProcessPath) ?? app;
        try
        {
            var probe = Path.Combine(expected, "bn-lock-probe-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        var lockFile = Path.Combine(expected, "running.lock");
        var existed = File.Exists(lockFile);
        try
        {
            Assert.Equal(0, Updater.ApplyPending(42, app, Exe, Current, _ => false, (_, _) => { }, helperFolder: null, probe: FakeProbe));
            Assert.True(File.Exists(lockFile));
            Assert.Contains("nothing to apply", Read(".update-helper.log"));
        }
        finally { if (!existed && File.Exists(lockFile)) File.Delete(lockFile); }
    }

    [Fact] public void AnOversizedHelperLogStartsOver()
    {
        File.WriteAllText(Path.Combine(app, ".update-helper.log"), new string('x', 1_000_001));
        Assert.Equal(0, Helper());
        var log = File.ReadAllText(Path.Combine(app, ".update-helper.log"));
        Assert.True(log.Length < 1_000_001, log.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Contains("started for process 42", log);
        Assert.Contains("nothing to apply", log);
    }

    [Fact] public void APreparedUpdateIsNotResumedFromASavedCopy()
    {
        Package(Good);
        Create().Stage(Release(), Runtime, true);
        var copy = Create(directory: Path.Combine(app, V20));
        Assert.True(copy.FromPrevious);
        // The package of the program folder is seen, but a saved copy never resumes it: the helper applies it at the start (line 796).
        Assert.Equal("0.2.0.21", copy.PendingVersion);
        Assert.Null(copy.ResumePending(Current, []));
    }

    [Fact] public void RestartFallsBackToTheProgramFolderWhenTheStartFolderIsGone()
    {
        Package(Good);
        Create().Stage(Release(), Runtime, true);
        Create().RequestRestart();
        // The folder the program was started from no longer exists: it is started in the program folder (line 887).
        var gone = Path.Combine(folder, "gone-folder");
        File.WriteAllLines(Path.Combine(HelperFolder, "arguments.txt"), [gone, "--x"]);
        var started = new List<(string Exe, IReadOnlyList<string> Args)>();
        Assert.Equal(0, Helper(start: (exe, args) => started.Add((exe, args))));
        var launch = Assert.Single(started);
        Assert.Equal(Path.Combine(app, Exe), launch.Exe);
        Assert.Equal([app, "--x"], launch.Args);
        Assert.Equal("new program", Read(Exe));
        Assert.Equal("ok 0.2.0.21", Updater.TakeResult(app));
    }

    [Fact] public void APackageOfAnOlderBuildWithoutIdentityIsApplied()
    {
        var pending = Path.Combine(app, Updater.PendingFolder);
        Directory.CreateDirectory(Path.Combine(pending, "Assets"));
        File.WriteAllText(Path.Combine(pending, Exe), "new program");
        File.WriteAllText(Path.Combine(pending, "Assets", "basenavigator.png"), "new icon");
        // A one-line update.txt of a build before this format: no identity, no setting, no variant, no whole flag (line 901).
        File.WriteAllLines(Path.Combine(pending, "update.txt"), ["0.2.0.21"]);
        Assert.Equal(0, Helper());
        Assert.Equal("new program", Read(Exe));
        Assert.Equal("new icon", Read("Assets", "basenavigator.png"));
        Assert.Equal("old program", Read(V20, Exe));
        Assert.Equal("ok 0.2.0.21", Updater.TakeResult(app));
        Assert.False(Directory.Exists(pending));
    }

    [Fact] public void ServiceFilesInThePreparedFolderAreNotInstalled()
    {
        var pending = Path.Combine(app, Updater.PendingFolder);
        Directory.CreateDirectory(pending);
        File.WriteAllText(Path.Combine(pending, Exe), "new program");
        File.WriteAllText(Path.Combine(pending, "arguments.txt"), "not a program file");
        File.WriteAllLines(Path.Combine(pending, "update.txt"), ["0.2.0.21", "abc"]);
        Assert.Equal(0, Helper());
        Assert.Equal("new program", Read(Exe));
        Assert.False(File.Exists(Path.Combine(app, "arguments.txt")));
        Assert.Equal("abc", File.ReadAllText(Path.Combine(app, ".update-applied")));
    }

    [Fact] public void APreparedReleaseMissingARequiredFileIsRefusedDespiteItsInventory()
    {
        Package(Good);
        Create().Stage(Release(), Runtime, true);
        var pending = Path.Combine(app, Updater.PendingFolder);
        // The package loses a required file and its inventory is rewritten to match what is left (line 935).
        File.Delete(Path.Combine(pending, "Assets", "basenavigator.png"));
        WriteInventory(pending);
        Assert.Equal(7, Helper());
        Assert.Contains("нет файла Assets/basenavigator.png; ничего не изменено.", Updater.TakeResult(app));
        Assert.Equal("old program", Read(Exe));
    }

    [Fact] public void APreparedPackageWithAnUnreadableFolderLabelKeepsTheFilesApart()
    {
        Package(Good);
        Create().Stage(Release(), Runtime, true);
        var pending = Path.Combine(app, Updater.PendingFolder);
        var info = File.ReadAllLines(Path.Combine(pending, "update.txt"));
        info[4] = "not-a-version";   // the version of the program folder cannot be read (line 909)
        File.WriteAllLines(Path.Combine(pending, "update.txt"), info);
        Assert.Equal(0, Helper());
        var result = Updater.TakeResult(app);
        Assert.StartsWith("ok 0.2.0.21", result);
        Assert.Contains("версия не определилась", result);
        var parked = Assert.Single(Directory.GetDirectories(Path.Combine(app, Updater.ArchiveFolder), ".unidentified-*"));
        Assert.Equal("old program", File.ReadAllText(Path.Combine(parked, Exe)));
        Assert.Equal("new program", Read(Exe));
    }

    // --- recovery of a committed operation ----------------------------------------------------------------------------

    [Fact] public void ACommittedOperationThatOnlyKeepsItsFolderIsDiscarded()
    {
        var staging = Path.Combine(app, ".previous.new");
        Directory.CreateDirectory(staging);
        File.WriteAllText(Path.Combine(staging, Exe), "saved program");
        File.WriteAllLines(Path.Combine(staging, "files.txt"), ["+" + Exe]);
        // "keep" of an older build: the copy is not archived, only dropped; the applied package is recorded (line 1153).
        File.WriteAllLines(Path.Combine(app, ".update-committed"), ["keep", "identity-keep"]);
        Assert.Equal(0, Helper());
        Assert.False(Directory.Exists(staging));
        Assert.False(File.Exists(Path.Combine(app, ".update-committed")));
        Assert.Equal("identity-keep", File.ReadAllText(Path.Combine(app, ".update-applied")));
        Assert.Equal("old program", Read(Exe));
        Assert.Equal("recovered", Updater.TakeResult(app));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACommittedOperationWhoseVersionFileIsMissingOrEmptyIsDropped(bool emptyFile)
    {
        var staging = Path.Combine(app, ".previous.new");
        Directory.CreateDirectory(staging);
        File.WriteAllText(Path.Combine(staging, Exe), "saved program");
        File.WriteAllLines(Path.Combine(staging, "files.txt"), ["+" + Exe]);
        if (emptyFile) File.WriteAllText(Path.Combine(staging, "version.txt"), "");
        File.WriteAllLines(Path.Combine(app, ".update-committed"), ["promote", "", "3", "0.2.0.21"]);
        Assert.Equal(0, Helper());
        Assert.False(Directory.Exists(staging));
        Assert.False(Directory.Exists(Path.Combine(app, Updater.ArchiveFolder)));
        Assert.False(File.Exists(Path.Combine(app, ".update-committed")));
        Assert.Equal("old program", Read(Exe));
    }

    [Fact] public void APromotionOfAnIncompleteCopyOfTheProgramIsDropped()
    {
        var staging = Path.Combine(app, ".previous.new");
        Directory.CreateDirectory(Path.Combine(staging, "Assets"));
        File.WriteAllText(Path.Combine(staging, "Assets", "basenavigator.png"), "saved icon");
        File.WriteAllText(Path.Combine(staging, "version.txt"), "0.2.0.20");
        File.WriteAllLines(Path.Combine(staging, "files.txt"), ["+" + Path.Combine("Assets", "basenavigator.png")]);
        File.WriteAllLines(Path.Combine(app, ".update-committed"), ["promote", "", "3", "0.2.0.21"]);
        // The staging folder has no program file: it is not allowed to replace a complete archived copy (line 1248).
        Assert.Equal(0, Helper());
        Assert.False(Directory.Exists(staging));
        Assert.Empty(Create().SavedVersions());
        Assert.Equal("old program", Read(Exe));
    }

    [Fact] public void APromotionWithoutItsCommitMarkerStillArchivesTheFiles()
    {
        Package(Good);
        var marker = Path.Combine(app, ".update-committed");
        // The marker disappears between the commit and the archive step (line 1273): the saved files are archived anyway,
        // only the folder for the trimming is not recorded.
        Updater.BeforeFinish = _ => File.Delete(marker);
        try { Create().Install(Release(), Current, Runtime, true); }
        finally { Updater.BeforeFinish = null; }
        Assert.Equal("new program", Read(Exe));
        Assert.Equal("old program", Read(V20, Exe));
        Assert.False(File.Exists(marker));
    }

    [Fact] public void ACommitMarkerWithoutEnoughLinesLeavesTheArchiveAlone()
    {
        foreach (var marker in new[] { new[] { "promote" }, ["keep", "identity"] })
        {
            var root = NewRoot();
            WriteArchiveCopy(root, "0.2.0.19");
            WriteArchiveCopy(root, "0.2.0.18");
            File.WriteAllLines(Path.Combine(root, ".update-committed"), marker);
            Updater.Cleanup(root, Path.Combine(root, Exe));
            Assert.False(File.Exists(Path.Combine(root, ".update-committed")));
            // Not enough lines for the archive size and the installed version (line 1165): nothing is trimmed.
            Assert.True(Directory.Exists(Path.Combine(root, Updater.ArchiveFolder, "0.2.0.19")));
            Assert.True(Directory.Exists(Path.Combine(root, Updater.ArchiveFolder, "0.2.0.18")));
            Assert.Equal("old program", File.ReadAllText(Path.Combine(root, Exe)));
        }
    }

    [Fact] public void ACommitMarkerWithoutAUsableArchiveFolderNameDoesNotProtectACopy()
    {
        var variants = new (string? Fifth, int Kept)[] { (null, 3), ("", 3), ("..", 1), (".", 1), ("nested/0.2.0.19", 1) };
        foreach (var (fifth, kept) in variants)
        {
            var root = NewRoot();
            WriteArchiveCopy(root, "0.2.0.19");
            WriteArchiveCopy(root, "0.2.0.18");
            WriteArchiveCopy(root, "0.2.0.17");
            var marker = new List<string> { "promote", "", "1", "0.2.0.21" };
            if (fifth is not null) marker.Add(fifth);
            File.WriteAllLines(Path.Combine(root, ".update-committed"), marker);
            Updater.Cleanup(root, Path.Combine(root, Exe));
            Assert.False(File.Exists(Path.Combine(root, ".update-committed")), fifth ?? "no fifth line");
            // A name that is no plain child of the archive is not used: without any name the archive is not trimmed at all,
            // an unusable one trims without protecting the operation's copy (line 1286).
            var copies = Directory.GetDirectories(Path.Combine(root, Updater.ArchiveFolder)).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
            string[] expected = kept == 3 ? ["0.2.0.17", "0.2.0.18", "0.2.0.19"] : ["0.2.0.19"];
            Assert.Equal(expected, copies);
        }
    }

    /// <summary>A program folder of its own for the marker tests, with the top-level program files.</summary>
    private string NewRoot()
    {
        var root = Path.Combine(folder, "marker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Assets"));
        File.WriteAllText(Path.Combine(root, Exe), "old program");
        File.WriteAllText(Path.Combine(root, "Assets", "basenavigator.png"), "old icon");
        return root;
    }

    private static void WriteArchiveCopy(string root, string version)
    {
        var copy = Path.Combine(root, Updater.ArchiveFolder, version);
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, Exe), "program " + version);
        File.WriteAllText(Path.Combine(copy, "version.txt"), version);
    }

    // --- promotion and trimming ---------------------------------------------------------------------------------------

    [Theory] [InlineData(false)] [InlineData(true)]
    public void PromotingReplacesAnUnusedCopyOfTheSameVersionOrKeepsTheNewOneAlongside(bool busy)
    {
        Package(Good);
        Create().Install(Release(), Current, Runtime, true);
        Restart();
        Assert.Equal("0.2.0.20", Create().Rollback(Next, V(20)));
        Restart();
        File.WriteAllText(Path.Combine(app, V20, Exe), "stale copy");
        FileStream? hold = null;
        if (busy) hold = new FileStream(Path.Combine(app, V20, ".run.lock"), FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite);
        try { Assert.Equal("0.2.0.21", Create().Rollback(V(20), V(21))); }
        finally { hold?.Dispose(); }
        Assert.Equal("new program", Read(Exe));
        if (!busy)
        {
            // The archived copy of 0.2.0.20 is unused: the new one of the same version replaces it (line 1255, else branch).
            Assert.Equal("old program", Read(V20, Exe));
            Assert.Empty(Directory.GetDirectories(Path.Combine(app, Updater.ArchiveFolder), "0.2.0.20~*"));
        }
        else
        {
            // A copy of the program runs from it: the busy copy stays as it was, the new one is kept beside it (line 1255).
            Assert.Equal("stale copy", Read(V20, Exe));
            var alongside = Assert.Single(Directory.GetDirectories(Path.Combine(app, Updater.ArchiveFolder), "0.2.0.20~*"));
            Assert.Equal("old program", File.ReadAllText(Path.Combine(alongside, Exe)));
        }
    }

    [Fact] public void TheInstalledVersionIsNotCountedWhenTheArchiveIsTrimmed()
    {
        Package(Good);
        Create().Install(Release(), Current, Runtime, true);
        Restart();
        Package(new() { ["BaseNavigator/" + Exe] = "program 0.2.0.20" }, version: V(20));
        var release = new ReleaseInfo(V(20), "v0.2.0.20", "");
        // The archive already holds the version being installed: it is neither trimmed nor counted against the setting (line 1328).
        new Updater(app, Path.Combine(app, Exe), new FolderSource(releases, release), FakeProbe) { Keep = 1, Light = true }
            .Install(release, Next, Runtime, true);
        Assert.Equal("program 0.2.0.20", Read(Exe));
        Assert.True(Directory.Exists(Path.Combine(app, V20)));
        Assert.True(Directory.Exists(Path.Combine(app, V21)));
    }

    [Fact] public void ACopyWhoseLockCannotBeTakenIsKeptForTheNextTrim()
    {
        WriteArchiveCopy(app, "0.2.0.19");
        // A folder in place of .run.lock: the copy cannot even be probed for use, so it is never renamed away (line 1372).
        var blocked = Path.Combine(app, Updater.ArchiveFolder, "0.2.0.18");
        Directory.CreateDirectory(blocked);
        Directory.CreateDirectory(Path.Combine(blocked, ".run.lock"));
        File.WriteAllText(Path.Combine(blocked, Exe), "program 0.2.0.18");
        File.WriteAllText(Path.Combine(blocked, "version.txt"), "0.2.0.18");
        Package(Good);
        Create(keep: 2).Install(Release(), Current, Runtime, true);
        Assert.Equal("new program", Read(Exe));
        Assert.True(Directory.Exists(blocked));
        Assert.True(Directory.Exists(Path.Combine(app, Updater.ArchiveFolder, "0.2.0.19")));
    }

    [Fact] public void PreviousWithoutAVersionIsLeftWhereItIs()
    {
        var legacy = Path.Combine(app, Updater.PreviousFolder);
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, Exe), "program 0.2.0.19");
        // No version.txt: not a saved copy, never moved into the archive (line 1302).
        Package(Good);
        Create().Install(Release(), Current, Runtime, true);
        Assert.True(File.Exists(Path.Combine(legacy, Exe)));
        Assert.Equal([V(20)], Create().SavedVersions().Select(x => x.Version));
    }

    [Fact] public void PreviousInUseByAnotherCopyIsNotMovedYet()
    {
        var legacy = Path.Combine(app, Updater.PreviousFolder);
        Directory.CreateDirectory(Path.Combine(legacy, "Assets"));
        File.WriteAllText(Path.Combine(legacy, Exe), "program 0.2.0.19");
        File.WriteAllText(Path.Combine(legacy, "Assets", "basenavigator.png"), "icon 0.2.0.19");
        File.WriteAllText(Path.Combine(legacy, "version.txt"), "0.2.0.19");
        File.WriteAllText(Path.Combine(legacy, ".run.lock"), "");
        using (new FileStream(Path.Combine(legacy, ".run.lock"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Package(Good);
            Create().Install(Release(), Current, Runtime, true);
            // A copy of the program holds .previous: it is left for the next operation (line 1302).
            Assert.True(Directory.Exists(legacy));
            Assert.False(Directory.Exists(Path.Combine(app, Updater.ArchiveFolder, "0.2.0.19")));
        }
        Restart();
        InstallVersion(V(21), V(22));
        Assert.False(Directory.Exists(legacy));
        Assert.Equal("program 0.2.0.19", Read(Updater.ArchiveFolder, "0.2.0.19", Exe));
    }

    [Fact] public void TrimmingWithoutAnArchiveFolderChangesNothing()
    {
        var root = NewRoot();
        // The marker names an unusable folder, so the archive size is used: there is no archive to trim (line 1319).
        File.WriteAllLines(Path.Combine(root, ".update-committed"), ["promote", "", "1", "0.2.0.21", ".."]);
        Updater.Cleanup(root, Path.Combine(root, Exe));
        Assert.False(File.Exists(Path.Combine(root, ".update-committed")));
        Assert.False(Directory.Exists(Path.Combine(root, Updater.ArchiveFolder)));
        Assert.Equal("old program", File.ReadAllText(Path.Combine(root, Exe)));
    }

    [Fact] public void RestoreIgnoresManifestLinesThatAreNotEntries()
    {
        var staging = Path.Combine(app, ".previous.new");
        Directory.CreateDirectory(staging);
        File.WriteAllText(Path.Combine(staging, Exe), "saved program");
        // Lines too short and of an unknown kind are not entries (line 1379); only the "+" line puts its file back.
        File.WriteAllLines(Path.Combine(staging, "files.txt"), ["+", "x" + Exe, "-", "+" + Exe]);
        File.WriteAllText(Path.Combine(app, Exe), "new program");
        Assert.Equal(0, Helper());
        Assert.Equal("saved program", Read(Exe));
        Assert.False(File.Exists(Path.Combine(app, "x" + Exe)));
        Assert.False(Directory.Exists(staging));
        Assert.Equal("recovered", Updater.TakeResult(app));
        // A "-" line of a file the operation added removes it again.
        Restart();
        Directory.CreateDirectory(staging);
        File.WriteAllLines(Path.Combine(staging, "files.txt"), ["-" + Exe]);
        Assert.Equal(0, Helper());
        Assert.False(File.Exists(Path.Combine(app, Exe)));
        Assert.False(Directory.Exists(staging));
    }

    // --- switches -----------------------------------------------------------------------------------------------------

    [Fact] public void TheFileLockingSwitchesAreRead()
    {
        var previous = Environment.GetEnvironmentVariable("DOTNET_SYSTEM_IO_DISABLEFILELOCKING");
        try
        {
            AppContext.SetSwitch("System.IO.DisableFileLocking", true);
            Assert.True(Updater.FileLockingDisabled);
            AppContext.SetSwitch("System.IO.DisableFileLocking", false);
            Environment.SetEnvironmentVariable("DOTNET_SYSTEM_IO_DISABLEFILELOCKING", "1");
            Assert.True(Updater.FileLockingDisabled);
            Environment.SetEnvironmentVariable("DOTNET_SYSTEM_IO_DISABLEFILELOCKING", "no");
            Assert.False(Updater.FileLockingDisabled);
            Environment.SetEnvironmentVariable("DOTNET_SYSTEM_IO_DISABLEFILELOCKING", null);
            Assert.False(Updater.FileLockingDisabled);
        }
        finally
        {
            AppContext.SetSwitch("System.IO.DisableFileLocking", false);
            Environment.SetEnvironmentVariable("DOTNET_SYSTEM_IO_DISABLEFILELOCKING", previous);
        }
    }
}
