using System.Text;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>Branches of the shared .v8i list that the other tests do not reach: snapshots, fixing an ID, a save over another
/// program's change, the markers of an interrupted write and the records this program does not understand. Every list lives in a
/// temporary folder of this test only.</summary>
public sealed class V8iStoreCoverageTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "v8i-cov-" + Guid.NewGuid().ToString("N"));
    private string PathName => Path.Combine(directory, "ibases.v8i");
    public V8iStoreCoverageTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private const string A = "11111111-1111-1111-1111-111111111111", B = "22222222-2222-2222-2222-222222222222", G = "33333333-3333-3333-3333-333333333333";
    private const string OneBase = "[A]\r\nConnect=File=\"C:\\a\";\r\nID=" + A + "\r\nFolder=/\r\n";

    private void Write(string text) => File.WriteAllText(PathName, text, new UTF8Encoding(false));

    [Fact]
    public void HasPersistentIdTellsAWrittenIdFromAComputedOne()
    {
        Write(OneBase + "[No id]\r\nConnect=File=\"C:\\b\";\r\nFolder=/\r\n");
        var store = new V8iStore(PathName);
        var library = store.Load(new());
        Assert.True(store.HasPersistentId(Guid.Parse(A)));
        // The ID of a record without an ID= line is computed on every load: it is not in the file.
        Assert.False(store.HasPersistentId(library.Bases.Single(x => x.Name == "No id").Id));
        Assert.False(store.HasPersistentId(Guid.NewGuid()));
    }

    [Fact]
    public void LoadAcceptsSettingsWithoutGroupFolders()
    {
        Write(OneBase);
        var store = new V8iStore(PathName);
        var library = store.Load(new Library { GroupFolders = null! });
        Assert.Equal("A", Assert.Single(library.Bases).Name);
        Assert.Empty(library.GroupFolders);
    }

    [Fact]
    public void SaveOverExternalChangeAndRestoreRequireALoad()
    {
        Write(OneBase);
        Assert.Throws<InvalidOperationException>(() => new V8iStore(PathName).SaveOverExternalChange(new Library()));
        Assert.Throws<InvalidOperationException>(() => new V8iStore(PathName).Restore(Encoding.UTF8.GetBytes(OneBase)));
    }

    [Fact]
    public void RestoreRefusesASnapshotOverTheImportLimit()
    {
        Write(OneBase);
        var store = new V8iStore(PathName);
        store.Load(new());
        var before = File.ReadAllBytes(PathName);
        var error = Assert.Throws<InvalidDataException>(() => store.Restore(new byte[LegacyImport.MaximumBytes + 1]));
        Assert.Contains("слишком велик", error.Message);
        Assert.Equal(before, File.ReadAllBytes(PathName));
        Assert.False(File.Exists(PathName + ".bak"));
    }

    [Fact]
    public void UnsupportedRecordsWithoutAFolderLineSurviveASave()
    {
        // A record of an unsupported platform (7.7) without a Folder= line, next to a normal base this program does import.
        const string text = "[Old]\nVersion=7.7\nConnect=File=old;\n[New]\nConnect=File=new;\nID=" + A + "\nFolder=/\n";
        Write(text);
        var store = new V8iStore(PathName);
        var library = store.Load(new());
        Assert.Single(store.Warnings);
        Assert.Equal("New", Assert.Single(library.Bases).Name);
        store.Save(library);
        Assert.Equal(text, File.ReadAllText(PathName));
    }

    [Fact]
    public void SaveIgnoresCloneMappingsThatDoNotFit()
    {
        Write(OneBase + "[B]\r\nConnect=File=\"C:\\b\";\r\nID=" + B + "\r\nFolder=/\r\n");
        var store = new V8iStore(PathName);
        var library = store.Load(new());
        var added = new BaseEntry { Name = "New", Kind = ConnectionKind.File, Location = "C:\\new" };
        var copies = new Dictionary<Guid, Guid>
        {
            [Guid.NewGuid()] = Guid.Parse(A), // a copy of nothing that is saved
            [added.Id] = Guid.NewGuid(),      // its source is not a record of the list
            [Guid.Parse(B)] = Guid.Parse(A),  // the copy is a record of the list already
        };
        var saved = store.Save(library with { Bases = [.. library.Bases, added] }, copies: copies);
        Assert.Equal(["A", "B", "New"], saved.Bases.Select(x => x.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["A", "B", "New"], new V8iStore(PathName).Load(new()).Bases.Select(x => x.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void SaveOverExternalChangeTakesARenameWithoutATarget()
    {
        Write("[G]\r\nID=" + G + "\r\nFolder=/\r\n" + OneBase);
        var store = new V8iStore(PathName);
        var library = store.Load(new());
        var before = File.ReadAllBytes(PathName);
        var (_, saved) = store.SaveOverExternalChange(library, renamedFrom: "G");
        Assert.Equal(before, File.ReadAllBytes(PathName));
        Assert.Equal(["G"], saved.Groups);
        Assert.Equal("A", Assert.Single(saved.Bases).Name);
    }

    [Fact]
    public void SaveOverExternalChangeRefusesAConflictInAGroupRecord()
    {
        const string list = "[A]\r\nConnect=File=\"C:\\a\";\r\nID=" + A + "\r\nFolder=/G\r\n[G]\r\nID=" + G + "\r\nFolder=/\r\nCustom=keep\r\n";
        Write(list);
        var store = new V8iStore(PathName);
        var library = store.Load(new());
        // They changed the record of the group itself: the rename here would drop their line.
        Write(list.Replace("Custom=keep", "Custom=theirs"));
        var changed = Assert.Throws<ListConflictException>(() => store.SaveOverExternalChange(Groups.Rename(library, "G", "H"), "G", "H"));
        Assert.Contains("G", changed.Names);
        Assert.Contains("Custom=theirs", File.ReadAllText(PathName));
        // They removed the record: the group of our bases has no record to rename any more.
        Write(list);
        var removed = new V8iStore(PathName);
        var loaded = removed.Load(new());
        Write(list.Replace("[G]\r\nID=" + G + "\r\nFolder=/\r\nCustom=keep\r\n", ""));
        var gone = Assert.Throws<ListConflictException>(() => removed.SaveOverExternalChange(Groups.Rename(loaded, "G", "H"), "G", "H"));
        Assert.Contains("G", gone.Names);
    }

    [Fact]
    public void SaveOverExternalChangeCountsAFixedIdAndANewBase()
    {
        // The base has no ID= line: fixing its computed ID changes its record, which they changed too.
        Write("[No id]\r\nConnect=File=\"C:\\a\";\r\nFolder=/\r\n[B]\r\nConnect=File=\"C:\\b\";\r\nID=" + B + "\r\nFolder=/\r\n");
        var store = new V8iStore(PathName);
        var library = store.Load(new());
        var computed = library.Bases.Single(x => x.Name == "No id");
        Write(File.ReadAllText(PathName).Replace("Folder=/\r\n[B]", "Folder=/\r\nTheirs=keep\r\n[B]"));
        var conflict = Assert.Throws<ListConflictException>(() => store.SaveOverExternalChange(library, ensureId: computed.Id));
        Assert.Equal(["No id"], conflict.Names);
        // A base added here with its ID fixed is no change of a record they know: the save goes over their change.
        Write(OneBase);
        var fresh = new V8iStore(PathName);
        var loaded = fresh.Load(new());
        Write(File.ReadAllText(PathName).Replace("Folder=/", "Folder=/\r\nTheirs=keep"));
        var added = new BaseEntry { Name = "New", Kind = ConnectionKind.File, Location = "C:\\new" };
        var (_, saved) = fresh.SaveOverExternalChange(loaded with { Bases = [loaded.Bases[0], added] }, ensureId: added.Id);
        Assert.Contains("Theirs=keep", File.ReadAllText(PathName));
        Assert.Equal(added.Id, saved.Bases.Single(x => x.Name == "New").Id);
        // The base whose ID is fixed was removed here: no conflict with their list, the save then refuses the fixed ID.
        Write(OneBase + "[B]\r\nConnect=File=\"C:\\b\";\r\nID=" + B + "\r\nFolder=/\r\n");
        var removedStore = new V8iStore(PathName);
        var removedLibrary = removedStore.Load(new());
        Write(File.ReadAllText(PathName).Replace("ID=" + B, "ID=" + B + "\r\nTheirs=keep"));
        var theirs = File.ReadAllBytes(PathName);
        var removed = Assert.Throws<InvalidOperationException>(() => removedStore.SaveOverExternalChange(
            removedLibrary with { Bases = [removedLibrary.Bases.Single(x => x.Id == Guid.Parse(B))] }, ensureId: Guid.Parse(A)));
        Assert.Contains("закрепления ID", removed.Message);
        Assert.Equal(theirs, File.ReadAllBytes(PathName));
    }

    [Fact]
    public void SaveOverExternalChangeKeepsTheirRecordWhenACopyIsMade()
    {
        Write(OneBase + "[B]\r\nConnect=File=\"C:\\b\";\r\nID=" + B + "\r\nFolder=/\r\n");
        var store = new V8iStore(PathName);
        var library = store.Load(new());
        Write(File.ReadAllText(PathName).Replace("ID=" + B, "ID=" + B + "\r\nTheirs=keep"));
        var source = library.Bases.Single(x => x.Id == Guid.Parse(A));
        var copy = source with { Id = Guid.NewGuid(), Name = "Copy", Location = "C:\\copy" };
        var (_, saved) = store.SaveOverExternalChange(library with { Bases = [.. library.Bases, copy] },
            copies: new Dictionary<Guid, Guid> { [copy.Id] = source.Id });
        var text = File.ReadAllText(PathName);
        Assert.Contains("[Copy]", text);
        Assert.Contains("Theirs=keep", text);
        Assert.Equal(copy.Id, saved.Bases.Single(x => x.Name == "Copy").Id);
    }

    [Fact]
    public void AChangedGroupFolderMakesTheGroupRecord()
    {
        // Two groups of the list have a folder of this profile; the folder of «G» changes here.
        Write("[A]\r\nConnect=File=\"C:\\a\";\r\nID=" + A + "\r\nFolder=/G\r\n[B]\r\nConnect=File=\"C:\\b\";\r\nID=" + B + "\r\nFolder=/X\r\n");
        var old = new Library
        {
            GroupFolders =
            [
                new GroupFolder { Group = "X", Folder = Path.Combine(directory, "Old X") },
                new GroupFolder { Group = "G", Folder = Path.Combine(directory, "Old") },
            ]
        };
        var store = new V8iStore(PathName);
        var library = store.Load(old);
        var saved = store.Save(Groups.WithFolder(library, "G", Path.Combine(directory, "New")));
        Assert.Contains("[G]", File.ReadAllText(PathName));
        Assert.DoesNotContain("[X]", File.ReadAllText(PathName));
        Assert.NotNull(Assert.Single(saved.GroupFolders, x => x.Group == "G").Id);
        Assert.Null(Assert.Single(saved.GroupFolders, x => x.Group == "X").Id);
    }

    [Fact]
    public void VersionIsWrittenOnlyWhenItIsAValidOne()
    {
        Write(OneBase + "Version=8.3\r\n");
        var store = new V8iStore(PathName);
        var library = store.Load(new());
        var entry = Assert.Single(library.Bases);
        Assert.Equal("8.3", entry.PlatformVersion);
        // A version the platform list does not know does not replace the line of the record.
        var unknown = store.Save(library with { Bases = [entry with { PlatformVersion = "nosuch" }] });
        Assert.Contains("Version=8.3", File.ReadAllText(PathName));
        Assert.DoesNotContain("nosuch", File.ReadAllText(PathName));
        // A known release is written, as «Назначить версию» does.
        store.Save(unknown with { Bases = [unknown.Bases[0] with { PlatformVersion = "8.3.27" }] });
        Assert.Contains("Version=8.3.27", File.ReadAllText(PathName));
    }

    [Fact]
    public void AskCredentialsOfANewAndOfAChangedRecordIsWrittenAsWa()
    {
        Write(OneBase + "WA=1\r\n");
        var store = new V8iStore(PathName);
        var library = store.Load(new());
        Assert.False(library.Bases[0].AskCredentials);
        var added = new BaseEntry { Name = "New", Kind = ConnectionKind.File, Location = "C:\\new", AskCredentials = true };
        store.Save(library with { Bases = [library.Bases[0], added] });
        Assert.Equal(1, File.ReadAllText(PathName).Split("WA=0").Length - 1);
        var latest = store.Load(new());
        store.Save(latest with { Bases = [latest.Bases.Single(x => x.Name == "A") with { AskCredentials = true }, latest.Bases.Single(x => x.Name == "New")] });
        Assert.Equal(2, File.ReadAllText(PathName).Split("WA=0").Length - 1);
        // «Выбирать автоматически» again: the line is written back as WA=1.
        var asking = store.Load(new());
        store.Save(asking with { Bases = [asking.Bases.Single(x => x.Name == "A") with { AskCredentials = false }, asking.Bases.Single(x => x.Name == "New")] });
        Assert.Equal(1, File.ReadAllText(PathName).Split("WA=0").Length - 1);
    }

    [Fact]
    public void RebuildConnectKeepsASegmentWithoutAKey()
    {
        var entry = new BaseEntry { Kind = ConnectionKind.File, Location = "D:\\new" };
        var text = V8iStore.RebuildConnect("Srvr=\"s\";Ref=\"r\";Garbage;Usr=\"u\";", entry);
        Assert.StartsWith("File=\"D:\\new\";", text);
        Assert.Contains(";Garbage;", text);
        Assert.Contains("Usr=\"u\"", text);
        Assert.DoesNotContain("Srvr=", text);
        Assert.DoesNotContain("Ref=", text);
    }

    [Fact]
    public void RecoveryNeedsAReadableMarker()
    {
        Write(OneBase);
        var seen = File.ReadAllBytes(PathName);
        // No marker at all: there is no text before the write to put back.
        var missing = Assert.Throws<IOException>(() => V8iStore.RecoverInterruptedWrite(PathName, seen));
        Assert.Contains("Отметка прерванной записи не прочитана", missing.Message);
        // A marker without the hashes is a marker this program did not write: the list is not trusted and nothing is restored.
        File.WriteAllText(PathName + ".writing", "BaseNavigator write in progress\n");
        var interrupted = Assert.Throws<InterruptedWriteException>(() => new V8iStore(PathName).Load(new()));
        Assert.False(interrupted.BackupMatches);
        Assert.Throws<IOException>(() => V8iStore.RecoverInterruptedWrite(PathName, interrupted.Current));
        File.Delete(PathName + ".writing");
        Assert.Equal("A", Assert.Single(new V8iStore(PathName).Load(new()).Bases).Name);
    }
}
