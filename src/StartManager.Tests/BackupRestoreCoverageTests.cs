using System.IO.Compression;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// Branches of the load of a backup into a base that the fixtures of BackupRunTests do not reach: an archive with repeated names
// or a folder entry, a journal that does not know the set or has no stamp of it, a failure after part of the files were put in
// place, the refusals of a busy or unchecked base, and a loaded file base without its data file.
[Collection("Backup operation")]
public sealed class BackupRestoreCoverageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "bn-restore-cov-" + Guid.NewGuid().ToString("N"));
    private string BaseFolder => Path.Combine(root, "my base");
    private string Settings => Path.Combine(root, "profile", "library.json");
    private string Client => Path.Combine(root, OperatingSystem.IsWindows() ? "1cv8.cmd" : "1cv8");
    private string Record => Path.Combine(root, "record.txt");
    private const string BaseFile = "1Cv8.1CD";

    // The fake client: records its arguments, writes BN_FAKE_LOG to the /Out file, ends with BN_FAKE_EXIT.
    public BackupRestoreCoverageTests()
    {
        Directory.CreateDirectory(BaseFolder);
        Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
        File.WriteAllText(Path.Combine(BaseFolder, BaseFile), "base data");
        if (OperatingSystem.IsWindows())
            File.WriteAllText(Client, string.Join("\r\n", "@echo off", "if defined BN_FAKE_RECORD echo %*>>\"%BN_FAKE_RECORD%\"",
                "set \"out=\"", ":loop", "if \"%~1\"==\"\" goto done", "if /i \"%~1\"==\"/Out\" set \"out=%~2\"", "shift", "goto loop", ":done",
                "if defined out if defined BN_FAKE_LOG echo %BN_FAKE_LOG%>\"%out%\"",
                "if \"%BN_FAKE_EXIT%\"==\"1\" exit /b 1", "exit /b 0"));
        else
        {
            File.WriteAllText(Client, string.Join("\n", "#!/bin/sh", "[ -n \"$BN_FAKE_RECORD\" ] && echo \"$@\" >> \"$BN_FAKE_RECORD\"",
                "out=''", "while [ $# -gt 0 ]; do case \"$1\" in /Out) out=\"$2\";; esac; shift; done",
                "[ -n \"$out\" ] && [ -n \"$BN_FAKE_LOG\" ] && echo \"$BN_FAKE_LOG\" > \"$out\"",
                "[ \"$BN_FAKE_EXIT\" = \"1\" ] && exit 1", "exit 0") + "\n");
            File.SetUnixFileMode(Client, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(root, true);
    }

    private BaseEntry FileBase() => new() { Id = Guid.NewGuid(), Name = "Base", Location = BaseFolder };
    private static BaseEntry ServerBase => new() { Name = "Srv", Kind = ConnectionKind.Server, Location = "srv 1\\buh base" };
    private RestoreRequest Restore(string file, BaseEntry? entry = null) => new() { Client = Client, Base = entry ?? FileBase(), File = file };

    private RestorePlan Ready(RestoreRequest request, string? log = null, bool fail = false)
    {
        var plan = BackupRestore.Plan(request);
        plan.Environment["BN_FAKE_RECORD"] = Record;
        if (log is not null) plan.Environment["BN_FAKE_LOG"] = log;
        if (fail) plan.Environment["BN_FAKE_EXIT"] = "1";
        return plan;
    }

    private string Archive(string name, params (string Entry, string Text)[] entries)
    {
        var path = Path.Combine(root, name);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, text) in entries) using (var writer = new StreamWriter(archive.CreateEntry(entry).Open())) writer.Write(text);
        return path;
    }

    private string[] Aside() =>
        [.. Directory.EnumerateDirectories(root).Select(Path.GetFileName).OfType<string>().Where(x => x.StartsWith('.'))];

    [Fact] public void ThePlanRefusesAWebBaseAndImpossibleCredentials()
    {
        var dump = Path.Combine(root, "data.dt"); File.WriteAllText(dump, "x");
        var web = new BaseEntry { Name = "Веб", Kind = ConnectionKind.Web, Location = "https://srv/erp" };
        Assert.Contains("веб-сервере", Assert.Throws<ArgumentException>(() => BackupRestore.Plan(Restore(dump, web))).Message);
        Assert.Contains("управляющие символы",
            Assert.Throws<ArgumentException>(() => BackupRestore.Plan(Restore(dump) with { Credentials = new BackupCredentials("user\nname") })).Message);
        // The refusals the original had keep their texts.
        Assert.Contains("Не выбран файл!", Assert.Throws<ArgumentException>(() => BackupRestore.Plan(Restore(""))).Message);
        Assert.Contains("Выбранный файл не существует!",
            Assert.Throws<ArgumentException>(() => BackupRestore.Plan(Restore(Path.Combine(root, "none.dt")))).Message);
        var text = Path.Combine(root, "x.txt"); File.WriteAllText(text, "x");
        Assert.Contains("Неизвестный формат", Assert.Throws<ArgumentException>(() => BackupRestore.Plan(Restore(text))).Message);
        Assert.Contains("Каталог базы не найден",
            Assert.Throws<ArgumentException>(() => BackupRestore.Plan(Restore(dump, FileBase() with { Location = Path.Combine(root, "missing") }))).Message);
    }

    [Fact] public void AnEmptyVolumeSetCannotBeJoined()
    {
        Assert.Contains("Не найден первый том", BackupRestore.VolumeGap([], root, "a.zip")!);
        Assert.Null(BackupRestore.VolumeGap([Path.Combine(root, "a.zip.001")], root, "a.zip"));
    }

    [Fact] public async Task AnArchiveWithRepeatedNamesIsRefused()
    {
        var zip = Archive("repeat.zip", (BaseFile, "new"), ("a.txt", "one"), ("a.txt", "two"));
        var result = await BackupRestore.Run(Ready(Restore(zip)));
        Assert.False(result.Success);
        Assert.Contains("повторяются имена файлов", result.Message);
        Assert.Equal("base data", File.ReadAllText(Path.Combine(BaseFolder, BaseFile)));
    }

    [Fact] public async Task AFolderEntryOfTheArchiveIsMadeInTheStagingFolder()
    {
        var zip = Archive("folder.zip", (BaseFile, "restored"), ("inner/", ""));
        var result = await BackupRestore.Run(Ready(Restore(zip)));
        Assert.True(result.Success, result.Message);
        Assert.Equal("restored", File.ReadAllText(Path.Combine(BaseFolder, BaseFile)));
    }

    [Fact] public async Task ARestoreIntoAFolderWithoutTheDataFileHoldsNothing()
    {
        var empty = Path.Combine(root, "empty base"); Directory.CreateDirectory(empty);
        var zip = Archive("fresh.zip", (BaseFile, "fresh"));
        var result = await BackupRestore.Run(Ready(Restore(zip, FileBase() with { Location = empty })));
        Assert.True(result.Success, result.Message);
        Assert.Equal("fresh", File.ReadAllText(Path.Combine(empty, BaseFile)));
    }

    [Fact] public async Task AJournalThatDoesNotNameTheSetLetsTheArchiveCheckItself()
    {
        var zip = Archive("unknown.zip", (BaseFile, "checked"));
        // No record at all: nothing to compare the volumes with.
        var unknown = await BackupRestore.Run(Ready(Restore(zip) with { Journal = new BackupJournalStore(Settings) }));
        Assert.True(unknown.Success, unknown.Message);
        // A record of an older build has no stamps: nothing to compare either.
        var older = new BackupJournalStore(Settings);
        older.Add(new BackupRecord { BaseId = Guid.NewGuid(), Format = BackupFormat.Zip, Files = [zip] });
        var unstamped = await BackupRestore.Run(Ready(Restore(zip) with { Journal = older }));
        Assert.True(unstamped.Success, unstamped.Message);
        Assert.Equal("checked", File.ReadAllText(Path.Combine(BaseFolder, BaseFile)));
    }

    [Fact] public async Task ARecordWithoutTheStampOfTheVolumeRefusesTheSet()
    {
        var zip = Archive("stamped.zip", (BaseFile, "new"));
        var other = Path.Combine(root, "other.bin"); File.WriteAllText(other, "x");
        // The record names the volume but has no stamp of it.
        var journal = new BackupJournalStore(Settings);
        journal.Add(new BackupRecord { BaseId = Guid.NewGuid(), Format = BackupFormat.Zip, Files = [zip], Stamps = [BackupFileStamp.Of(other)] });
        var result = await BackupRestore.Run(Ready(Restore(zip) with { Journal = journal }));
        Assert.False(result.Success);
        Assert.Contains("не совпадают с записью журнала", result.Message);
        Assert.Equal("base data", File.ReadAllText(Path.Combine(BaseFolder, BaseFile)));
        // Its stamp no longer matches the file: the set is not the one written.
        var second = Path.Combine(root, "second"); Directory.CreateDirectory(second);
        var stamped = Path.Combine(second, "stamped.zip"); File.Copy(zip, stamped);
        var stamp = BackupFileStamp.Of(stamped);
        var changed = new BackupJournalStore(Path.Combine(second, "profile", "library.json"));
        changed.Add(new BackupRecord { BaseId = Guid.NewGuid(), Format = BackupFormat.Zip, Files = [stamped], Stamps = [stamp] });
        File.SetLastWriteTimeUtc(stamped, stamp.Written.AddMinutes(-5));
        var refused = await BackupRestore.Run(Ready(Restore(stamped) with { Journal = changed }));
        Assert.False(refused.Success);
        Assert.Contains("не совпадают с записью журнала", refused.Message);
    }

    [Fact] public async Task AFailureAfterAPlacedFilePutsItAndTheOldOneBack()
    {
        File.WriteAllText(Path.Combine(BaseFolder, "aaa.txt"), "old");
        File.Delete(Path.Combine(BaseFolder, BaseFile));
        // A folder where the archive brings the data file: it fails after aaa.txt was already moved aside and placed.
        Directory.CreateDirectory(Path.Combine(BaseFolder, BaseFile));
        var zip = Archive("conflict.zip", (BaseFile, "new"), ("aaa.txt", "new"));
        var result = await BackupRestore.Run(Ready(Restore(zip)));
        Assert.False(result.Success);
        Assert.Contains("каталог", result.Message);
        Assert.Equal("old", File.ReadAllText(Path.Combine(BaseFolder, "aaa.txt")));
        Assert.Empty(Aside());
    }

    [Fact] public async Task ABusyOrUncheckedBaseIsRefusedWithItsOwnText()
    {
        var dump = Path.Combine(root, "d.dt"); File.WriteAllText(dump, "x");
        var busy = BackupRestore.Plan(Restore(dump));
        busy.Busy = _ => new BaseBusy(BaseBusyState.Busy);
        var refused = await BackupRestore.Run(busy);
        Assert.False(refused.Success);
        Assert.Equal(BaseBusyCheck.BusyForLoad, refused.Message);
        Assert.False(File.Exists(Record));
        // Who holds the base is told when the check knows it.
        var held = BackupRestore.Plan(Restore(dump));
        held.Busy = _ => new BaseBusy(BaseBusyState.Busy, "Файл открыт другой программой.");
        var withDetail = await BackupRestore.Run(held);
        Assert.False(withDetail.Success);
        Assert.Equal(BaseBusyCheck.BusyForLoad + " Файл открыт другой программой.", withDetail.Message);
        var uncheckedBase = BackupRestore.Plan(Restore(dump));
        uncheckedBase.Busy = _ => new BaseBusy(BaseBusyState.NotChecked);
        var asked = await BackupRestore.Run(uncheckedBase);
        Assert.False(asked.Success); Assert.True(asked.Unchecked);
        Assert.Equal(BaseBusyCheck.NotCheckedForLoad, asked.Message);
        var why = BackupRestore.Plan(Restore(dump));
        why.Busy = _ => new BaseBusy(BaseBusyState.NotChecked, "/proc недоступен.");
        var askedWithDetail = await BackupRestore.Run(why);
        Assert.False(askedWithDetail.Success); Assert.True(askedWithDetail.Unchecked);
        Assert.Equal(BaseBusyCheck.NotCheckedForLoad + " /proc недоступен.", askedWithDetail.Message);
        Assert.Equal("base data", File.ReadAllText(Path.Combine(BaseFolder, BaseFile)));
    }

    [Fact] public async Task ACancelledLoadDoesNotStartOneC()
    {
        var dump = Path.Combine(root, "d.dt"); File.WriteAllText(dump, "x");
        var result = await BackupRestore.Run(Ready(Restore(dump, ServerBase)), cancel: new CancellationToken(true));
        Assert.False(result.Success); Assert.True(result.Cancelled);
        Assert.Equal("Загрузка отменена.", result.Message);
        Assert.False(File.Exists(Record));
    }

    [Fact] public async Task TheLoadWithoutAProgressCallbackRunsTheClient()
    {
        var dump = Path.Combine(root, "d.dt"); File.WriteAllText(dump, "x");
        var result = await BackupRestore.Run(Ready(Restore(dump)), progress: null);
        Assert.True(result.Success, result.Message);
        Assert.Contains("/RestoreIB", File.ReadAllText(Record));
        Assert.Equal("base data", File.ReadAllText(Path.Combine(BaseFolder, BaseFile)));
        // The same load reports its stages when a callback is given.
        var stages = new List<BackupProgress>();
        var watched = await BackupRestore.Run(Ready(Restore(dump)), stages.Add);
        Assert.True(watched.Success, watched.Message);
        Assert.Contains(stages, x => x.Stage.StartsWith("Загрузка", StringComparison.Ordinal));
    }

    [Fact] public async Task ALogThatCannotBeRemovedIsTold()
    {
        if (!OperatingSystem.IsWindows()) return;   // Linux removes a file that is open elsewhere
        var dump = Path.Combine(root, "d.dt"); File.WriteAllText(dump, "x");
        var streams = new List<FileStream>();
        var folders = new List<string>();
        RawLog.BeforeRemove = path =>
        {
            folders.Add(Path.GetDirectoryName(path)!);
            try { streams.Add(new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)); } catch (IOException) { }
        };
        try
        {
            var loaded = await BackupRestore.Run(Ready(Restore(dump), log: "loaded"));
            Assert.True(loaded.Success, loaded.Message);
            Assert.Contains("Временный журнал 1С не удалён", loaded.Message);
            // A load that failed says the same.
            var failed = await BackupRestore.Run(Ready(Restore(dump), log: "bad log", fail: true));
            Assert.False(failed.Success);
            Assert.Contains("Временный журнал 1С не удалён", failed.Message);
            // Each run kept its own log.
            Assert.Equal(2, folders.Distinct().Count());
        }
        finally
        {
            RawLog.BeforeRemove = null;
            foreach (var stream in streams) stream.Dispose();
            foreach (var folder in folders)
                try { Directory.Delete(folder, true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    [Fact] public void AFileBaseWithoutTheDataFileIsFree()
    {
        var empty = Path.Combine(root, "no data"); Directory.CreateDirectory(empty);
        var entry = new BaseEntry { Name = "B", Kind = ConnectionKind.File, Location = empty };
        Assert.Equal(BaseBusyState.Free, BaseBusyCheck.Check(entry).State);
    }

    [Fact] public void TheLastUserIsNotInventedWithoutAFolderOrAName()
    {
        // No settings roots given: the real ones of this user hold nothing for a new ID.
        Assert.Null(LastUser.Read(Guid.NewGuid()));
        var settingsRoots = Path.Combine(root, "last-user");
        var id = Guid.NewGuid();
        Directory.CreateDirectory(Path.Combine(settingsRoots, id.ToString("D")));
        File.WriteAllText(Path.Combine(settingsRoots, id.ToString("D"), "def.usr"), "   \r\n");
        Assert.Null(LastUser.Read(id, [settingsRoots]));
        File.WriteAllText(Path.Combine(settingsRoots, id.ToString("D"), "def.usr"), "{\"Бухгалтер\"}");
        Assert.Equal("Бухгалтер", LastUser.Read(id, [settingsRoots]));
    }
}
