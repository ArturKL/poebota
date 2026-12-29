using System.Text.Json;
using System.Text.RegularExpressions;
using PoEBot.Application.Models;

namespace PoEBot.Infrastructure.Persistence;

internal static class TradeItemCharacteristicsParser
{
    private const int MaxLineLength = 600;
    private const int MaxProperties = 20;
    private const int MaxRequirements = 10;
    private const int MaxGrantedSkills = 8;
    private const int MaxMods = 20;
    private const int MaxSocketedItems = 12;

    private static readonly Regex MarkupPattern = new(
        @"\[([^\[\]|]+)(?:\|([^\[\]]+))?\]",
        RegexOptions.Compiled);

    private static readonly Regex PlaceholderPattern = new(
        @"\{(\d+)\}",
        RegexOptions.Compiled);

    public static ItemCharacteristics? Parse(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(rawJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("item", out var item) ||
                item.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var name = CleanText(GetString(item, "name"));
            var baseType = CleanText(GetString(item, "baseType")) ??
                           CleanText(GetString(item, "typeLine"));
            var itemLevel = GetPositiveInt(item, "ilvl");
            var flags = GetFlags(item);
            var sections = new List<ItemCharacteristicSection>();

            AddPropertySection(sections, item, "properties", "Свойства", MaxProperties);
            AddPropertySection(sections, item, "requirements", "Требования", MaxRequirements);
            AddPropertySection(sections, item, "grantedSkills", "Дарованные навыки", MaxGrantedSkills);
            AddModSection(sections, item, "implicitMods", "Имплиситы", MaxMods);
            AddModSection(sections, item, "explicitMods", "Эксплиситы", MaxMods);
            AddModSection(sections, item, "runeMods", "Рунные моды", MaxMods);
            AddModSection(sections, item, "bondedMods", "Bonded-моды", MaxMods);
            AddModSection(sections, item, "fracturedMods", "Фрактурные моды", MaxMods);
            AddModSection(sections, item, "enchantMods", "Зачарования", MaxMods);
            AddSocketedItemsSection(sections, item);

            if (itemLevel is null && flags.Count == 0 && sections.Count == 0)
            {
                return null;
            }

            return new ItemCharacteristics(name, baseType, itemLevel, flags, sections);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void AddPropertySection(
        ICollection<ItemCharacteristicSection> sections,
        JsonElement item,
        string propertyName,
        string title,
        int maximumLines)
    {
        if (!item.TryGetProperty(propertyName, out var properties) ||
            properties.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var lines = new List<string>();
        foreach (var property in properties.EnumerateArray())
        {
            if (property.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var line = FormatProperty(property);
            if (line is not null)
            {
                lines.Add(line);
            }

            if (lines.Count >= maximumLines)
            {
                break;
            }
        }

        if (lines.Count > 0)
        {
            sections.Add(new ItemCharacteristicSection(title, lines));
        }
    }

    private static string? FormatProperty(JsonElement property)
    {
        var name = CleanText(GetString(property, "name"));
        var values = GetValues(property);

        if (name is null)
        {
            return values.Count == 0 ? null : string.Join(" / ", values);
        }

        if (PlaceholderPattern.IsMatch(name))
        {
            return PlaceholderPattern.Replace(
                name,
                match => int.TryParse(match.Groups[1].Value, out var index) &&
                         index >= 0 &&
                         index < values.Count
                    ? values[index]
                    : match.Value);
        }

        return values.Count == 0 ? name : $"{name}: {string.Join(" / ", values)}";
    }

    private static List<string> GetValues(JsonElement property)
    {
        var values = new List<string>();
        if (!property.TryGetProperty("values", out var rawValues) ||
            rawValues.ValueKind != JsonValueKind.Array)
        {
            return values;
        }

        foreach (var entry in rawValues.EnumerateArray())
        {
            string? raw = null;
            if (entry.ValueKind == JsonValueKind.Array && entry.GetArrayLength() > 0)
            {
                var first = entry[0];
                if (first.ValueKind == JsonValueKind.String)
                {
                    raw = first.GetString();
                }
            }
            else if (entry.ValueKind == JsonValueKind.String)
            {
                raw = entry.GetString();
            }

            var cleaned = CleanText(raw);
            if (cleaned is not null)
            {
                values.Add(cleaned);
            }
        }

        return values;
    }

    private static void AddModSection(
        ICollection<ItemCharacteristicSection> sections,
        JsonElement item,
        string propertyName,
        string title,
        int maximumLines)
    {
        if (!item.TryGetProperty(propertyName, out var mods) ||
            mods.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var lines = new List<string>();
        foreach (var mod in mods.EnumerateArray())
        {
            var raw = mod.ValueKind switch
            {
                JsonValueKind.String => mod.GetString(),
                JsonValueKind.Object when
                    mod.TryGetProperty("description", out var description) &&
                    description.ValueKind == JsonValueKind.String =>
                    description.GetString(),
                _ => null,
            };
            var line = CleanText(raw);
            if (line is not null)
            {
                lines.Add(line);
            }

            if (lines.Count >= maximumLines)
            {
                break;
            }
        }

        if (lines.Count > 0)
        {
            sections.Add(new ItemCharacteristicSection(title, lines));
        }
    }

    private static void AddSocketedItemsSection(
        ICollection<ItemCharacteristicSection> sections,
        JsonElement item)
    {
        if (!item.TryGetProperty("socketedItems", out var socketedItems) ||
            socketedItems.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var lines = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var socketedItem in socketedItems.EnumerateArray())
        {
            if (socketedItem.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = CleanText(GetString(socketedItem, "name")) ??
                       CleanText(GetString(socketedItem, "typeLine")) ??
                       CleanText(GetString(socketedItem, "baseType"));
            if (name is null || !seen.Add(name))
            {
                continue;
            }

            lines.Add(name);
            if (lines.Count >= MaxSocketedItems)
            {
                break;
            }
        }

        if (lines.Count > 0)
        {
            sections.Add(new ItemCharacteristicSection("В сокетах", lines));
        }
    }

    private static List<string> GetFlags(JsonElement item)
    {
        var flags = new List<string>();
        AddFlag(item, "corrupted", "Corrupted", flags);
        AddFlag(item, "mirrored", "Mirrored", flags);
        AddFlag(item, "split", "Split", flags);
        AddFlag(item, "fractured", "Fractured", flags);
        AddFlag(item, "desecrated", "Desecrated", flags);
        AddFlag(item, "forgemarked", "Forgemarked", flags);
        AddFlag(item, "searing", "Searing", flags);
        AddFlag(item, "tangled", "Tangled", flags);

        if (item.TryGetProperty("identified", out var identified) &&
            identified.ValueKind == JsonValueKind.False)
        {
            flags.Add("Unidentified");
        }

        return flags;
    }

    private static void AddFlag(
        JsonElement item,
        string propertyName,
        string label,
        ICollection<string> flags)
    {
        if (item.TryGetProperty(propertyName, out var property) &&
            property.ValueKind == JsonValueKind.True)
        {
            flags.Add(label);
        }
    }

    private static int? GetPositiveInt(JsonElement item, string propertyName)
    {
        if (!item.TryGetProperty(propertyName, out var property) ||
            property.ValueKind != JsonValueKind.Number ||
            !property.TryGetInt32(out var value) ||
            value <= 0)
        {
            return null;
        }

        return value;
    }

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) &&
        property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static string? CleanText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var withoutMarkup = MarkupPattern.Replace(
            value,
            match => match.Groups[2].Success
                ? match.Groups[2].Value
                : match.Groups[1].Value);
        var normalized = string.Join(
            ' ',
            withoutMarkup.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (normalized.Length == 0)
        {
            return null;
        }

        return normalized.Length <= MaxLineLength
            ? normalized
            : normalized[..(MaxLineLength - 1)] + "…";
    }
}
