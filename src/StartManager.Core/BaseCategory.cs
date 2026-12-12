namespace StartManager.Core;

/// <summary>«Назначить цвет» of the original's base context menu (ItemSetColorCategory): 0 is «Стандартный», 1–7 are the
/// colours of its palette in the order of its menu — brown, red, orange, lilac, light blue, green, turquoise. The names and
/// the RGB values are the original's own (its category icons, ImgListTree 15–21 / ImgListButtons 29–35 of smMainForm.dfm).</summary>
public static class BaseCategory
{
    /// <summary>The highest colour number; 0 is «Стандартный».</summary>
    public const int Max = 7;

    private static readonly string[] Names = ["Коричневый", "Красный", "Оранжевый", "Сиреневый", "Голубой", "Зелёный", "Бирюзовый"];
    private static readonly string[] Colors = ["#CA7038", "#E65363", "#F68157", "#E04FF0", "#4FAFF0", "#44C25E", "#46BEBB"];

    /// <summary>The name of a colour as the original's menu shows it; null for «Стандартный» and unknown numbers.</summary>
    public static string? Name(int category) => category is >= 1 and <= Max ? Names[category - 1] : null;

    /// <summary>The RGB value (#RRGGBB) of a colour; null for «Стандартный» and unknown numbers.</summary>
    public static string? Color(int category) => category is >= 1 and <= Max ? Colors[category - 1] : null;

    /// <summary>The names of all colours (1–7), in the original's order.</summary>
    public static IReadOnlyList<string> AllNames => Names;

    /// <summary>The RGB values of all colours (1–7), in the original's order.</summary>
    public static IReadOnlyList<string> AllColors => Colors;
}
