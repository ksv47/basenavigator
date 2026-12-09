using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>Branches of the backup run, of the lock of a base and of the volume streams that the other tests do not reach:
/// refused requests, a cancelled copy, a log that stays, the commit of the final names and the limits of the streams.
/// The fake client is the same script as in <see cref="BackupRunTests"/>; everything lives in a temporary folder.</summary>
[Collection("Backup operation")]
public sealed class BackupRunCoverageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "bn-backup-cov-" + Guid.NewGuid().ToString("N"));
    private string Client => Path.Combine(root, OperatingSystem.IsWindows() ? "1cv8.cmd" : "1cv8");
    private string Record => Path.Combine(root, "record.txt");
    private string BaseFolder => Path.Combine(root, "cov base");
    private string Copies => Path.Combine(root, "cov backups");
    private string Settings => Path.Combine(root, "profile", "library.json");
    private static readonly DateTime Morning = new(2026, 3, 5, 7, 8, 9);

    public BackupRunCoverageTests()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(BaseFolder);
        Directory.CreateDirectory(Path.Combine(root, "profile"));
        File.WriteAllText(Path.Combine(BaseFolder, "1Cv8.1CD"), "base data");
        // The fake client of BackupRunTests: records its arguments, writes BN_FAKE_LOG to /Out and the file of /DumpIB or /DumpCfg;
        // BN_FAKE_MODE=fail ends with an error, =nofile succeeds without a dump.
        if (OperatingSystem.IsWindows())
            File.WriteAllText(Client, string.Join("\r\n", "@echo off", "echo %*>>\"%BN_FAKE_RECORD%\"", "set \"out=\"", "set \"dump=\"", ":loop", "if \"%~1\"==\"\" goto done",
                "if /i \"%~1\"==\"/Out\" set \"out=%~2\"", "if /i \"%~1\"==\"/DumpIB\" set \"dump=%~2\"", "if /i \"%~1\"==\"/DumpCfg\" set \"dump=%~2\"", "shift", "goto loop", ":done",
                "if defined out if defined BN_FAKE_LOG echo %BN_FAKE_LOG%>\"%out%\"",
                "if \"%BN_FAKE_MODE%\"==\"fail\" exit /b 1", "if \"%BN_FAKE_MODE%\"==\"nofile\" exit /b 0",
                "if defined dump echo dump-data>\"%dump%\"", "exit /b 0"));
        else
        {
            File.WriteAllText(Client, string.Join("\n", "#!/bin/sh", "echo \"$@\" >> \"$BN_FAKE_RECORD\"", "out=''", "dump=''", "while [ $# -gt 0 ]; do",
                "  case \"$1\" in /Out) out=\"$2\";; /DumpIB|/DumpCfg) dump=\"$2\";; esac; shift; done",
                "[ -n \"$out\" ] && [ -n \"$BN_FAKE_LOG\" ] && echo \"$BN_FAKE_LOG\" > \"$out\"",
                "[ \"$BN_FAKE_MODE\" = fail ] && exit 1", "[ \"$BN_FAKE_MODE\" = nofile ] && exit 0",
                "[ -n \"$dump\" ] && echo dump-data > \"$dump\"", "exit 0") + "\n");
            File.SetUnixFileMode(Client, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(root, true);
    }

    private readonly Guid baseId = Guid.NewGuid();
    private BaseEntry FileBase(string name = "Base") => new() { Id = baseId, Name = name, Location = BaseFolder };
    private static BackupScenario Scenario(BackupFormat format = BackupFormat.Dt) => new() { Name = "S", Format = format };
    private BackupRequest Request(BackupScenario? scenario = null, BaseEntry? entry = null, string? folder = null) => new()
    {
        Client = Client, Base = entry ?? FileBase(), Scenario = scenario ?? Scenario(), Folder = folder ?? Copies,
        Values = new BackupMacroValues((entry ?? FileBase()).Name, "", "PC", Morning)
    };
    private BackupPlan Prepared(BackupRequest request, string mode = "", string log = "")
    {
        var plan = BackupRun.Plan(request);
        plan.Environment["BN_FAKE_RECORD"] = Record; plan.Environment["BN_FAKE_MODE"] = mode; plan.Environment["BN_FAKE_LOG"] = log;
        return plan;
    }
    private Task<BackupResult> RunBackup(BackupPlan plan, Action<BackupProgress>? progress = null, CancellationToken cancel = default) =>
        BackupRun.Run(plan, new BackupJournalStore(Settings), progress, null, cancel);

    [Fact]
    public void CredentialsAreValidatedAndShown()
    {
        var os = new BackupCredentials(OsAuthentication: true);
        Assert.Equal("/WA+", os.ToString());
        Assert.Equal(["/WA+"], os.Arguments());
        Assert.Equal("user", new BackupCredentials("user").ToString());
        Assert.Equal(["/WA-"], new BackupCredentials(AskCredentials: true).Arguments());
        Assert.Equal(["/N", "u", "/WA-"], new BackupCredentials(" u ").Arguments());
        // A damaged pair of a saved profile is refused instead of being passed to 1C.
        Assert.Throws<ArgumentException>(() => new BackupCredentials(User: null!).Validate());
        Assert.Throws<ArgumentException>(() => new BackupCredentials(Password: null!).Validate());
        Assert.Throws<ArgumentException>(() => new BackupCredentials("bad\nuser").Validate());
        Assert.Throws<ArgumentException>(() => new BackupCredentials("user", "bad\0password").Validate());
        // «Использовать аутентификацию ОС» and a designer login without a user: nobody is passed.
        var entry = new BaseEntry { Authentication = new AuthenticationSettings { DesignerLogin = true, DesignerUser = "" } };
        Assert.Equal(new BackupCredentials(), BackupCredentials.FromBase(entry, _ => "x"));
    }

    [Fact]
    public void TheOperationLeaseIsGivenBackOnce()
    {
        var lease = BackupOperation.TryBegin();
        Assert.NotNull(lease);
        Assert.True(BackupOperation.Running);
        lease!.Dispose();
        lease.Dispose();
        Assert.False(BackupOperation.Running);
        var second = BackupOperation.TryBegin();
        Assert.NotNull(second);
        second!.Dispose();
        Assert.False(BackupOperation.Running);
    }

    [Fact]
    public void PlanRefusesAnEmptyClientAndUsesTheTemplateForABlankName()
    {
        Assert.Contains("Клиент 1С не найден", Assert.Throws<ArgumentException>(() => BackupRun.Plan(Request() with { Client = "" })).Message);
        // A bare name is no full path of an installed platform.
        Assert.Contains("Клиент 1С не найден", Assert.Throws<ArgumentException>(() => BackupRun.Plan(Request() with { Client = "1cv8.exe" })).Message);
        var blank = BackupRun.Plan(Request() with { FileName = "   " });
        Assert.Equal(Path.Combine(Copies, "Base_20260305.dt"), blank.Target);
        // A copy folder that is only spaces is not a folder.
        Assert.Empty(BackupRun.Plan(Request(Scenario() with { UseFolder2 = true, Folder2 = "   " })).Copies);
    }

    [Fact]
    public void VolumeNamesAndNumbersAreReadFromTheFileName()
    {
        Assert.Equal("a.zip", BackupRun.VolumeSet("a.zip.001"));
        Assert.Equal("Base_1", BackupRun.VolumeSet("Base_1.00012"));
        Assert.Null(BackupRun.VolumeSet("a.zip"));
        Assert.Null(BackupRun.VolumeNumber(Path.Combine(root, "a.zip")));
        Assert.Equal(12L, BackupRun.VolumeNumber(Path.Combine(root, "a.zip.012")));
    }

    [Fact]
    public async Task ABaseFileGoneAfterThePlanRefusesTheRun()
    {
        var plan = Prepared(Request());
        File.Delete(Path.Combine(BaseFolder, "1Cv8.1CD"));
        var result = await RunBackup(plan);
        Assert.False(result.Success);
        Assert.Contains("Файл информационной базы не найден", result.Message);
        Assert.False(File.Exists(plan.Target));
    }

    [Fact]
    public async Task CFDumpTellsItsOwnTitle()
    {
        var plan = Prepared(Request(Scenario(BackupFormat.Cf)));
        var shown = new List<BackupProgress>();
        var result = await RunBackup(plan, shown.Add);
        Assert.True(result.Success, result.Message);
        Assert.EndsWith(".cf", plan.Target);
        Assert.Contains(shown, x => x.Stage.StartsWith("Выгрузка конфигурации"));
    }

    [Fact]
    public async Task ACancelledCopyIsWarnedAndTheNextCopySkipped()
    {
        // Three volumes of one megabyte: the copy of the first one is cancelled after some bytes are written.
        var data = new byte[(int)(2.5 * 1024 * 1024)];
        new Random(7).NextBytes(data);
        File.WriteAllBytes(Path.Combine(BaseFolder, "1Cv8.1CD"), data);
        var second = Path.Combine(root, "second copies");
        var scenario = Scenario(BackupFormat.Zip) with
        {
            Compression = BackupCompression.Save, Split = BackupSplit.Custom, VolumeSize = 1,
            UseFolder2 = true, Folder2 = second, UseFolder3 = true, Folder3 = Path.Combine(root, "third copies")
        };
        using var cancel = new CancellationTokenSource();
        var plan = Prepared(Request(scenario) with { Client = "", Overwrite = true });
        var result = await RunBackup(plan, step =>
        {
            if (step.Stage.StartsWith("Копирование в ") && step.Done > 0) cancel.Cancel();
        }, cancel.Token);
        Assert.True(result.Success, result.Message);
        Assert.Equal(3, result.Files.Count);
        Assert.Contains(result.Warnings, x => x.StartsWith("Копирование в " + second));
        Assert.Contains(result.Warnings, x => x.StartsWith("Копирование в ") && x.EndsWith("отменено."));
        Assert.All(plan.Copies, copy => Assert.Empty(Directory.Exists(copy) ? Directory.GetFiles(copy) : []));
    }

    [Fact]
    public async Task AFailedSplitArchiveLeavesNoVolumes()
    {
        // The archive is written in three volumes when reading a file fails: every volume written so far goes.
        var data = new byte[(int)(2.5 * 1024 * 1024)];
        new Random(11).NextBytes(data);
        File.WriteAllBytes(Path.Combine(BaseFolder, "1Cv8.1CD"), data);
        var plan = Prepared(Request(Scenario(BackupFormat.Zip) with
        {
            Compression = BackupCompression.Save, Split = BackupSplit.Custom, VolumeSize = 1
        }) with { Client = "" });
        FileStream? held = null;
        Action<BackupProgress>? progress = null;
        if (OperatingSystem.IsWindows())
        {
            // A file of the base is held without sharing: it cannot be read while the archive is written.
            var blocked = Path.Combine(BaseFolder, "blocked.bin");
            File.WriteAllText(blocked, "x");
            held = new FileStream(blocked, FileMode.Open, FileAccess.Read, FileShare.None);
        }
        else
        {
            progress = step =>
            {
                if (step.Stage.StartsWith("Архивирование") && step.Done > 0) throw new IOException("the file cannot be read");
            };
        }
        BackupResult result;
        try { result = await RunBackup(plan, progress); }
        finally { held?.Dispose(); }
        Assert.False(result.Success);
        Assert.Contains("Архивирование не выполнено", result.Message);
        Assert.False(File.Exists(plan.Target));
        Assert.Empty(Directory.Exists(Copies) ? Directory.GetFiles(Copies) : []);
    }

    [Fact]
    public async Task ARetainedRawLogIsToldWithAFailedDump()
    {
        // Windows: the log of 1C held without delete sharing stays and its place goes into the failure's text.
        if (!OperatingSystem.IsWindows()) return;
        FileStream? held = null;
        var paths = new List<string>();
        RawLog.BeforeRemove = path => { paths.Add(path); held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); };
        BackupResult result;
        try { result = await RunBackup(Prepared(Request(), "fail", "wrong password")); }
        finally
        {
            held?.Dispose();
            RawLog.BeforeRemove = null;
            foreach (var path in paths) if (Directory.Exists(Path.GetDirectoryName(path))) Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
        Assert.False(result.Success);
        Assert.Contains("Временный журнал 1С не удалён", result.Message);
        Assert.False(File.Exists(Path.Combine(Copies, "Base_20260305.dt")));
    }

    [Fact]
    public void CommitMovesAndRefusesTheSurplusVolumesOfAnOlderBackup()
    {
        Directory.CreateDirectory(Copies);
        var stale = Path.Combine(Copies, "old.zip.004");
        File.WriteAllText(stale, "old");
        var warnings = new List<string>();
        // Without the agreement the whole old set stays: the extra volume is refused before anything moves.
        Assert.Throws<FileExistsException>(() => BackupRun.Commit([], false, warnings, [stale]));
        Assert.Equal("old", File.ReadAllText(stale));
        // With the agreement it goes with the new set.
        BackupRun.Commit([], true, warnings, [stale]);
        Assert.False(File.Exists(stale));
        Assert.Empty(warnings);
    }

    [Fact]
    public void VolumeStreamsSeekRejectAndDispose()
    {
        var prefix = Path.Combine(root, "seek.zip");
        var bytes = Enumerable.Range(0, 120).Select(x => (byte)x).ToArray();
        using (var write = new VolumeWriteStream(prefix, 50))
        {
            write.Write(bytes);
            Assert.Equal(3, write.Parts.Count);
            Assert.Equal(0, write.Seek(0, SeekOrigin.Begin));
            Assert.Equal(10, write.Seek(10, SeekOrigin.Begin));
            Assert.Equal(5, write.Seek(-5, SeekOrigin.Current));
            Assert.Equal(write.Length - 1, write.Seek(-1, SeekOrigin.End));
            Assert.Throws<IOException>(() => write.Seek(-1, SeekOrigin.Begin));
            Assert.Throws<IOException>(() => write.Seek(write.Length + 1, SeekOrigin.Begin));
            write.Flush();
        }
        // A stream of no written volume: nothing to flush, nothing to dispose.
        new VolumeWriteStream(Path.Combine(root, "nothing.zip"), 10).Dispose();
        // A volume shorter than its name declares: the read stops where the bytes end.
        var truncatable = new[] { Path.Combine(root, "t.001"), Path.Combine(root, "t.002") };
        File.WriteAllBytes(truncatable[0], new byte[5]);
        File.WriteAllBytes(truncatable[1], new byte[5]);
        using (var read = new VolumeReadStream(truncatable))
        {
            Assert.Throws<IOException>(() => read.Seek(-1, SeekOrigin.Begin));
            File.WriteAllBytes(truncatable[1], []);
            Assert.Throws<IOException>(() => read.Read(new byte[10], 0, 10));
        }
        // The volumes of an archive joined in order; an empty one in the middle is skipped.
        var parts = new[] { Path.Combine(root, "v.001"), Path.Combine(root, "v.002"), Path.Combine(root, "v.003") };
        File.WriteAllBytes(parts[0], [1, 2, 3, 4, 5]);
        File.WriteAllBytes(parts[1], []);
        File.WriteAllBytes(parts[2], [6, 7, 8, 9, 10]);
        using (var read = new VolumeReadStream(parts))
        {
            var all = new byte[10];
            Assert.Equal(10, read.Read(all, 0, 10));
            Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], all);
        }
        using (var unused = new VolumeReadStream(parts)) Assert.Equal(10, unused.Length);
    }

    [Fact]
    public void HoldBaseWithoutTheDataFileIsNothing()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Path.Combine(root, "empty base");
        Directory.CreateDirectory(folder);
        Assert.Null(BackupRun.HoldBase(folder));
        Assert.Null(BackupRun.HoldBase(folder, allowMove: true));
    }

    [Fact]
    public void SharingViolationIsOnlyASharingError()
    {
        Assert.False(BackupRun.SharingViolation(new IOException("not sharing")));
        if (OperatingSystem.IsWindows())
        {
            Assert.True(BackupRun.SharingViolation(new IOException("sharing", unchecked((int)0x80070020))));
            Assert.True(BackupRun.SharingViolation(new IOException("lock violation", unchecked((int)0x80070021))));
        }
    }

    [Fact]
    public void MaskHidesOnlyWhenThereIsSomethingToHide()
    {
        Assert.Equal("", BackupLock.Mask("", "code"));
        Assert.Equal("text", BackupLock.Mask("text", null));
        Assert.Equal("text", BackupLock.Mask("text", ""));
        Assert.Equal("a *** b", BackupLock.Mask("a code b", "code"));
    }

    [Fact]
    public void ASecondNameThatStaysWithAChangedLockIsTold()
    {
        // Our lock was changed by another program and the second name cannot be removed: both facts are told, the lock is not
        // «gone» and the name of the file that stays is kept for the window's message and the log.
        const string written = "{1,20261020000000,20261020010000,\"Выполняется выгрузка данных!\",\"Code\",\"\"}";
        var lockPath = InfobaseLock.PathIn(BaseFolder);
        var alias = Path.Combine(BaseFolder, BackupLock.NewPrivateName());
        File.WriteAllText(lockPath, written);
        File.WriteAllText(alias, written);
        File.WriteAllText(lockPath, "changed by another program");
        var once = true;
        BackupLock.Unlinking = _ => { if (once) { once = false; throw new IOException("denied"); } };
        BackupLockRelease release;
        try { release = BackupLock.Release(new BackupLockGrant(BaseFolder, "Code", written, alias)); }
        finally { BackupLock.Unlinking = null; }
        Assert.False(release.Removed); Assert.False(release.LockGone);
        Assert.Equal(LockKeptReason.Changed, release.Reason);
        Assert.Contains("изменён другой программой", release.Message);
        Assert.Contains("не удалено", release.Message);
        Assert.NotNull(release.KeptFile);
        Assert.True(File.Exists(Path.Combine(BaseFolder, release.KeptFile!)));
        Assert.Equal("changed by another program", File.ReadAllText(lockPath));
    }

    [Fact]
    public void ASecondNameWhoseOwnNameIsTakenStaysAndIsTold()
    {
        // The lock is gone and only its second name (the code) is left; another file takes that name while the second name goes
        // back, so it stays under the private name and the window names it.
        const string written = "{1,20261020000000,20261020010000,\"Выполняется выгрузка данных!\",\"Code\",\"\"}";
        var lockPath = InfobaseLock.PathIn(BaseFolder);
        var alias = Path.Combine(BaseFolder, BackupLock.NewPrivateName());
        File.WriteAllText(alias, written);
        BackupLock.Unlinking = _ =>
        {
            File.WriteAllText(alias, "taken by another program");
            throw new IOException("denied");
        };
        BackupLockRelease release;
        try { release = BackupLock.Release(new BackupLockGrant(BaseFolder, "Code", written, alias)); }
        finally { BackupLock.Unlinking = null; }
        Assert.False(File.Exists(lockPath));
        Assert.Equal("taken by another program", File.ReadAllText(alias));
        Assert.False(release.Removed); Assert.True(release.LockGone);
        Assert.Equal(LockKeptReason.Undeletable, release.Reason);
        Assert.StartsWith("Блокировка снята, но второе имя файла блокировки", release.Message);
        Assert.Contains("не удалено", release.Message);
        Assert.NotNull(release.KeptFile);
        Assert.True(BackupLock.IsPrivateName(release.KeptFile!));
        Assert.True(File.Exists(Path.Combine(BaseFolder, release.KeptFile!)));
    }
}
