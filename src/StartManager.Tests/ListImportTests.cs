using System.IO.Compression;
using System.Text;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class ListImportTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "bn-list-import-" + Guid.NewGuid().ToString("N"));
    public ListImportTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    private static BaseEntry Base(string name, string location, ConnectionKind kind = ConnectionKind.File, string group = "") =>
        new() { Name = name, Kind = kind, Location = location, Group = group };

    private string Write(string name, string text)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public void AddsNewBasesAndGroupsAndSkipsDuplicates()
    {
        var existing = Base("Старая", @"D:\Bases\Old\Demo") with { Id = Guid.Parse("11111111-1111-1111-1111-111111111111") };
        var current = new Library { Bases = [existing], Groups = ["Старая"] };
        const string text = """
            [Новая]
            Connect=File="D:\Bases\New";
            Folder=/Импорт/Подгруппа
            Version=8.3.27
            [Дубликат]
            Connect=File="d:/bases/old/demo";
            Folder=/
            [Сервер]
            Connect=Srvr="demo-server";Ref="demo";
            Folder=/Импорт
            [Веб]
            Connect=ws="https://demo-server/erp";
            [ПустаяГруппа]
            Folder=/
            """;
        var path = Write("incoming.v8i", text);
        var before = File.ReadAllBytes(path);
        var bytes = ListImport.ReadFile(path);
        Assert.Equal(before, bytes);
        var preview = ListImport.Preview(current, bytes);

        Assert.Equal(4, preview.SourceBases);
        Assert.Equal(1, preview.Duplicates);
        Assert.Equal(["Новая", "Сервер", "Веб"], preview.Added.Select(x => x.Name));
        Assert.Contains("Импорт", preview.AddedGroups);
        Assert.Contains("Импорт/Подгруппа", preview.AddedGroups);
        Assert.Contains("ПустаяГруппа", preview.AddedGroups);
        Assert.DoesNotContain("Старая", preview.AddedGroups);
        Assert.Empty(preview.Warnings);
        Assert.Equal(existing.Id, preview.Result.Bases[0].Id);
        Assert.Equal(existing.Name, preview.Result.Bases[0].Name);
        Assert.Equal(4, preview.Result.Bases.Count);
        Assert.DoesNotContain(preview.Added, x => x.Id == existing.Id);
        Assert.Equal(3, preview.Added.Select(x => x.Id).Distinct().Count());
        Assert.All(preview.Added, x => Assert.NotEqual(Guid.Empty, x.Id));
        Assert.Equal("8.3.27", preview.Result.Bases[1].PlatformVersion);
        Assert.Equal(ConnectionKind.Server, preview.Result.Bases[2].Kind);
        Assert.Equal(ConnectionKind.Web, preview.Result.Bases[3].Kind);
        Assert.Equal("Импорт/Подгруппа", preview.Result.Bases[1].Group);
        Assert.Equal(before, File.ReadAllBytes(path));
        LibraryStore.Validate(preview.Result);
    }

    [Fact]
    public void AllDuplicatesGiveNoChangesAndKeepTheExistingBase()
    {
        var current = new Library { Bases = [Base("A", @"D:\Bases\A")] };
        var preview = ListImport.Preview(current, Encoding.UTF8.GetBytes("[Другая]\nConnect=File=\"d:\\bases\\A\";\n"));
        Assert.Empty(preview.Added);
        Assert.Empty(preview.AddedGroups);
        Assert.Equal(1, preview.Duplicates);
        Assert.Equal(1, preview.SourceBases);
        Assert.Equal(current.Bases[0].Id, Assert.Single(preview.Result.Bases).Id);
    }

    [Fact]
    public void RejectsWrongExtensionNonListContentAndMissingSections()
    {
        var text = Write("list.txt", "[A]\nConnect=File=\"D:\\Bases\\A\";\n");
        Assert.Contains(".v8i", Assert.Throws<InvalidDataException>(() => ListImport.ReadFile(text)).Message);
        var notList = Write("notlist.v8i", "; только комментарий\n");
        Assert.Contains("нет списка", Assert.Throws<InvalidDataException>(() => ListImport.Preview(new Library(), ListImport.ReadFile(notList))).Message);
        var empty = Write("empty.v8i", "");
        Assert.Contains("нет списка", Assert.Throws<InvalidDataException>(() => ListImport.Preview(new Library(), File.ReadAllBytes(empty))).Message);
        var duplicateId = Encoding.UTF8.GetBytes("[Первая]\nConnect=File=\"D:\\Bases\\A\";\nID=11111111-1111-1111-1111-111111111111\n[Вторая]\nConnect=File=\"D:\\Bases\\B\";\nID=11111111-1111-1111-1111-111111111111\n");
        Assert.Contains("Повторяющийся ID", Assert.Throws<InvalidDataException>(() => ListImport.Preview(new Library(), duplicateId)).Message);
    }

    [Fact]
    public void ReportsMalformedRecordsAndImportsTheValidOnes()
    {
        const string text = """
            [Хорошая]
            Connect=File="D:\Bases\Good";
            [Плохая]
            Connect=File=x;Srvr=y;
            [СтараяПлатформа]
            Connect=File="D:\Bases\V77";
            Version=7.7
            """;
        var preview = ListImport.Preview(new Library(), Encoding.UTF8.GetBytes(text));
        Assert.Equal("Хорошая", Assert.Single(preview.Added).Name);
        Assert.Equal(1, preview.SourceBases);
        Assert.Equal(2, preview.Warnings.Count);
        Assert.Contains(preview.Warnings, x => x.Contains("8.x"));
    }

    [Fact]
    public void ReadsV8sxSnapshotAndRejectsDamagedArchives()
    {
        const string text = "[ИзСнимка]\nConnect=File=\"D:\\Bases\\Snap\";\n";
        var snapshot = Path.Combine(folder, "test.v8sx");
        using (var archive = ZipFile.Open(snapshot, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("ibases.v8i").Open(), new UTF8Encoding(false)))
            writer.Write(text);
        var preview = ListImport.Preview(new Library(), ListImport.ReadFile(snapshot));
        Assert.Equal("ИзСнимка", Assert.Single(preview.Added).Name);

        var extra = Path.Combine(folder, "extra.v8sx");
        using (var archive = ZipFile.Open(extra, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("ibases.v8i").Open(), new UTF8Encoding(false))) writer.Write(text);
            archive.CreateEntry("other.txt");
        }
        Assert.Equal("ИзСнимка", Assert.Single(ListImport.Preview(new Library(), ListImport.ReadFile(extra)).Added).Name);

        var bad = Write("bad.v8sx", "not a zip");
        Assert.Contains(".v8sx", Assert.Throws<InvalidDataException>(() => ListImport.ReadFile(bad)).Message);
        var missing = Path.Combine(folder, "missing.v8sx");
        using (var archive = ZipFile.Open(missing, ZipArchiveMode.Create)) archive.CreateEntry("other.txt");
        Assert.Contains(".v8sx", Assert.Throws<InvalidDataException>(() => ListImport.ReadFile(missing)).Message);
        var many = Path.Combine(folder, "many.v8sx");
        using (var archive = ZipFile.Open(many, ZipArchiveMode.Create))
        {
            for (var i = 0; i < 17; i++) archive.CreateEntry(i == 0 ? "ibases.v8i" : "file" + i + ".txt");
        }
        Assert.Contains(".v8sx", Assert.Throws<InvalidDataException>(() => ListImport.ReadFile(many)).Message);
    }

    [Fact]
    public void RejectsFilesLargerThanTheImportLimit()
    {
        var big = Path.Combine(folder, "big.v8i");
        using (var file = File.Create(big)) file.SetLength(LegacyImport.MaximumBytes + 1);
        Assert.Contains("16 МБ", Assert.Throws<InvalidDataException>(() => ListImport.ReadFile(big)).Message);
    }

    [Fact]
    public void SavedResultKeepsUnknownFieldsOfTheOpenListAndAddsImportedRecords()
    {
        var path = Path.Combine(folder, "ibases.v8i");
        File.WriteAllText(path, "[Старая]\r\nConnect=File=\"D:\\Bases\\Old\";\r\nCustom=keep\r\nID=11111111-1111-1111-1111-111111111111\r\n", new UTF8Encoding(false));
        var store = new V8iStore(path);
        var current = store.Load(new());
        var preview = ListImport.Preview(current, Encoding.UTF8.GetBytes("[Новая]\nConnect=File=\"D:\\Bases\\New\";\n"));
        var saved = store.Save(preview.Result);
        var text = File.ReadAllText(path);
        Assert.Contains("Custom=keep", text);
        Assert.Contains("[Новая]", text);
        Assert.Equal(2, saved.Bases.Count);
        var reloaded = new V8iStore(path).Load(new());
        Assert.Equal(["Старая", "Новая"], reloaded.Bases.Select(x => x.Name));
        Assert.NotEqual(reloaded.Bases[0].Id, reloaded.Bases[1].Id);
    }
}
