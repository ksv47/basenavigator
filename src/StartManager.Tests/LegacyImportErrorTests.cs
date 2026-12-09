using System.Text.Json;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>The branches of the import that show only on failures and unusual originals: the texts of I/O errors, missing
/// settings elements, unsupported values, transfer of properties and passwords (coverage task 09.12.2026).</summary>
public sealed class LegacyImportErrorTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "legacy-import-errors-" + Guid.NewGuid().ToString("N"));
    private readonly Guid id = Guid.NewGuid();
    private string Target => Path.Combine(root, "library.json");
    public LegacyImportErrorTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    private string Write(string name, string text) { var path = Path.Combine(root, name); File.WriteAllText(path, text); return path; }
    private static string ListText => $"[Бухгалтерия]\nID={Guid.Empty}\nConnect=Srvr=\"demo-server\";Ref=\"demo\";\nFolder=/Работа\nVersion=8.3\n";
    private LegacyImportPreview Preview(Library? local = null, string? list = null, LegacyImportOptions? options = null,
        bool settings = true, BackupScenarioStore? scenarios = null) =>
        LegacyImport.Preview(local ?? new(), Write("input.v8i", list ?? $"[Бухгалтерия]\nID={id}\nConnect=Srvr=\"demo-server\";Ref=\"demo\";\nFolder=/Работа\nVersion=8.3\n"),
            settings ? root : null, options ?? new(), scenarios);

    [Theory]
    [InlineData(32, "Файл занят другим процессом")]
    [InlineData(33, "Файл занят другим процессом")]
    [InlineData(39, "Недостаточно свободного места")]
    [InlineData(112, "Недостаточно свободного места")]
    [InlineData(1326, "Сетевая папка не приняла имя пользователя")]
    [InlineData(86, "Сетевая папка не приняла имя пользователя")]
    [InlineData(1219, "уже есть подключение под другим именем пользователя")]
    [InlineData(51, "Сетевая папка недоступна")]
    [InlineData(53, "Сетевая папка недоступна")]
    [InlineData(1231, "Сетевая папка недоступна")]
    [InlineData(121, "Истекло время ожидания")]
    [InlineData(123, "Недопустимый путь к файлу")]
    [InlineData(206, "Путь к файлу слишком длинный")]
    [InlineData(183, "путь уже занят")]
    public void WindowsCodesOfFileErrorsAreExplained(int code, string expected)
    {
        // The Win32 table is used on Windows only; on Unix the same numbers mean other things (LegacyImport.cs:352).
        if (!OperatingSystem.IsWindows()) return;
        Assert.Contains(expected, LegacyImport.ErrorMessage(new IOException("Системный текст", code)));
    }

    [Fact]
    public void UnknownCodeAndOwnMessagesKeepTheSystemText()
    {
        var unknown = new IOException("Системный текст", 9999);
        Assert.Equal("Системный текст", LegacyImport.ErrorMessage(unknown));
        Assert.Equal("Готовый текст", LegacyImport.ErrorMessage(new ExplainedIOException("Готовый текст", 32)));
    }

    [Fact]
    public void StandardExceptionsGetTheirOwnTexts()
    {
        Assert.Contains("Путь к файлу слишком длинный", LegacyImport.ErrorMessage(new PathTooLongException()));
        Assert.Contains("Файл источника не найден", LegacyImport.ErrorMessage(new FileNotFoundException()));
        Assert.Contains("Папка источника или временных файлов недоступна", LegacyImport.ErrorMessage(new DirectoryNotFoundException()));
        Assert.Contains("Нет доступа к файлу или папке", LegacyImport.ErrorMessage(new UnauthorizedAccessException()));
        Assert.Contains("не соответствующие указанной кодировке", LegacyImport.ErrorMessage(new System.Text.DecoderFallbackException()));
    }

    [Fact]
    public void UnknownKeysOfTheListAndItsConnectionsAreNamed()
    {
        var plan = Preview(list: $"[База]\nID={id}\nConnect=Srvr=\"demo-server\";Ref=\"demo\";Shared=1;\nUnknownKey=1\n");
        Assert.Contains(plan.Notices, x => x.Contains("Строка подключения — не переносятся:", StringComparison.Ordinal) &&
            x.Contains("shared", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(plan.Notices, x => x.Contains("Список — не переносятся: UnknownKey"));
    }

    [Theory]
    [InlineData("8.1", "V81AppFile")]
    [InlineData("8.2", "V82AppFile")]
    [InlineData("8.3", "V83AppFile")]
    [InlineData("8.4", "V84AppFile")]
    public void ClientComesFromTheKeyOfTheListVersion(string version, string key)
    {
        var client = Write("1cv8-test", "never executed");
        Write("settings.cnf", $"<Settings><InfoBases><V8DefVersion>{version}</V8DefVersion></InfoBases><Launch><{key}>{client}</{key}></Launch></Settings>");
        Assert.Equal(client, Preview().Result.Executable);
    }

    [Theory]
    [InlineData("<Settings><Launch><V83AppFile>CLIENT</V83AppFile></Launch></Settings>")]
    [InlineData("<Settings><InfoBases><V8DefVersion>8.3</V8DefVersion></InfoBases></Settings>")]
    [InlineData("<Settings />")]
    public void ClientNeedsBothTheVersionAndTheLaunchElement(string xml)
    {
        Write("settings.cnf", xml);
        var plan = Preview();
        Assert.Equal("", plan.Result.Executable);
        // A client named for another list version is not even looked at.
        Assert.DoesNotContain(plan.Notices, x => x.Contains("Путь клиента из оригинала недоступен"));
    }

    [Fact]
    public void ExistingDestinationClientAndBackupFolderAreKept()
    {
        var client = Write("1cv8-test", "never executed");
        var own = Path.Combine(root, "own-backup");
        Write("settings.cnf", $"<Settings><InfoBases><V8DefVersion>8.3</V8DefVersion></InfoBases><Launch><V83AppFile>{client}</V83AppFile></Launch>" +
            $"<Backup><BackupFolder>{Path.Combine(root, "other-backup")}</BackupFolder></Backup></Settings>");
        var plan = Preview(local: new Library { Executable = "existing", BackupFolder = own });
        Assert.Equal("existing", plan.Result.Executable);
        Assert.Equal(own, plan.Result.BackupFolder);
        Assert.Contains(plan.Notices, x => x.Contains("Общий клиент назначения уже задан"));
        Assert.Contains(plan.Notices, x => x.Contains("Общий каталог резервных копий назначения уже задан"));
    }

    [Fact]
    public void BackupFolderIsTakenWhenTheDestinationHasNone()
    {
        var folder = Path.Combine(root, "backup");
        Write("settings.cnf", $"<Settings><Backup><BackupFolder>{folder}</BackupFolder></Backup></Settings>");
        var options = new LegacyImportOptions(false, false, false, false, false, true);
        Assert.Equal(folder, Preview(options: options).Result.BackupFolder);
        // The same folder of the destination is the same folder: nothing to tell.
        var same = Preview(options: options, local: new Library { BackupFolder = folder });
        Assert.DoesNotContain(same.Notices, x => x.Contains("Общий каталог резервных копий"));
    }

    [Fact]
    public void UnknownGeneralSettingsAreNamedAndClientsOffKeepsTheRest()
    {
        Write("settings.cnf", "<Settings><InfoBases><V8DefVersion>8.3</V8DefVersion><Unknown>1</Unknown></InfoBases>" +
            "<Launch><Other>2</Other></Launch><Backup><BackupFolder>backup-folder</BackupFolder><Misc>3</Misc></Backup></Settings>");
        var plan = Preview();
        var notice = plan.Notices.Single(x => x.StartsWith("Общие настройки — не переносятся: ", StringComparison.Ordinal));
        Assert.Contains("InfoBases/Unknown", notice);
        Assert.Contains("Launch/Other", notice);
        Assert.Contains("Backup/Misc", notice);
        Assert.Equal("backup-folder", plan.Result.BackupFolder);
        // Without the clients the version itself is an unsupported setting, as before.
        var withoutClients = Preview(options: new LegacyImportOptions(Clients: false));
        Assert.Contains(withoutClients.Notices, x => x.Contains("InfoBases/V8DefVersion"));
    }

    [Fact]
    public void ImportReplacesAnUnrecognizedAppearanceProfile()
    {
        Write("config.sme", "[Environment]\nFontName=Verdana\nFontSize=10\n");
        var appearance = new AppearanceSettings { UnrecognizedSource = JsonSerializer.SerializeToElement(new { unknown = 1 }) };
        var plan = Preview(options: new LegacyImportOptions(Appearance: true), local: new Library { Appearance = appearance });
        Assert.Contains(plan.Notices, x => x.Contains("заменит ранее неподдерживаемый профиль оформления"));
        Assert.Equal("Verdana", plan.Result.Appearance.List.Family);
        Assert.Null(plan.Result.Appearance.UnrecognizedSource);
    }

    [Fact]
    public void VaultFailureKeepsTheImportedBasesAndWarns()
    {
        Write("v8config.smc", $"[{id}]\nEntPassword=secret-value\n");
        // No NewMethodEncryption means the old method, whose passwords are readable (LegacyImport.cs:581).
        Write("settings.cnf", "<Settings />");
        var store = new LibraryStore(Target);
        var plan = Preview();
        Assert.Single(plan.Passwords);
        Assert.DoesNotContain("secret-value", string.Join("\n", plan.Notices));
        // The vault of the profile is a file next to the list; a folder of that name cannot be written.
        Directory.CreateDirectory(Path.Combine(root, "passwords.json"));
        var applied = LegacyImport.Apply(plan, store, new ActivityStore(Target));
        Assert.Contains("но пароли не перенесены", applied.FavoriteError);
        Assert.Single(store.Load().Bases);
    }

    [Fact]
    public void PropertiesOfTheOriginalAreTransferred()
    {
        var client = Path.Combine(root, OperatingSystem.IsWindows() ? "1cv8.exe" : "1cv8");
        File.WriteAllText(client, "never executed");
        Write("v8config.smc", $"[{id}]\nActionDblClick=6\nDisallowDelete=True\nRunAsAdmin=1\nCheckRAgent=True\nApp=3\n" +
            "Note=заметка\nConfigVersion=1.0\nConfigId=abc\nV8UseAppFile=1\nV8AppFile=" + client + "\n");
        Directory.CreateDirectory(Path.Combine(root, "Updates"));
        Write(Path.Combine("Updates", "v8updates.lst"), "[abc]\nDescr=Релиз 1.0\n[other]\nName=Без описания\n");
        var entry = Assert.Single(Preview().Added);
        Assert.Equal(BaseDoubleClick.Properties, entry.DoubleClick);
        Assert.True(entry.DisallowDelete);
        Assert.True(entry.RunAsAdmin);
        Assert.True(entry.CheckServerAgent);
        Assert.Equal("ThickClient", entry.ClientType);
        Assert.True(entry.ManagedApplication);
        Assert.Equal("заметка", entry.Comment);
        Assert.Equal("1.0", entry.ConfigurationRelease);
        Assert.Equal("abc", entry.ConfigurationId);
        Assert.Equal("Релиз 1.0", entry.Configuration);
        Assert.Equal(client, entry.Executable);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("14")]
    public void UnsupportedDoubleClickIsNamedAndTheGeneralSettingStays(string action)
    {
        Write("v8config.smc", $"[{id}]\nActionDblClick={action}\n");
        var plan = Preview();
        Assert.Null(Assert.Single(plan.Added).DoubleClick);
        Assert.Contains(plan.Notices, x => x.Contains("действие при двойном щелчке не поддерживается"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("")]
    public void GeneralDoubleClickIsNotReported(string action)
    {
        Write("v8config.smc", action.Length == 0 ? $"[{id}]\nNote=пусто\n" : $"[{id}]\nActionDblClick={action}\n");
        var plan = Preview();
        Assert.Null(Assert.Single(plan.Added).DoubleClick);
        Assert.DoesNotContain(plan.Notices, x => x.Contains("действие при двойном щелчке"));
    }

    [Theory]
    [InlineData("1", BaseDoubleClick.Enterprise)]
    [InlineData("2", BaseDoubleClick.EnterpriseLogin)]
    [InlineData("3", BaseDoubleClick.EnterpriseParameters)]
    [InlineData("4", BaseDoubleClick.Designer)]
    [InlineData("6", BaseDoubleClick.Properties)]
    public void DoubleClickValuesOfTheOriginalAreKnown(string action, BaseDoubleClick expected)
    {
        Write("v8config.smc", $"[{id}]\nActionDblClick={action}\n");
        Assert.Equal(expected, Assert.Single(Preview().Added).DoubleClick);
    }

    [Fact]
    public void WebAndWindowsFileConnectionsMatchTheirVariants()
    {
        var web = new BaseEntry { Name = "Веб", Kind = ConnectionKind.Web, Location = "http://demo-server/demo/" };
        var plan = Preview(local: new Library { Bases = [web] }, list: $"[Веб]\nID={id}\nConnect=ws=\"http://demo-server/demo\";\n");
        Assert.Equal(1, plan.Duplicates);
        Assert.Empty(plan.Added);

        var file = new BaseEntry { Name = "Файловая", Kind = ConnectionKind.File, Location = Path.Combine(root, "Bases", "Demo") };
        var other = OperatingSystem.IsWindows() ? file.Location.ToUpperInvariant() : file.Location;
        var duplicate = Preview(local: new Library { Bases = [file] }, list: $"[Файловая]\nID={id}\nConnect=File=\"{other}\";\n");
        Assert.Equal(1, duplicate.Duplicates);
        Assert.Empty(duplicate.Added);
        // A different kind is never the same base.
        var server = new BaseEntry { Name = "Серверная", Kind = ConnectionKind.Server, Location = "demo-server\\demo" };
        var different = Preview(local: new Library { Bases = [server] }, list: $"[База]\nID={id}\nConnect=File=\"D:\\Bases\\Demo\";\n");
        Assert.Equal(0, different.Duplicates);
    }

    [Theory]
    [InlineData("1", true, false)]
    [InlineData("0", false, false)]
    [InlineData("maybe", false, true)]
    public void UnknownPasswordMethodStopsOnlyThePasswords(string value, bool newMethod, bool unknown)
    {
        Write("v8config.smc", $"[{id}]\nEntPassword=secret-value\n");
        Write("settings.cnf", $"<Settings><NewMethodEncryption>{value}</NewMethodEncryption></Settings>");
        var plan = Preview();
        var notices = string.Join("\n", plan.Notices);
        Assert.Equal(unknown, notices.Contains("Способ шифрования паролей оригинала не определён"));
        Assert.Equal(newMethod, notices.Contains("другой способ шифрования паролей"));
        Assert.Equal(unknown ? 0 : (newMethod ? 0 : 1), plan.Passwords.Count);
    }

    [Fact]
    public void MissingOrDoubledPasswordMethodIsNotGuessed()
    {
        Write("v8config.smc", $"[{id}]\nEntPassword=secret-value\n");
        var missing = Preview();
        Assert.Contains(missing.Notices, x => x.Contains("Способ шифрования паролей оригинала не определён"));
        Assert.Empty(missing.Passwords);

        var doubt = Preview(options: new LegacyImportOptions(Clients: false));
        Write("settings.cnf", "<Settings><A><NewMethodEncryption>1</NewMethodEncryption></A><B><NewMethodEncryption>0</NewMethodEncryption></B></Settings>");
        var doubled = Preview(options: new LegacyImportOptions(Clients: false));
        Assert.Contains(doubled.Notices, x => x.Contains("Способ шифрования паролей оригинала не определён"));
        Assert.Empty(doubled.Passwords);
        _ = doubt;
    }

    [Fact]
    public void DamagedSettingsDoNotStopTheBackupFolderOnlyImport()
    {
        Write("settings.cnf", "not xml at all");
        var plan = Preview(options: new LegacyImportOptions(Clients: false, Authentication: false, Backup: true));
        Assert.Contains(plan.Notices, x => x.Contains("общий каталог резервных копий не перенесён"));
        Assert.Equal("", plan.Result.BackupFolder);
        Assert.Single(plan.Added);
    }
}
