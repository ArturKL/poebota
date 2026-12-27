using System.Globalization;

namespace PoEBot.Domain;

public readonly record struct CurrencyId
{
    public string Value { get; }

    public CurrencyId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Currency id is required.", nameof(value));
        }

        Value = value.Trim().ToLowerInvariant();
    }

    public override string ToString() => Value;
}

public readonly record struct Money
{
    public decimal Amount { get; }
    public CurrencyId Currency { get; }

    public Money(decimal amount, CurrencyId currency)
    {
        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "Money amount must be positive.");
        }

        Amount = amount;
        Currency = currency;
    }

    public bool IsGreaterThan(Money other)
    {
        if (Currency != other.Currency)
        {
            throw new InvalidOperationException("Money amounts in different currencies cannot be compared.");
        }

        return Amount > other.Amount;
    }

    public override string ToString() => $"{Amount.ToString("0.########", CultureInfo.InvariantCulture)} {Currency}";
}

public readonly record struct GoldAmount
{
    public long Value { get; }

    public GoldAmount(long value)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Gold amount cannot be negative.");
        }

        Value = value;
    }

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
