namespace PoEBot.Domain;

public sealed record AcquisitionPolicy
{
    public CurrencyId AllowedCurrency { get; }
    public Money MaxPrice { get; }
    public GoldAmount MaxGoldFee { get; }

    public AcquisitionPolicy(CurrencyId allowedCurrency, decimal maxPrice, long maxGoldFee)
    {
        if (maxPrice <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPrice), "Maximum price must be positive.");
        }

        if (maxGoldFee < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxGoldFee), "Maximum gold fee cannot be negative.");
        }

        AllowedCurrency = allowedCurrency;
        MaxPrice = new Money(maxPrice, allowedCurrency);
        MaxGoldFee = new GoldAmount(maxGoldFee);
    }
}
