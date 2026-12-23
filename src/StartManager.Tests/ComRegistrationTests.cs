using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class ComRegistrationTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "bn-comreg-" + Guid.NewGuid().ToString("N"));
    public ComRegistrationTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    private (PlatformInstallation Installation, string Dll) Install(string version, PlatformArchitecture architecture)
    {
        var bin = Path.Combine(folder, version + "-" + architecture, "bin"); Directory.CreateDirectory(bin);
        var client = Path.Combine(bin, OperatingSystem.IsWindows() ? "1cv8.exe" : "1cv8");
        var dll = Path.Combine(bin, "comcntr.dll");
        File.WriteAllText(client, "fixture"); File.WriteAllText(dll, "fixture");
        return (new(client, Version.Parse(version), architecture), dll);
    }

    [Fact]
    public void ListsExistingConnectorLibrariesNewestFirstAndOncePerFolder()
    {
        var old = Install("8.3.20.1000", PlatformArchitecture.X64);
        var current = Install("8.3.27.1989", PlatformArchitecture.X64);
        // The thin client beside the thick one in the same bin is the same COM connector.
        var thin = Install("8.3.27.1989", PlatformArchitecture.X64);
        var thinClient = Path.Combine(Path.GetDirectoryName(thin.Installation.Executable)!, OperatingSystem.IsWindows() ? "1cv8c.exe" : "1cv8c");
        File.WriteAllText(thinClient, "fixture");
        var thinInstallation = thin.Installation with { Executable = thinClient };
        var missing = Path.Combine(folder, "empty", "bin"); Directory.CreateDirectory(missing);
        var withoutDll = new PlatformInstallation(Path.Combine(missing, OperatingSystem.IsWindows() ? "1cv8.exe" : "1cv8"), new Version(8, 3, 30, 1), PlatformArchitecture.X64);
        var x86 = Install("8.3.27.1989", PlatformArchitecture.X86);

        var malformed = new PlatformInstallation("bad\0path", new Version(8, 3, 1, 1), PlatformArchitecture.X64);
        var components = ComRegistration.Components([old.Installation, current.Installation, thinInstallation, withoutDll, x86.Installation, malformed]);
        Assert.Equal(["8.3.27.1989", "8.3.27.1989", "8.3.20.1000"], components.Select(x => x.Version.ToString()));
        Assert.Equal([x86.Dll, current.Dll, old.Dll], components.Select(x => x.Path));
        Assert.Contains("x86", components[0].Title);
        Assert.Contains("x64", components[1].Title);
        Assert.Contains(components[0].Path, components[0].Label);
    }

    [Fact]
    public void ReRegisterUsesRegsvr32SilentlyWithElevationOnWindowsOnly()
    {
        var (installation, dll) = Install("8.3.27.1989", PlatformArchitecture.X64);
        var component = Assert.Single(ComRegistration.Components([installation]));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Throws<PlatformNotSupportedException>(() => ComRegistration.ReRegister(component));
            Assert.Empty(ComRegistration.RegisteredLibraries());
            return;
        }
        var start = ComRegistration.ReRegister(component);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "regsvr32.exe"), start.FileName);
        Assert.True(start.UseShellExecute);
        Assert.Equal("runas", start.Verb);
        Assert.Equal(["/s", dll], start.ArgumentList);
        var (x86Installation, x86Dll) = Install("8.3.27.1989", PlatformArchitecture.X86);
        var x86 = Assert.Single(ComRegistration.Components([x86Installation]));
        var x86Start = ComRegistration.ReRegister(x86);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.Is64BitOperatingSystem ? Environment.SpecialFolder.SystemX86 : Environment.SpecialFolder.System), "regsvr32.exe"), x86Start.FileName);
        Assert.Equal(["/s", x86Dll], x86Start.ArgumentList);
        Assert.True(File.Exists(x86Start.FileName));
        Assert.NotNull(ComRegistration.RegisteredLibraries());
        File.Delete(dll);
        Assert.Throws<FileNotFoundException>(() => ComRegistration.ReRegister(component));
    }
}
