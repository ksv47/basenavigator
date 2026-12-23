using System.Text;

namespace StartManager.Core;

/// <summary>The original's «Список параметров запуска»: the own dictionary of launch keys (v8keys.smc next to the
/// profile). A file of lines Key=Description in UTF-8; a repeated key keeps the first line, a malformed line is skipped.</summary>
public static class LaunchKeysFile
{
    public const string FileName = "v8keys.smc";

    public static string PathOf(string settingsPath) =>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(settingsPath))!, FileName);

    // '=' separates the key from its description in the file, so a key containing it could not be read back.
    public static bool ValidKey(string key) => key.Length >= 2 && key[0] is '/' or '-' && key.Skip(1).All(c => !char.IsWhiteSpace(c) && !char.IsControl(c) && c != '=');
    public static bool ValidDescription(string description) => !description.Any(c => c is '\r' or '\n' or '\0');
}

/// <summary>The file was changed by another window or program after <see cref="LaunchKeysStore.Load"/> or
/// <see cref="ConfigurationReferencesStore.Load"/>; saving would overwrite those changes.</summary>
public sealed class AdminListConflictException(string message) : IOException(message);

/// <summary>Loads and saves v8keys.smc as the profile stores do: <see cref="Load"/> reads the file (a missing file is an
/// empty list, an unreadable one throws), <see cref="Save"/> locks the file, verifies it is still as loaded, replaces the
/// target behind a link, keeps the previous bytes in .bak and validates the keys. Saving the unchanged parsed list does
/// not rewrite the file, so its comments and skipped lines stay.</summary>
public sealed class LaunchKeysStore(string path)
{
    private byte[]? observed;
    private bool loaded;
    private List<LaunchParameters.Parameter> loadedEntries = [];
    public string PathName { get; } = System.IO.Path.GetFullPath(path);

    // Read directly: File.Exists returns false for an access-denied file, which would hide an unreadable list as absent.
    private byte[]? Current()
    {
        try { return File.ReadAllBytes(PathName); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    public IReadOnlyList<LaunchParameters.Parameter> Load()
    {
        var bytes = Current();
        observed = bytes; loaded = true;
        if (bytes is null) { loadedEntries = []; return []; }
        var result = new List<LaunchParameters.Parameter>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in ListsFile.Decode(bytes).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.IndexOf('=') is not (var index and > 0)) continue;
            var key = line[..index].Trim(); var description = line[(index + 1)..].Trim();
            if (!LaunchKeysFile.ValidKey(key) || !keys.Add(key) || !LaunchKeysFile.ValidDescription(description)) continue;
            result.Add(new(key, description, false));
        }
        loadedEntries = [.. result];
        return result;
    }

    public void Save(IReadOnlyList<LaunchParameters.Parameter> entries)
    {
        if (!loaded) throw new InvalidOperationException("Сначала прочитайте список параметров запуска.");
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (!LaunchKeysFile.ValidKey(entry.Key))
                throw new ArgumentException($"Параметр «{entry.Key}» должен начинаться с / или - и не содержать пробелов и знака =.");
            if (!keys.Add(entry.Key)) throw new ArgumentException($"Параметр «{entry.Key}» уже есть в списке.");
            if (!LaunchKeysFile.ValidDescription(entry.Description))
                throw new ArgumentException($"Описание параметра «{entry.Key}» содержит недопустимые символы.");
        }
        var unchanged = loadedEntries.Count == entries.Count &&
            loadedEntries.Zip(entries).All(x => x.First.Key == x.Second.Key && x.First.Description == x.Second.Description);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathName)!);
        using var guard = FilePersistence.Lock(PathName);
        var current = Current();
        if (!Same(current, observed))
            throw new AdminListConflictException("Список параметров запуска изменён другим окном или программой. Закройте окно и откройте заново.");
        // Comments, skipped lines and duplicates are not part of the parsed list: do not drop them without a change.
        if (unchanged) return;
        var text = string.Concat(entries.Select(x => x.Key + "=" + x.Description + "\r\n"));
        byte[] bytes = [.. new UTF8Encoding(true).GetPreamble(), .. new UTF8Encoding(false).GetBytes(text)];
        FilePersistence.Replace(FilePersistence.Target(PathName), bytes, current is null ? null : PathName,
            () => { if (current is not null) FilePersistence.Replace(PathName + ".bak", current, PathName); }, durable: true);
        observed = bytes; loadedEntries = [.. entries.Select(x => new LaunchParameters.Parameter(x.Key, x.Description, false))];
    }

    private static bool Same(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
}

internal static class ListsFile
{
    /// <summary>UTF-8 (with an optional BOM), falling back to Windows-1251 for old files of the original written in the
    /// system ANSI encoding.</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) return new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1251).GetString(bytes);
        }
    }
}

/// <summary>One configuration of the original's «Список конфигураций» (Updates\v8updates.lst): the section ID and the
/// fields of its record (Descr, ConfigName, ConfigRelease, PlatformVer, Country, Link, UseLink).</summary>
public sealed record ConfigurationReference(string Id, string Name, string Configuration, string Release,
    string Platform, string Country, string Link, bool UseLink)
{
    public static bool ValidId(string id) => !string.IsNullOrWhiteSpace(id) && !id.Any(char.IsControl);

    public void Validate()
    {
        if (!ValidId(Id))
            throw new ArgumentException("Идентификатор конфигурации должен быть непустым и не содержать управляющих символов.");
        foreach (var (label, value) in new[] { ("Наименование", Name), ("Конфигурация", Configuration), ("Редакция", Release),
            ("Версия платформы", Platform), ("Страна", Country), ("Ссылка", Link) })
            if (value.Any(c => c is '\r' or '\n' or '\0'))
                throw new ArgumentException($"Поле «{label}» не должно содержать переводы строк.");
    }
}

/// <summary>The original's FormConfigsList: the configurations reference in Updates\v8updates.lst next to the profile.
/// Unknown sections, keys and comment lines of the loaded file are kept when the list is saved; removed entries are
/// dropped and new ones appended. Saving checks that the file is still as loaded, locks it and follows a link.</summary>
public static class ConfigurationReferences
{
    public static string PathOf(string settingsPath) =>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(settingsPath))!, "Updates", "v8updates.lst");
}

public sealed class ConfigurationReferencesStore(string path)
{
    private sealed class Section(string name)
    {
        public string Name = name;
        public List<string> Lines = [];
        public string? Get(string key) => Lines.LastOrDefault(x => KeyOf(x)?.Equals(key, StringComparison.OrdinalIgnoreCase) == true) is { } line
            ? line[(line.IndexOf('=') + 1)..].Trim() : null;
        public void Set(string key, string value)
        {
            var index = Lines.FindLastIndex(x => KeyOf(x)?.Equals(key, StringComparison.OrdinalIgnoreCase) == true);
            if (index >= 0) Lines[index] = key + "=" + value;
            else Lines.Add(key + "=" + value);
        }
        private static string? KeyOf(string line)
        {
            var index = line.IndexOf('=');
            return index > 0 ? line[..index].Trim() : null;
        }
    }

    private List<string> prefix = [];
    private List<Section> sections = [];
    private byte[]? observed;
    private bool loaded;
    public string PathName { get; } = System.IO.Path.GetFullPath(path);

    // Read directly: File.Exists returns false for an access-denied file, which would hide an unreadable list as absent.
    private byte[]? Current()
    {
        try { return File.ReadAllBytes(PathName); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static (List<string> Prefix, List<Section> Sections) Parse(string text)
    {
        var prefix = new List<string>(); var sections = new List<Section>(); Section? current = null;
        foreach (var raw in text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']') && line.Length > 2)
            {
                current = new(line[1..^1]);
                // A repeated section is one record: its lines continue the first one.
                var existing = sections.FirstOrDefault(x => x.Name.Equals(current.Name, StringComparison.OrdinalIgnoreCase));
                if (existing is not null) { current = existing; continue; }
                sections.Add(current);
            }
            else if (current is null) prefix.Add(raw);
            else current.Lines.Add(raw);
        }
        return (prefix, sections);
    }

    private static bool Flag(string? value) => value is "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<ConfigurationReference> Load()
    {
        var bytes = Current();
        observed = bytes; loaded = true;
        if (bytes is null) { prefix = []; sections = []; return []; }
        (prefix, sections) = Parse(ListsFile.Decode(bytes));
        return [.. sections.Select(section => new ConfigurationReference(section.Name,
            section.Get("Descr") ?? "", section.Get("ConfigName") ?? "", section.Get("ConfigRelease") ?? "",
            section.Get("PlatformVer") ?? "", section.Get("Country") ?? "", section.Get("Link") ?? "", Flag(section.Get("UseLink"))))];
    }

    public void Save(IReadOnlyList<ConfigurationReference> entries)
    {
        if (!loaded) throw new InvalidOperationException("Сначала прочитайте список конфигураций.");
        var byId = new Dictionary<string, ConfigurationReference>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            entry.Validate();
            if (!byId.TryAdd(entry.Id, entry)) throw new ArgumentException($"Идентификатор «{entry.Id}» указан дважды.");
        }
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathName)!);
        using var guard = FilePersistence.Lock(PathName);
        var current = Current();
        if (!Same(current, observed))
            throw new AdminListConflictException("Список конфигураций изменён другим окном или программой. Закройте окно и откройте заново.");
        // Build the new sections only after the conflict check, so a refused save leaves the loaded section lines intact.
        var kept = new List<Section>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in sections)
        {
            if (!byId.TryGetValue(section.Name, out var entry)) continue; // a removed record is dropped
            seen.Add(section.Name); Write(section, entry); kept.Add(section);
        }
        foreach (var entry in entries.Where(x => !seen.Contains(x.Id)))
        {
            var section = new Section(entry.Id); Write(section, entry); kept.Add(section);
        }
        var lines = new List<string>();
        lines.AddRange(prefix);
        foreach (var section in kept)
        {
            lines.Add("[" + section.Name + "]");
            lines.AddRange(section.Lines);
        }
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var text = string.Join("\r\n", lines) + (lines.Count > 0 ? "\r\n" : "");
        byte[] bytes = [.. new UTF8Encoding(true).GetPreamble(), .. new UTF8Encoding(false).GetBytes(text)];
        FilePersistence.Replace(FilePersistence.Target(PathName), bytes, current is null ? null : PathName,
            () => { if (current is not null) FilePersistence.Replace(PathName + ".bak", current, PathName); }, durable: true);
        observed = bytes; sections = kept;
    }

    private static void Write(Section section, ConfigurationReference entry)
    {
        section.Set("Descr", entry.Name.Trim());
        section.Set("ConfigName", entry.Configuration.Trim());
        section.Set("ConfigRelease", entry.Release.Trim());
        section.Set("PlatformVer", entry.Platform.Trim());
        section.Set("Country", entry.Country.Trim());
        section.Set("Link", entry.Link.Trim());
        section.Set("UseLink", entry.UseLink ? "1" : "0");
    }

    private static bool Same(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
}
