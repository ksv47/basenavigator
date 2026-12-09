using System.Diagnostics;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// Branch coverage of the remaining Core files of this task: ListMaintenance (paths of another system, a file where a
// folder is expected, the fields of the .v8i export, a copy that cannot replace its target), Starters (a starter path
// that is no installation, the shown architecture), BaseDuplicate (a link inside the base, a target with control
// characters) and MainCommands (refusals of rows without a selected base) and InfobaseCreation (refused requests, the
// redaction of a connection string, a server base whose load failed and a log that cannot be removed).
public sealed class MiscCoverageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "bn-misccov-" + Guid.NewGuid().ToString("N"));
    public MiscCoverageTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    private string Under(params string[] parts)
    {
        var path = Path.Combine([root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private static BaseEntry FileEntry(string location, string name = "База") =>
        new() { Name = name, Kind = ConnectionKind.File, Location = location };

    // ── ListMaintenance ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact] public void AFileWhereTheBaseFolderIsExpectedIsUnknownNotMissing()
    {
        var parent = Under("lm"); Directory.CreateDirectory(parent);
        var file = Path.Combine(parent, "not a folder"); File.WriteAllText(file, "x");
        Assert.Equal(ListMaintenance.Presence.Unknown, ListMaintenance.Check(file));
        Assert.Empty(ListMaintenance.Missing([FileEntry(file)]));
        // The same name without an entry at all is a base that is gone.
        Assert.Equal(ListMaintenance.Presence.Missing, ListMaintenance.Check(Path.Combine(parent, "gone")));
    }

    [Fact] public void PathsOfTheOtherSystemAreForeign()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.True(ListMaintenance.ForeignPath("/home/user/base"));
            Assert.False(ListMaintenance.ForeignPath("//server/share"));
            Assert.False(ListMaintenance.ForeignPath(@"C:\bases\demo"));
            Assert.Equal(ListMaintenance.Presence.Unknown, ListMaintenance.Check("/home/user/base"));
        }
        else
        {
            Assert.True(ListMaintenance.ForeignPath(@"C:\bases\demo"));
            Assert.True(ListMaintenance.ForeignPath(@"\\server\share\demo"));
            Assert.False(ListMaintenance.ForeignPath("/home/user/base"));
            Assert.False(ListMaintenance.ForeignPath("relative/base"));
            Assert.Equal(ListMaintenance.Presence.Unknown, ListMaintenance.Check(@"C:\bases\demo"));
            Assert.Equal(ListMaintenance.Presence.Unknown, ListMaintenance.Check(@"\\server\share\demo"));
        }
    }

    [Fact] public void TheExportWritesTheClientAndTheWebCredentialFields()
    {
        var library = new Library
        {
            Bases =
            [
                new BaseEntry { Name = "Тонкий", Kind = ConnectionKind.File, Location = @"C:\a", ClientType = "ThinClient" },
                new BaseEntry { Name = "Веб1", Kind = ConnectionKind.Web, Location = "https://srv/b", ClientType = "WebClient",
                    AskCredentials = true, WebServerAskCredentials = false },
                new BaseEntry { Name = "Веб2", Kind = ConnectionKind.Web, Location = "https://srv/c", WebServerAskCredentials = true },
            ],
        };
        var text = ListMaintenance.ToV8i(library);
        Assert.Contains("App=ThinClient\r\n", text);
        Assert.Contains("App=WebClient\r\n", text);
        Assert.Contains("WA=0\r\n", text);
        Assert.Contains("WSA=0\r\n", text);
        Assert.Contains("WSA=1\r\n", text);
        // An offset of a location that is not a folder on the drive is not counted; only the shapes «X:», «X:\…» and «X:/…» are.
        var shapes = new[] { FileEntry("C"), FileEntry("C:"), FileEntry("C:\\b"), FileEntry("C:/b"), FileEntry("C:b"), FileEntry("D:b") };
        Assert.Equal(3, ListMaintenance.CountOnDrive(shapes, 'c'));
        Assert.Throws<ArgumentException>(() => ListMaintenance.ReplaceDrive(new Library { Bases = [] }, 'X', '['));
        Assert.Throws<ArgumentException>(() => ListMaintenance.ReplaceDrive(new Library { Bases = [] }, '[', 'X'));
        Assert.Throws<ArgumentException>(() => ListMaintenance.ReplaceDrive(new Library { Bases = [] }, 'X', '1'));
        Assert.Throws<ArgumentException>(() => ListMaintenance.ReplaceDrive(new Library { Bases = [] }, '{', 'D'));
    }

    [Fact] public void ACopyOntoAFolderLeavesNoTemporaryFile()
    {
        var target = Under("lm", "occupied.v8i"); Directory.CreateDirectory(target);
        var failure = Assert.ThrowsAny<Exception>(() => ListMaintenance.Export(target, [1, 2, 3]));
        Assert.True(failure is IOException or UnauthorizedAccessException, failure.GetType().Name);
        Assert.True(Directory.Exists(target));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(target)!, "*.tmp"));
    }

    // ── Starters ──────────────────────────────────────────────────────────────────────────────────────────────────

    private static string ClientName(string client) => OperatingSystem.IsWindows() ? client + ".exe" : client;

    [Fact] public void AStarterPathMustBeAFullPathOfAnInstallation()
    {
        Assert.Null(Starters.For(null!));
        Assert.Null(Starters.For(""));
        Assert.Null(Starters.For("   "));
        Assert.Null(Starters.For("relative" + Path.DirectorySeparatorChar + ClientName("1cv8")));
        // A client right in the root of a drive has no installation above it; a folder that is no version folder is not one either.
        Assert.Null(Starters.For(Path.Combine(Path.GetPathRoot(Path.GetFullPath(root))!, ClientName("1cv8"))));
        var tools = Under("st", "tools", ClientName("1cv8c")); File.WriteAllText(tools, "x");
        Assert.Null(Starters.For(tools));
    }

    [Fact] public void TheShownStarterNamesItsArchitectureAndItsOwnFile()
    {
        var arm = new PlatformStarter(Under("st", ClientName("1cv8")), PlatformArchitecture.Arm64, new Version(8, 3, 27, 1989));
        Assert.Equal("1С:Предприятие 8.3 (ARM64) · 8.3.27.1989 · " + ClientName("1cv8"), arm.ToString());
        var x86 = new PlatformStarter(Under("st", ClientName("1cv8s")), PlatformArchitecture.X86, new Version(8, 3, 20, 100));
        Assert.Equal("1С:Предприятие 8.3 · 8.3.20.100 · " + ClientName("1cv8s"), x86.ToString());
        // The common starter serves every version: its file name is not shown.
        var common = new PlatformStarter(Under("st", ClientName("1cestart")), PlatformArchitecture.X64, new Version(8, 3, 27, 1989));
        Assert.Equal("1С:Предприятие 8.3 (x64) · 8.3.27.1989", common.ToString());
    }

    // ── BaseDuplicate ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact] public void ATargetWithControlCharactersIsRefused()
    {
        var source = Under("bd", "base"); Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "1Cv8.1CD"), "x");
        var target = Under("bd") + "bad\u0001name";
        Assert.Contains("недопустимые символы", Assert.Throws<ArgumentException>(() => BaseDuplicate.CheckTarget(source, target)).Message);
        if (!OperatingSystem.IsWindows()) return;
        // A share root is the whole path: there is no parent folder to copy into.
        Assert.Contains("Родительский каталог",
            Assert.Throws<ArgumentException>(() => BaseDuplicate.CheckTarget(source, @"\\server\share")).Message);
    }

    [Fact] public void ALinkInsideTheBaseFolderIsRefused()
    {
        var source = Under("bd", "linked"); Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "1Cv8.1CD"), "x");
        var outside = Under("bd", "outside"); Directory.CreateDirectory(outside);
        var link = Path.Combine(source, "sub");
        LinkFolder(link, outside);
        try
        {
            var failure = Assert.Throws<IOException>(() => BaseDuplicate.CopyFiles(source, Under("bd", "copy")));
            Assert.Contains("ссылка", failure.Message);
            Assert.False(Directory.Exists(Under("bd", "copy")));
            Assert.True(Directory.Exists(outside));
        }
        finally { DeleteLink(link); }
    }

    private static void LinkFolder(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (var argument in new[] { "/c", "mklink", "/J", link, target }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!; process.WaitForExit(10_000);
            Assert.Equal(0, process.ExitCode);
            return;
        }
        Directory.CreateSymbolicLink(link, target);
    }

    private static void DeleteLink(string link)
    {
        if (OperatingSystem.IsWindows()) { if (Directory.Exists(link)) Directory.Delete(link); }
        else if (File.Exists(link) || Directory.Exists(link)) File.Delete(link);
    }

    // ── MainCommands ──────────────────────────────────────────────────────────────────────────────────────────────

    private static CommandState State(SelectionKind selection, bool own = true, ConnectionKind? kind = null, bool readOnly = false) =>
        new(true, false, readOnly, selection, own, kind);

    [Fact] public void RefusalsOfRowsWithoutASelectedBaseAndOfACommonRecord()
    {
        var group = State(SelectionKind.Group);
        Assert.Equal(CommandRefusal.SelectBase, MainCommands.Refusal(MainCommand.Designer, group));
        Assert.Equal(CommandRefusal.SelectBase, MainCommands.Refusal(MainCommand.DesignerWithLogin, group));
        Assert.Equal(CommandRefusal.None, MainCommands.Refusal(MainCommand.DuplicateBase, group));
        Assert.Equal(CommandRefusal.None, MainCommands.Refusal(MainCommand.RemoveLock, group));
        Assert.Equal(CommandRefusal.None, MainCommands.Refusal(MainCommand.ChangeFolder, group));
        Assert.Equal(CommandRefusal.None, MainCommands.Refusal(MainCommand.AssignVersion, State(SelectionKind.None)));
        Assert.Equal(CommandRefusal.None, MainCommands.Refusal(MainCommand.Rename, State(SelectionKind.None)));
        Assert.Equal(CommandRefusal.None, MainCommands.Refusal(MainCommand.Properties, State(SelectionKind.None)));
        Assert.Equal(CommandRefusal.None, MainCommands.Refusal(MainCommand.MoveToGroup, group));
        // A file base of a common list: its record is not this list's to duplicate, move or rename.
        var commonFile = State(SelectionKind.Base, own: false, kind: ConnectionKind.File);
        Assert.Equal(CommandRefusal.CommonBase, MainCommands.Refusal(MainCommand.DuplicateBase, commonFile));
        Assert.Equal(CommandRefusal.CommonBase, MainCommands.Refusal(MainCommand.MoveToGroup, commonFile));
        Assert.Equal(CommandRefusal.CommonBase, MainCommands.Refusal(MainCommand.RemoveLock, commonFile));
        // A read-only list: the same actions refuse writing it.
        var readOnly = State(SelectionKind.Base, kind: ConnectionKind.File, readOnly: true);
        Assert.Equal(CommandRefusal.ReadOnlyList, MainCommands.Refusal(MainCommand.DuplicateBase, readOnly));
        Assert.Equal(CommandRefusal.ReadOnlyList, MainCommands.Refusal(MainCommand.ChangeFolder, readOnly));
        Assert.Equal(CommandRefusal.ReadOnlyList, MainCommands.Refusal(MainCommand.Delete, State(SelectionKind.Group, readOnly: true)));
        Assert.Equal(CommandRefusal.ReadOnlyList, MainCommands.Refusal(MainCommand.AssignVersion, State(SelectionKind.Group, readOnly: true)));
        // A group of common lists.
        Assert.Equal(CommandRefusal.CommonGroup, MainCommands.Refusal(MainCommand.Delete, State(SelectionKind.Group, own: false)));
        // A server base has no folder and no lock file to remove; a server file base is no file one.
        var server = State(SelectionKind.Base, kind: ConnectionKind.Server);
        Assert.Equal(CommandRefusal.None, MainCommands.Refusal(MainCommand.DuplicateBase, server));
        Assert.Equal(CommandRefusal.FileLock, MainCommands.Refusal(MainCommand.RemoveLock, server));
        Assert.Equal(CommandRefusal.FileFolderChange, MainCommands.Refusal(MainCommand.ChangeFolder, server));
    }

    [Fact] public void TheFavoriteRemovalTextBelongsToTheDeleteCommandOnly()
    {
        var favorite = State(SelectionKind.FavoriteShortcut, kind: ConnectionKind.File);
        Assert.Equal(MainCommands.FavoriteRemoveText, MainCommands.Caption(MainCommand.Delete, favorite));
        Assert.Equal(MainCommands.Caption(MainCommand.Rename), MainCommands.Caption(MainCommand.Rename, favorite));
        Assert.Equal(MainCommands.Hint(MainCommand.Launch), MainCommands.Hint(MainCommand.Launch, favorite));
    }

    // ── InfobaseCreation ──────────────────────────────────────────────────────────────────────────────────────────

    private string Client => Under("create", OperatingSystem.IsWindows() ? "1cv8.cmd" : "1cv8");

    private void WriteFakeClient()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Client)!);
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(Client, string.Join("\r\n", "@echo off", "set \"first=%~1\"", "set \"out=\"", ":loop", "if \"%~1\"==\"\" goto done",
                "if /i \"%~1\"==\"/Out\" set \"out=%~2\"", "shift", "goto loop", ":done",
                "if defined out if defined BN_FAKE_LOG echo %BN_FAKE_LOG%>\"%out%\"",
                "if /i \"%first%\"==\"DESIGNER\" if defined BN_FAKE_FAIL_DESIGNER exit /b 1",
                "if defined BN_FAKE_CREATE echo x>\"%BN_FAKE_CREATE%\"", "exit /b 0"));
            return;
        }
        File.WriteAllText(Client, string.Join("\n", "#!/bin/sh", "first=\"$1\"", "out=''", "while [ $# -gt 0 ]; do",
            "  if [ \"$1\" = \"/Out\" ]; then out=\"$2\"; fi; shift; done",
            "[ -n \"$out\" ] && [ -n \"$BN_FAKE_LOG\" ] && echo \"$BN_FAKE_LOG\" > \"$out\"",
            "[ \"$first\" = DESIGNER ] && [ -n \"$BN_FAKE_FAIL_DESIGNER\" ] && exit 1",
            "[ -n \"$BN_FAKE_CREATE\" ] && echo x > \"$BN_FAKE_CREATE\"", "exit 0") + "\n");
        File.SetUnixFileMode(Client, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private NewBaseRequest Request(string location, NewBaseSource source = NewBaseSource.Empty, string file = "") =>
        new() { Client = Client, Location = location, Source = source, SourceFile = file };

    private NewBaseRequest ServerRequest(string connection) =>
        new() { Client = Client, Kind = ConnectionKind.Server, Location = "srv\\db", ConnectionString = connection };

    [Fact] public void RequestsWithoutAClientWithoutAKnownSourceOrWithoutAParentAreRefused()
    {
        WriteFakeClient();
        var folder = Under("create"); Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, "base");
        void Refused(NewBaseRequest request, string fragment) =>
            Assert.Contains(fragment, Assert.Throws<ArgumentException>(() => InfobaseCreation.Validate(request)).Message);
        Refused(new NewBaseRequest { Client = "", Location = target }, "Клиент 1С не найден");
        Refused(new NewBaseRequest { Client = "   ", Location = target }, "Клиент 1С не найден");
        // The target right in the root of a drive has no parent folder.
        Refused(new NewBaseRequest { Client = Client, Location = Path.GetPathRoot(folder)! }, "Родительский каталог");
        // An unknown source is not an empty base.
        Refused(Request(target) with { Source = (NewBaseSource)99 }, "Неизвестный способ создания базы");
        // The source file path must be full, and a server connection string must be one line.
        Refused(Request(target, NewBaseSource.Template, "   "), "полный путь к файлу шаблона");
        Refused(Request(target, NewBaseSource.Template, ""), "полный путь к файлу шаблона");
        Refused(ServerRequest("Srvr=srv;Ref=db;\nBroken"), "переносы строк");
        // The connection string needs both names, no file and no web server.
        Refused(ServerRequest("Srvr=\"srv\";"), "Srvr и Ref");
        Refused(ServerRequest("Ref=\"db\";"), "Srvr и Ref");
        Refused(ServerRequest("Srvr=\"\";Ref=\"db\";"), "Srvr и Ref");
        Refused(ServerRequest("Srvr=\"srv\";Ref=\"\";"), "Srvr и Ref");
        Refused(ServerRequest("Srvr=\"srv\";Ref=\"db\";File=\"C:\\\\base\";"), "Srvr и Ref");
        Refused(ServerRequest("Srvr=\"srv\";Ref=\"db\";ws=\"http://srv\";"), "Srvr и Ref");
    }

    [Fact] public void AJunctionAsTheTargetFolderIsRefused()
    {
        if (!OperatingSystem.IsWindows()) return;
        WriteFakeClient();
        var folder = Under("create"); Directory.CreateDirectory(folder);
        var real = Path.Combine(folder, "real"); Directory.CreateDirectory(real);
        var target = Path.Combine(folder, "linked");
        LinkFolder(target, real);
        try
        {
            Assert.Contains("ссылка",
                Assert.Throws<ArgumentException>(() => InfobaseCreation.Validate(Request(target))).Message);
        }
        finally { DeleteLink(target); }
    }

    [Fact] public void RedactionKeepsAStringWithoutPasswordsAndHandlesEveryValueShape()
    {
        // A connection string that parses and names no password: the text stays as it is.
        Assert.Equal("nothing secret", InfobaseCreation.Redact("nothing secret", ServerRequest("Srvr=srv;Ref=b;")));
        // A string the parser refuses and that has no password: the text stays and says the string was not parsed.
        var unparsed = InfobaseCreation.Redact("plain text", ServerRequest("Srvr=srv;Ref=b;broken"));
        Assert.StartsWith("plain text", unparsed);
        Assert.Contains("не разобрана", unparsed);
        // A value of a string the parser refuses is quoted or unquoted by hand: a doubled single quote, double quotes, a quote
        // that does not close, and a one-letter password hidden only as a whole word. The note about the unparsed string is
        // added after the text and is checked above.
        static string FirstLine(string text) => text.Split('\n')[0];
        Assert.Equal("failed ***", FirstLine(InfobaseCreation.Redact("failed a'b", ServerRequest("Pwd='a''b';broken"))));
        Assert.Equal("failed ***", FirstLine(InfobaseCreation.Redact("failed d q", ServerRequest("Pwd=\"d q\";broken"))));
        Assert.Equal("failed ***", FirstLine(InfobaseCreation.Redact("failed abc", ServerRequest("Pwd='abc\";broken"))));
        Assert.Equal("failed *** b", FirstLine(InfobaseCreation.Redact("failed a b", ServerRequest("Pwd=a;broken"))));
        // A key whose value is empty: the key is kept and its value hidden.
        Assert.Equal("Pwd=***; ***", FirstLine(InfobaseCreation.Redact("Pwd=; secret", ServerRequest("Pwd=;DBPwd=secret;broken"))));
    }

    [Fact] public async Task AServerBaseWhoseLoadFailedSaysTheCreationTarget()
    {
        WriteFakeClient();
        var folder = Under("run"); Directory.CreateDirectory(folder);
        var dump = Path.Combine(folder, "data.dt"); File.WriteAllText(dump, "x");
        var logs = Path.Combine(folder, "logs"); Directory.CreateDirectory(logs);
        var plan = InfobaseCreation.Plan(new NewBaseRequest
        {
            Client = Client, Kind = ConnectionKind.Server, Location = "srv\\db", Source = NewBaseSource.LoadDump, SourceFile = dump,
        }, logs);
        plan.Environment["BN_FAKE_LOG"] = "refused";
        plan.Environment["BN_FAKE_FAIL_DESIGNER"] = "1";
        var result = await InfobaseCreation.Run(plan);
        Assert.False(result.Success);
        Assert.True(result.BaseCreated);
        Assert.Contains("Загрузка информационной базы: refused", result.Message);
        // The second step of a server base needs no data file, and the creation target is named instead of a folder.
        Assert.Contains("Пустая информационная база уже создана (srv\\db)", result.Message);
    }

    [Fact] public async Task ALogThatCannotBeRemovedIsToldForAListWithItsOwnLogFolder()
    {
        WriteFakeClient();
        var folder = Under("run", "kept"); Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, "base"); Directory.CreateDirectory(target);
        var logs = Path.Combine(folder, "logs"); Directory.CreateDirectory(logs);
        var plan = InfobaseCreation.Plan(Request(target), logs);
        // The log of the step is a folder: 1C cannot write it and the run cannot remove it, and that is reported.
        Directory.CreateDirectory(plan.Steps[0].LogPath);
        plan.Environment["BN_FAKE_CREATE"] = Path.Combine(target, "1Cv8.1CD");
        var result = await InfobaseCreation.Run(plan);
        Assert.True(result.Success, result.Message);
        Assert.Contains("Временный журнал 1С не удалён: " + plan.Steps[0].LogPath, result.Message);
    }
}
