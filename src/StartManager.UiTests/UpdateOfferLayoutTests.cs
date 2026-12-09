using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// The offer window of step 3e is fixed and sized to its content: on a short working area FitToScreen caps it by MaxHeight,
// and the body must scroll while the buttons stay inside, also when the download row is shown (audit P3 of 09.12).
public sealed class UpdateOfferLayoutTests
{
    [AvaloniaFact]
    public void OfferBodyScrollsAndButtonsStayInsideWhenTheHeightIsCapped()
    {
        foreach (var font22 in new[] { false, true })
        {
            using var temp = new TempProfile(font22: font22);
            var window = new MainWindow(temp.SettingsPath);
            window.Show();
            Headless.Pump(() => !Headless.Field<bool>(window, "reading"));

            Headless.SetField(window, "offeredRelease", new ReleaseInfo(new Version(9, 9, 9, 9), "v9.9.9.9",
                "Изменения выпуска 9.9.9.9:\n- первая строка описания.\n- вторая строка описания.", null));
            Headless.SetField(window, "offeredRepository", "example/nonexistent-offer-check");
            window.GetType().GetMethod("ShowUpdateOffer", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(window, [false]);

            Headless.Pump(() => window.OwnedWindows.Count > 0);
            var dialog = window.OwnedWindows[0];
            Headless.Pump(() => dialog.IsVisible && dialog.Bounds.Height > 0 && dialog.Bounds.Width > 0);

            // What a short working area makes of a content-sized window: FitToScreen caps it by MaxHeight. The test takes the
            // window at a capped height instead — its own MaxHeight is reset by FitOnScreenChanges on every size change.
            dialog.SizeToContent = SizeToContent.Manual;
            dialog.Height = 320;
            Headless.Pump(() => Math.Abs(dialog.Bounds.Height - 320) < 1);

            var notes = dialog.GetVisualDescendants().OfType<TextBox>()
                .First(x => AutomationProperties.GetName(x) == "Описание выпуска");
            var scroll = notes.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault();
            Assert.NotNull(scroll);
            Assert.True(scroll!.Extent.Height > scroll.Viewport.Height + 1,
                $"font 22: {font22}: the body does not scroll: extent {scroll.Extent} viewport {scroll.Viewport}");
            Assert.True(notes.IsVisible, "the notes field became invisible instead of scrolling");

            // The download row makes the body taller while the window stays capped: the buttons must stay in place.
            var body = Assert.IsType<StackPanel>(scroll.Content);
            var progress = body.Children.OfType<StackPanel>().Last();
            progress.IsVisible = true;
            progress.Children.OfType<TextBlock>().First().Text = "Загрузка обновления…";
            Headless.Pump(() => dialog.Bounds.Height <= 321);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height + 1, "the taller body does not scroll");
            AssertInside(dialog, "Напомнить позже", font22);
            AssertInside(dialog, "Загрузить", font22);

            dialog.Close();
            Headless.Pump(() => window.OwnedWindows.Count == 0);
            window.Close();
        }
    }

    private static void AssertInside(Window dialog, string caption, bool font22)
    {
        var button = dialog.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == caption);
        var rect = Layout.InWindow(button, dialog);
        Assert.True(rect.Bottom <= dialog.ClientSize.Height + 0.5,
            $"«{caption}» is outside the capped window (font 22: {font22}): {rect} vs {dialog.ClientSize}");
    }
}
