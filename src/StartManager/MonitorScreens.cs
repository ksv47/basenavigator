using Avalonia.Controls;
using Avalonia.Platform;
using StartManager.Core;

namespace StartManager;

/// <summary>The screens of the platform as profile values: the same description is used by the settings page and by the
/// placing of the main window, so a saved choice is compared with the screens the same way in both places.</summary>
internal static class MonitorScreens
{
    public static IReadOnlyList<MonitorChoice> All(Screens? screens) =>
        screens?.All.Select(Describe).ToArray() ?? [];

    public static MonitorChoice Describe(Screen screen) => new()
    {
        Name = screen.DisplayName ?? "",
        X = screen.Bounds.X,
        Y = screen.Bounds.Y,
        Width = screen.Bounds.Width,
        Height = screen.Bounds.Height,
    };

    /// <summary>«Монитор 1 (2560×1440)»: the number is the order of the platform's list, the size tells two equal screens apart.</summary>
    public static string Label(MonitorChoice monitor, int index) =>
        $"Монитор {index + 1} ({monitor.Width}×{monitor.Height})";
}
