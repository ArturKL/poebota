using System.Globalization;
using System.Text.RegularExpressions;
using PoEBot.Domain;

namespace PoEBot.Game.Windows;

public static partial class GameOfferTextParser
{
    public static GameOfferObservation Parse(
        string? text,
        TravelExpectation expected,
        bool purpleHighlightDetected,
        CurrencyCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(catalog);
        var raw = text ?? string.Empty;
        var normalized = NormalizeText(raw);
        var merchant = WordMerchant().IsMatch(normalized);
        var itemSeen = IsLabelPresent(normalized, expected.ItemName);
        var baseTypeSeen = IsLabelPresent(normalized, expected.BaseType);
        var price = ExtractPrice(normalized, catalog);
        var fee = ExtractFee(normalized);

        return new GameOfferObservation(
            MerchantDetected: merchant,
            PurpleHighlightDetected: purpleHighlightDetected,
            ItemName: itemSeen ? expected.ItemName : null,
            BaseType: baseTypeSeen ? expected.BaseType : null,
            PriceAmount: price.Amount,
            CurrencyId: price.CurrencyId,
            GoldFee: fee);
    }

    private static bool IsLabelPresent(string normalizedText, string? expected)
    {
        if (string.IsNullOrWhiteSpace(expected))
        {
            return false;
        }

        var normalizedExpected = NormalizeText(expected);
        return normalizedExpected.Length > 0 &&
               normalizedText.Contains(normalizedExpected, StringComparison.Ordinal);
    }

    private static (decimal? Amount, string? CurrencyId) ExtractPrice(
        string text,
        CurrencyCatalog catalog)
    {
        var candidates = new HashSet<(decimal Amount, string CurrencyId)>();
        foreach (var (label, currencyId) in catalog.ByNormalizedLabel
                     .OrderByDescending(pair => pair.Key.Length))
        {
            var escaped = Regex.Escape(label);
            var pattern = $@"(?<![a-z0-9])(?<amount>\d+(?:[.,]\d+)?)\s*[x×]?\s*{escaped}(?![a-z])";
            foreach (Match match in Regex.Matches(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                if (TryParsePriceAmount(match.Groups["amount"].Value, out var amount))
                {
                    candidates.Add((amount, currencyId));
                }
            }
        }

        return candidates.Count == 1 ? candidates.First() : (null, null);
    }

    private static long? ExtractFee(string text)
    {
        var candidates = new HashSet<long>();
        foreach (Match match in FeePattern().Matches(text))
        {
            var digits = new string(match.Groups["amount"].Value.Where(char.IsDigit).ToArray());
            if (digits.Length > 0 &&
                long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var fee))
            {
                candidates.Add(fee);
            }
        }

        return candidates.Count == 1 ? candidates.First() : null;
    }

    private static bool TryParsePriceAmount(string value, out decimal amount)
    {
        var normalized = value.Trim();
        if (decimal.TryParse(
                normalized,
                NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture,
                out amount) &&
            amount > 0)
        {
            return true;
        }

        amount = 0;
        return false;
    }

    private static string NormalizeText(string value) =>
        Regex.Replace(value, @"\s+", " ").Trim().ToLowerInvariant();

    [GeneratedRegex(@"\bmerchant\b", RegexOptions.CultureInvariant)]
    private static partial Regex WordMerchant();

    [GeneratedRegex(@"(?i)\bfee\b[^0-9]{0,16}(?<amount>[0-9][0-9,.'\s]*)", RegexOptions.CultureInvariant)]
    private static partial Regex FeePattern();
}
