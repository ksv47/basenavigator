using System.Globalization;

namespace StartManager.Core;

/// <summary>
/// «Выделение цветом в списке информационных баз» of the original (smFormOptions, page Tab4; TTreeSettings of
/// _Unit188.pas): the colour of the name of a base — by the family of its platform, of the elements of «Избранное»,
/// or of a missing base with its own weight and decoration. The master switch (<see cref="AppearanceSettings.ListColorsEnabled"/>)
/// gates the favourite and version colours, as FUseColorScheme does in vstV8ListPaintText; the missing one is a warning
/// and stays on its own settings.
/// </summary>
public static class ListColors
{
    /// <summary>The families a colour is offered for, newest first (the original's page has 8.4…8.1 in 1.4.0.157 and
    /// 8.5 instead of 8.4 in 1.4.0.160; our platform model knows 8.5, 8.3 and 8.2, and a base may still name 8.4 or 8.1).</summary>
    public static readonly string[] Branches = ["8.5", "8.4", "8.3", "8.2", "8.1"];

    public const string FavoriteClass = "list-favorite";
    public const string MissingClass = "list-missing";

    /// <summary>The class of a row of the family; <see cref="FavoriteClass"/> and <see cref="MissingClass"/> are not versions.</summary>
    public static string ClassOf(string family) => "list-v" + family.Replace(".", "");

    /// <summary>A stored colour: #RRGGBB in either case; empty (no colour of its own) is not a colour.</summary>
    public static bool IsColor(string? value)
    {
        if (value is not { Length: 7 } || value[0] != '#') return false;
        for (var i = 1; i < value.Length; i++)
            if (!Uri.IsHexDigit(value[i])) return false;
        return true;
    }

    /// <summary>8.3 of 8.3.27.1989, of 8.3 and of 8.3 * (a version only assigned in the list); null for anything else,
    /// including families this program does not offer (8.6) and the placeholders of an unknown platform.</summary>
    public static string? Family(string? platform)
    {
        if (string.IsNullOrWhiteSpace(platform)) return null;
        var text = platform.Trim();
        if (text.EndsWith('*')) text = text[..^1].TrimEnd();
        var parts = text.Split('.');
        if (parts.Length < 2 || parts[0] != "8") return null;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor)) return null;
        var family = "8." + minor.ToString(CultureInfo.InvariantCulture);
        return Array.IndexOf(Branches, family) >= 0 ? family : null;
    }

    /// <summary>«для элементов "1С:Предприятие 8.N"» is switched on.</summary>
    public static bool IsEnabled(AppearanceSettings appearance, string family) => family switch
    {
        "8.5" => appearance.Color85Enabled,
        "8.4" => appearance.Color84Enabled,
        "8.3" => appearance.Color83Enabled,
        "8.2" => appearance.Color82Enabled,
        "8.1" => appearance.Color81Enabled,
        _ => false
    };

    /// <summary>The colour stored for the family; null when it is not set (or not a colour at all).</summary>
    public static string? ColorOf(AppearanceSettings appearance, string family)
    {
        var color = family switch
        {
            "8.5" => appearance.Color85,
            "8.4" => appearance.Color84,
            "8.3" => appearance.Color83,
            "8.2" => appearance.Color82,
            "8.1" => appearance.Color81,
            _ => ""
        };
        return IsColor(color) ? color : null;
    }

    /// <summary>The colour of the elements of «Избранное», when the master switch and their own one are on.</summary>
    public static string? Favorite(AppearanceSettings appearance) =>
        appearance.ListColorsEnabled && appearance.FavoriteColorEnabled && IsColor(appearance.FavoriteColor) ? appearance.FavoriteColor : null;

    /// <summary>The colour of a missing base; null keeps the theme's error colour.</summary>
    public static string? MissingColor(AppearanceSettings appearance) => IsColor(appearance.MissingBaseColor) ? appearance.MissingBaseColor : null;

    /// <summary>The colours of the settings are chosen once for both themes, while the original has no dark one. A stored colour
    /// that would not read on the field of the current theme (contrast below 4.5:1, the level of ordinary text) is blended towards
    /// white (dark field) or black (light field) just enough to reach it: the hue stays, the stored code does not change. The field
    /// colours are <see cref="AppearanceSettings"/>'s list background: #FFFFFF light and #20262D dark (UiColors.Field).</summary>
    public static string? Readable(string? color, bool dark)
    {
        if (!IsColor(color)) return color;
        var background = dark ? "#20262D" : "#FFFFFF";
        if (AppearanceSettings.Contrast(color!, background) >= 4.5) return color;
        var target = dark ? 0xFF : 0x00;
        int Channel(int offset) => Convert.ToInt32(color!.Substring(offset, 2), 16);
        var (r, g, b) = (Channel(1), Channel(3), Channel(5));
        double low = 0, high = 1;
        for (var i = 0; i < 24 && high - low > 0.002; i++)
        {
            var middle = (low + high) / 2;
            var candidate = Format(Mix(r, target, middle), Mix(g, target, middle), Mix(b, target, middle));
            if (AppearanceSettings.Contrast(candidate, background) >= 4.5) high = middle; else low = middle;
        }
        return Format(Mix(r, target, high), Mix(g, target, high), Mix(b, target, high));
    }
    private static int Mix(int value, int target, double part) => (int)Math.Round(value + (target - value) * part, MidpointRounding.AwayFromZero);
    private static string Format(int r, int g, int b) => $"#{r:X2}{g:X2}{b:X2}";

    /// <summary>The classes of the name of a row: a missing base first (its warning wins over any cosmetic colour), then the
    /// element of «Избранное» (the original paints its own nodes), then the family of the shown platform. No classes when the
    /// master switch is off: the name keeps the ordinary colour.</summary>
    public static IReadOnlyList<string> Classes(AppearanceSettings appearance, bool favorite, string? platform, bool missing)
    {
        if (missing) return [MissingClass];
        if (!appearance.ListColorsEnabled) return [];
        if (favorite) return Favorite(appearance) is not null ? [FavoriteClass] : [];
        if (Family(platform) is { } family && IsEnabled(appearance, family) && ColorOf(appearance, family) is not null)
            return [ClassOf(family)];
        return [];
    }
}
