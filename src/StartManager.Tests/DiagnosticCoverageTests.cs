using System.Text.Json;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// Branch coverage of DiagnosticPreferences and DiagnosticLog: every level text, the shape of the saved preferences,
// the names of the temporary log folders, the bounds of an event code, the closed and the saturated queue,
// and the malformed file names the retention must not touch.
public sealed class DiagnosticCoverageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "bn-diagcov-" + Guid.NewGuid().ToString("N"));
    public DiagnosticCoverageTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);
    private string Logs => Path.Combine(root, "logs");

    private static string ReadLive(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private string Content => Directory.Exists(Logs)
        ? string.Join("\n", Directory.GetFiles(Logs).Select(ReadLive)) : "";

    [Fact] public void EveryLevelTextIsParsedAndUnknownTextIsRefused()
    {
        Assert.True(DiagnosticPreferences.TryLevel("off", out var off)); Assert.Equal(DiagnosticLevel.Off, off);
        Assert.True(DiagnosticPreferences.TryLevel("ERROR", out var error)); Assert.Equal(DiagnosticLevel.Error, error);
        Assert.True(DiagnosticPreferences.TryLevel("warning", out var warning)); Assert.Equal(DiagnosticLevel.Warning, warning);
        Assert.True(DiagnosticPreferences.TryLevel("Info", out var info)); Assert.Equal(DiagnosticLevel.Info, info);
        Assert.True(DiagnosticPreferences.TryLevel("debug", out var debug)); Assert.Equal(DiagnosticLevel.Debug, debug);
        Assert.False(DiagnosticPreferences.TryLevel(null, out _));
        Assert.False(DiagnosticPreferences.TryLevel("", out _));
        Assert.False(DiagnosticPreferences.TryLevel(" verbose ", out _));
        Assert.False(DiagnosticPreferences.TryLevel("1", out _));
        // The saved value is read only from the object's «Level» string; anything else is the default.
        Assert.Equal(DiagnosticLevel.Info, DiagnosticPreferences.Read(null));
        Assert.Equal(DiagnosticLevel.Info, DiagnosticPreferences.Read(JsonSerializer.SerializeToElement(7)));
        Assert.Equal(DiagnosticLevel.Info, DiagnosticPreferences.Read(JsonSerializer.SerializeToElement(new[] { "debug" })));
        Assert.Equal(DiagnosticLevel.Info, DiagnosticPreferences.Read(JsonSerializer.SerializeToElement(new { Other = 1 })));
        Assert.Equal(DiagnosticLevel.Warning, DiagnosticPreferences.Read(JsonSerializer.SerializeToElement(new { Level = "Warning" })));
    }

    [Fact] public void WithLevelRefusesAnUnknownValueAndKeepsTheOtherProperties()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DiagnosticPreferences.WithLevel(null, (DiagnosticLevel)7));
        // No saved object at all: a new one with the level only.
        var created = DiagnosticPreferences.WithLevel(null, DiagnosticLevel.Warning);
        Assert.Equal(DiagnosticLevel.Warning, DiagnosticPreferences.Read(created));
        // A saved value that is no object: it is replaced, not extended.
        var fromNumber = DiagnosticPreferences.WithLevel(JsonSerializer.SerializeToElement(42), DiagnosticLevel.Debug);
        Assert.Equal(DiagnosticLevel.Debug, DiagnosticPreferences.Read(fromNumber));
        Assert.Equal(JsonValueKind.Object, fromNumber.ValueKind);
        // An object keeps what this build does not know.
        var changed = DiagnosticPreferences.WithLevel(JsonSerializer.SerializeToElement(new { Level = "info", Future = 42 }), DiagnosticLevel.Error);
        Assert.Equal(42, changed.GetProperty("Future").GetInt32());
        Assert.Equal("error", changed.GetProperty("Level").GetString());
    }

    [Fact] public void OnlyATemporaryFolderOfItsOwnNameIsReported()
    {
        var temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        Assert.Equal("bn-1c-abc.def_123", DiagnosticLog.RawLogName(Path.Combine(temp, "bn-1c-abc.def_123")));
        Assert.Equal("bn-1c-ABC", DiagnosticLog.RawLogName(Path.Combine(temp, "bn-1c-ABC")));
        // The name must be longer than «bn-1c-» and no longer than the bound.
        Assert.Null(DiagnosticLog.RawLogName(Path.Combine(temp, "bn-1c-")));
        Assert.Null(DiagnosticLog.RawLogName(Path.Combine(temp, "bn-1c-" + new string('a', 60))));
        // Another folder, another place, and characters that are not allowed in the name.
        Assert.Null(DiagnosticLog.RawLogName(Path.Combine(temp, "private-1c-abc")));
        Assert.Null(DiagnosticLog.RawLogName(Path.Combine(root, "bn-1c-abc")));
        Assert.Null(DiagnosticLog.RawLogName(Path.Combine(temp, "bn-1c-a b")));
        // The root of a drive has no parent folder at all.
        Assert.Null(DiagnosticLog.RawLogName(Path.GetPathRoot(Path.GetFullPath(root))!));
        // The comparison of the folders follows the file system: the same folder in another case is the same place on Windows only.
        var upper = Path.Combine(temp.ToUpperInvariant(), "bn-1c-abc");
        if (OperatingSystem.IsWindows()) Assert.Equal("bn-1c-abc", DiagnosticLog.RawLogName(upper));
        else Assert.Null(DiagnosticLog.RawLogName(upper));
    }

    [Fact] public void AnEventCodeLongerThanTheBoundIsNotWritten()
    {
        using var log = new DiagnosticLog(Logs, DiagnosticLevel.Info, "test");
        log.Write(DiagnosticLevel.Info, new string('a', 101));
        Assert.True(log.Flush());
        Assert.False(Directory.Exists(Logs));
        // Exactly the bound is accepted.
        log.Write(DiagnosticLevel.Info, new string('b', 100));
        Assert.True(log.Flush());
        Assert.Contains(new string('b', 100), Content);
    }

    [Fact] public void AClosedJournalRefusesRecordsAndFlushes()
    {
        var log = new DiagnosticLog(Logs, DiagnosticLevel.Debug, "test");
        log.Write(DiagnosticLevel.Info, "before.close");
        Assert.True(log.Flush());
        log.Dispose();
        Assert.False(log.Flush());
        log.Write(DiagnosticLevel.Info, "after.close");
        log.Dispose(); // a second dispose is a no-op
        Assert.Contains("before.close", Content);
        Assert.DoesNotContain("after.close", Content);
    }

    [Fact] public void AZeroWaitingFlushDoesNotDeliverAStageBehindTheBacklog()
    {
        using var log = new DiagnosticLog(Logs, DiagnosticLevel.Info, "test", 1024);
        for (var i = 0; i < 200; i++) log.Write(DiagnosticLevel.Info, "backlog." + i);
        // Nothing can be written in zero milliseconds while the queue is not empty: the stage is not delivered.
        Assert.False(log.Flush(0));
        // With time it is delivered, and no record was lost meanwhile.
        Assert.True(log.Flush(30000));
        Assert.Null(log.Failure);
        Assert.Equal(0, log.DroppedRecords);
    }

    [Fact] public void ASaturatedQueueRefusesTheStageAndIsReported()
    {
        using var log = new DiagnosticLog(Logs, DiagnosticLevel.Info, "test", 1024);
        for (var i = 0; i < 5000 && log.DroppedRecords == 0; i++) log.Write(DiagnosticLevel.Info, "flood." + i);
        Assert.True(log.DroppedRecords > 0);
        Assert.Equal("QueueOverflow", log.Failure);
        Assert.False(log.Flush(0));
    }

    [Fact] public void RetentionUnderstandsOnlyItsOwnFileNames()
    {
        Directory.CreateDirectory(Logs);
        var guid = Guid.NewGuid().ToString("N");
        var pid = Environment.ProcessId;
        var foreign = new[]
        {
            Path.Combine(Logs, "bn-notes.log"),                           // no process and no id
            Path.Combine(Logs, $"bn-x-{guid}-0.log"),                     // the process id is not a number
            Path.Combine(Logs, $"bn-{pid}-notaguid-0.log"),               // the id is no GUID
            Path.Combine(Logs, $"bn-{pid}-{guid}-9.log"),                 // the part number is out of range
            Path.Combine(Logs, $"bn-{pid}-{guid}-0.log"),                 // this live process: never removed
            Path.Combine(Logs, $"bn-{int.MaxValue}-{guid}-1.log"),        // a dead process: inactive
        };
        foreach (var path in foreign) File.WriteAllText(path, "keep");
        using var log = new DiagnosticLog(Logs, DiagnosticLevel.Info, "test");
        log.Write(DiagnosticLevel.Info, "new.record");
        Assert.True(log.Flush());
        foreach (var path in foreign) Assert.True(File.Exists(path), path);
        Assert.Contains("new.record", Content);
    }
}
