using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using StartManager.Core;

namespace StartManager;

internal sealed class StorageModeWindow : Window
{
    public StorageModeWindow(string currentSettings, AppearanceSettings appearance, SettingsStorage? storage = null)
    {
        storage ??= new SettingsStorage();
        var expected = storage.ReadPortable();
        var type = UiTypography.From(appearance);
        Title = "Режим хранения настроек · БазоНавигатор";
        // Our window (the original has no such form): a fixed dialog of the compact settings look (steps 3v, 4), as the
        // fixed-size dialogs of the original.
        Width = 620; Height = 500; MinWidth = 340; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false; CanMinimize = false; CanMaximize = false; ShowInTaskbar = false;

        // «Текущий сеанс»: where the settings of this run are read and written.
        TextBlock PathText(string path) => new() { Text = path, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.PathSegmentEllipsis };
        var currentFolder = PathText(Path.GetDirectoryName(Path.GetFullPath(currentSettings)) ?? "");
        ToolTip.SetTip(currentFolder, currentFolder.Text);
        var current = new StackPanel { Spacing = 6 };
        current.Children.Add(DialogLayout.Field("Папка текущего сеанса:", currentFolder));

        // «Следующие запуски»: the saved mode and the folder of the chosen mode.
        var mode = new ComboBox
        {
            ItemsSource = new[] { "Обычный", "Портативный" }, SelectedIndex = expected ? 1 : 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(mode, "Режим хранения настроек");
        var path = PathText("");
        void UpdatePath()
        {
            path.Text = storage.DirectoryFor(mode.SelectedIndex == 1);
            ToolTip.SetTip(path, path.Text);
        }
        mode.SelectionChanged += (_, _) => UpdatePath(); UpdatePath();
        var next = new StackPanel { Spacing = 6 };
        next.Children.Add(DialogLayout.Field("Сохранённый режим для следующих запусков:", mode));
        next.Children.Add(DialogLayout.Field("Папка настроек:", path));
        next.Children.Add(DialogLayout.Note("Обычный режим хранит настройки отдельно для каждого пользователя. " +
            "Портативный — в папке Settings рядом с программой; требуется право записи в её каталог.", type.DialogSize));

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(DialogLayout.Group("Текущий сеанс", current, type.DialogSize));
        body.Children.Add(DialogLayout.Group("Следующие запуски", next, type.DialogSize));
        body.Children.Add(DialogLayout.Note("Выбор применяется после перезапуска. Данные не переносятся и не удаляются. " +
            "Если в выбранной папке уже есть настройки, будут загружены они; иначе откроется пустой список.", type.DialogSize));
        body.Children.Add(DialogLayout.Note("Ключи --settings, --portable и --normal имеют приоритет над сохранённым режимом.", type.DialogSize));

        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(message, "Результат сохранения режима");
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        var saving = false;
        var save = SettingsWindow.Command("Сохранить режим", async () =>
        {
            if (saving) return;
            saving = true; buttons.IsEnabled = mode.IsEnabled = false;
            var selected = mode.SelectedIndex == 1;
            try
            {
                await Task.Run(() => storage.SaveMode(selected, expected));
                expected = selected;
                message.Foreground = UiColors.Text;
                message.Text = "Режим сохранён. Закройте программу и запустите её снова. Текущий сеанс продолжает работать с прежними настройками.";
            }
            catch (Exception ex)
            {
                AppLog.Error("storage.mode.failed", ex);
                message.Foreground = UiColors.Error;
                message.Text = "Режим не изменён. " + (ex switch
                {
                    DirectoryNotFoundException => "Папка программы или настроек недоступна.",
                    FileNotFoundException => "Файл переключателя режима недоступен.",
                    _ => LegacyImport.ErrorMessage(ex)
                });
            }
            finally { saving = false; buttons.IsEnabled = mode.IsEnabled = true; }
        });
        buttons.Children.Add(save);
        var close = SettingsWindow.Command("Закрыть", Close); close.IsCancel = true;
        buttons.Children.Add(close);

        // The heading of the dialogs (steps 3v, 4); the message of the result stays above the buttons, as before.
        var heading = BackupDialogs.Heading("Режим хранения настроек", "БазоНавигатор", type.DialogSize);
        Content = BackupDialogs.WithHeading(heading, DialogLayout.Frame(body, buttons, message));
        type.ApplyDialog(this);
        // The minimum follows the dialog font too: ApplyDialog scales the size, not the limits.
        MinWidth *= UiTypography.DialogScale(type.DialogSize);
        MinHeight *= UiTypography.DialogScale(type.DialogSize);
        // The heading's second line (the program) stays one line.
        BackupDialogs.KeepSingleLines(this);
        // ApplyDialog wraps every text; the two paths keep their single line and the middle ellipsis, as in the other windows
        // (MainWindow.Versions.cs, RestoreVersionWindow, PlatformVersionWindow). A long settings path must not wrap the dialog.
        currentFolder.TextWrapping = path.TextWrapping = TextWrapping.NoWrap;
        Closing += (_, e) => { if (saving) e.Cancel = true; };
    }
}
