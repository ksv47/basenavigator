using System.Diagnostics;
using Microsoft.Win32;

namespace StartManager.Core;

/// <summary>A platform's COM connector (comcntr.dll) that can be re-registered.</summary>
public sealed record ComComponent(Version Version, PlatformArchitecture Architecture, string Path)
{
    public string Bits => Architecture switch { PlatformArchitecture.X86 => "x86", PlatformArchitecture.X64 => "x64", PlatformArchitecture.Arm64 => "ARM64", _ => "" };
    public string Title => Bits.Length > 0 ? $"{Version} ({Bits})" : Version.ToString();
    public string Label => $"{Title} · {Path}";
}

/// <summary>The original's «Перерегистрация COM класса» (actCOMReinit, FormV8MSCServer mode 2): the comcntr.dll files of
/// installed 1C platforms and calling regsvr32 for the chosen one with administrator rights.</summary>
public static class ComRegistration
{
    private static readonly string[] RegisteredKeys =
    [
        @"SOFTWARE\Classes\TypeLib\{98AC3B5B-5323-418F-8F07-E32F231D2393}\1.0\0\win32",
        @"SOFTWARE\Classes\TypeLib\{98AC3B5B-5323-418F-8F07-E32F231D2393}\1.0\0\win64",
        @"SOFTWARE\Classes\TypeLib\{2EC2A380-9200-4067-AE35-A6586D1B2888}\1.0\0\win32",
        @"SOFTWARE\Classes\TypeLib\{2EC2A380-9200-4067-AE35-A6586D1B2888}\1.0\0\win64"
    ];

    /// <summary>The existing comcntr.dll of each installed platform (the bin folder of its client), newest version first.</summary>
    public static IReadOnlyList<ComComponent> Components(IEnumerable<PlatformInstallation>? installations = null)
    {
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var result = new List<ComComponent>();
        foreach (var item in installations ?? PlatformCatalog.Scan().Installations)
        {
            string? folder;
            try { folder = Path.GetDirectoryName(item.Executable); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { continue; }
            if (string.IsNullOrEmpty(folder)) continue;
            var dll = Path.Combine(folder, "comcntr.dll");
            if (!File.Exists(dll) || !seen.Add(dll)) continue;
            result.Add(new(item.Version, item.Architecture, dll));
        }
        return [.. result.OrderByDescending(x => x.Version).ThenBy(x => x.Architecture).ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>regsvr32 of the component's bitness: SysWOW64 for a 32-bit dll on a 64-bit Windows, System32 otherwise.</summary>
    public static string Regsvr32Path(PlatformArchitecture architecture)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Перерегистрация COM-класса доступна только в Windows.");
        var folder = architecture == PlatformArchitecture.X86 && Environment.Is64BitOperatingSystem
            ? Environment.GetFolderPath(Environment.SpecialFolder.SystemX86)
            : Environment.GetFolderPath(Environment.SpecialFolder.System);
        return Path.Combine(folder, "regsvr32.exe");
    }

    /// <summary>regsvr32 for all users: /s registers silently and runas asks for administrator rights when needed.</summary>
    public static ProcessStartInfo ReRegister(ComComponent component)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Перерегистрация COM-класса доступна только в Windows.");
        if (!File.Exists(component.Path))
            throw new FileNotFoundException("Файл COM-класса не найден: " + component.Path, component.Path);
        var regsvr32 = Regsvr32Path(component.Architecture);
        if (!File.Exists(regsvr32))
            throw new FileNotFoundException("Системная утилита regsvr32.exe не найдена.", regsvr32);
        var start = new ProcessStartInfo(regsvr32) { UseShellExecute = true, Verb = "runas" };
        start.ArgumentList.Add("/s");
        start.ArgumentList.Add(component.Path);
        return start;
    }

    /// <summary>The comcntr.dll path currently named by the 1C COM type libraries of the registry, if readable.</summary>
    public static IReadOnlyList<string> RegisteredLibraries()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var result = new List<string>();
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var root = RegistryKey.OpenBaseKey(hive, view);
                    foreach (var keyPath in RegisteredKeys)
                    {
                        using var key = root.OpenSubKey(keyPath);
                        if (key?.GetValue(null) is string path && path.Length > 0) result.Add(path);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
        return [.. result.Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
