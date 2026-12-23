using System.Text;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class AdminListsTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "bn-adminlists-" + Guid.NewGuid().ToString("N"));
    private readonly string settings;
    public AdminListsTests() { Directory.CreateDirectory(folder); settings = Path.Combine(folder, "library.json"); }
    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void LaunchKeysRoundTripWithBomCommentsAndBackup()
    {
        var path = LaunchKeysFile.PathOf(settings);
        Assert.EndsWith("v8keys.smc", path);
        var store = new LaunchKeysStore(path);
        Assert.Empty(store.Load());
        File.WriteAllText(path, "; comment\n/Debug=Описание отладки\n/Bad key=пропуск\n/Debug=дубль игнорируется\n=пусто\n-Custom=Своё значение\nBroken\n", new UTF8Encoding(true));
        var loaded = new LaunchKeysStore(path);
        var keys = loaded.Load();
        Assert.Equal(["/Debug", "-Custom"], keys.Select(x => x.Key));
        Assert.Equal("Описание отладки", keys[0].Description);
        Assert.Equal("Своё значение", keys[1].Description);
        // Saving the unchanged parsed list keeps comments and skipped lines and does not create a backup.
        var untouched = File.ReadAllBytes(path);
        loaded.Save([new("/Debug", "Описание отладки", false), new("-Custom", "Своё значение", false)]);
        Assert.Equal(untouched, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".bak"));
        loaded.Save([new("/Debug", "Новое описание", false), new("-Custom", "Своё значение", false)]);
        var bytes = File.ReadAllBytes(path);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes[3..]);
        Assert.Contains("/Debug=Новое описание\r\n", text);
        Assert.Equal(["Новое описание", "Своё значение"], new LaunchKeysStore(path).Load().Select(x => x.Description));
        Assert.True(File.Exists(path + ".bak"));
        Assert.Throws<ArgumentException>(() => loaded.Save([new("bad key", "", false)]));
        Assert.Throws<ArgumentException>(() => loaded.Save([new("/A", "", false), new("/a", "", false)]));
        Assert.Throws<ArgumentException>(() => loaded.Save([new("/A", "x\ny", false)]));
        Assert.Throws<InvalidOperationException>(() => new LaunchKeysStore(path + ".never-loaded").Save([]));
        Assert.True(LaunchKeysFile.ValidKey("/DebuggerURL"));
        Assert.False(LaunchKeysFile.ValidKey("/Bad key"));
        // '=' separates a key from its description: a key with it cannot be read back, a description may contain it.
        Assert.False(LaunchKeysFile.ValidKey("/Out=log.txt"));
        Assert.Throws<ArgumentException>(() => loaded.Save([new("/Out=log.txt", "", false)]));
        loaded.Save([new("/Eq", "a=b", false)]);
        var equal = Assert.Single(new LaunchKeysStore(path).Load());
        Assert.Equal("/Eq", equal.Key);
        Assert.Equal("a=b", equal.Description);
        // A Windows-1251 file of the original is still read (and written back in UTF-8).
        var old = Path.Combine(folder, "old-v8keys.smc");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        File.WriteAllBytes(old, Encoding.GetEncoding(1251).GetBytes("/Старый=Описание\r\n"));
        Assert.Equal("Описание", Assert.Single(new LaunchKeysStore(old).Load()).Description);
    }

    [Fact]
    public void ConfigurationReferencesPreserveUnknownDataAndUpdateRecords()
    {
        var path = ConfigurationReferences.PathOf(settings);
        Assert.EndsWith(Path.Combine("Updates", "v8updates.lst"), path);
        Assert.Empty(new ConfigurationReferencesStore(path).Load());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "; header\r\n[keep-id]\r\nDescr=Старая\r\nConfigName=Accounting\r\nCustom=keep\r\nUseLink=1\r\nLink=acc\r\n[remove-id]\r\nDescr=Удалить\r\n[a=b]\r\nDescr=Странный ID\r\n",
            new UTF8Encoding(true));
        var store = new ConfigurationReferencesStore(path);
        var items = store.Load();
        var stale = new ConfigurationReferencesStore(path); var staleItems = stale.Load();
        Assert.Equal(3, items.Count);
        Assert.Equal(new ConfigurationReference("keep-id", "Старая", "Accounting", "", "", "", "acc", true), items[0]);
        Assert.Equal("Удалить", items[1].Name);
        Assert.Equal("a=b", items[2].Id);
        var added = new ConfigurationReference("new-id", "Новая", "Trade", "3.0", "8.3", "RU", "trade", false);
        store.Save([items[0] with { Name = "Новая старая", Release = "2.0" }, added, items[2]]);
        var text = File.ReadAllText(path, Encoding.UTF8);
        Assert.Contains("; header", text);
        Assert.Contains("Custom=keep", text);
        Assert.Contains("[keep-id]", text);
        Assert.Contains("Descr=Новая старая", text);
        Assert.Contains("ConfigRelease=2.0", text);
        Assert.Contains("UseLink=1", text);
        Assert.Contains("[a=b]", text);
        Assert.Contains("[new-id]", text);
        Assert.Contains("UseLink=0", text);
        Assert.DoesNotContain("[remove-id]", text);
        var roundTrip = new ConfigurationReferencesStore(path).Load();
        Assert.Equal([("Новая старая", "2.0", true), ("Странный ID", "", false), ("Новая", "3.0", false)],
            roundTrip.Select(x => (x.Name, x.Release, x.UseLink)));
        Assert.True(File.Exists(path + ".bak"));
        Assert.Throws<AdminListConflictException>(() => stale.Save(staleItems));
        var fresh = new ConfigurationReferencesStore(path); fresh.Load();
        Assert.Throws<ArgumentException>(() => fresh.Save([added, added with { Name = "Дубль" }]));
        Assert.Throws<ArgumentException>(() => fresh.Save([added with { Id = "" }]));
        Assert.Throws<ArgumentException>(() => fresh.Save([added with { Name = "x\ny" }]));
        Assert.Throws<InvalidOperationException>(() => new ConfigurationReferencesStore(path + ".never").Save([]));
    }

    [Fact]
    public void DirectoryInsteadOfAListFileIsAnErrorNotAnEmptyList()
    {
        // File.Exists returns false for a path that exists but cannot be read as a file; Load must report the error.
        var keysDir = Path.Combine(folder, "keys-as-directory.smc");
        var configurationsDir = Path.Combine(folder, "configs-as-directory.lst");
        Directory.CreateDirectory(keysDir); Directory.CreateDirectory(configurationsDir);
        var keysError = Record.Exception(() => new LaunchKeysStore(keysDir).Load());
        var configurationsError = Record.Exception(() => new ConfigurationReferencesStore(configurationsDir).Load());
        Assert.NotNull(keysError);
        Assert.NotNull(configurationsError);
        Assert.IsNotType<FileNotFoundException>(keysError);
        Assert.IsNotType<DirectoryNotFoundException>(keysError);
        Assert.IsNotType<FileNotFoundException>(configurationsError);
        Assert.IsNotType<DirectoryNotFoundException>(configurationsError);
    }

    [Fact]
    public void SavesFollowALinkAndRefuseAnExternallyChangedFile()
    {
        var path = LaunchKeysFile.PathOf(settings);
        var target = Path.Combine(folder, "real-v8keys.smc");
        File.WriteAllText(target, "/Before=До\r\n", new UTF8Encoding(true));
        try { File.CreateSymbolicLink(path, target); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        var store = new LaunchKeysStore(path); store.Load();
        store.Save([new("/After", "После", false)]);
        Assert.True((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0);
        Assert.Contains("/After=После", File.ReadAllText(target, Encoding.UTF8));
        var changed = new LaunchKeysStore(path); changed.Load();
        store.Save([new("/Again", "Ещё", false)]);
        Assert.Throws<AdminListConflictException>(() => changed.Save([new("/Stale", "Старое", false)]));
    }
}
