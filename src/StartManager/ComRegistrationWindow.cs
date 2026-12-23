using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using StartManager.Core;

namespace StartManager;

/// <summary>«Перерегистрация COM класса»: the comcntr.dll files of installed 1C platforms; the chosen one is re-registered by
/// regsvr32 with administrator rights. Follows the dialog layout of the program (heading, themed list, dialog font).</summary>
internal sealed class ComRegistrationWindow : Window
{
    private readonly ListBox list;
    private readonly TextBlock message;

    public static async Task<ComComponent?> Choose(Window owner, UiTypography typography, IReadOnlyList<ComComponent> components)
    {
        var dialog = new ComRegistrationWindow(components, typography);
        return await dialog.ShowDialog<ComComponent?>(owner);
    }

    private ComRegistrationWindow(IReadOnlyList<ComComponent> components, UiTypography typography)
    {
        Title = "Перерегистрация COM класса · БазоНавигатор";
        Width = 760; Height = 430; MinWidth = 460; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanMinimize = false; CanMaximize = false; ShowInTaskbar = false;

        var body = new StackPanel { Spacing = 10 };
        list = new ListBox { ItemsSource = components, SelectedIndex = 0, Background = UiColors.Field, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1) };
        AutomationProperties.SetName(list, "COM-классы платформы 1С");
        DialogLayout.YellowSelection(list);
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ComComponent>((item, _) =>
        {
            if (item is null) return new TextBlock();
            var text = new TextBlock { Text = item.Label, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(text, item.Path);
            return text;
        });
        body.Children.Add(DialogLayout.Label("Выберите версию для привязки имени COM класса к конкретному dll-файлу:"));
        body.Children.Add(list);

        var registered = ComRegistration.RegisteredLibraries();
        var registration = registered.Count == 0
            ? "Сейчас COM-класс не зарегистрирован (путь в реестре не найден)."
            : "Сейчас зарегистрировано: " + string.Join("; ", registered);
        body.Children.Add(DialogLayout.Label(registration));
        const string note = "Для регистрации Windows запросит права администратора.";
        message = new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Foreground = UiColors.Muted };
        body.Children.Add(message);
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not null) { message.Text = note; message.Foreground = UiColors.Muted; }
        };

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        var close = SettingsWindow.Command("Закрыть", () => Close(null)); close.IsCancel = true;
        var run = SettingsWindow.Command("Перерегистрировать", () =>
        {
            if (list.SelectedItem is ComComponent chosen) { Close(chosen); return; }
            message.Text = "Выберите COM-класс в списке."; message.Foreground = UiColors.Error;
        });
        run.IsDefault = true;
        buttons.Children.Add(close); buttons.Children.Add(run);

        var heading = BackupDialogs.Heading("Перерегистрация COM класса", "Выберите версию для привязки имени COM класса к конкретному dll-файлу.", typography.DialogSize);
        Content = BackupDialogs.WithHeading(heading, DialogLayout.Frame(body, buttons));
        typography.ApplyDialog(this);
        CanResize = false;
    }
}
