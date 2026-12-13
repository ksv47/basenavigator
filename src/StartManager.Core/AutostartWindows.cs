using System.Security;
using Microsoft.Win32;

namespace StartManager.Core;

/// <summary>
/// The Windows autostart entry: the value <see cref="Autostart.ValueName"/> of the current user's Run key. Only that
/// value is touched; another program's value with the same name is reported and left as it is. The key is opened for
/// every operation and closed at once, so nothing is held between the reads and writes of the settings window.
/// </summary>
internal sealed class AutostartWindows : IAutostartRegistration
{
    internal const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly string runKeyPath;
    private readonly string valueName;

    public AutostartWindows() : this(RunKeyPath) { }

    /// <param name="runKeyPath">A section of <c>HKCU</c>; the tests use a temporary one instead of the real Run key.</param>
    internal AutostartWindows(string runKeyPath, string valueName = Autostart.ValueName)
    {
        if (string.IsNullOrWhiteSpace(runKeyPath)) throw new ArgumentException("Укажите раздел реестра автозапуска.");
        this.runKeyPath = runKeyPath;
        this.valueName = valueName;
    }

    public AutostartStatus Read()
    {
        if (!OperatingSystem.IsWindows())
            return AutostartStatus.Unavailable("Автозапуск в реестре доступен только в Windows.");
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: false);
            return Classify(key is null ? null : key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return AutostartStatus.Error("Не удалось прочитать запись автозапуска: " + LegacyImport.ErrorMessage(ex));
        }
    }

    public AutostartStatus Enable(string executable, string settingsPath, bool minimized)
    {
        if (!OperatingSystem.IsWindows())
            return AutostartStatus.Unavailable("Автозапуск в реестре доступен только в Windows.");
        try
        {
            // The value is read through the same writable key that is used for writing: a foreign or unreadable entry is
            // not overwritten, and the check and the write are not separated by a second open (AUD-04 of 13.12).
            using var key = Registry.CurrentUser.CreateSubKey(runKeyPath, writable: true);
            if (key is null) return AutostartStatus.Error("Не удалось открыть раздел автозапуска для записи.");
            var current = Classify(key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
            if (current.Kind is AutostartKind.Foreign or AutostartKind.Error or AutostartKind.Unavailable) return current;
            var includeSettings = Autostart.IncludeSettings(settingsPath);
            var command = Autostart.Command(executable, settingsPath, minimized, includeSettings);
            key.SetValue(valueName, command, RegistryValueKind.String);
            return AutostartStatus.On(command);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            return AutostartStatus.Error("Не удалось включить автозапуск: " + LegacyImport.ErrorMessage(ex));
        }
    }

    public AutostartStatus Disable()
    {
        if (!OperatingSystem.IsWindows())
            return AutostartStatus.Unavailable("Автозапуск в реестре доступен только в Windows.");
        try
        {
            // The value is checked through the writable key and deleted only when it is ours; a foreign value that
            // appeared or changed meanwhile is left alone (AUD-04 of 13.12).
            using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: true);
            if (key is null) return AutostartStatus.Off();
            var current = Classify(key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
            if (current.Kind is AutostartKind.Foreign or AutostartKind.Error or AutostartKind.Unavailable or AutostartKind.Off)
                return current;
            key.DeleteValue(valueName, throwOnMissingValue: false);
            return AutostartStatus.Off();
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return AutostartStatus.Error("Не удалось выключить автозапуск: " + LegacyImport.ErrorMessage(ex));
        }
    }

    /// <summary>The meaning of a Run value: absent or empty is off, a value of another type or another program is foreign.</summary>
    private AutostartStatus Classify(object? raw)
    {
        if (raw is null) return AutostartStatus.Off();
        if (raw is string empty && empty.Trim().Length == 0) return AutostartStatus.Off();
        if (raw is not string command) return Foreign(raw.ToString());
        return Autostart.LooksLikeOwnExecutable(command) ? AutostartStatus.On(command) : Foreign(command);
    }

    private AutostartStatus Foreign(string? command) => AutostartStatus.Foreign(command,
        "Запись автозапуска с именем «" + valueName + "» сделана не БазоНавигатором. Программа не изменяет и не удаляет её.");
}
