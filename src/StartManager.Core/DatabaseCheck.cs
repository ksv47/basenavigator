using System.Diagnostics;
using System.Runtime.InteropServices;

namespace StartManager.Core;

/// <summary>What the original's «Запустить проверку физической целостности файла БД» starts: the database file of a
/// file base and the platform's chdbfl utility next to the client of that base.</summary>
public sealed record DatabaseCheckPlan(string DatabaseFile, string Utility);

public static class DatabaseCheck
{
    /// <summary>The message of the original for a server or web base (actCheckDB1Execute).</summary>
    public const string FileKindText = "Проверка физической целостности предусмотрена только для файлового варианта информационной базы.";

    /// <summary>The title of the chdbfl window the original fills with the database file path.</summary>
    public const string WindowTitle = "Проверка физической целостности файла БД";

    /// <summary>The database file and the utility of a file base: 1Cv8.1CD in its folder and chdbfl next to the client
    /// chosen by the base's settings. The utility is only looked up, never started here.</summary>
    public static DatabaseCheckPlan Plan(Library library, BaseEntry entry, IReadOnlyList<PlatformInstallation>? installations = null)
    {
        if (entry.Kind != ConnectionKind.File) throw new ArgumentException(FileKindText);
        if (string.IsNullOrWhiteSpace(entry.Location) || !Path.IsPathFullyQualified(entry.Location))
            throw new ArgumentException("У файловой базы не указан полный путь каталога.");
        var database = Path.Combine(entry.Location, "1Cv8.1CD");
        if (!File.Exists(database))
            throw new ArgumentException($"Файл базы данных 1Cv8.1CD не найден в каталоге {entry.Location}.");
        var executable = PlatformCatalog.Resolve(library, entry, installations);
        var folder = Path.GetDirectoryName(executable);
        if (string.IsNullOrEmpty(folder))
            throw new InvalidOperationException("Не удалось определить каталог установленной платформы 1С.");
        var utility = Path.Combine(folder, OperatingSystem.IsWindows() ? "chdbfl.exe" : "chdbfl");
        if (!File.Exists(utility))
            throw new InvalidOperationException($"Утилита проверки целостности {Path.GetFileName(utility)} не найдена в каталоге платформы: {folder}.");
        return new(database, utility);
    }

    public static ProcessStartInfo StartInfo(DatabaseCheckPlan plan) =>
        new(plan.Utility) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(plan.Utility)! };

    public static Process Start(DatabaseCheckPlan plan) =>
        Process.Start(StartInfo(plan)) ?? throw new InvalidOperationException("Не удалось запустить утилиту проверки целостности.");

    /// <summary>As the original: the path is already copied to the clipboard; when the chdbfl window appears it is
    /// brought to front and receives Ctrl+V. Windows only; any failure leaves the path in the clipboard for the user.</summary>
    public static bool PastePath(string windowTitle, TimeSpan timeout)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        IntPtr window;
        while ((window = FindWindowW(null, windowTitle)) == IntPtr.Zero)
        {
            if (Environment.TickCount64 >= deadline) return false;
            Thread.Sleep(100);
        }
        if (IsIconic(window)) ShowWindow(window, 9);
        SetForegroundWindow(window);
        for (var attempt = 0; attempt < 10 && GetForegroundWindow() != window; attempt++)
        {
            Thread.Sleep(50);
            SetForegroundWindow(window);
        }
        if (GetForegroundWindow() != window) return false;
        const byte Control = 0x11, V = 0x56;
        const uint KeyUp = 0x0002;
        var vScan = (byte)MapVirtualKeyW(V, 0);
        keybd_event(Control, 0, 0, UIntPtr.Zero);
        keybd_event(V, vScan, 0, UIntPtr.Zero);
        keybd_event(V, vScan, KeyUp, UIntPtr.Zero);
        keybd_event(Control, 0, KeyUp, UIntPtr.Zero);
        return true;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowW(string? className, string windowName);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte virtualKey, byte scanCode, uint flags, UIntPtr extraInfo);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint code, uint mapType);
}
