using System.Reflection;
using System.Text.Json;
using PoEBot.Domain;

namespace PoEBot.Game.Windows;

public sealed class CurrencyCatalog
{
    private readonly Dictionary<string, string> _byLabel;

    private CurrencyCatalog(Dictionary<string, string> byLabel)
    {
        _byLabel = byLabel;
    }

    public static CurrencyCatalog LoadDefault()
    {
        var assembly = typeof(CurrencyCatalog).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith("currency-catalog.json", StringComparison.OrdinalIgnoreCase));
        if (resourceName is null)
        {
            return new CurrencyCatalog([]);
        }

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return new CurrencyCatalog([]);
        }

        using var document = JsonDocument.Parse(stream);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object ||
                !entry.TryGetProperty("id", out var idElement) ||
                !entry.TryGetProperty("text", out var textElement))
            {
                continue;
            }

            var id = idElement.GetString();
            var text = textElement.GetString();
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            map[TravelText.Normalize(text)] = id;
        }

        return new CurrencyCatalog(map);
    }

    public IReadOnlyDictionary<string, string> ByNormalizedLabel => _byLabel;

    public string? FindId(string label) =>
        _byLabel.TryGetValue(TravelText.Normalize(label), out var id) ? id : null;

    public string? FindLabel(string currencyId)
    {
        foreach (var pair in _byLabel)
        {
            if (string.Equals(pair.Value, currencyId, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Key;
            }
        }

        return null;
    }
}
