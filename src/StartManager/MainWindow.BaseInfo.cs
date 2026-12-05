using System.IO;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using StartManager.Core;

namespace StartManager;

public sealed partial class MainWindow
{
    // The original's «Сводная информация» (acTotalBaseInfo, FormBaseInfo, Ctrl+Alt+I): the name, ID, connection, platform and list
    // of the selected base, read only. As the original: captions in one column at the right of the values, the ID monospaced, a
    // missing folder of a file base red, and a click on the copy button of the ID or of the list path puts it on the clipboard.
    private async void ShowBaseInfo()
    {
        if (loadFailed || reading || closed) return;
        if (bases.SelectedItem is not LibraryRow { Orphan: null, Entry: { } entry }) { status.Text = MainCommands.ChooseBaseText; return; }
        var common = CommonOf(entry);
        information.TryGetValue(entry.Id, out var data);
        var platform = data is null ? "Определяется…" : (data.Release.Length > 0 ? data.Release : data.Platform) +
            (data.ArchitectureLabel.Length > 0 ? $" ({data.ArchitectureLabel})" : "") + (data.PlatformMissing ? " — не установлена" : "");
        var listPath = common?.ListPath ?? (library.ListPath.Length > 0 ? library.ListPath : "профиль БазоНавигатора: " + store.PathName);
        var connection = BaseClipboard.ConnectionString(entry);
        // As FormBaseInfo: the folder of a file base is red only when it is gone, not when the base inside is empty or broken.
        var folderMissing = entry.Kind == ConnectionKind.File && !Directory.Exists(entry.Location);
        var dialog = new Window
        {
            Title = "Сводная информация", Width = 480, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false, CanMaximize = false, CanMinimize = false
        };
        // The confirmation of a copy, as the balloon of the original: a line under the fields that goes by itself.
        var hint = new TextBlock { Foreground = UiColors.Muted, TextWrapping = TextWrapping.Wrap };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) => { timer.Stop(); hint.Text = ""; };
        void Copied(string text) { hint.Text = text; timer.Stop(); timer.Start(); }
        var page = new StackPanel { Spacing = 10 };
        // One caption column, the captions at the right of it, as the original's labels (taRightJustify).
        DialogLayout.AlignCaptions(page);
        page.SetValue(DialogLayout.RightCaptionsProperty, true);
        Button Copy(string name, Func<string> text, string done)
        {
            var button = DialogLayout.Icon(new Button(), "copy", name, typography.DialogIconSize, flat: true);
            AutomationProperties.SetName(button, name);
            button.Click += async (_, _) =>
            {
                if (dialog.Clipboard is not { } clipboard) { Copied("Буфер обмена недоступен."); return; }
                var value = text();
                await clipboard.SetTextAsync(value);
                Copied(done);
            };
            return button;
        }
        // A value with its copy button at the right; the values stay selectable by themselves. A path stays on one line with its
        // middle cut and the whole text in the tooltip, as the original's epPathEllipsis labels: wrapped, a long path pushed the
        // row taller and left its caption between the lines.
        Control Value(string text, Button? copy = null, IBrush? foreground = null, FontFamily? family = null, bool path = false)
        {
            var block = new SelectableTextBlock { Text = text, TextWrapping = path ? TextWrapping.NoWrap : TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            if (path) { block.TextTrimming = TextTrimming.PathSegmentEllipsis; block.Classes.Add("single"); ToolTip.SetTip(block, text); }
            if (foreground is not null) block.Foreground = foreground;
            if (family is not null) block.FontFamily = family;
            if (copy is null) return block;
            var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6 };
            row.Children.Add(block); Grid.SetColumn(copy, 1); row.Children.Add(copy);
            return row;
        }
        // The ID is a GUID in a monospace face: it goes under its caption whole rather than wrap in two parts at a large font.
        var id = entry.Id.ToString();
        var idCopy = Copy("Скопировать идентификатор", () => id, "Идентификатор скопирован в буфер обмена.");
        var idValue = Value(id, idCopy, family: UiTypography.Monospace);
        idValue.SetValue(DialogLayout.PreferredWidthProperty,
            Math.Ceiling(UiTypography.Measure(id, UiTypography.Monospace, typography.DialogSize).Width) + typography.DialogIconSize * 2 + 12);
        // The order of FormBaseInfo: the name, ID, connection, platform, list and the type of the list.
        page.Children.Add(DialogLayout.Field("Наименование:", Value(entry.Name)));
        page.Children.Add(DialogLayout.Field("Идентификатор:", idValue));
        page.Children.Add(DialogLayout.Field("Размещение:", Value(connection.Replace("\0", "\\0"), foreground: folderMissing ? UiColors.Error : null, path: true)));
        page.Children.Add(DialogLayout.Field("Платформа:", Value(platform)));
        page.Children.Add(DialogLayout.Field("Список баз:", Value(
            listPath.Replace("\0", "\\0"), Copy("Скопировать путь к списку", () => listPath.Replace("\0", "\\0"), "Путь к списку скопирован в буфер обмена."), path: true)));
        page.Children.Add(DialogLayout.Field("Тип списка баз:", Value(common is null ? "Локальный" : "Общий")));
        // As the original: one «Закрыть» in the middle.
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var close = SettingsWindow.Command("Закрыть", dialog.Close); close.IsCancel = close.IsDefault = true;
        buttons.Children.Add(close);
        var heading = BackupDialogs.Heading("Сведения по информационной базе", "", typography.DialogSize);
        AutomationProperties.SetName(heading, "Сведения по информационной базе");
        dialog.Content = BackupDialogs.WithHeading(heading, DialogLayout.Frame(page, buttons, hint, line: false));
        typography.ApplyDialog(dialog);
        // ApplyDialog wraps every text of a window; the path rows marked «single» stay on one line and shorten instead.
        BackupDialogs.KeepSingleLines(dialog);
        dialog.Opened += (_, _) => { close.Focus(); };
        dialog.Closed += (_, _) => timer.Stop();
        await dialog.ShowDialog(this);
        RestoreListFocus();
    }
}
