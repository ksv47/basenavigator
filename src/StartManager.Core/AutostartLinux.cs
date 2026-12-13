using System.Text;

namespace StartManager.Core;

/// <summary>
/// The Linux autostart entry: <c>$XDG_CONFIG_HOME/autostart/basenavigator.desktop</c> (or <c>$HOME/.config/…</c>).
/// Only a regular file with <see cref="Autostart.OwnerKey"/> is ever changed or removed; a foreign file, a link or a
/// non-regular file is reported and left as it is.
/// </summary>
internal sealed class AutostartLinux : IAutostartRegistration
{
    private readonly Func<string, string?> environment;
    private readonly string? configHome;

    public AutostartLinux() : this(Environment.GetEnvironmentVariable) { }

    /// <param name="configHome">Overrides the XDG resolution; the tests use a temporary folder.</param>
    internal AutostartLinux(Func<string, string?> environment, string? configHome = null)
    {
        this.environment = environment;
        this.configHome = configHome;
    }

    /// <summary>The .desktop file of this user; resolution failures are reported by <see cref="Read"/>.</summary>
    internal string EntryPath =>
        Path.Combine(configHome ?? Autostart.LinuxConfigHome(environment), "autostart", Autostart.FileName);

    public AutostartStatus Read()
    {
        try
        {
            var path = EntryPath;
            if (DesktopEntry.FileProblem(path) is { } problem) return AutostartStatus.Error(problem);
            if (!File.Exists(path)) return AutostartStatus.Off();
            if (new FileInfo(path).Length > DesktopEntry.MaxEntrySize)
                return AutostartStatus.Error("Файл автозапуска слишком велик: " + path + ".");
            var text = File.ReadAllText(path, Encoding.UTF8);
            if (DesktopEntry.IsOwn(path)) return AutostartStatus.On(text);
            // A file that carries our marker but is no longer a valid own entry is damaged, not another program's: saying
            // «создан не БазоНавигатором» would hide that the user's own autostart file needs repair (AUD-07 of 13.12).
            if (text.Contains(Autostart.OwnerKey + "=", StringComparison.Ordinal))
                return AutostartStatus.Error("Файл автозапуска " + path +
                    " содержит отметку БазоНавигатора, но повреждён. Программа не изменяет и не удаляет его.");
            return AutostartStatus.Foreign(text,
                "Файл автозапуска " + path + " создан не БазоНавигатором. Программа не изменяет и не удаляет его.");
        }
        catch (InvalidOperationException ex) { return AutostartStatus.Unavailable(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return AutostartStatus.Error("Не удалось прочитать файл автозапуска: " + LegacyImport.ErrorMessage(ex));
        }
    }

    public AutostartStatus Enable(string executable, string settingsPath, bool minimized)
    {
        try
        {
            var path = EntryPath;
            var current = Read();
            if (current.Kind is AutostartKind.Foreign or AutostartKind.Error or AutostartKind.Unavailable) return current;
            if (DesktopEntry.FileProblem(path) is { } problem) return AutostartStatus.Error(problem);
            // The file may have appeared between Read and the write: never overwrite a foreign file (AUD-04 of 13.12).
            if (File.Exists(path) && !DesktopEntry.IsOwn(path))
                return AutostartStatus.Foreign(null,
                    "Файл автозапуска " + path + " создан не БазоНавигатором. Программа не изменяет и не удаляет его.");
            var text = Autostart.LinuxEntry(executable, settingsPath, minimized, Autostart.IncludeSettings(settingsPath));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            FilePersistence.Replace(path, new UTF8Encoding(false).GetBytes(text), permissionsFrom: null);
            return AutostartStatus.On(text);
        }
        catch (InvalidOperationException ex) { return AutostartStatus.Unavailable(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return AutostartStatus.Error("Не удалось включить автозапуск: " + LegacyImport.ErrorMessage(ex));
        }
    }

    public AutostartStatus Disable()
    {
        try
        {
            var path = EntryPath;
            var current = Read();
            if (current.Kind is AutostartKind.Foreign or AutostartKind.Error or AutostartKind.Unavailable or AutostartKind.Off)
                return current;
            if (DesktopEntry.FileProblem(path) is { } problem) return AutostartStatus.Error(problem);
            // The file may have been replaced between the read and the delete: never remove a foreign file.
            if (!DesktopEntry.IsOwn(path)) return AutostartStatus.Foreign(null,
                "Файл автозапуска " + path + " больше не принадлежит БазоНавигатору. Программа не удаляет его.");
            File.Delete(path);
            return AutostartStatus.Off();
        }
        catch (InvalidOperationException ex) { return AutostartStatus.Unavailable(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return AutostartStatus.Error("Не удалось выключить автозапуск: " + LegacyImport.ErrorMessage(ex));
        }
    }
}
