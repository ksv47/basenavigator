using System.IO.Compression;

namespace StartManager.Core;

/// <summary>What loading a .v8i or .v8sx list into the open list would add: the result, the new bases and groups,
/// skipped duplicates and records with errors from the file.</summary>
public sealed record ListFileImportPreview(Library Result, IReadOnlyList<BaseEntry> Added, int Duplicates,
    IReadOnlyList<string> AddedGroups, IReadOnlyList<string> Warnings, int SourceBases);

/// <summary>«Загрузить список информационных баз из файла»: bases and groups of another .v8i or .v8sx list are added
/// to the open list. The chosen file is only read; existing bases, their IDs and unknown fields of the open list stay.</summary>
public static class ListImport
{
    /// <summary>The bytes of the list in the chosen file: a .v8i as is, or ibases.v8i of a .v8sx snapshot, with the same
    /// limits as the import from StartManager (16 MB, one ibases.v8i, at most 16 entries).</summary>
    public static byte[] ReadFile(string path)
    {
        var extension = Path.GetExtension(path);
        if (!extension.Equals(".v8i", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".v8sx", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Выберите список .v8i или снимок .v8sx.");
        byte[] bytes;
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            bytes = ReadLimited(file);
        if (extension.Equals(".v8i", StringComparison.OrdinalIgnoreCase)) return bytes;
        try
        {
            using var stream = new MemoryStream(bytes);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            if (archive.Entries.Count > 16) throw new InvalidDataException("В снимке слишком много файлов.");
            var candidates = archive.Entries.Where(x => x.FullName.Equals("ibases.v8i", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (candidates.Length != 1) throw new InvalidDataException("Снимок должен содержать ровно один ibases.v8i в корне архива.");
            if (candidates[0].Length > LegacyImport.MaximumBytes) throw new InvalidDataException("Список в снимке слишком велик.");
            using var content = candidates[0].Open();
            return ReadLimited(content);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException("Не удалось прочитать снимок .v8sx: архив повреждён, превышает ограничения или не содержит единственный корневой ibases.v8i.", ex);
        }
    }

    private static byte[] ReadLimited(Stream stream)
    {
        using var output = new MemoryStream();
        var buffer = new byte[81920]; int count;
        while ((count = stream.Read(buffer)) != 0)
        {
            if (output.Length + count > LegacyImport.MaximumBytes) throw new InvalidDataException("Файл списка больше 16 МБ.");
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    /// <summary>Merges the list text into <paramref name="current"/>: a base whose connection is already there is skipped
    /// (counted in <see cref="ListFileImportPreview.Duplicates"/>), a new base gets a new ID and keeps its record fields,
    /// missing groups are added. Rejects content without any section and duplicate IDs in the source.</summary>
    public static ListFileImportPreview Preview(Library current, byte[] content)
    {
        // Read in memory: no copy of the source is written (a list may hold ProxyPassword= of another record).
        var incoming = V8iStore.Read(content, out var warnings);
        if (incoming.Bases.Count == 0 && incoming.Groups.Count == 0 && warnings.Count == 0)
            throw new InvalidDataException("В выбранном файле нет списка информационных баз.");
        var entries = current.Bases.ToList();
        var added = new List<BaseEntry>();
        var duplicates = 0;
        foreach (var candidate in incoming.Bases)
        {
            if (entries.Any(x => LegacyImport.SameConnection(x, candidate))) { duplicates++; continue; }
            // A fresh ID: an ID of another list may already belong to a different base of the open list.
            var entry = candidate with { Id = Guid.NewGuid() };
            entry.Validate();
            entries.Add(entry); added.Add(entry);
        }
        var importedGroups = Groups.All(new Library { Bases = added, Groups = incoming.Groups });
        var currentGroups = Groups.All(current);
        var newGroups = importedGroups.Except(currentGroups, StringComparer.OrdinalIgnoreCase).ToList();
        var result = current with { Bases = entries, Groups = currentGroups.Concat(newGroups).ToList() };
        LibraryStore.Validate(result);
        return new(result, added, duplicates, newGroups, warnings, incoming.Bases.Count);
    }
}
