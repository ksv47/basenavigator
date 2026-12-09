using System.IO.Compression;
using System.Text;
using System.Text.Json;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>Uncovered branches of the small Core helpers: a damaged local state inside a snapshot, the limits and the automatic
/// snapshots, the activity file of another program, unknown clipboard kinds and connection strings, the architecture text and
/// the sources of the orphan cache (coverage task 09.12.2026).</summary>
public sealed class StoreBranchCoverageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "bn-branches-" + Guid.NewGuid().ToString("N"));
    private string Settings => Path.Combine(root, "library.json");
    public StoreBranchCoverageTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    [Fact]
    public void LocalListStateRefusesEmptyAndDamagedText()
    {
        Assert.Contains("Пустое состояние", Assert.Throws<InvalidDataException>(() => LocalListState.Read("null"u8.ToArray())).Message);
        Assert.Contains("повреждено", Assert.Throws<InvalidDataException>(() => LocalListState.Read("{ не json"u8.ToArray())).Message);
        // A snapshot of an older build carries no groups and no folders: empty lists are used, not a refusal.
        var state = LocalListState.Read("{\"Bases\":null,\"Groups\":null}"u8.ToArray());
        Assert.Null(state.Bases);
        Assert.Null(state.Groups);
        Assert.Null(state.GroupFolders);
    }

    [Fact]
    public void SnapshotBranchesKnowTheirLists()
    {
        Assert.Equal("8.3", SnapshotBranches.ListPath("8.3") is null ? "" : "8.3");
        Assert.Null(SnapshotBranches.ListPath("9.0"));
        if (!OperatingSystem.IsWindows()) Assert.Null(SnapshotBranches.ListPath("8.2"));
        else Assert.NotNull(SnapshotBranches.ListPath("8.2"));
        // «8.1» has its own list in the original's profile on Windows only.
        Assert.Equal(OperatingSystem.IsWindows(), SnapshotBranches.ListPath("8.1") is not null);
        Assert.All(SnapshotBranches.Available(), x => Assert.True(File.Exists(x.Path)));
    }

    [Fact]
    public void SnapshotsRefuseOversizedContentBeforeWriting()
    {
        var snapshots = new ListSnapshots(Path.Combine(root, "snapshots"));
        Assert.Contains("Список слишком велик для снимка",
            Assert.Throws<InvalidDataException>(() => snapshots.Create("local:x", new byte[LegacyImport.MaximumBytes + 1], "big")).Message);
        Assert.Contains("Состояние списка слишком велико для снимка",
            Assert.Throws<InvalidDataException>(() => snapshots.Create("local:x", "x"u8.ToArray(), "big", new byte[LegacyImport.MaximumBytes + 1])).Message);
        var big = Path.Combine(root, "big.v8i");
        using (var stream = new FileStream(big, FileMode.Create, FileAccess.Write)) stream.SetLength(LegacyImport.MaximumBytes + 1);
        Assert.Contains("больше 16 МБ", Assert.Throws<InvalidDataException>(() => ListSnapshots.ReadList(big)).Message);
        // The same list written by a program of the original: UTF-16 with a BOM is decoded too.
        var utf16 = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("Connect=File=\"demo\";\n")).ToArray();
        Assert.Equal(1, ListSnapshots.CountBases(utf16));
    }

    [Fact]
    public void SnapshotsOfANewerBuildAreRefused()
    {
        var folder = Path.Combine(root, "broken");
        Directory.CreateDirectory(folder);
        System.IO.File.WriteAllText(Path.Combine(folder, "bad.v8sx"), "not a zip");
        var snapshots = new ListSnapshots(folder);
        Assert.Contains("Снимок повреждён", Assert.Throws<InvalidDataException>(() => snapshots.Read(new ListSnapshot("bad.v8sx", "local:x", DateTime.Now, 0, ""))).Message);

        // A state entry of 16 MB and more is refused while read, a list that grows while read too.
        var statePath = Path.Combine(folder, "big-state.v8sx");
        using (var zip = ZipFile.Open(statePath, ZipArchiveMode.Create))
        using (var entry = zip.CreateEntry("basenavigator.json").Open())
            WriteZeros(entry, LegacyImport.MaximumBytes + 1);
        Assert.Contains("Состояние списка в снимке слишком велико",
            Assert.Throws<InvalidDataException>(() => snapshots.ReadState(new ListSnapshot("big-state.v8sx", "local:x", DateTime.Now, 0, ""))).Message);

        var listPath = Path.Combine(folder, "big-list.v8sx");
        using (var zip = ZipFile.Open(listPath, ZipArchiveMode.Create))
        using (var entry = zip.CreateEntry("ibases.v8i").Open())
            WriteZeros(entry, LegacyImport.MaximumBytes + 1);
        Assert.Contains("не больше 16 МБ", Assert.Throws<InvalidDataException>(() => snapshots.Read(new ListSnapshot("big-list.v8sx", "local:x", DateTime.Now, 0, ""))).Message);
    }

    [Fact]
    public void AutomaticSnapshotIsTakenOnceAndPruned()
    {
        var snapshots = new ListSnapshots(Path.Combine(root, "auto"));
        var first = snapshots.CreateAutoIfNeeded("local:x", () => ("Connect=File=\"demo\";\n"u8.ToArray(), null), "перед изменением", keep: 5);
        Assert.NotNull(first);
        Assert.True(first!.Auto);
        Assert.Null(snapshots.CreateAutoIfNeeded("local:x", () => ("Connect=File=\"demo\";\n"u8.ToArray(), null), "перед изменением", keep: 5));
        Assert.False(snapshots.NeedsAuto("local:x", DateTime.Now));
        // «Хранить копий» 0 removes the automatic snapshots of the list (manual ones are not touched).
        snapshots.PruneAuto("local:x", keep: 0);
        Assert.Empty(snapshots.List());
    }

    [Fact]
    public void ActivityFileOfAnotherBuildIsRefused()
    {
        var store = new ActivityStore(Settings);
        System.IO.File.WriteAllText(store.PathName, "{\"Version\":2}");
        Assert.Contains("Повреждён файл избранного", Assert.Throws<InvalidDataException>(() => store.Load()).Message);
        System.IO.File.WriteAllText(store.PathName, "{\"Version\":1,\"Favorites\":[null],\"History\":[]}");
        Assert.Contains("Повреждён файл избранного", Assert.Throws<InvalidDataException>(() => store.Load()).Message);
        System.IO.File.WriteAllText(store.PathName, "{ не json");
        Assert.Contains("некорректный JSON", Assert.Throws<InvalidDataException>(() => store.Load()).Message);
    }

    [Fact]
    public void FavoriteTogglesWithAndWithoutTheExistingMark()
    {
        var store = new ActivityStore(Settings);
        var id = Guid.NewGuid();
        Assert.True(store.ToggleFavorite("local:x", id, removeOnly: false).Enabled);
        Assert.Single(store.Load().Favorites);
        // A second toggle of the same mark removes it, as the menu command does.
        Assert.False(store.ToggleFavorite("local:x", id, removeOnly: false).Enabled);
        Assert.Empty(store.Load().Favorites);
        Assert.False(store.ToggleFavorite("local:x", id, removeOnly: true).Enabled);
    }

    [Fact]
    public void ViewsAndColumnsKeepUnknownFields()
    {
        var store = new ActivityStore(Settings);
        var extra = JsonSerializer.SerializeToElement("kept");
        store.SaveView(new ListView("local:x") { Selected = "a" }, new ListColumns { Extra = new() { ["future"] = extra } });
        store.SaveView(new ListView("local:x") { Selected = "b" }, new ListColumns { Extra = null });
        var loaded = store.Load();
        Assert.Equal("b", loaded.Views.Single(x => x.Source == "local:x").Selected);
        Assert.Equal("kept", loaded.Columns.Extra!["future"].GetString());
    }

    [Fact]
    public void ActivityChangedBetweenReadAndWriteIsRetriedAndThenRefused()
    {
        var store = new ActivityStore(Settings);
        store.SetFavorite("local:x", Guid.NewGuid(), true);
        var step = 0;
        store.BeforeWrite = () =>
        {
            step++;
            System.IO.File.WriteAllText(store.PathName,
                "{\"Version\":1,\"Favorites\":[],\"History\":[],\"Views\":[],\"Columns\":{},\"Other\":" + step + "}");
        };
        try { Assert.Contains("всё время меняет другая программа", Assert.Throws<IOException>(() => store.SetFavorite("local:y", Guid.NewGuid(), true)).Message); }
        finally { store.BeforeWrite = null; }
        Assert.Equal(3, step);
    }

    [Fact]
    public void ClipboardRefusesUnknownKindsAndWrongStrings()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BaseClipboard.Label((BaseClipboardKind)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => BaseClipboard.Text(new BaseEntry { Name = "x" }, (BaseClipboardKind)99));
        var server = new BaseEntry { Name = "x", Kind = ConnectionKind.Server, Location = "demo" };
        Assert.Null(BaseClipboard.Text(server, BaseClipboardKind.Path));
        Assert.Equal("Srvr=\"demo\";", BaseClipboard.ConnectionString(server));
        Assert.Throws<ArgumentException>(() => BaseClipboard.Paste("", ConnectionKind.Server));
        Assert.Throws<ArgumentException>(() => BaseClipboard.Paste("line1\nline2", ConnectionKind.Server));
        Assert.Throws<ArgumentException>(() => BaseClipboard.Paste("Srvr=\"a\";Ref=\"b\";File=\"c\";", ConnectionKind.Server));
        Assert.Throws<ArgumentException>(() => BaseClipboard.Paste("Srvr=\"a\\\\b\";Ref=\"c\";", ConnectionKind.Server));
        Assert.Throws<ArgumentException>(() => BaseClipboard.Paste("File=\"c\";Srvr=\"a\";", ConnectionKind.File));
        Assert.Throws<ArgumentException>(() => BaseClipboard.Paste("Srvr=\"a\";Ref=\"b\";", ConnectionKind.File));
        var file = BaseClipboard.Paste("Connect=File=\"D:\\Bases\\Demo\";Usr=\"user\";", ConnectionKind.File);
        Assert.Equal("D:\\Bases\\Demo", file.Location);
        Assert.Equal(BaseClipboard.IgnoredFileParameters, file.Notice);
        var plain = BaseClipboard.Paste("File=\"D:\\Bases\\Demo\"", ConnectionKind.File);
        Assert.Null(plain.Notice);
        Assert.Equal("D:\\Bases\\Demo", plain.Location);
    }

    [Fact]
    public void ArchitectureTextOfAnUnknownValue()
    {
        Assert.Equal("неподдерживаемая разрядность", PlatformCatalog.ArchitectureText((PlatformArchitecture)99));
        Assert.Equal("только ARM64", PlatformCatalog.ArchitectureText(PlatformArchitecture.Arm64));
        Assert.Equal("предпочитать x64", PlatformCatalog.ArchitectureText(PlatformArchitecture.PreferX64));
    }

    [Fact]
    public void OrphanKnowledgeReadsTheGivenSourcesOnly()
    {
        var maps = Path.Combine(root, "maps");
        Directory.CreateDirectory(maps);
        var roots = new BaseCacheRoots(Path.Combine(maps, "program"), Path.Combine(maps, "user"));
        var shared = Path.Combine(root, "shared.v8i");
        System.IO.File.WriteAllText(shared, $"[База]\nID={Guid.NewGuid()}\nConnect=Srvr=\"demo-server\";Ref=\"demo\";\n");
        var library = new Library { ListPath = "", Sources = { ["v8i:" + shared] = new SourceSettings() } };
        var known = OrphanCache.KnownIds(library, lists: [], startConfigs: [], roots: roots);
        // The list named by a source of the profile was read: its IDs are known.
        Assert.Single(known.Ids);
        Assert.Empty(known.Unavailable);
        Assert.Equal(Path.Combine(maps, "program"), roots.Root(BaseCacheKind.Program));
        Assert.Equal(Path.Combine(maps, "user"), roots.Root(BaseCacheKind.UserSettings));
        Assert.False(roots.Shared);
    }

    private static void WriteZeros(Stream stream, long count)
    {
        var chunk = new byte[81920];
        while (count > 0)
        {
            var part = (int)Math.Min(count, chunk.Length);
            stream.Write(chunk, 0, part);
            count -= part;
        }
    }
}

