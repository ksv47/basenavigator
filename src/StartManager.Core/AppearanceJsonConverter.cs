using System.Text.Json;
using System.Text.Json.Serialization;

namespace StartManager.Core;

// Cosmetic incompatibility must not block the library. Preserve the complete original
// subtree on unrelated saves; only an explicit style save/reset replaces invalid values.
public sealed class AppearanceJsonConverter : JsonConverter<AppearanceSettings>
{
    private static readonly string[] Known = ["Theme", "List", "Interface", "Headers", "Dialogs", "MinimumRowHeight", "SelectionIntensity", "ListTooltips", "GroupsOnTop", "SortByName", "CollapseGroupsOnStart",
        "ListColorsEnabled", "FavoriteColorEnabled", "FavoriteColor",
        "Color85Enabled", "Color85", "Color84Enabled", "Color84", "Color83Enabled", "Color83", "Color82Enabled", "Color82", "Color81Enabled", "Color81",
        "MissingBaseColor", "MissingBaseBold", "MissingBaseItalic", "MissingBaseStrike"];
    private static readonly string[] FontKnown = ["Family", "Size"];
    public override bool HandleNull => true;
    public override AppearanceSettings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var raw = document.RootElement;
        var defaults = new AppearanceSettings(); var invalid = raw.ValueKind != JsonValueKind.Object;
        JsonElement? Property(JsonElement parent, string name) => parent.ValueKind == JsonValueKind.Object
            ? parent.EnumerateObject().Where(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(x => (JsonElement?)x.Value).LastOrDefault() : null;
        double Number(JsonElement? node, double fallback, double minimum, double maximum)
        {
            if (node is null) return fallback;
            if (node.Value.ValueKind == JsonValueKind.Number && node.Value.TryGetDouble(out var number) &&
                double.IsFinite(number) && number >= minimum && number <= maximum) return number;
            invalid = true; return fallback;
        }
        Dictionary<string, JsonElement>? Extra(JsonElement node, string[] known)
        {
            if (node.ValueKind != JsonValueKind.Object) return null;
            var result = new Dictionary<string, JsonElement>();
            foreach (var property in node.EnumerateObject())
                if (!known.Contains(property.Name, StringComparer.OrdinalIgnoreCase)) result[property.Name] = property.Value.Clone();
            return result.Count == 0 ? null : result;
        }
        FontPreference Font(string name, FontPreference fallback)
        {
            var node = Property(raw, name);
            if (node is null) return fallback;
            if (node.Value.ValueKind != JsonValueKind.Object) { invalid = true; return fallback; }
            var family = fallback.Family; var field = Property(node.Value, "Family");
            if (field is { } value)
            {
                if (value.ValueKind == JsonValueKind.String && value.GetString() is { Length: <= 256 } text && !text.Any(char.IsControl)) family = text;
                else invalid = true;
            }
            return fallback with { Family = family, Size = Number(Property(node.Value, "Size"), fallback.Size, 10, 24), Extra = Extra(node.Value, FontKnown) };
        }
        // The slider gives whole steps; a fraction is not a value of this program and is kept as unrecognized text.
        double Whole(double value, double fallback)
        {
            if (value == Math.Floor(value)) return value;
            invalid = true; return fallback;
        }
        bool Flag(string name, bool fallback)
        {
            if (Property(raw, name) is not { } node) return fallback;
            if (node.ValueKind is JsonValueKind.True or JsonValueKind.False) return node.GetBoolean();
            invalid = true; return fallback;
        }
        // A colour of the list: empty (no colour of its own) or #RRGGBB; anything else keeps the raw profile as unknown text.
        string Color(string name, string fallback)
        {
            if (Property(raw, name) is not { } node) return fallback;
            if (node.ValueKind == JsonValueKind.String && node.GetString() is { } text && (text.Length == 0 || ListColors.IsColor(text))) return text;
            invalid = true; return fallback;
        }
        var theme = defaults.Theme;
        if (Property(raw, "Theme") is { } themeNode)
        {
            if (themeNode.ValueKind == JsonValueKind.Number && themeNode.TryGetInt32(out var number) && Enum.IsDefined((AppearanceTheme)number)) theme = (AppearanceTheme)number;
            else invalid = true;
        }
        var result = defaults with
        {
            Theme = theme, List = Font("List", defaults.List), Interface = Font("Interface", defaults.Interface),
            Headers = Font("Headers", defaults.Headers), Dialogs = Font("Dialogs", defaults.Dialogs),
            MinimumRowHeight = Number(Property(raw, "MinimumRowHeight"), defaults.MinimumRowHeight, 20, 64),
            SelectionIntensity = Whole(Number(Property(raw, "SelectionIntensity"), defaults.SelectionIntensity, 0, 255), defaults.SelectionIntensity),
            ListTooltips = Flag("ListTooltips", defaults.ListTooltips), GroupsOnTop = Flag("GroupsOnTop", defaults.GroupsOnTop),
            SortByName = Flag("SortByName", defaults.SortByName),
            CollapseGroupsOnStart = Flag("CollapseGroupsOnStart", defaults.CollapseGroupsOnStart),
            ListColorsEnabled = Flag("ListColorsEnabled", defaults.ListColorsEnabled),
            FavoriteColorEnabled = Flag("FavoriteColorEnabled", defaults.FavoriteColorEnabled), FavoriteColor = Color("FavoriteColor", defaults.FavoriteColor),
            Color85Enabled = Flag("Color85Enabled", defaults.Color85Enabled), Color85 = Color("Color85", defaults.Color85),
            Color84Enabled = Flag("Color84Enabled", defaults.Color84Enabled), Color84 = Color("Color84", defaults.Color84),
            Color83Enabled = Flag("Color83Enabled", defaults.Color83Enabled), Color83 = Color("Color83", defaults.Color83),
            Color82Enabled = Flag("Color82Enabled", defaults.Color82Enabled), Color82 = Color("Color82", defaults.Color82),
            Color81Enabled = Flag("Color81Enabled", defaults.Color81Enabled), Color81 = Color("Color81", defaults.Color81),
            MissingBaseColor = Color("MissingBaseColor", defaults.MissingBaseColor),
            MissingBaseBold = Flag("MissingBaseBold", defaults.MissingBaseBold), MissingBaseItalic = Flag("MissingBaseItalic", defaults.MissingBaseItalic),
            MissingBaseStrike = Flag("MissingBaseStrike", defaults.MissingBaseStrike),
            Extra = Extra(raw, Known)
        };
        return invalid ? result with
        {
            UnrecognizedSource = raw.Clone(),
            LoadWarning = "Часть оформления не поддерживается. Использованы безопасные значения; исходный профиль сохранён до изменения через «Стиль»."
        } : result;
    }
    public override void Write(Utf8JsonWriter writer, AppearanceSettings value, JsonSerializerOptions options)
    {
        if (value.UnrecognizedSource is { } original) { original.WriteTo(writer); return; }
        value.Validate();
        writer.WriteStartObject(); writer.WriteNumber("Theme", (int)value.Theme);
        foreach (var (name, font) in new[] { ("List", value.List), ("Interface", value.Interface), ("Headers", value.Headers), ("Dialogs", value.Dialogs) })
        {
            writer.WritePropertyName(name); JsonSerializer.Serialize(writer, font, options);
        }
        writer.WriteNumber("MinimumRowHeight", value.MinimumRowHeight);
        writer.WriteNumber("SelectionIntensity", value.SelectionIntensity);
        writer.WriteBoolean("ListTooltips", value.ListTooltips); writer.WriteBoolean("GroupsOnTop", value.GroupsOnTop);
        writer.WriteBoolean("SortByName", value.SortByName);
        writer.WriteBoolean("CollapseGroupsOnStart", value.CollapseGroupsOnStart);
        writer.WriteBoolean("ListColorsEnabled", value.ListColorsEnabled);
        writer.WriteBoolean("FavoriteColorEnabled", value.FavoriteColorEnabled); writer.WriteString("FavoriteColor", value.FavoriteColor);
        writer.WriteBoolean("Color85Enabled", value.Color85Enabled); writer.WriteString("Color85", value.Color85);
        writer.WriteBoolean("Color84Enabled", value.Color84Enabled); writer.WriteString("Color84", value.Color84);
        writer.WriteBoolean("Color83Enabled", value.Color83Enabled); writer.WriteString("Color83", value.Color83);
        writer.WriteBoolean("Color82Enabled", value.Color82Enabled); writer.WriteString("Color82", value.Color82);
        writer.WriteBoolean("Color81Enabled", value.Color81Enabled); writer.WriteString("Color81", value.Color81);
        writer.WriteString("MissingBaseColor", value.MissingBaseColor);
        writer.WriteBoolean("MissingBaseBold", value.MissingBaseBold); writer.WriteBoolean("MissingBaseItalic", value.MissingBaseItalic);
        writer.WriteBoolean("MissingBaseStrike", value.MissingBaseStrike);
        if (value.Extra is not null)
            foreach (var (name, extra) in value.Extra)
                if (!Known.Contains(name, StringComparer.OrdinalIgnoreCase)) { writer.WritePropertyName(name); extra.WriteTo(writer); }
        writer.WriteEndObject();
    }
}
