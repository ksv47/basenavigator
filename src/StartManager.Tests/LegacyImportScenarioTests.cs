using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>The unusual originals of the import: the .bks scenarios of BackupScripts, group folders of the .v8i, a failed write of
/// the imported scenarios and the tolerated junk of the list (coverage task 09.12.2026).</summary>
public sealed class LegacyImportScenarioTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "legacy-import-scenarios-" + Guid.NewGuid().ToString("N"));
    private readonly Guid id = Guid.NewGuid();
    private readonly Guid groupId = Guid.NewGuid();
    private string Target => Path.Combine(root, "library.json");
    private string Scripts => Path.Combine(root, "BackupScripts");
    private string StorePath => Path.Combine(root, "scenarios", "library.json");
    public LegacyImportScenarioTests()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Scripts);
        Directory.CreateDirectory(Path.Combine(root, "scenarios"));
    }
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    private string Write(string name, string text) { var path = Path.Combine(root, name); File.WriteAllText(path, text); return path; }
    private BackupScenarioStore Store => new(StorePath);
    private static string BaseText(Guid id) => $"[Бухгалтерия]\nID={id}\nConnect=Srvr=\"demo-server\";Ref=\"demo\";\nVersion=8.3\n";
    private LegacyImportPreview Preview(Library? local = null, LegacyImportOptions? options = null, BackupScenarioStore? scenarios = null) =>
        LegacyImport.Preview(local ?? new(), Write("input.v8i", BaseText(id)), root, options ?? new(), scenarios);

    private void ScriptsList(params (string Section, string Body)[] sections)
    {
        var text = "";
        foreach (var (section, body) in sections) text += "[" + section + "]\n" + body + "\n";
        File.WriteAllText(Path.Combine(Scripts, "bckscripts.lst"), text);
    }
    private void Script(string name, string text) => File.WriteAllText(Path.Combine(Scripts, name), text);

    [Fact]
    public void ScenariosOfTheOriginalAreImportedWithTheirSettings()
    {
        var backup = Path.Combine(root, "bases", "demo-backups");
        var copies = Path.Combine(root, "copies");
        ScriptsList(("MAIN", "ID=111111111111"), ("111111111111", "FILE=one.bks"), ("222222222222", "FILE=split.bks"));
        Script("one.bks", "[INFO]\nName=Архив\nDescr=Описание\n[FILE]\nFormatId=1\nFName=demo-backup.dt\n[TARGET]\n" +
            $"UseLocalFolder1=True\nLocalFolder1={backup}\n[ARCHIVE]\nSplitVolumePreset=5\nSplitVolume=100\nVolumUnit=mb\n[UNKNOWN]\nKey=1\n");
        Script("split.bks", "[INFO]\nName=Объём\n[FILE]\nFormatId=2\n[TARGET]\nUseLocalFolder2=True\nLocalFolder2=" + copies +
            "\n[ARCHIVE]\nSplitVolumePreset=1\nSplitVolume=200\n");
        var plan = Preview(scenarios: Store);
        Assert.NotNull(plan.Backup);
        Assert.True(plan.Backup!.Write);
        var added = Assert.Single(plan.Backup.Result.Scenarios, x => x.Name == "Архив");
        Assert.Equal(BackupFormat.Cf, added.Format);
        Assert.Equal("demo-backup.dt", added.Template);
        Assert.Equal("Описание", added.Description);
        Assert.Equal(backup, added.Folder1);
        Assert.Equal(BackupSplit.Mb500, added.Split);
        Assert.Equal(0, added.VolumeSize);
        Assert.Contains(plan.Notices, x => x.Contains("Сценарий резервирования «Архив» — не переносятся: UNKNOWN/Key"));
        var volume = Assert.Single(plan.Backup.Result.Scenarios, x => x.Name == "Объём");
        Assert.Equal(BackupSplit.Custom, volume.Split);
        Assert.Equal(200, volume.VolumeSize);
        Assert.True(volume.UseFolder2);
        Assert.Equal(copies, volume.Folder2);
        // The default of a profile that never saved its scenarios follows the original's MAIN.
        Assert.Equal(added.Id, plan.Backup.Result.DefaultId);
    }

    [Fact]
    public void InvalidScenarioEntriesAreNamedAndSkipped()
    {
        ScriptsList(("MAIN", "ID=111111111111"), ("111111111111", "FILE=one.bks"), ("111111111111", "FILE=duplicate.bks"),
            ("", "FILE=empty.bks"), ("222222222222", "FILE=../evil.bks"), ("333333333333", "FILE=."), ("444444444444", "FILE=missing.bks"),
            ("555555555555", "FILE=unknown.bks"), ("666666666666", "FILE=rar.bks"), ("777777777777", "FILE=noname.bks"));
        Script("one.bks", "[INFO]\nName=Архив\n[FILE]\nFormatId=0\n");
        Script("duplicate.bks", "[INFO]\nName=Повтор\n");
        Script("unknown.bks", "[INFO]\nName=Неизвестный\n[FILE]\nFormatId=9\n");
        Script("rar.bks", "[INFO]\nName=Старый RAR\n[FILE]\nFormatId=3\n");
        Script("noname.bks", "[FILE]\nFormatId=2\n[ARCHIVE]\nSplitVolumePreset=1\nSplitVolume=100\nVolumUnit=gb\n");
        var plan = Preview(scenarios: Store);
        var notices = string.Join("\n", plan.Notices);
        Assert.Contains("Пропущена повторяющаяся или пустая запись сценария резервирования «111111111111»", notices);
        Assert.Contains("недопустимое имя файла «../evil.bks»", notices);
        Assert.Contains("недопустимое имя файла «.»", notices);
        Assert.Contains("неизвестный формат выгрузки", notices);
        Assert.Contains("формат RAR не поддерживается", notices);
        Assert.Contains("размер тома не распознан", notices);
        Assert.Contains("Не найден необязательный файл: missing.bks", notices);
        var scenarios = plan.Backup!.Result.Scenarios;
        Assert.DoesNotContain(scenarios, x => x.Name is "Неизвестный" or "Повтор");
        var rar = Assert.Single(scenarios, x => x.Name == "Старый RAR");
        Assert.Equal(BackupFormat.Zip, rar.Format);
        // A .bks without a name and a template gets both from the defaults, as the original's window does.
        var nameless = Assert.Single(scenarios, x => x.Id == LegacyImport.LegacyBackupId("777777777777"));
        Assert.Equal("Сценарий 777777777777", nameless.Name);
        Assert.Equal(BackupName.DefaultTemplate, nameless.Template);
        Assert.True(nameless.UseFolder1);
        Assert.Equal(BackupSplit.None, nameless.Split);
        Assert.Contains(plan.Notices, x => x.Contains("Сжатие ZIP в оригинале не настраивалось"));
    }

    [Fact]
    public void SavedDefaultOfTheDestinationIsKept()
    {
        ScriptsList(("MAIN", "ID=111111111111"), ("111111111111", "FILE=one.bks"));
        Script("one.bks", "[INFO]\nName=Архив\n[FILE]\nFormatId=0\n");
        var store = new BackupScenarioStore(StorePath);
        store.Save(BackupScenarioSet.Original());
        var plan = Preview(scenarios: store);
        Assert.Contains(plan.Notices, x => x.Contains("Сценарий резервирования по умолчанию назначения сохранён"));
        Assert.Equal(BackupScenarioSet.Original().DefaultId, plan.Backup!.Result.DefaultId);
        Assert.True(plan.Backup.Write);
        Assert.True(plan.Backup.Result.Scenarios.Count > BackupScenarioSet.Original().Scenarios.Count);
    }

    [Fact]
    public void ScenarioOfABaseIsMappedToTheImportedOne()
    {
        ScriptsList(("MAIN", "ID=111111111111"), ("111111111111", "FILE=one.bks"));
        Script("one.bks", "[INFO]\nName=Архив\n[FILE]\nFormatId=0\n");
        Write("v8config.smc", $"[{id}]\nBackupScriptID=111111111111\n");
        var plan = Preview(scenarios: Store);
        var imported = Assert.Single(plan.Backup!.Result.Scenarios, x => x.Name == "Архив");
        Assert.Equal(imported.Id, Assert.Single(plan.Added).BackupScriptId);
        Assert.True(plan.Backup.Write);
        new BackupScenarioStore(StorePath).Save(plan.Backup.Result);

        // The imported scenario is in the destination now; an ID the original does not know is named and not guessed.
        Write("v8config.smc", $"[{id}]\nBackupScriptID=999999999999\n");
        var unknown = Preview(scenarios: new BackupScenarioStore(StorePath));
        Assert.Null(unknown.Backup);
        Assert.Contains(unknown.Notices, x => x.Contains("сценарий резервирования 999999999999 не найден среди сценариев оригинала"));
        Assert.Null(Assert.Single(unknown.Added).BackupScriptId);
    }

    [Fact]
    public void ScenarioAlreadyPresentIsNotRepeated()
    {
        ScriptsList(("111111111111", "FILE=one.bks"));
        Script("one.bks", "[INFO]\nName=Архив\n[FILE]\nFormatId=1\nFName=demo.dt\n");
        var first = Preview(scenarios: Store);
        var imported = Assert.Single(first.Backup!.Result.Scenarios, x => x.Name == "Архив");
        new BackupScenarioStore(StorePath).Save(first.Backup.Result);
        var saved = File.ReadAllBytes(new BackupScenarioStore(StorePath).PathName);
        var again = Preview(scenarios: new BackupScenarioStore(StorePath));
        // Nothing new and no base refers to a scenario: nothing to write, the stored set stays as it is.
        Assert.Null(again.Backup);
        Assert.Equal(saved, File.ReadAllBytes(new BackupScenarioStore(StorePath).PathName));
        Assert.Single(new BackupScenarioStore(StorePath).Load().Scenarios, x => x.Name == "Архив");
        Assert.Equal(imported.Id, new BackupScenarioStore(StorePath).Load().Scenarios.Single(x => x.Name == "Архив").Id);
    }

    [Fact]
    public void FailedWriteOfScenariosKeepsTheImportedBasesAndWarns()
    {
        ScriptsList(("111111111111", "FILE=one.bks"));
        Script("one.bks", "[INFO]\nName=Архив\n[FILE]\nFormatId=0\n");
        var store = new BackupScenarioStore(StorePath);
        var plan = Preview(scenarios: store);
        Assert.True(plan.Backup!.Write);
        var library = new LibraryStore(Target);
        // The file of the scenarios is a folder: the bases are saved, the scenarios are not.
        Directory.CreateDirectory(store.PathName);
        var applied = LegacyImport.Apply(plan, library, new ActivityStore(Target));
        Assert.Contains("но сценарии резервирования не перенесены", applied.FavoriteError);
        Assert.Single(library.Load().Bases);
    }

    [Fact]
    public void GroupFolderOfTheOriginalIsImported()
    {
        var folder = Path.Combine(root, "bases", "demo");
        Directory.CreateDirectory(folder);
        Write("input.v8i", $"[Работа]\nID={groupId}\nFolder=\n[Бухгалтерия]\nID={id}\nConnect=Srvr=\"demo-server\";Ref=\"demo\";\nFolder=/Работа\n");
        Write("v8config.smc", $"[{groupId}]\nDirectory={folder}\n");
        var plan = LegacyImport.Preview(new(), Path.Combine(root, "input.v8i"), root, new LegacyImportOptions());
        var mapped = Assert.Single(plan.Result.GroupFolders);
        Assert.Equal("Работа", mapped.Group);
        Assert.Equal(folder, mapped.Folder);
        Assert.Equal(groupId, mapped.Id);
    }

    [Fact]
    public void ForeignOrKnownGroupFolderIsNotImported()
    {
        var list = $"[Работа]\nID={groupId}\nFolder=\n[Бухгалтерия]\nID={id}\nConnect=Srvr=\"demo-server\";Ref=\"demo\";\nFolder=/Работа\n";
        Write("input.v8i", list);
        Write("v8config.smc", $"[{groupId}]\nDirectory=relative\\folder\n");
        var foreign = LegacyImport.Preview(new(), Path.Combine(root, "input.v8i"), root, new LegacyImportOptions());
        Assert.Empty(foreign.Result.GroupFolders);
        Assert.Contains(foreign.Notices, x => x.Contains("не перенесён: путь «relative\\folder» недоступен на этой системе"));

        // A control character in a folder path is refused the same way.
        Write("v8config.smc", $"[{groupId}]\nDirectory=bad\tfolder\n");
        var control = LegacyImport.Preview(new(), Path.Combine(root, "input.v8i"), root, new LegacyImportOptions());
        Assert.Empty(control.Result.GroupFolders);
        Assert.Contains(control.Notices, x => x.Contains("не перенесён: путь"));

        // The destination already has a folder of that group: it stays.
        var own = Path.Combine(root, "own");
        Directory.CreateDirectory(own);
        var mapped = Path.Combine(root, "bases", "demo");
        Directory.CreateDirectory(mapped);
        Write("v8config.smc", $"[{groupId}]\nDirectory={mapped}\n");
        var local = new Library { Groups = ["Работа"], GroupFolders = [new GroupFolder { Group = "Работа", Folder = own, Id = Guid.NewGuid() }] };
        var kept = LegacyImport.Preview(local, Path.Combine(root, "input.v8i"), root, new LegacyImportOptions());
        Assert.Equal(own, Assert.Single(kept.Result.GroupFolders).Folder);
        Assert.Contains(kept.Notices, x => x.Contains("Каталог группы «Работа» уже задан и сохранён"));
    }

    [Fact]
    public void JunkLinesOfTheListAreIgnoredAndTrailingSeparatorIsTheSameBase()
    {
        var folder = Path.Combine(root, "bases", "demo");
        Directory.CreateDirectory(folder);
        var text = $";комментарий\n[Бухгалтерия]\nID={id}\nBrokenLineWithoutEquals\n=value\nConnect=File=\"{folder}\";\nVersion=8.3\n";
        var local = new Library { Bases = [new BaseEntry { Name = "Бухгалтерия", Kind = ConnectionKind.File, Location = folder + Path.DirectorySeparatorChar }] };
        var plan = LegacyImport.Preview(local, Write("input.v8i", text), null, new LegacyImportOptions());
        Assert.Equal(1, plan.Duplicates);
        Assert.Empty(plan.Added);
    }
}

