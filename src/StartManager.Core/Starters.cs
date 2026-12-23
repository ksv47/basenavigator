using System.Diagnostics;

namespace StartManager.Core;

/// <summary>A starter of 1C: <see cref="Executable"/> is common/1cestart of an installation, or, where the installation has none,
/// its 1cv8s or 1cv8 (as the original falls back). <see cref="Newest"/> is the newest version it serves.</summary>
public sealed record PlatformStarter(string Executable, PlatformArchitecture Architecture, Version Newest)
{
    public bool Common => Path.GetFileNameWithoutExtension(Executable).Equals("1cestart", StringComparison.OrdinalIgnoreCase);
    public string Family => $"{Newest.Major}.{Newest.Minor}";
    private string ArchitectureSuffix => Architecture == PlatformArchitecture.X64 ? " (x64)" : Architecture == PlatformArchitecture.Arm64 ? " (ARM64)" : "";

    /// <summary>The caption of the ▾ menu, as the original's items: the platform family and architecture, without a build.</summary>
    public string MenuLabel => $"1С:Предприятие {Family}{ArchitectureSuffix}";

    public override string ToString() => $"1С:Предприятие {Family}{ArchitectureSuffix}" +
        $" · {Newest}" + (Common ? "" : " · " + Path.GetFileName(Executable));
}

/// <summary>
/// The original's «1С:Стартер» (ButRunStarter, V8RunStarter): the standard window of 1C with its own list of bases. It is started
/// without any argument and nothing is recorded. The starter lies in the folder common next to the version folders
/// (C:\Program Files\1cv8\common\1cestart.exe, /opt/1cv8/common/1cestart); an installation without one gives its 1cv8s, then 1cv8.
/// </summary>
public static class Starters
{
    private static string Name(string client) => OperatingSystem.IsWindows() ? client + ".exe" : client;

    private static bool IsCommon(string executable) =>
        Path.GetFileNameWithoutExtension(executable).Equals("1cestart", StringComparison.OrdinalIgnoreCase);

    /// <summary>The interactive launcher of the version folder itself (1cv8s, else 1cv8), without the root's common starter.</summary>
    private static string? Own(string? executable)
    {
        if (string.IsNullOrWhiteSpace(executable) || !Path.IsPathFullyQualified(executable)) return null;
        var own = Path.GetDirectoryName(executable)!;
        foreach (var client in new[] { "1cv8s", "1cv8" })
            if (Path.Combine(own, Name(client)) is var path && File.Exists(path)) return path;
        return null;
    }

    /// <summary>The starter of an installation by the path of its client, or null when there is none.</summary>
    public static string? For(string executable)
    {
        if (string.IsNullOrWhiteSpace(executable) || !Path.IsPathFullyQualified(executable)) return null;
        var own = Path.GetDirectoryName(executable)!;
        // Only the layout of an installation of 1C owns the folder common: <root>\<version>\bin\1cv8.exe on Windows,
        // <root>/<x86_64|i386|aarch64>/<version>/1cv8 on Linux. A client elsewhere never takes a common folder of another tree.
        if (InstallationRoot(own) is { } root && Path.Combine(root, "common", Name("1cestart")) is var common && File.Exists(common)) return common;
        return Own(executable);
    }

    private static bool IsVersion(string? name) => name is not null && Version.TryParse(name, out var version) && version.Major == 8;

    private static string? InstallationRoot(string clientFolder)
    {
        var name = Path.GetFileName(clientFolder);
        var parent = Path.GetDirectoryName(clientFolder);
        if (parent is null) return null;
        if (OperatingSystem.IsWindows())
            return name.Equals("bin", StringComparison.OrdinalIgnoreCase) && IsVersion(Path.GetFileName(parent)) ? Path.GetDirectoryName(parent) : null;
        return IsVersion(name) && Path.GetFileName(parent) is "x86_64" or "i386" or "aarch64" ? Path.GetDirectoryName(parent) : null;
    }

    private static string? RootOf(string executable)
    {
        var folder = Path.GetDirectoryName(executable);
        return folder is null ? null : InstallationRoot(folder);
    }

    private static string FamilyOf(Version version) => $"{version.Major}.{version.Minor}";

    // 1C's common 1cestart may choose any installation of its family and architecture on the machine, not only
    // the root it lies in. With the same pair installed in another root, only the installation's own launcher
    // unambiguously belongs to the selected tree (real 8.5.4 x64: common C chose the thin client in F).
    private static bool HasAnotherRootWithSamePair(PlatformInstallation installation, IReadOnlyCollection<PlatformInstallation> all)
    {
        if (RootOf(installation.Executable) is not { } root) return false;
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return all.Any(other =>
            other.Architecture == installation.Architecture &&
            other.Version.Major == installation.Version.Major &&
            other.Version.Minor == installation.Version.Minor &&
            RootOf(other.Executable) is { } otherRoot && !comparer.Equals(otherRoot, root));
    }

    private static string? EffectiveStarter(PlatformInstallation installation, IReadOnlyCollection<PlatformInstallation> all)
    {
        var via = For(installation.Executable);
        if (via is null || !IsCommon(via)) return via;
        return HasAnotherRootWithSamePair(installation, all) ? Own(installation.Executable) ?? via : via;
    }

    // The root's common starter is still owned by its newest pair (as in the original), even when another root
    // sharing the pair makes that pair take its own launcher. Owners are therefore computed from For, not from Find.
    private static Dictionary<string, (string Family, PlatformArchitecture Architecture)> CommonOwners(
        IReadOnlyCollection<PlatformInstallation> all, StringComparer comparer)
    {
        return all
            .Select(installation => (Installation: installation, Via: For(installation.Executable)))
            .Where(x => x.Via is not null && IsCommon(x.Via))
            .GroupBy(x => Path.GetFullPath(x.Via!), comparer)
            .ToDictionary(group => group.Key, group =>
            {
                var newest = group.OrderByDescending(x => x.Installation.Version)
                    .ThenBy(x => x.Installation.Architecture != PlatformArchitecture.X64)
                    .ThenBy(x => x.Installation.Thin)
                    .ThenBy(x => x.Installation.Executable, comparer).First().Installation;
                return (FamilyOf(newest.Version), newest.Architecture);
            }, comparer);
    }

    /// <summary>The starters of the installations, one per effective launcher file, the newest version first.
    /// An installation whose family and architecture are also installed in another root takes its own launcher
    /// instead of the root's shared common starter, when it has one.</summary>
    public static IReadOnlyList<PlatformStarter> Find(IEnumerable<PlatformInstallation> installations)
    {
        var all = installations as IReadOnlyCollection<PlatformInstallation> ?? installations.ToList();
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return [.. all
            .Select(x => (Installation: x, Starter: EffectiveStarter(x, all)))
            .Where(x => x.Starter is not null)
            .GroupBy(x => Path.GetFullPath(x.Starter!), comparer)
            .Select(group =>
            {
                // The newest version; of equal ones x64, then a full installation before a thin-only one, as the list prefers.
                var newest = group.OrderByDescending(x => x.Installation.Version)
                    .ThenBy(x => x.Installation.Architecture != PlatformArchitecture.X64)
                    .ThenBy(x => x.Installation.Thin)
                    .ThenBy(x => x.Installation.Executable, comparer).First().Installation;
                return (Starter: new PlatformStarter(group.Key, newest.Architecture, newest.Version), Thin: newest.Thin);
            })
            .OrderByDescending(x => x.Starter.Newest)
            .ThenBy(x => x.Starter.Architecture != PlatformArchitecture.X64)
            .ThenBy(x => x.Thin)
            .ThenBy(x => x.Starter.Executable, comparer)
            .Select(x => x.Starter)];
    }

    /// <summary>The ▾ menu: one starter per platform family and architecture, the newest installation of the pair, as the
    /// original's family items offer no choice of a build. A root's common 1cestart is shared by all its versions and
    /// belongs to the root's newest pair (as in <see cref="Find"/>); other families of the same root take their own
    /// 1cv8s or 1cv8, so a newer family installed beside them does not hide a newer build of the family. Falls back to
    /// the common starter where an installation has no own launcher. If another root has the same pair, the pair's
    /// newest installation takes its own launcher rather than the shared common one, which may choose that other root;
    /// of equal versions a full installation comes before a thin-only one, and a standard installation layout before a
    /// client outside it. Newer first; of equal versions x64 first.</summary>
    public static IReadOnlyList<PlatformStarter> Menu(IEnumerable<PlatformInstallation> installations)
    {
        var all = installations as IReadOnlyCollection<PlatformInstallation> ?? installations.ToList();
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var commonOwners = CommonOwners(all, comparer);
        string? Candidate(PlatformInstallation installation)
        {
            var via = For(installation.Executable);
            if (via is null || !IsCommon(via)) return via;
            var own = Own(installation.Executable);
            if (own is not null && HasAnotherRootWithSamePair(installation, all)) return own;
            return commonOwners.TryGetValue(Path.GetFullPath(via), out var owner) &&
                owner.Family == FamilyOf(installation.Version) && owner.Architecture == installation.Architecture
                ? via
                : own ?? via;
        }
        return [.. all
            .Select(installation => (Installation: installation, Starter: Candidate(installation)))
            .Where(x => x.Starter is not null)
            .GroupBy(x => (Family: FamilyOf(x.Installation.Version), x.Installation.Architecture))
            .Select(group => group.OrderByDescending(x => x.Installation.Version)
                .ThenBy(x => x.Installation.Thin)
                .ThenBy(x => RootOf(x.Installation.Executable) is null)
                .ThenBy(x => x.Installation.Executable, comparer).First())
            .Select(x => new PlatformStarter(x.Starter!, x.Installation.Architecture, x.Installation.Version))
            .OrderByDescending(x => x.Newest).ThenBy(x => x.Architecture != PlatformArchitecture.X64)
            .ThenBy(x => x.Executable, comparer)];
    }

    /// <summary>The starter for the main button: of the platform the selected base starts with, else the newest one.</summary>
    public static PlatformStarter? Choose(IReadOnlyList<PlatformStarter> starters, string? baseExecutable)
    {
        if (starters.Count == 0) return null;
        if (baseExecutable is not null)
        {
            var comparer = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            // Own first: when another root shares the base's pair, Find contains the installation's own launcher
            // and no longer the root's common one, although For still describes the common preference.
            foreach (var candidate in new[] { Own(baseExecutable), For(baseExecutable) })
            {
                if (candidate is null) continue;
                if (starters.FirstOrDefault(x => string.Equals(x.Executable, Path.GetFullPath(candidate), comparer)) is { } found) return found;
            }
        }
        return starters[0];
    }

    /// <summary>No arguments by default: the starter opens its own list, as in the original. A starter chosen explicitly
    /// in the ▾ menu pins its architecture on Windows with /AppArch: 1C's automatic choice favours x86, whatever the
    /// bitness of the launcher file or the root it lies in (issue #3, 20.12.2026). Linux uses the native bitness only,
    /// and /AppArch names no ARM64 value, so those starters get no argument.</summary>
    public static ProcessStartInfo StartInfo(PlatformStarter starter, bool pinArchitecture = false)
    {
        if (!File.Exists(starter.Executable)) throw new FileNotFoundException($"Стартер 1С не найден: {starter.Executable}. Обновите список платформ.");
        var info = new ProcessStartInfo(starter.Executable) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(starter.Executable)! };
        var architecture = starter.Architecture switch { PlatformArchitecture.X86 => "x86", PlatformArchitecture.X64 => "x86_64", _ => null };
        if (pinArchitecture && OperatingSystem.IsWindows() && architecture is not null)
        {
            info.ArgumentList.Add("/AppArch");
            info.ArgumentList.Add(architecture);
        }
        return info;
    }

    public static void Start(PlatformStarter starter, bool pinArchitecture = false)
    {
        using var process = Process.Start(StartInfo(starter, pinArchitecture));
    }
}
