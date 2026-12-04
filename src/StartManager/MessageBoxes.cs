using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace StartManager;

/// <summary>The message boxes of the program, as the system ones of the original (MessageDlg; step 3v, group 1 of the remaining windows
/// 02.12): the icon of the kind on the left, the text beside it, the buttons under it with no line over them, only «×» in the title and
/// a fixed size. <see cref="Show{T}"/> is a box with a set of answers; <see cref="Box"/> is the frame alone, for a window that does its
/// own work before it closes (the recovery of the settings).</summary>
internal static class MessageBoxes
{
    /// <summary>An answer of a box: <see cref="Default"/> is the answer of Enter and has the focus, <see cref="Cancel"/> that of Escape;
    /// a disabled answer is shown greyed.</summary>
    public sealed record Choice<T>(string Text, T Result)
    {
        public bool Default { get; init; }
        public bool Cancel { get; init; }
        public bool Enabled { get; init; } = true;
    }

    public static string KindName(string kind) => kind switch { "question" => "Вопрос", "error" => "Ошибка", "warning" => "Предупреждение", _ => "Информация" };

    /// <summary>The text of a box: a bold first line when given, then the paragraphs; selectable, so a path or a log can be copied.</summary>
    public static StackPanel Text(string? heading, IEnumerable<string> lines, IBrush? foreground = null)
    {
        var panel = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrEmpty(heading)) panel.Children.Add(Paragraph(heading, foreground, bold: true));
        foreach (var line in lines) panel.Children.Add(Paragraph(line, foreground));
        return panel;
    }

    public static SelectableTextBlock Paragraph(string text, IBrush? foreground = null, bool bold = false)
    {
        var block = new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        if (foreground is not null) block.Foreground = foreground;
        if (bold) block.FontWeight = FontWeight.Bold;
        AutomationProperties.SetName(block, text.Length > 200 ? text[..200] : text);
        return block;
    }

    /// <summary>The buttons in the middle, as the system boxes; long answers at a large font go on to a second line, also centred.</summary>
    public static WrapPanel Centered(IEnumerable<Button> buttons)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 6, ItemsAlignment = WrapPanelItemsAlignment.Center };
        foreach (var button in buttons) row.Children.Add(button);
        return row;
    }

    /// <summary>A dangerous action: the safe answer on the left, the action on the right (UI/UX audit; the user's decision 02.12).</summary>
    public static DockPanel Split(Button safe, Button action)
    {
        var row = new DockPanel();
        DockPanel.SetDock(safe, Dock.Left); DockPanel.SetDock(action, Dock.Right);
        safe.HorizontalAlignment = HorizontalAlignment.Left; action.HorizontalAlignment = HorizontalAlignment.Right;
        row.Children.Add(safe); row.Children.Add(action);
        return row;
    }

    /// <summary>Lays out a box: the icon of <paramref name="kind"/> (info, question, warning, error) beside <paramref name="body"/> and
    /// <paramref name="buttons"/> under them; the dialog font, no «Свернуть»/«Развернуть», not resizable. The width is at the font 12 and
    /// grows with the font; the height follows the text. <paramref name="focus"/> gets the focus when the box opens.</summary>
    public static Window Box(string title, double width, UiTypography typography, string kind, Control body, Panel buttons, Button? focus)
    {
        var box = Create(title, width);
        Fill(box, typography, kind, body, buttons, focus);
        return box;
    }

    /// <summary>The empty window of a box, for a window whose buttons need it before it is laid out by <see cref="Fill"/>.</summary>
    public static Window Create(string title, double width) =>
        new() { Title = title, Width = width, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, CanMaximize = false, CanMinimize = false };

    public static void Fill(Window box, UiTypography typography, string kind, Control body, Panel buttons, Button? focus)
    {
        // The icon is 32 at the font 12 (the system size) and grows with the font. A drawing has no automation element of its own: it
        // stands in a Label, which has one, so a screen reader tells the kind (step 3v, the live check).
        var icon = new Label { Content = UiIcons.Create(kind, Math.Round(typography.DialogSize * 8 / 3)), Padding = default, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(icon, KindName(kind));
        var content = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12 };
        content.Children.Add(icon); Grid.SetColumn(body, 1); content.Children.Add(body);
        box.Content = DialogLayout.Frame(content, buttons, line: false);
        typography.ApplyDialog(box);
        // After ApplyDialog, which gives the children of a WrapPanel its own margins: the row has its spacing.
        // The caption in the middle of the button, as the system boxes (a command button of the dialogs keeps it on the left).
        foreach (var button in buttons.Children.OfType<Button>())
        { button.Margin = default; button.MinWidth = Math.Round(typography.DialogSize * 8); button.HorizontalContentAlignment = HorizontalAlignment.Center; }
        box.CanResize = false;
        if (focus is not null) box.Opened += (_, _) => Dispatcher.UIThread.Post(() => focus.Focus(), DispatcherPriority.Input);
    }

    /// <summary>A box with these answers; closing it by «×» gives <paramref name="dismissed"/>. <paramref name="split"/> puts the first
    /// answer on the left and the second on the right (a dangerous action), otherwise they stand in the middle in their order.</summary>
    public static async Task<T> Show<T>(Window owner, UiTypography typography, string title, string kind, Control body, IReadOnlyList<Choice<T>> choices,
        T dismissed, bool split = false, double width = 480)
    {
        if (split && choices.Count != 2) throw new ArgumentException("A split row has two answers.", nameof(choices));
        Window? box = null;
        var buttons = choices.Select(choice =>
        {
            var button = SettingsWindow.Command(choice.Text, () => box?.Close(new Answer<T>(choice.Result)));
            button.IsDefault = choice.Default; button.IsCancel = choice.Cancel; button.IsEnabled = choice.Enabled;
            return button;
        }).ToList();
        var focus = buttons.Where((_, i) => choices[i].Default && choices[i].Enabled).FirstOrDefault() ?? buttons.FirstOrDefault(x => x.IsEnabled);
        Panel row = split ? Split(buttons[0], buttons[1]) : Centered(buttons);
        box = Box(title, width, typography, kind, body, row, focus);
        // A wrapper, so a null or default answer is told from «×».
        return await box.ShowDialog<Answer<T>?>(owner) is { } answer ? answer.Result : dismissed;
    }

    private sealed record Answer<T>(T Result);

    /// <summary>A message with «OK».</summary>
    public static Task Inform(Window owner, UiTypography typography, string title, string text, string kind = "info") =>
        Show(owner, typography, title, kind, Text(null, [text]), [new Choice<bool>("OK", false) { Default = true, Cancel = true }], false);

    /// <summary>A question with «Да» and «Нет»; <paramref name="safeDefault"/> makes «Нет» the answer of Enter.</summary>
    public static Task<bool> Ask(Window owner, UiTypography typography, string title, string text, bool safeDefault = true, string kind = "question") =>
        Show(owner, typography, title, kind, Text(null, [text]),
            [new Choice<bool>("Да", true) { Default = !safeDefault }, new Choice<bool>("Нет", false) { Default = safeDefault, Cancel = true }], false);
}
