namespace StartManager.Core;

/// <summary>What the machine says about the autostart entry of this program.</summary>
public enum AutostartKind
{
    /// <summary>No entry of ours; the program does not start at login.</summary>
    Off,
    /// <summary>An entry of this program is registered (possibly of another copy at another path).</summary>
    On,
    /// <summary>An entry with our name exists but was not written by this program; it is never changed or removed.</summary>
    Foreign,
    /// <summary>The platform or the user's folders do not provide autostart; nothing can be read or written.</summary>
    Unavailable,
    /// <summary>The entry could not be read or written (access denied, I/O, a damaged file).</summary>
    Error,
}

/// <summary>The result of reading or changing the autostart entry; <see cref="Detail"/> is ready for the settings page.</summary>
public sealed record AutostartStatus(AutostartKind Kind, string? Command = null, string? Detail = null)
{
    public static AutostartStatus Off() => new(AutostartKind.Off);
    public static AutostartStatus On(string command) => new(AutostartKind.On, command);
    public static AutostartStatus Foreign(string? command, string detail) => new(AutostartKind.Foreign, command, detail);
    public static AutostartStatus Unavailable(string detail) => new(AutostartKind.Unavailable, null, detail);
    public static AutostartStatus Error(string detail) => new(AutostartKind.Error, null, detail);
}

/// <summary>The autostart entry of the current machine: a state read from the system, never a profile field.</summary>
public interface IAutostartRegistration
{
    AutostartStatus Read();
    AutostartStatus Enable(string executable, string settingsPath, bool minimized);
    AutostartStatus Disable();
}

/// <summary>
/// Autostart at login (the original's «Запускать StartManager вместе с Windows»): the Windows Run key of the current
/// user or the XDG autostart file on Linux. The command always carries <c>--autostart</c>, and <c>--minimized</c> when
/// «Свернуть после запуска» is chosen; <c>--settings</c> is passed only for a profile that is not the standard one of
/// the current mode, so a moved portable folder uses its own resolution.
/// </summary>
public static class Autostart
{
    /// <summary>Name of the Run value; only this value is ever written or removed.</summary>
    public const string ValueName = "BaseNavigator";
    /// <summary>Autostart file in <c>~/.config/autostart</c>.</summary>
    public const string FileName = "basenavigator.desktop";
    /// <summary>Key that marks a .desktop file written by this program (the same key as the application menu entry).</summary>
    public const string OwnerKey = "X-BaseNavigator-Owner";
    public const string OwnerLine = OwnerKey + "=true";
    /// <summary>File name of this program on Windows; an entry pointing to it is another copy of this program, not a foreign one.</summary>
    public const string ProgramFileName = "BaseNavigator.exe";

    /// <summary>The registration of this platform; null where autostart is not implemented.</summary>
    public static IAutostartRegistration? ForCurrentUser() =>
        OperatingSystem.IsWindows() ? new AutostartWindows() :
        OperatingSystem.IsLinux() ? new AutostartLinux() : null;

    /// <summary>True when the command must name the profile: it is not the standard file of the current mode.</summary>
    public static bool IncludeSettings(string settingsPath)
    {
        if (string.IsNullOrWhiteSpace(settingsPath)) throw new ArgumentException("Укажите файл настроек автозапуска.");
        return !SamePath(settingsPath, LibraryStore.DefaultPath);
    }

    /// <summary>
    /// The modern Run value: the quoted executable and the switches, each quoted when it contains a space or a quote.
    /// A path to the program itself is quoted always; Windows opens such a value as a command line.
    /// </summary>
    public static string Command(string executable, string settingsPath, bool minimized, bool includeSettings)
    {
        if (!Path.IsPathFullyQualified(executable)) throw new ArgumentException("Путь к программе автозапуска должен быть полным.");
        var args = Arguments(settingsPath, minimized, includeSettings);
        return ShortcutRequest.WindowsQuote(executable) + " " + string.Join(" ", args.Select(WindowsArgument));
    }

    /// <summary>The switches of the autostart command, in their printed order.</summary>
    public static string[] Arguments(string settingsPath, bool minimized, bool includeSettings)
    {
        var args = new List<string> { "--autostart" };
        if (minimized) args.Add("--minimized");
        if (includeSettings)
        {
            if (!Path.IsPathFullyQualified(settingsPath)) throw new ArgumentException("Путь к файлу настроек автозапуска должен быть полным.");
            args.Add("--settings");
            args.Add(settingsPath);
        }
        return [.. args];
    }

    /// <summary>The Linux autostart file. NoDisplay keeps it out of the application menus; the ownership key lets the
    /// program remove only its own file.</summary>
    public static string LinuxEntry(string executable, string settingsPath, bool minimized, bool includeSettings)
    {
        if (!Path.IsPathRooted(executable)) throw new ArgumentException("Путь к программе автозапуска должен быть полным.");
        var args = Arguments(settingsPath, minimized, includeSettings);
        return "[Desktop Entry]\n" +
            "Type=Application\n" +
            "Version=1.0\n" +
            "Name=БазоНавигатор\n" +
            "Comment=Запуск информационных баз 1С\n" +
            "Exec=" + ShortcutRequest.DesktopExec(executable, args) + "\n" +
            "Terminal=false\n" +
            "NoDisplay=true\n" +
            "StartupNotify=false\n" +
            OwnerLine + "\n";
    }

    /// <summary><c>$XDG_CONFIG_HOME</c> when set and absolute, otherwise <c>$HOME/.config</c>. The same rule as
    /// <see cref="DesktopEntry.DataHome"/>, for the autostart file.</summary>
    internal static string LinuxConfigHome(Func<string, string?> variable)
    {
        var xdg = variable("XDG_CONFIG_HOME");
        if (!string.IsNullOrEmpty(xdg) && Path.IsPathRooted(xdg)) return xdg;
        var home = variable("HOME");
        if (string.IsNullOrEmpty(home) || !Path.IsPathRooted(home))
            throw new InvalidOperationException("Не найден домашний каталог пользователя (HOME).");
        return Path.Combine(home, ".config");
    }

    /// <summary>
    /// True when a Run value points to another copy of this program: its file name is <see cref="ProgramFileName"/>.
    /// Such a copy may have been moved or updated, so the entry is treated as ours and may be rewritten or removed;
    /// anything else is foreign and stays untouched.
    /// </summary>
    internal static bool LooksLikeOwnExecutable(string command)
    {
        var path = ExecutableOf(command);
        if (path is null) return false;
        // The Run value is always a Windows path, but this check is also used by tests on another OS: split both separators.
        var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        return string.Equals(name, ProgramFileName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The executable of a Run command: the quoted first part, else the part before the first space. Null for
    /// an empty command or an unclosed quote.</summary>
    internal static string? ExecutableOf(string command)
    {
        command = command.Trim();
        if (command.Length == 0) return null;
        if (command[0] == '"')
        {
            var end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : null;
        }
        var space = command.IndexOfAny([' ', '\t']);
        return space < 0 ? command : command[..space];
    }

    internal static bool SamePath(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string WindowsArgument(string argument) =>
        argument.Length > 0 && argument.Any(x => x is ' ' or '\t' or '"') ? ShortcutRequest.WindowsQuote(argument) : argument;
}
