using Avalonia.Controls;
using Avalonia.Threading;

namespace StartManager;

/// <summary>The question after a version was prepared (issue #5): restart now, or install it when the program is closed.</summary>
internal static class UpdateRestart
{
    public const string Now = "Перезапустить сейчас", Later = "Позже";
    private const string Title = "Обновление";
    private const string Unapplied = "Неприменённые изменения настроек будут потеряны.";

    public static Task<bool> Ask(Window owner, UiTypography typography, Version version, bool unapplied = false) =>
        Show(owner, typography, [$"Версия {version} загружена и готова к установке.",
            "«Перезапустить сейчас» закроет программу, установит версию и откроет программу снова. «Позже» — версия установится, " +
            "когда вы закроете программу; сама программа после этого не откроется.", .. unapplied ? new[] { Unapplied } : []], !unapplied);

    public static Task<bool> AskUnapplied(Window owner, UiTypography typography) =>
        Show(owner, typography, [Unapplied + " Перезапустить программу?"], false);

    private static async Task<bool> Show(Window owner, UiTypography typography, string[] lines, bool restartDefault)
    {
        var restart = await MessageBoxes.Show(owner, typography, Title, "question", MessageBoxes.Text(null, lines),
            [new MessageBoxes.Choice<bool>(Now, true) { Default = restartDefault },
             new MessageBoxes.Choice<bool>(Later, false) { Default = !restartDefault, Cancel = true }], false);
        // The answer arrives while the box is still closing. Closing the main window from there left the process without a window
        // but running (the live check of 26.12), so the caller goes on only after the box is gone.
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
        return restart;
    }
}
