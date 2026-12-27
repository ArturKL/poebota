using PoEBot.Domain;

namespace PoEBot.Domain.Tests;

public sealed class MoneyTests
{
    [Fact]
    public void CurrencyId_Normalizes_And_Rejects_Empty()
    {
        Assert.Equal("greater-exalted-orb", new CurrencyId(" Greater-Exalted-Orb ").Value);
        Assert.Throws<ArgumentException>(() => new CurrencyId(" "));
    }

    [Fact]
    public void Money_Requires_Positive_Amount()
    {
        var currency = new CurrencyId("exalted");

        Assert.Throws<ArgumentOutOfRangeException>(() => new Money(0, currency));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Money(-1, currency));
    }

    [Fact]
    public void Money_Compares_Only_Same_Currency()
    {
        var exalted = new CurrencyId("exalted");
        var divine = new CurrencyId("divine");

        Assert.True(new Money(2, exalted).IsGreaterThan(new Money(1, exalted)));
        Assert.False(new Money(1, exalted).IsGreaterThan(new Money(1, exalted)));
        Assert.Throws<InvalidOperationException>(() => new Money(1, exalted).IsGreaterThan(new Money(1, divine)));
    }

    [Fact]
    public void GoldAmount_Allows_Zero_And_Rejects_Negative()
    {
        Assert.Equal(0, new GoldAmount(0).Value);
        Assert.Throws<ArgumentOutOfRangeException>(() => new GoldAmount(-1));
    }

    [Fact]
    public void AcquisitionPolicy_Requires_Positive_Price_And_NonNegative_Fee()
    {
        var currency = new CurrencyId("exalted");

        Assert.Throws<ArgumentOutOfRangeException>(() => new AcquisitionPolicy(currency, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AcquisitionPolicy(currency, 1, -1));
    }
}
