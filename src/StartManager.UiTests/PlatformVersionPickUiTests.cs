using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

/// <summary>Issue #6: the original's vstV8ListColumnDblClick — a double click in the «Платформа» column is «Назначить
/// версию» for the row (a base, or a group with its bases), not the double click action of the row (a start of the base).</summary>
public sealed class PlatformVersionPickUiTests
{
    private static void WriteList(string path) =>
        File.WriteAllText(path,
            "[Nordwind]\nID=11111111-1111-1111-1111-111111111111\nConnect=File=\"D:\\\\Bases\\\\Nordwind\";\n" +
            "[Южный]\nID=22222222-2222-2222-2222-222222222222\nFolder=Отдел\nConnect=File=\"D:\\\\Bases\\\\South\";\n",
            new UTF8Encoding(false));

    private static MainWindow Open(TempProfile temp, Action<LibraryStore>? prepare = null)
    {
        WriteList(temp.ListPath);
        if (prepare is not null) prepare(new LibraryStore(temp.SettingsPath));
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        return window;
    }

    private static ListBoxItem Row(MainWindow window, string prefix)
    {
        var list = Headless.Field<ListBox>(window, "bases");
        list.UpdateLayout();
        return list.GetRealizedContainers().OfType<ListBoxItem>()
            .First(x => (x.Content?.ToString() ?? "").StartsWith(prefix, StringComparison.Ordinal));
    }

    private static Grid VersionCell(ListBoxItem row) =>
        row.GetVisualDescendants().OfType<Grid>()
            .First(x => (AutomationProperties.GetHelpText(x) ?? "").StartsWith("Двойной щелчок — назначить версию", StringComparison.Ordinal));

    private static void DoubleClick(MainWindow window, Control target)
    {
        window.UpdateLayout();
        // A large interface font widens the columns and the right panel: the cell may be outside the list viewport,
        // which scrolls horizontally (platform font metrics differ). Scroll it into view first, as a user would.
        target.BringIntoView();
        window.UpdateLayout();
        var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window);
        Assert.NotNull(point);
        Assert.True(point!.Value.X >= 0 && point.Value.X <= window.ClientSize.Width && point.Value.Y >= 0 && point.Value.Y <= window.ClientSize.Height,
            $"the cell center {point.Value} is outside the window client {window.ClientSize}; cell bounds {target.Bounds}");
        window.MouseDown(point!.Value, MouseButton.Left); window.MouseUp(point.Value, MouseButton.Left);
        window.MouseDown(point.Value, MouseButton.Left); window.MouseUp(point.Value, MouseButton.Left);
    }

    [AvaloniaFact]
    public void ADoubleClickOnTheVersionOfABaseOpensTheChoiceAndDoesNotStartIt()
    {
        using var temp = new TempProfile();
        var window = Open(temp);
        try
        {
            var before = File.ReadAllText(temp.ListPath);
            DoubleClick(window, VersionCell(Row(window, "Nordwind")));
            Headless.Pump(() => window.OwnedWindows.Count > 0);
            var dialog = Assert.Single(window.OwnedWindows);
            Assert.Equal("Выбор версии платформы", dialog.Title);
            // As the original: the caption is the window's title, with no repeated heading above the filters.
            Assert.DoesNotContain(dialog.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "Выбор версии платформы" || x.Text == "Nordwind");
            Assert.DoesNotContain("Ошибка запуска", Headless.Field<TextBlock>(window, "status").Text ?? "");
            Assert.Equal(before, File.ReadAllText(temp.ListPath));

            // «Отмена»: the list is not written and the base was not started.
            dialog.Close(null);
            Headless.Pump(() => window.OwnedWindows.Count == 0);
            Assert.Equal(before, File.ReadAllText(temp.ListPath));
            Assert.Empty(new ActivityStore(temp.SettingsPath).Load().History);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ADoubleClickOnTheVersionOfAGroupChoosesForTheGroup()
    {
        using var temp = new TempProfile();
        var window = Open(temp);
        try
        {
            DoubleClick(window, VersionCell(Row(window, "Отдел")));
            Headless.Pump(() => window.OwnedWindows.Count > 0);
            var dialog = Assert.Single(window.OwnedWindows);
            Assert.Equal("Выбор версии платформы", dialog.Title);
            Assert.DoesNotContain(dialog.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "Выбор версии платформы" || x.Text == "Отдел");
            dialog.Close(null);
            Headless.Pump(() => window.OwnedWindows.Count == 0);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ADoubleClickOnTheNameStillStartsTheBase()
    {
        using var temp = new TempProfile();
        // A client that is not there stops the start before any process: the test never runs a real 1C.
        var window = Open(temp, store => store.Save(store.Load() with { Executable = Path.Combine(temp.Root, "1cv8.exe") }));
        try
        {
            var name = Row(window, "Nordwind").GetVisualDescendants().OfType<TextBlock>().First(x => x.Text == "Nordwind");
            DoubleClick(window, name);
            Headless.Pump(() => window.OwnedWindows.Count > 0);
            var dialog = Assert.Single(window.OwnedWindows);
            Assert.Equal("Ошибка запуска", dialog.Title);
            Assert.Contains("Клиент 1С не найден", Headless.Field<TextBlock>(window, "status").Text);
            dialog.Close();
            Headless.Pump(() => window.OwnedWindows.Count == 0);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void TheChoiceWindowMatchesTheOriginalOuterSizeAndKeepsItsControlsInsideAtBothFonts()
    {
        foreach (var font22 in new[] { false, true })
        {
            using var temp = new TempProfile(font22);
            var window = Open(temp);
            try
            {
                DoubleClick(window, VersionCell(Row(window, "Nordwind")));
                Headless.Pump(() => window.OwnedWindows.Count > 0);
                var dialog = Assert.Single(window.OwnedWindows);
                Headless.Pump(() => dialog.Bounds.Width > 0 && dialog.GetVisualDescendants().OfType<TreeView>().Any(x => x.Bounds.Height > 0));
                // 298 x 375 Avalonia client + the visible frame's 2 x 32 = the original's 300 x 407 at 100 % scaling;
                // at a larger dialog font the whole original frame is scaled, not only its client.
                var scale = UiTypography.DialogScale(font22 ? 22 : 13);
                Assert.InRange(dialog.Bounds.Width, Math.Round(300 * scale) - 2 - 1, Math.Round(300 * scale) - 2 + 1);
                Assert.InRange(dialog.Bounds.Height, Math.Round(407 * scale) - 32 - 1, Math.Round(407 * scale) - 32 + 1);

                var buttons = dialog.GetVisualDescendants().OfType<Button>()
                    .Where(x => x.IsVisible && AutomationProperties.GetName(x) is "Применить" or "Отмена").ToList();
                Assert.Equal(2, buttons.Count);
                foreach (var button in buttons)
                {
                    var rect = Layout.InWindow(button, dialog);
                    Assert.True(rect.Width > 0 && rect.Height > 0 && rect.Left >= -0.5 && rect.Right <= dialog.ClientSize.Width + 0.5
                        && rect.Top >= -0.5 && rect.Bottom <= dialog.ClientSize.Height + 0.5,
                        $"button «{AutomationProperties.GetName(button)}» is clipped at font22={font22}: {rect} in {dialog.ClientSize}");
                }
                var tree = dialog.GetVisualDescendants().OfType<TreeView>().Single();
                var treeRect = Layout.InWindow(tree, dialog);
                Assert.True(treeRect.Height >= 100 && treeRect.Width > 0 && treeRect.Left >= -0.5 && treeRect.Right <= dialog.ClientSize.Width + 0.5
                    && treeRect.Top >= -0.5 && treeRect.Bottom <= dialog.ClientSize.Height + 0.5,
                    $"the version tree is clipped or collapsed at font22={font22}: {treeRect} in {dialog.ClientSize}");
                dialog.Close(null);
                Headless.Pump(() => window.OwnedWindows.Count == 0);
            }
            finally { window.Close(); }
        }
    }
}
