using System.Globalization;
using System.Text;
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
        return Parse(raw, raw, expected, ContainsMerchant(raw), purpleHighlightDetected, catalog);
    }

    public static GameOfferObservation Parse(
        string? screenText,
        string? tooltipText,
        TravelExpectation expected,
        bool merchantDetected,
        bool purpleHighlightDetected,
        CurrencyCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(catalog);
        var screen = screenText ?? string.Empty;
        var tooltip = tooltipText ?? string.Empty;

        var itemSeen =
            IsLabelPresent(tooltip, expected.ItemName) ||
            IsLabelPresent(screen, expected.ItemName);
        var baseTypeSeen =
            IsLabelPresent(tooltip, expected.BaseType) ||
            IsLabelPresent(screen, expected.BaseType);

        var screenFields = ExtractFields(screen, catalog);
        var tooltipFields = ExtractFields(tooltip, catalog);
        var prices = tooltipFields.Prices.Count > 0 ? tooltipFields.Prices : screenFields.Prices;
        var fees = tooltipFields.Fees.Count > 0 ? tooltipFields.Fees : screenFields.Fees;

        (decimal Amount, string CurrencyId)? price =
            prices.Count == 1 ? prices.First() : null;
        long? fee = fees.Count == 1 ? fees.First() : null;

        return new GameOfferObservation(
            MerchantDetected: merchantDetected,
            PurpleHighlightDetected: purpleHighlightDetected,
            ItemName: itemSeen ? expected.ItemName : null,
            BaseType: baseTypeSeen ? expected.BaseType : null,
            PriceAmount: price?.Amount,
            CurrencyId: price?.CurrencyId,
            GoldFee: fee);
    }

    public static bool ContainsMerchant(string? text) =>
        WordMerchant().IsMatch(NormalizeText(text ?? string.Empty));

    private static bool IsLabelPresent(string text, string? expected)
    {
        if (string.IsNullOrWhiteSpace(expected))
        {
            return false;
        }

        var normalizedExpected = NormalizeLabel(expected);
        var normalizedText = NormalizeLabel(text);
        if (normalizedExpected.Length == 0 || normalizedText.Length == 0)
        {
            return false;
        }

        return ContainsApproximate(
            normalizedText,
            normalizedExpected,
            Tolerance(normalizedExpected.Length));
    }

    private static FieldCandidates ExtractFields(string text, CurrencyCatalog catalog)
    {
        var candidates = new FieldCandidates();
        if (string.IsNullOrWhiteSpace(text))
        {
            return candidates;
        }

        foreach (Match match in FeePattern().Matches(text))
        {
            var digits = new string(match.Groups["amount"].Value.Where(char.IsDigit).ToArray());
            if (digits.Length > 0 &&
                long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var fee))
            {
                candidates.Fees.Add(fee);
            }
        }

        var lines = text.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
        var feeAnchorLineIndices = new SortedSet<int>();
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (FindCurrencyId(line, catalog) is not null)
            {
                feeAnchorLineIndices.Add(index);
            }

            foreach (Match match in PricePattern().Matches(line))
            {
                var rest = line[(match.Index + match.Length)..];
                var currencyId = FindCurrencyId(rest, catalog);
                if (currencyId is null ||
                    !TryParsePriceAmount(match.Groups["amount"].Value, out var amount))
                {
                    continue;
                }

                candidates.Prices.Add((amount, currencyId));
                feeAnchorLineIndices.Add(index);
            }
        }

        foreach (var anchorLineIndex in feeAnchorLineIndices)
        {
            var remainingLines = 5;
            for (var index = anchorLineIndex + 1;
                 index < lines.Length && remainingLines > 0;
                 index++)
            {
                if (string.IsNullOrWhiteSpace(lines[index]))
                {
                    continue;
                }

                remainingLines--;
                if (TryParseFeeLine(lines[index], catalog, out var fee))
                {
                    candidates.Fees.Add(fee);
                    break;
                }
            }
        }

        return candidates;
    }

    private static string? FindCurrencyId(string text, CurrencyCatalog catalog)
    {
        var normalized = NormalizeLabel(text);
        if (normalized.Length == 0)
        {
            return null;
        }

        var bestLength = -1;
        var bestIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (label, currencyId) in catalog.ByNormalizedLabel)
        {
            var normalizedLabel = NormalizeLabel(label);
            if (normalizedLabel.Length < 3 ||
                !ContainsApproximate(normalized, normalizedLabel, Tolerance(normalizedLabel.Length)))
            {
                continue;
            }

            if (normalizedLabel.Length > bestLength)
            {
                bestLength = normalizedLabel.Length;
                bestIds.Clear();
                bestIds.Add(currencyId);
            }
            else if (normalizedLabel.Length == bestLength)
            {
                bestIds.Add(currencyId);
            }
        }

        return bestIds.Count == 1 ? bestIds.First() : null;
    }

    private static bool TryParseFeeLine(string line, CurrencyCatalog catalog, out long fee)
    {
        fee = 0;
        var trimmed = line.Trim();
        if (trimmed.Length == 0 ||
            PricePattern().IsMatch(trimmed) ||
            FindCurrencyId(trimmed, catalog) is not null)
        {
            return false;
        }

        var tokens = NumericToken().Matches(trimmed);
        if (tokens.Count == 0)
        {
            return false;
        }

        var digits = new string(tokens[^1].Value.Where(char.IsDigit).ToArray());
        return digits.Length is > 0 and <= 9 &&
               long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out fee);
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

    private static bool ContainsApproximate(string haystack, string needle, int maxDistance)
    {
        if (needle.Length == 0)
        {
            return false;
        }

        if (haystack.Contains(needle, StringComparison.Ordinal))
        {
            return true;
        }

        if (maxDistance <= 0)
        {
            return false;
        }

        var minLength = Math.Max(1, needle.Length - maxDistance);
        var maxLength = Math.Min(needle.Length + maxDistance, haystack.Length);
        for (var length = minLength; length <= maxLength; length++)
        {
            for (var start = 0; start + length <= haystack.Length; start++)
            {
                if (DistanceWithin(haystack.AsSpan(start, length), needle, maxDistance))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool DistanceWithin(ReadOnlySpan<char> value, string target, int maxDistance)
    {
        if (Math.Abs(value.Length - target.Length) > maxDistance)
        {
            return false;
        }

        var previous = new int[target.Length + 1];
        var current = new int[target.Length + 1];
        for (var column = 0; column <= target.Length; column++)
        {
            previous[column] = column;
        }

        for (var row = 1; row <= value.Length; row++)
        {
            current[0] = row;
            var rowMinimum = current[0];
            for (var column = 1; column <= target.Length; column++)
            {
                var substitution = previous[column - 1] +
                    (value[row - 1] == target[column - 1] ? 0 : 1);
                current[column] = Math.Min(
                    Math.Min(previous[column] + 1, current[column - 1] + 1),
                    substitution);
                rowMinimum = Math.Min(rowMinimum, current[column]);
            }

            if (rowMinimum > maxDistance)
            {
                return false;
            }

            (previous, current) = (current, previous);
        }

        return previous[target.Length] <= maxDistance;
    }

    private static int Tolerance(int length) => length switch
    {
        < 6 => 0,
        < 12 => 1,
        < 24 => 2,
        _ => 3,
    };

    private static string NormalizeLabel(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
            }
        }

        return builder.ToString();
    }

    private static string NormalizeText(string value) =>
        Regex.Replace(value, @"\s+", " ").Trim().ToLowerInvariant();

    private sealed class FieldCandidates
    {
        public HashSet<(decimal Amount, string CurrencyId)> Prices { get; } = [];
        public HashSet<long> Fees { get; } = [];
    }

    [GeneratedRegex(@"\b(?:m)?erchant\b", RegexOptions.CultureInvariant)]
    private static partial Regex WordMerchant();

    [GeneratedRegex(@"(?i)\bfee\b[^0-9]{0,16}(?<amount>[0-9][0-9,.'\t ]*)", RegexOptions.CultureInvariant)]
    private static partial Regex FeePattern();

    [GeneratedRegex(@"(?<![a-z0-9])(?<amount>\d+(?:[.,]\d+)?)\s*[x×]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PricePattern();

    [GeneratedRegex(@"[0-9][0-9,.'\.]*", RegexOptions.CultureInvariant)]
    private static partial Regex NumericToken();
}
