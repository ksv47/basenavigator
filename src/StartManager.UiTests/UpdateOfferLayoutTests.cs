using System.Reflection;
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

// Issue #4: the offer window no longer scrolls its body — the release description scrolls in its own field. A long release
// keeps the window within the working area with the buttons in place; a short one keeps the field at six lines of the
// dialog font at least. The FitToScreen cap of the window stays.
public sealed class UpdateOfferLayoutTests
{
    private static readonly string LongNotes = "Изменения выпуска 9.9.9.9:\n" + string.Join("\n",
        Enumerable.Range(1, 40).Select(i => $"- строка {i} описания выпуска: изменения, исправления и прочие подробности версии."));

    [AvaloniaFact]
    public void LongNotesScrollInTheirFieldAndTheButtonsStayInside()
    {
        foreach (var font22 in new[] { false, true })
        {
            using var temp = new TempProfile(font22: font22);
            var window = new MainWindow(temp.SettingsPath);
            window.Show();
            Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
            var release = new ReleaseInfo(new Version(9, 9, 9, 9), "v9.9.9.9", LongNotes, null);
            Headless.SetField(window, "offeredRelease", release);
            Headless.SetField(window, "offeredRepository", "example/nonexistent-offer-check");
            window.GetType().GetMethod("ShowUpdateOffer", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(window, [false]);
            Headless.Pump(() => window.OwnedWindows.Count > 0);
            var dialog = window.OwnedWindows[0];
            Headless.Pump(() => dialog.IsVisible && dialog.Bounds.Height > 0 && dialog.Bounds.Width > 0);

            var notes = NotesField(dialog);
            var working = WorkingHeight(dialog);
            // The window is capped by FitToScreen at 0.9 of the working area; a long release must stay inside.
            Assert.True(dialog.Bounds.Height <= Math.Round(working * .9) + 1,
                $"font 22: {font22}: the offer {dialog.Bounds.Height} is higher than the working area cap {Math.Round(working * .9)}");
            Assert.True(notes.Bounds.Height <= Math.Round(working * .4) + 1,
                $"font 22: {font22}: the notes field {notes.Bounds.Height} is not capped by 40 % of the working area {working}");
            // The body itself is no longer in a ScrollViewer: only the notes field scrolls.
            Assert.Empty(notes.GetVisualAncestors().OfType<ScrollViewer>());
            var inner = notes.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            Assert.NotNull(inner);
            Assert.True(inner!.Extent.Height > inner.Viewport.Height + 1,
                $"font 22: {font22}: the notes field does not scroll: extent {inner.Extent} viewport {inner.Viewport}");
            // The wheel over the notes scrolls their text, not the window.
            var point = notes.TranslatePoint(new Point(notes.Bounds.Width / 2, Math.Min(20, notes.Bounds.Height / 2)), dialog)!.Value;
            dialog.MouseWheel(point, new Vector(0, -1), RawInputModifiers.None);
            Headless.Pump(() => inner.Offset.Y > 0);
            Assert.True(inner.Offset.Y > 0, $"font 22: {font22}: the wheel over the notes did not scroll them");
            AssertInside(dialog, "Напомнить позже", font22);
            AssertInside(dialog, "Загрузить", font22);

            // The download row makes the body taller: the window stays capped and the buttons stay in place.
            var body = notes.GetVisualAncestors().OfType<StackPanel>()
                .First(x => x.Children.OfType<StackPanel>().Any(row => !row.IsVisible && row.Children.OfType<TextBlock>().Any()));
            var progress = body.Children.OfType<StackPanel>().Last();
            var stage = progress.Children.OfType<TextBlock>().First();
            stage.Text = "Загрузка обновления…"; stage.IsVisible = progress.IsVisible = true;
            progress.Children.OfType<ProgressBar>().First().IsVisible = true;
            Headless.Pump(() => progress.Bounds.Height > 0);
            Assert.True(dialog.Bounds.Height <= Math.Round(working * .9) + 1,
                $"font 22: {font22}: the download row pushed the offer above the working area cap");
            AssertInside(dialog, "Напомнить позже", font22);
            AssertInside(dialog, "Загрузить", font22);

            dialog.Close();
            Headless.Pump(() => window.OwnedWindows.Count == 0);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ShortNotesKeepSixLinesAndTheWindowStaysCompact()
    {
        foreach (var font22 in new[] { false, true })
        {
            using var temp = new TempProfile(font22: font22);
            var window = new MainWindow(temp.SettingsPath);
            window.Show();
            Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
            var release = new ReleaseInfo(new Version(9, 9, 9, 9), "v9.9.9.9",
                "Изменения выпуска 9.9.9.9:\n- короткое описание.", null);
            Headless.SetField(window, "offeredRelease", release);
            Headless.SetField(window, "offeredRepository", "example/nonexistent-offer-check");
            window.GetType().GetMethod("ShowUpdateOffer", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(window, [false]);
            Headless.Pump(() => window.OwnedWindows.Count > 0);
            var dialog = window.OwnedWindows[0];
            Headless.Pump(() => dialog.IsVisible && dialog.Bounds.Height > 0 && dialog.Bounds.Width > 0);

            var notes = NotesField(dialog);
            var line = Math.Ceiling(UiTypography.Measure("Йру", dialog.FontFamily, dialog.FontSize).Height);
            Assert.True(notes.Bounds.Height >= Math.Ceiling(line * 6) - 1,
                $"font 22: {font22}: the notes field {notes.Bounds.Height} is shorter than six lines ({line} px each)");
            Assert.True(notes.Bounds.Height <= Math.Ceiling(line * 6 + 6) + 1,
                $"font 22: {font22}: a short description made the notes field {notes.Bounds.Height} higher than six lines");
            var inner = notes.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            Assert.NotNull(inner);
            Assert.True(inner!.Extent.Height <= inner.Viewport.Height + 1,
                $"font 22: {font22}: a short description scrolls: extent {inner.Extent} viewport {inner.Viewport}");
            Assert.True(dialog.Bounds.Height < WorkingHeight(dialog) * .9,
                $"font 22: {font22}: a short description made the offer {dialog.Bounds.Height} fill the working area");
            AssertInside(dialog, "Напомнить позже", font22);
            AssertInside(dialog, "Загрузить", font22);

            dialog.Close();
            Headless.Pump(() => window.OwnedWindows.Count == 0);
            window.Close();
        }
    }

    private static TextBox NotesField(Window dialog) =>
        dialog.GetVisualDescendants().OfType<TextBox>().First(x => AutomationProperties.GetName(x) == "Описание выпуска");

    private static double WorkingHeight(Window dialog)
    {
        var screen = dialog.Screens.ScreenFromWindow(dialog) ?? dialog.Screens.Primary;
        Assert.NotNull(screen);
        return screen!.WorkingArea.Height / screen.Scaling;
    }

    private static void AssertInside(Window dialog, string caption, bool font22)
    {
        var button = dialog.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == caption);
        var rect = Layout.InWindow(button, dialog);
        Assert.True(rect.Bottom <= dialog.ClientSize.Height + 0.5,
            $"«{caption}» is outside the window (font 22: {font22}): {rect} vs {dialog.ClientSize}");
    }
}
