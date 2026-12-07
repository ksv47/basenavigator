using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace StartManager.UiTests;

internal static class Layout
{
    public static ScrollViewer RightPanel(Window window) =>
        window.GetVisualDescendants().OfType<ScrollViewer>()
            .FirstOrDefault(x => Grid.GetColumn(x) == 1 && x.Content is DockPanel)
        ?? throw new InvalidOperationException("right launch panel not found");

    public static Rect InWindow(Visual visual, Window window)
    {
        var origin = visual.TranslatePoint(new Point(0, 0), window);
        return origin is { } point ? new Rect(point, visual.Bounds.Size) : default;
    }

    public static Button? LaunchButton(Window window, string prefix) =>
        window.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
            (AutomationProperties.GetName(button) ?? button.Content?.ToString() ?? "")
                .StartsWith(prefix, StringComparison.Ordinal));

    public static IReadOnlyList<Button> VisibleButtons(Window window) =>
        window.GetVisualDescendants().OfType<Button>().Where(x => x.IsVisible).ToList();
}
