using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

public sealed class DialogLayoutTests
{
    [AvaloniaFact]
    public void SettingsWindowFooterStaysInsideClientAreaAtFont22()
    {
        using var temp = new TempProfile(font22: true);
        var library = new LibraryStore(temp.SettingsPath).Load();
        var window = new SettingsWindow(
            library,
            temp.SettingsPath,
            "general",
            (_, _, _) => Task.FromResult<(Library Library, V8iStore? Source)>((library, null)),
            (saved, _, _) => Task.FromResult<(Library Library, string? Warning)>((saved, null)));
        window.Show();
        Headless.Pump(() => window.IsVisible);

        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        Headless.Pump(() => window.Bounds.Width > 0 && window.Bounds.Height > 0);
        Assert.InRange(window.Bounds.Width, window.MinWidth - 1, window.MinWidth + 1);
        Assert.InRange(window.Bounds.Height, window.MinHeight - 1, window.MinHeight + 1);

        var footer = Headless.Field<List<Button>>(window, "footerButtons");
        Assert.NotEmpty(footer);
        foreach (var button in footer.Where(x => x.IsVisible))
        {
            var rect = Layout.InWindow(button, window);
            Assert.True(rect.Left >= -0.5 && rect.Right <= window.ClientSize.Width + 0.5,
                $"settings footer button is clipped horizontally: {rect} vs {window.ClientSize}");
            Assert.True(rect.Top >= -0.5 && rect.Bottom <= window.ClientSize.Height + 0.5,
                $"settings footer button is clipped vertically: {rect} vs {window.ClientSize}");
        }

        window.Close();
    }
}
