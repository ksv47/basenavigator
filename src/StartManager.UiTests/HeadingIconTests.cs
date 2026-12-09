using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace StartManager.UiTests;

// Every dialog heading keeps the program's icon of the original (returned to all dialogs on the user's request 09.12).
public sealed class HeadingIconTests
{
    [AvaloniaFact]
    public void DialogHeadingShowsTheProgramIconScaledWithTheFont()
    {
        foreach (var (size, expected) in new[] { (13d, 32d), (22d, 54d) })
        {
            var heading = BackupDialogs.Heading("Обновление БазоНавигатора", "вторая строка пояснения", size);
            var window = new Window { Content = heading, Width = 760, Height = 200 };
            window.Show();
            Headless.Pump(() => window.IsVisible && heading.Bounds.Width > 0);
            var icon = heading.GetVisualDescendants().OfType<Control>().FirstOrDefault(x =>
                (x is Image || x is Viewbox) && Math.Abs(x.Bounds.Width - expected) < 0.6 && Math.Abs(x.Bounds.Height - expected) < 0.6);
            Assert.NotNull(icon);
            Assert.Equal("Значок программы", AutomationProperties.GetName(icon!));
            var caption = heading.GetVisualDescendants().OfType<TextBlock>().First(x => x.Classes.Contains("heading"));
            var iconRect = Layout.InWindow(icon!, window);
            var textRect = Layout.InWindow(caption, window);
            Assert.True(iconRect.Right <= textRect.Left + 0.5, $"the icon overlaps the title at {size}: {iconRect} vs {textRect}");
            Assert.True(iconRect.Left >= -0.5 && iconRect.Right <= window.ClientSize.Width + 0.5,
                $"the icon leaves the window at {size}: {iconRect}");
            window.Close();
        }
    }
}
