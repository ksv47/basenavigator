using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>The journal of backups outside the happy path: damaged records, an empty or unreadable file, removal of records whose
/// files are gone, are folders or were replaced, and the rotation that keeps files of an unreachable folder
/// (coverage task 09.12.2026).</summary>
public sealed class BackupJournalValidationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "bn-journal-" + Guid.NewGuid().ToString("N"));
    private string Settings => Path.Combine(root, "library.json");
    public BackupJournalValidationTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    private BackupJournalStore Store => new(Settings);
    private string File(string name) { var path = Path.Combine(root, name); System.IO.File.WriteAllText(path, "backup"); return path; }
    private BackupRecord Record(params string[] files) => new() { BaseId = Guid.NewGuid(), ScenarioId = Guid.NewGuid(), Format = BackupFormat.Dt,
        Time = DateTimeOffset.Now, Files = [.. files], Size = 4 };

    [Fact]
    public void DamagedRecordsAreRefused()
    {
        var valid = Record("backup.dt");
        Assert.Contains("нет идентификатора", Assert.Throws<InvalidDataException>(() => (valid with { Id = Guid.Empty }).Validate()).Message);
        Assert.Contains("список файлов", Assert.Throws<InvalidDataException>(() => (valid with { Files = null! }).Validate()).Message);
        Assert.Contains("список файлов", Assert.Throws<InvalidDataException>(() => (valid with { Files = [""] }).Validate()).Message);
        Assert.Contains("список файлов", Assert.Throws<InvalidDataException>(() => (valid with { Files = ["a\nb"] }).Validate()).Message);
        Assert.Contains("Повреждена запись", Assert.Throws<InvalidDataException>(() => (valid with { Format = (BackupFormat)9 }).Validate()).Message);
        Assert.Contains("Повреждена запись", Assert.Throws<InvalidDataException>(() => (valid with { Size = -1 }).Validate()).Message);
        Assert.Contains("Повреждена запись", Assert.Throws<InvalidDataException>(() => (valid with { Stamps = null! }).Validate()).Message);
        Assert.Contains("Повреждена запись", Assert.Throws<InvalidDataException>(() => (valid with { Stamps = [null!] }).Validate()).Message);
        Assert.Contains("Повреждена запись", Assert.Throws<InvalidDataException>(() => (valid with { Stamps = [new BackupFileStamp { Path = null! }] }).Validate()).Message);
        valid.Validate();
    }

    [Fact]
    public void DamagedJournalsAreRefused()
    {
        var record = Record("backup.dt");
        Assert.Contains("Неподдерживаемая версия", Assert.Throws<InvalidDataException>(() => new BackupJournal { Version = 2 }.Validate()).Message);
        Assert.Contains("Повреждён журнал", Assert.Throws<InvalidDataException>(() => new BackupJournal { Records = null! }.Validate()).Message);
        Assert.Contains("Повреждён журнал", Assert.Throws<InvalidDataException>(() => new BackupJournal { Records = [null!] }.Validate()).Message);
        Assert.Contains("Повторяющиеся записи", Assert.Throws<InvalidDataException>(() => new BackupJournal { Records = [record, record] }.Validate()).Message);
    }

    [Theory]
    [InlineData("null", "Журнал выгрузок пуст")]
    [InlineData("{ не json", "некорректный JSON")]
    [InlineData("{\"Version\":2}", "Неподдерживаемая версия")]
    [InlineData("{\"Records\":null}", "Повреждён журнал")]
    [InlineData("{\"Records\":[]}", null)]
    public void StoreReportsEmptyDamagedAndHealthyFiles(string text, string? message)
    {
        System.IO.File.WriteAllText(Store.PathName, text);
        if (message is null) { Assert.Empty(Store.Load().Records); return; }
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => Store.Load()).Message);
    }

    [Fact]
    public void StampsAreFoundOnlyForARecordThatNamesTheFile()
    {
        var file = File("backup.dt");
        Assert.Null(Store.StampsOf([]));
        var record = Record(file);
        Store.Add(record);
        Assert.Null(Store.StampsOf([Path.Combine(root, "other.dt")]));
        // A record of an older build has no stamps: the files are known, their size and time are not.
        Assert.Empty(Store.StampsOf([file])!);
        Store.Add(record with { Id = Guid.NewGuid(), Stamps = [BackupFileStamp.Of(file)] });
        var stamps = Store.StampsOf([file]);
        Assert.NotNull(stamps);
        Assert.Equal(file, Assert.Single(stamps!).File);
        Assert.NotNull(stamps![0].Stamp);
    }

    [Fact]
    public void DeletingAnUnknownRecordChangesNothing()
    {
        var file = File("backup.dt");
        Store.Add(Record(file));
        Assert.Empty(Store.Delete(Guid.NewGuid()));
        Assert.Single(Store.Load().Records);
        Assert.True(System.IO.File.Exists(file));
    }

    [Fact]
    public void FilesThatAreNotFilesStayAndAreNamed()
    {
        var folder = Path.Combine(root, "folder.dt");
        Directory.CreateDirectory(folder);
        System.IO.File.WriteAllText(Path.Combine(root, "relative.dt"), "not the journal's file");
        var record = Record(folder, "relative.dt");
        Store.Add(record);
        var warnings = Store.Delete(record.Id);
        Assert.Contains(warnings, x => x.Contains("это каталог, а не файл"));
        Assert.Contains(warnings, x => x.Contains("путь не полный"));
        Assert.True(Directory.Exists(folder));
        Assert.True(System.IO.File.Exists(Path.Combine(root, "relative.dt")), "a relative path is never touched");
    }

    [Fact]
    public void DeletingAnOlderRecordDropsItWithoutTouchingAFileOfTheNewerOne()
    {
        var file = File("backup.dt");
        var older = Record(file);
        Store.Add(older);
        Store.Add(Record(file));
        // The same file is now named by the newer record only: deleting the older one leaves it.
        var warnings = Store.Delete(older.Id);
        Assert.Empty(warnings);
        Assert.True(System.IO.File.Exists(file));
    }

    [Fact]
    public void AReplacedFileIsNotRemoved()
    {
        var file = File("backup.dt");
        var record = Record(file) with { Stamps = [new BackupFileStamp { Path = file, Size = 1, Written = DateTime.UtcNow.AddMinutes(-5) }] };
        Store.Add(record);
        var warnings = Store.Delete(record.Id);
        Assert.Contains(warnings, x => x.Contains("заменён более новой копией"));
        Assert.True(System.IO.File.Exists(file));
    }

    [Fact]
    public void RotationKeepsFilesOfAnUnreachableFolder()
    {
        var older = Record(Path.Combine(root, "missing", "old.dt")) with { Time = DateTimeOffset.Now.AddMinutes(-10) };
        var newer = Record(File("new.dt"));
        Store.Add(older);
        Store.Add(newer);
        var warnings = Store.Rotate(older.BaseId == newer.BaseId ? older.BaseId : newer.BaseId, Guid.Empty, 0);
        Assert.Empty(warnings);
        // Both records belong to different bases here: nothing is rotated.
        Store.Add(older with { Id = Guid.NewGuid(), BaseId = newer.BaseId, ScenarioId = newer.ScenarioId, Files = [Path.Combine(root, "missing", "old2.dt")],
            Time = DateTimeOffset.Now.AddMinutes(-20) });
        Store.Add(newer with { Id = Guid.NewGuid(), Files = [Path.Combine(root, "missing", "new2.dt")] });
        var rotated = Store.Rotate(newer.BaseId, newer.ScenarioId, 1);
        Assert.Contains(rotated, x => x.Contains("Каталог недоступен"));
        Assert.Equal(2, Store.Load().Records.Count(x => x.BaseId == newer.BaseId));
        Assert.Empty(Store.Rotate(newer.BaseId, newer.ScenarioId, 0));
    }

    [Fact]
    public void IdentityKeepsAnImpossiblePathAndExpandsShortNames()
    {
        Assert.Equal("", BackupJournalStore.Identity(""));
        // Windows: every existing path is expanded, a path with «~» reaches GetLongPathName and comes back as it is.
        if (!OperatingSystem.IsWindows()) return;
        var file = File("LONGFO~1.txt");
        Assert.Equal(file, BackupJournalStore.Identity(file));
        // The missing part of the path is kept as it was: only the existing prefix is expanded by the system.
        Assert.EndsWith(Path.Combine("missing", "LONGFO~1.txt"), BackupJournalStore.Identity(Path.Combine(root, "missing", "LONGFO~1.txt")),
            StringComparison.OrdinalIgnoreCase);
    }
}

