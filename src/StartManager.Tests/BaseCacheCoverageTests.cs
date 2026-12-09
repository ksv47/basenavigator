using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// Branches of the cache folders that the fixtures of BaseCacheTests and CacheStage11Tests do not reach: a server address without
// both parts, connection strings the cluster parser does not recognise, a web base in the connection map, the roots of the current
// user (no explicit roots), a settings file that cannot be removed and a folder or root the removal must refuse.
public sealed class BaseCacheCoverageTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "bn-cache-cov-" + Guid.NewGuid().ToString("N"));
    private BaseCacheRoots Separate => new(Path.Combine(folder, "Local", "1cv8"), Path.Combine(folder, "Roaming", "1cv8"));
    private BaseCacheRoots SharedRoots => new(Path.Combine(folder, "home", "1cv8"), Path.Combine(folder, "home", "1cv8"));
    private static readonly BaseEntry FileBase = new()
    { Id = Guid.Parse("66666666-2222-4333-8444-555555555501"), Name = "Файловая", Location = @"D:\Bases\Учебные материалы" };
    private static readonly BaseEntry ServerBase = new()
    { Id = Guid.Parse("66666666-2222-4333-8444-555555555502"), Name = "Серверная", Kind = ConnectionKind.Server, Location = @"host1:8314\accounting" };

    public BaseCacheCoverageTests() => Directory.CreateDirectory(folder);
    public void Dispose()
    {
        if (!Directory.Exists(folder)) return;
        // Links made by a test are removed as links first, so the cleanup never walks into their targets.
        foreach (var link in Directory.EnumerateDirectories(folder, "*", SearchOption.AllDirectories)
            .Where(x => new DirectoryInfo(x).Attributes.HasFlag(FileAttributes.ReparsePoint)).OrderByDescending(x => x.Length).ToList())
            Directory.Delete(link);
        Directory.Delete(folder, true);
    }

    private static string Make(string path, params string[] files)
    {
        Directory.CreateDirectory(path);
        foreach (var file in files) { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(path, file))!); File.WriteAllText(Path.Combine(path, file), "12345"); }
        return path;
    }

    private static void WriteMap(BaseCacheRoots roots, params (string Connection, string Guid)[] pairs)
    {
        Directory.CreateDirectory(roots.User);
        var body = string.Join(",\n", pairs.Select((x, i) => $"{{2,{i},2,\n{{\"S\",\"{x.Connection.Replace("\"", "\"\"")}\"}},\n{{\"S\",\"{x.Guid}\"}},0}}"));
        File.WriteAllText(Path.Combine(roots.User, "1cv8u.pfl"), "\uFEFF{\n{\"Universal\",\n{\"IdConnStrMap\",\n{1,2,\n" + body + "\n}}}}");
    }

    // A junction on Windows (no rights needed), a symbolic link elsewhere.
    private static bool MakeDirectoryLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(link, target); return true; }
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        { ArgumentList = { "/c", "mklink", "/J", link, target }, UseShellExecute = false, CreateNoWindow = true })!;
        process.WaitForExit(10000);
        return Directory.Exists(link);
    }

    [Fact] public void AServerAddressWithoutBothPartsAddsNoOldFolderName()
    {
        var roots = Separate;
        // No backslash: «server» names no base. A trailing backslash leaves an empty base name.
        foreach (var location in new[] { "server", "server\\" })
        {
            var entry = ServerBase with { Location = location };
            Assert.DoesNotContain(BaseCache.Names(entry, false, roots), x => x.StartsWith("Srvr__", StringComparison.Ordinal));
        }
        Assert.Contains("Srvr__host1_8314__Ref__accounting__", BaseCache.Names(ServerBase, false, roots));
    }

    [Fact] public void ServerAddressesTheClusterParserCannotReadMatchOnlyThemselves()
    {
        var roots = Separate;
        var (openBracket, twoColons, badPort) = ("66666666-2222-4333-8444-555555555511", "66666666-2222-4333-8444-555555555512", "66666666-2222-4333-8444-555555555513");
        WriteMap(roots, ("Srvr=\"[fe80::1\";Ref=\"base\";", openBracket),
            ("Srvr=\"host:a:b\";Ref=\"base\";", twoColons),
            ("Srvr=\"[fe80::1]:abc\";Ref=\"base\";", badPort),
            // A port of an IPv6 host, and a connection string without a server at all.
            ("Srvr=\"[fe80::1]:2541\";Ref=\"base\";", "66666666-2222-4333-8444-555555555514"),
            ("Ref=\"base\";", "66666666-2222-4333-8444-555555555515"));
        var entry = ServerBase with { Location = @"[fe80::1]:abc\base" };
        var names = BaseCache.Names(entry, false, roots);
        // An unclosed bracket, two colons and a port that is not a number are each compared as a whole, never as the same cluster.
        Assert.DoesNotContain(openBracket, names);
        Assert.DoesNotContain(twoColons, names);
        Assert.Contains(badPort, names);
    }

    [Fact] public void AWebBaseIsFoundByItsAddressInTheConnectionMap()
    {
        var roots = Separate;
        const string guid = "66666666-2222-4333-8444-555555555521";
        // A connection string without ws and one with an empty ws are not the address of any web base.
        WriteMap(roots, ("File=\"d:/bases/demo\";", "66666666-2222-4333-8444-555555555522"),
            ("ws=\"\";", "66666666-2222-4333-8444-555555555523"),
            ("ws=\"https://srv/erp\";", guid));
        var web = new BaseEntry { Id = Guid.NewGuid(), Name = "Веб", Kind = ConnectionKind.Web, Location = "https://srv/erp" };
        Assert.Equal([guid], BaseCache.Names(web, false, roots));
        // Another address of the same server is another base.
        Assert.DoesNotContain(guid, BaseCache.Names(web with { Location = "https://srv/other" }, false, roots));
    }

    [Fact] public void FindUsesTheRootsOfTheCurrentUserWhenNoneAreGiven()
    {
        var entry = new BaseEntry
        { Id = Guid.NewGuid(), Name = "Нет в кэше", Kind = ConnectionKind.File, Location = @"D:\Bases\" + Guid.NewGuid().ToString("N") };
        Assert.Empty(BaseCache.Find(entry, true, BaseCacheKind.Program));
        Assert.Empty(BaseCache.Find(entry, true, BaseCacheKind.Program, Separate));
    }

    [Fact] public void SizeUsesTheRootsOfTheCurrentUserWhenNoneAreGiven()
    {
        var cache = Make(Path.Combine(folder, "sizing"), "cache.bin");
        Assert.Equal(5, BaseCache.Size(cache, BaseCacheKind.Program));
        Assert.Equal(5, BaseCache.Size(cache, BaseCacheKind.Program, Separate));
    }

    [Fact] public void ClearUsesTheRootsOfTheCurrentUserAndRefusesAFolderOutsideThem()
    {
        var outside = Make(Path.Combine(folder, "elsewhere", FileBase.Id.ToString("D")), "cache.bin");
        var result = BaseCache.Clear([outside], BaseCacheKind.Program);
        Assert.Equal(0, result.Removed);
        Assert.Equal([outside], result.Failed);
        Assert.Equal("12345", File.ReadAllText(Path.Combine(outside, "cache.bin")));
        Assert.Equal([outside], BaseCache.Clear([outside], BaseCacheKind.Program, Separate).Failed);
    }

    [Fact] public void ASettingsFileThatCannotBeRemovedFailsTheClearedFolder()
    {
        if (!OperatingSystem.IsWindows()) return;   // Linux deletes a file that is open elsewhere
        var roots = SharedRoots;
        var cache = Make(Path.Combine(roots.Program, FileBase.Id.ToString("D")), "1cv8c.pfl", "cache.bin");
        using (new FileStream(Path.Combine(cache, "cache.bin"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = BaseCache.Clear([cache], BaseCacheKind.Program, roots);
            Assert.Equal(0, result.Removed);
            Assert.Equal([cache], result.Failed);
        }
        Assert.True(File.Exists(Path.Combine(cache, "1cv8c.pfl")));
        Assert.True(File.Exists(Path.Combine(cache, "cache.bin")));
        // Released, the same clear removes the cache and keeps the settings.
        var done = BaseCache.Clear([cache], BaseCacheKind.Program, roots);
        Assert.Equal(1, done.Removed); Assert.Empty(done.Failed);
        Assert.True(File.Exists(Path.Combine(cache, "1cv8c.pfl")));
        Assert.False(File.Exists(Path.Combine(cache, "cache.bin")));
    }

    [Fact] public void AFolderThatIsGoneIsRefused()
    {
        var roots = Separate;
        var gone = Path.Combine(roots.Program, FileBase.Id.ToString("D"), "gone");
        var result = BaseCache.Clear([gone], BaseCacheKind.Program, roots);
        Assert.Equal(0, result.Removed);
        Assert.Equal([gone], result.Failed);
    }

    [Fact] public void ADriveRootCannotProveThatAFolderIsInsideIt()
    {
        // A root at a drive root has no directory above it to stop at: nothing is removed, the folder stays.
        var driveRoot = Path.GetPathRoot(Path.GetTempPath())!;
        var roots = new BaseCacheRoots(driveRoot, driveRoot);
        var cache = Make(Path.Combine(folder, "drive-root", FileBase.Id.ToString("D")), "cache.bin");
        var result = BaseCache.Clear([cache], BaseCacheKind.Program, roots);
        Assert.Equal(0, result.Removed);
        Assert.Equal([cache], result.Failed);
        Assert.Equal("12345", File.ReadAllText(Path.Combine(cache, "cache.bin")));
    }

    [Fact] public void AProfileWithALinkAboveTheRootsIsSkipped()
    {
        if (!OperatingSystem.IsWindows()) return;
        var profile = Path.Combine(folder, "profile");
        var target = Path.Combine(folder, "elsewhere");
        Directory.CreateDirectory(Path.Combine(target, "1C", "1cv8"));
        Directory.CreateDirectory(Path.Combine(profile, "AppData"));
        Assert.NotNull(BaseCacheRoots.For("8.3", profile));
        // Local is replaced by a junction: the program cache of the profile would be the other folder.
        if (!MakeDirectoryLink(Path.Combine(profile, "AppData", "Local"), target)) return;
        try { Assert.Null(BaseCacheRoots.For("8.3", profile)); }
        finally { Directory.Delete(Path.Combine(profile, "AppData", "Local")); }
    }
}
