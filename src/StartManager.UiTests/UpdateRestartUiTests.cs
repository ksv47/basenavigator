using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// Issue #5 (the comment of 24.12): «Выход» long after «Загрузить» started the new version, because the restart was asked for by the
// download. Now it is the user's answer, and an exit that did not happen takes the request back.
public sealed class UpdateRestartUiTests
{
    private sealed class NoSource : IReleaseSource
    {
        public ReleaseInfo Latest() => throw new NotSupportedException();
        public void Download(ReleaseInfo release, IReadOnlyList<string> assets, string directory) => throw new NotSupportedException();
    }

    // A program folder with a prepared version; only the marker of the restart matters here.
    private static (Updater Updater, string Marker) Prepared(TempProfile temp)
    {
        var app = Path.Combine(temp.Root, "app");
        Directory.CreateDirectory(Path.Combine(app, Updater.PendingFolder));
        return (new Updater(app, Path.Combine(app, "BaseNavigator.exe"), new NoSource()), Path.Combine(app, Updater.PendingFolder, Updater.OwnRestartName));
    }

    private static MainWindow Opened(TempProfile temp)
    {
        var store = new LibraryStore(temp.SettingsPath);
        store.Save(store.Load() with { HideToTrayOnClose = true });
        var window = new MainWindow(temp.SettingsPath);
        window.AssumeTrayIcon();
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading") && Headless.Field<Library>(window, "library").ListPath == temp.ListPath);
        return window;
    }

    private static void Finish(MainWindow window)
    {
        if (Headless.Field<bool>(window, "closed")) return;
        Headless.SetField(window, "library", new Library());
        window.Close();
    }

    private static Button ButtonNamed(Window window, string caption) =>
        window.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == caption);

    // «Прятать окно в трэй по кнопке закрытия» is on: the restart must still end the program, not hide it.
    [AvaloniaFact]
    public void TheRestartClosesTheProgramAndKeepsItsRequest()
    {
        using var temp = new TempProfile();
        var (updater, marker) = Prepared(temp);
        var window = Opened(temp);
        try
        {
            Assert.Null(window.RestartForUpdate(updater));
            Headless.Pump(() => Headless.Field<bool>(window, "closed"));
            Assert.True(File.Exists(marker));
        }
        finally { Finish(window); }
    }

    [AvaloniaFact]
    public void ARefusedRestartIsTakenBackAndTheNextExitIsAnExit()
    {
        using var temp = new TempProfile();
        var (updater, marker) = Prepared(temp);
        var window = Opened(temp);
        var refuse = true;
        var work = new Window { Width = 200, Height = 100 };
        work.Closing += (_, e) => e.Cancel = refuse;
        try
        {
            work.Show(window);
            Assert.Contains("не закрыто", window.RestartForUpdate(updater));
            Assert.False(File.Exists(marker));
            refuse = false;
            window.ExitProgram();
            Headless.Pump(() => Headless.Field<bool>(window, "closed"));
            Assert.False(File.Exists(marker));
        }
        finally { refuse = false; Finish(window); }
    }

    // A write in progress only delays the exit: the request waits with it.
    [AvaloniaFact]
    public void ARestartDelayedByAWriteKeepsItsRequest()
    {
        using var temp = new TempProfile();
        var (updater, marker) = Prepared(temp);
        var window = Opened(temp);
        try
        {
            Headless.SetField(window, "writing", true);
            Assert.Null(window.RestartForUpdate(updater));
            Assert.False(Headless.Field<bool>(window, "closed"));
            Assert.True(File.Exists(marker));
            Headless.SetField(window, "writing", false);
            window.ExitWhenRequested();
            Headless.Pump(() => Headless.Field<bool>(window, "closed"));
            Assert.True(File.Exists(marker));
        }
        finally { Headless.SetField(window, "writing", false); Finish(window); }
    }

    // The request cannot be written: the program says so and stays open.
    [AvaloniaFact]
    public void ARequestThatCannotBeWrittenKeepsTheProgramOpen()
    {
        using var temp = new TempProfile();
        var (updater, marker) = Prepared(temp);
        Directory.CreateDirectory(marker);
        var window = Opened(temp);
        try
        {
            Assert.StartsWith("Перезапуск не выполнен", window.RestartForUpdate(updater));
            Assert.False(Headless.Field<bool>(window, "closed"));
            Assert.False(Headless.Field<bool>(window, "exitRequested"));
        }
        finally { Finish(window); }
    }

    // The answer after the download in the offer, up to the end of the program.
    [AvaloniaTheory, InlineData(true), InlineData(false)]
    public void TheAnswerDecidesWhatTheExitLeaves(bool now)
    {
        using var temp = new TempProfile();
        var (updater, marker) = Prepared(temp);
        var window = Opened(temp);
        try
        {
            var offered = window.OfferRestart(new Version(9, 9, 9, 9), updater);
            Headless.Pump(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
            ButtonNamed(window.OwnedWindows[0], now ? UpdateRestart.Now : UpdateRestart.Later).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Headless.Pump(() => offered.IsCompleted);
            if (!now)
            {
                Assert.False(Headless.Field<bool>(window, "closed"));
                window.ExitProgram();
            }
            Headless.Pump(() => Headless.Field<bool>(window, "closed"));
            Assert.Equal(now, File.Exists(marker));
        }
        finally { Finish(window); }
    }

    // The button of the settings goes the same way: through the main window, not past it.
    [AvaloniaFact]
    public void TheSettingsAskTheMainWindowToRestart()
    {
        using var temp = new TempProfile();
        var library = new LibraryStore(temp.SettingsPath).Load();
        var asked = 0;
        var settings = new SettingsWindow(library, temp.SettingsPath, "update", (_, _, _) => Task.FromResult<(Library Library, V8iStore? Source)>((library, null)),
            (draft, _, _) => Task.FromResult<(Library Library, string? Warning)>((draft, null))) { RestartRequested = _ => { asked++; return "Отказано."; } };
        settings.Show();
        try
        {
            Headless.Pump(() => settings.IsVisible && settings.Bounds.Width > 0);
            Headless.Field<Dictionary<string, Control>>(settings, "pages")["update"].GetLogicalDescendants().OfType<Button>()
                .First(x => AutomationProperties.GetName(x) == UpdateRestart.Now).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Headless.Pump(() => asked > 0);
            Assert.Equal(1, asked);
            Assert.Contains(settings.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "Отказано.");
        }
        finally { settings.Close(); }
    }

    [AvaloniaFact]
    public void TheQuestionAnswersNowLaterAndDismissed()
    {
        using var temp = new TempProfile();
        var window = Opened(temp);
        try
        {
            foreach (var (answer, unapplied, expected) in new (string?, bool, bool)[]
                { (UpdateRestart.Now, false, true), (UpdateRestart.Later, false, false), (null, true, false) })
            {
                var asked = UpdateRestart.Ask(window, UiTypography.Default, new Version(9, 9, 9, 9), unapplied);
                Headless.Pump(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
                var box = window.OwnedWindows[0];
                // Enter restarts only while nothing would be lost.
                Assert.Equal(!unapplied, ButtonNamed(box, UpdateRestart.Now).IsDefault);
                Assert.True(ButtonNamed(box, UpdateRestart.Later).IsCancel);
                if (answer is null) box.Close();
                else ButtonNamed(box, answer).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Headless.Pump(() => asked.IsCompleted);
                Assert.Equal(expected, asked.Result);
            }
        }
        finally { Finish(window); }
    }
}
