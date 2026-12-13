using Microsoft.Win32;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class AutostartWindowsTests : IDisposable
{
    private readonly string keyPath = @"Software\BaseNavigator.Tests\" + Guid.NewGuid().ToString("N");

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows()) return;
        try { Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false); } catch { }
    }

    private AutostartWindows Service() => new(keyPath);

    [Fact]
    public void EnableWritesTheRunValueAndDisableRemovesIt()
    {
        if (!OperatingSystem.IsWindows()) return;
        var service = Service();
        Assert.Equal(AutostartKind.Off, service.Read().Kind);

        using (var key = Registry.CurrentUser.CreateSubKey(keyPath)!)
        {
            var enabled = service.Enable(@"C:\Program Files\BaseNavigator\BaseNavigator.exe",
                Path.Combine(Path.GetTempPath(), "bn-profile.json"), minimized: true);
            Assert.Equal(AutostartKind.On, enabled.Kind);
            Assert.True(key.GetValue(Autostart.ValueName) is string value && value.Contains("--autostart") && value.Contains("--minimized"));
        }
        Assert.Equal(AutostartKind.On, service.Read().Kind);
        Assert.Equal(AutostartKind.Off, service.Disable().Kind);
        Assert.Equal(AutostartKind.Off, service.Read().Kind);
    }

    [Fact]
    public void AForeignValueIsReportedAndLeftUntouched()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(keyPath)!;
        key.SetValue(Autostart.ValueName, "\"C:\\Other\\tool.exe\" --start", RegistryValueKind.String);
        var service = Service();

        Assert.Equal(AutostartKind.Foreign, service.Read().Kind);
        Assert.Equal(AutostartKind.Foreign, service.Disable().Kind);
        Assert.Equal("\"C:\\Other\\tool.exe\" --start", key.GetValue(Autostart.ValueName));
        Assert.Equal(AutostartKind.Foreign, service.Enable(@"C:\BaseNavigator.exe", "", false).Kind);
        Assert.Equal("\"C:\\Other\\tool.exe\" --start", key.GetValue(Autostart.ValueName));
    }

    [Fact]
    public void AnotherCopyOfThisProgramIsOurs()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(keyPath)!;
        key.SetValue(Autostart.ValueName, "\"D:\\Old\\BaseNavigator.exe\" --autostart", RegistryValueKind.String);
        var service = Service();
        Assert.Equal(AutostartKind.On, service.Read().Kind);

        Assert.Equal(AutostartKind.On, service.Enable(@"C:\BaseNavigator.exe", Path.Combine(Path.GetTempPath(), "p.json"), false).Kind);
        Assert.StartsWith("\"C:\\BaseNavigator.exe\" --autostart", (string)key.GetValue(Autostart.ValueName)!);
        Assert.Equal(AutostartKind.Off, service.Disable().Kind);
        Assert.Null(key.GetValue(Autostart.ValueName));
    }

    [Fact]
    public void AnEmptyValueMeansOff()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(keyPath)!;
        key.SetValue(Autostart.ValueName, "  ", RegistryValueKind.String);
        Assert.Equal(AutostartKind.Off, Service().Read().Kind);
    }
}
